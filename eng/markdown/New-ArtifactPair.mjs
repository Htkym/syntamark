// Explicit stages only: prepare performs Git/file I/O; seal/verify-restored follow authorized dotnet work.
import fs from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {execFileSync} from 'node:child_process';
import {inflateRawSync} from 'node:zlib';
import {fileURLToPath} from 'node:url';

const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../..');
const [action,...args]=process.argv.slice(2);
const component='src/Syntamark/';
const stamp=component+'Portable/MarkdownParserVersion.g.cs';
const ids=['Syntamark','Syntamark.Source'];
const versionPattern=/(?:1\.0\.[01]|1\.[12]\.0|[23]\.0\.0(?:-preview\.[1-9][0-9]*)?)/;
const runtimeFrameworks=['net10.0','net11.0'];
const sha=b=>createHash('sha256').update(b).digest('hex');
const json=p=>JSON.parse(fs.readFileSync(p,'utf8'));
function assert(ok,why){if(!ok)throw Error(why);}
function git(args){return execFileSync('git',args,{cwd:root,windowsHide:true,maxBuffer:4*1024*1024});}
function blob(commit,p){return git(['show',commit+':'+p]);}
function write(p,b){fs.mkdirSync(path.dirname(p),{recursive:true});fs.writeFileSync(p,b,{flag:'wx'});}
function writeJson(p,v){write(p,JSON.stringify(v,null,2)+'\n');}
function hashFiles(entries){
  const h=createHash('sha256');
  for(const {path:p,bytes} of entries){
    const pb=Buffer.from(p,'utf8'),n=Buffer.alloc(8);
    n.writeBigUInt64BE(BigInt(pb.length));h.update(n);h.update(pb);
    n.writeBigUInt64BE(BigInt(bytes.length));h.update(n);h.update(bytes);
  }
  return h.digest('hex');
}
function zip(p){
  const b=fs.readFileSync(p),out=new Map();assert(b.length>=22,'ZIP too short');let e=b.length-22;
  while(e>=Math.max(0,b.length-65557)&&b.readUInt32LE(e)!==0x06054b50)e--;
  assert(e>=Math.max(0,b.length-65557),'ZIP directory missing');
  const count=b.readUInt16LE(e+10);let at=b.readUInt32LE(e+16);
  for(let i=0;i<count;i++){
    assert(b.readUInt32LE(at)===0x02014b50,'Invalid ZIP entry');
    const flags=b.readUInt16LE(at+8),method=b.readUInt16LE(at+10),compressed=b.readUInt32LE(at+20);
    const size=b.readUInt32LE(at+24),nl=b.readUInt16LE(at+28),xl=b.readUInt16LE(at+30),cl=b.readUInt16LE(at+32);
    const name=b.subarray(at+46,at+46+nl).toString('utf8'),local=b.readUInt32LE(at+42);
    assert(!name.startsWith('/')&&!name.includes('\\')&&!name.includes(':')&&!name.split('/').includes('..')&&!out.has(name),'Unsafe/duplicate ZIP path');
    assert((flags&1)===0&&[0,8].includes(method)&&size<8*1024*1024,'Unsupported ZIP format/size');
    assert(b.readUInt32LE(local)===0x04034b50,'Invalid ZIP local entry');
    const start=local+30+b.readUInt16LE(local+26)+b.readUInt16LE(local+28),data=b.subarray(start,start+compressed);
    const bytes=method===8?inflateRawSync(data,{maxOutputLength:8*1024*1024}):data;
    assert(bytes.length===size,'ZIP entry length mismatch');out.set(name,bytes);
    at+=46+nl+xl+cl;
  }
  return out;
}
function checkLicenses(z,metadata){
  for(const license of metadata.licenses)
    assert(z.has(license.packagePath)&&sha(z.get(license.packagePath))===license.sha256,'License mismatch: '+license.packagePath);
}
function checkParserDependencies(z,nuspec){
  assert(!/<dependency\s/.test(nuspec),'Parser package must have no third-party package dependencies');
  for(const [name,bytes] of z){
    assert(!/(?:^|\/)(?:YamlDotNet|SkiaSharp)[^/]*\.(?:dll|so|dylib)$/i.test(name),'Retired dependency payload: '+name);
    if(name.endsWith('.cs'))assert(!/\b(?:using\s+YamlDotNet|YamlDotNet\.|SkiaSharp\.)/.test(bytes.toString()),'Source imports a retired dependency: '+name);
  }
}
function checkIcon(z,metadata,nuspec){
  if(!metadata.icon)return;
  const {packagePath,sha256}=metadata.icon;
  assert(z.has(packagePath)&&sha(z.get(packagePath))===sha256,'Packaged icon changed');
  assert(nuspec.includes('<icon>'+packagePath+'</icon>'),'Package icon reference mismatch');
}
function checkPublishedPackage(local,published){
  const expected=zip(local),actual=zip(published);
  // NuGet.org adds a repository signature; all original package entries must match.
  actual.delete('.signature.p7s');
  assert(expected.size===actual.size,'Published package entry set differs from the sealed package');
  for(const [name,bytes] of expected)
    assert(actual.has(name)&&bytes.equals(actual.get(name)),'Published package differs from the sealed package: '+name);
  console.log(JSON.stringify({matchesSealedPackage:true,entries:expected.size}));
}
function assemblyDigests(packageEntries,frameworks){
  const assets=frameworks.map(framework=>'lib/'+framework+'/Syntamark.dll');
  const digests=frameworks.map((framework,index)=>{
    const asset=assets[index];
    assert(packageEntries.has(asset),'Runtime facade DLL missing: '+asset);
    return [framework,sha(packageEntries.get(asset))];
  });
  if(frameworks.length>1)
    assert([...packageEntries.keys()].filter(p=>/\.dll$/i.test(p)).length===assets.length,'Unexpected runtime DLL payload');
  return Object.fromEntries(digests);
}
function equalDigests(actual,expected){
  return actual!==null&&typeof actual==='object'&&
    Object.keys(actual).length===Object.keys(expected).length&&
    Object.entries(expected).every(([framework,digest])=>actual[framework]===digest);
}
function legacyAssemblyDigest(manifest){
  return !/^3\.0\.0(?:-|$)/.test(manifest.componentVersion)&&typeof manifest.artifacts.runtime.assemblySha256==='string';
}
function prepare(commit,version,out){
  assert(/^[0-9a-f]{40}$/.test(commit),'Require one full source commit');
  assert(version.match(versionPattern)?.[0]===version,'Require one new immutable 1.0.0, 1.0.1, 1.1.0, 1.2.0, 2.0.0[-preview.N] or 3.0.0[-preview.N]');
  assert(!json(path.join(root,'eng/markdown/immutable-versions.json')).some(a=>a.componentVersion===version),'Version is already immutable; choose an unused version');
  out=path.resolve(out);assert(!fs.existsSync(out),'Never overwrite an artifact stage; choose new output/version');
  assert(git(['rev-parse',commit+'^{commit}']).toString().trim()===commit,'Source commit mismatch');
  const all=git(['ls-tree','-r','--name-only',commit,'--',component]).toString().trim().split('\n');
  const selected=all.filter(p=>(p.startsWith(component+'Portable/')&&p.endsWith('.cs')&&p!==stamp)||p.startsWith(component+'Contracts/'));
  selected.sort((a,b)=>Buffer.compare(Buffer.from(a),Buffer.from(b)));
  const entries=selected.map(p=>({path:p,bytes:blob(commit,p)})),hash=hashFiles(entries);
  const stampBytes=blob(commit,stamp),parserVersion='1/'+hash;
  assert(stampBytes.toString().includes('"'+parserVersion+'"'),'Canonical hash differs from the selected Git stamp');
  const dependencies=JSON.parse(blob(commit,component+'Contracts/markdown-dependencies.json'));
  assert(JSON.stringify(dependencies.dependencies)===JSON.stringify({}),'Portable parser must have no third-party dependencies');
  assert(dependencies.yamlProfileId==='native-yaml/1','Unexpected YAML profile');
  const profile=JSON.parse(blob(commit,component+'Contracts/markdown-profile.json'));
  const defaultProfileId=profile.defaultProfileId??profile.profileId;
  const supportedProfileIds=(profile.availableProfiles??[{profileId:profile.profileId}]).map(p=>p.profileId);
  assert(defaultProfileId==='lithosharp-markdown/1'&&supportedProfileIds.includes(defaultProfileId),'Unexpected default profile');
  const metadata={
    componentVersion:version,sourceCommit:commit,canonicalSourceHash:hash,parserVersion,
    sourceRepository:{kind:'git',url:'https://github.com/Htkym/syntamark',component:'Syntamark',historyMap:'eng/markdown/source-history.json'},
    contractVersion:dependencies.contractVersion,profileId:defaultProfileId,defaultProfileId,supportedProfileIds,
    hashEncoding:'UTF8 path byte order + uint64 BE path/content lengths + Git blob bytes',
    excludedGeneratedStamp:stamp,
    dependencies:[],yamlProfileId:dependencies.yamlProfileId,
    canonicalFiles:entries.map(e=>({path:e.path,byteLength:e.bytes.length,sha256:sha(e.bytes)})),
    generatedStamp:{packagePath:'src/Portable/MarkdownParserVersion.g.cs',sha256:sha(stampBytes)},
    licenses:[],runtimeFiles:[],packagingInputs:[]
  };
  const icon=blob(commit,'images/icon.png');
  metadata.icon={sourcePath:'images/icon.png',packagePath:'icon.png',sha256:sha(icon)};
  for(const kind of ['runtime','source'])write(path.join(out,kind,metadata.icon.packagePath),icon);
  const retainedLicenses=git(['ls-tree','-r','--name-only',commit,'--','licenses']).toString().trim().split('\n');
  const licenseMap=[['LICENSE','LICENSE'],
    ...['licenses/WHATWG.LICENSE.txt','licenses/Unicode.LICENSE.txt'].filter(p=>retainedLicenses.includes(p)).map(p=>[p,p])];
  // Keep notices specific to the portable component; site-only dependencies are not distributed.
  const notice=Buffer.from('Portable parser author/license are preserved in LICENSE.\n'
    +(retainedLicenses.includes('licenses/WHATWG.LICENSE.txt')?'CommonMark named entity data derives from WHATWG HTML source portions (BSD-3-Clause); see licenses/WHATWG.LICENSE.txt.\n':'')
    +(retainedLicenses.includes('licenses/Unicode.LICENSE.txt')?'CommonMark Unicode case folding data is covered by the Unicode data license; see licenses/Unicode.LICENSE.txt.\n':''));
  for(const [original,packagePath] of licenseMap){
    const bytes=blob(commit,original);metadata.licenses.push({sourcePath:original,packagePath,sha256:sha(bytes)});
    for(const kind of ['runtime','source'])write(path.join(out,kind,packagePath),bytes);
  }
  metadata.licenses.push({packagePath:'licenses/THIRD-PARTY-NOTICES.md',sha256:sha(notice)});
  for(const kind of ['runtime','source'])write(path.join(out,kind,'licenses/THIRD-PARTY-NOTICES.md'),notice);
  for(const e of entries){
    const relative=e.path.slice(component.length);
    if(relative.startsWith('Portable/')){
      write(path.join(out,'runtime',relative),e.bytes);
      write(path.join(out,'source','src',relative),e.bytes);
    }else write(path.join(out,'source','contracts',path.basename(relative)),e.bytes);
  }
  write(path.join(out,'runtime','Portable/MarkdownParserVersion.g.cs'),stampBytes);
  write(path.join(out,'source','src/Portable/MarkdownParserVersion.g.cs'),stampBytes);
  for(const original of all.filter(p=>p.startsWith(component+'Public/')||p.startsWith(component+'Properties/'))){
    const bytes=blob(commit,original),stagePath=original.slice(component.length);
    metadata.runtimeFiles.push({path:original,stagePath,byteLength:bytes.length,sha256:sha(bytes)});
    write(path.join(out,'runtime',stagePath),bytes);
  }
  for(const template of ['runtime.csproj','source.csproj','Syntamark.Source.targets']){
    const input=fs.readFileSync(path.join(root,'eng/markdown/package',template));
    const text=input.toString().replaceAll('__VERSION__',version).replaceAll('__COMMIT__',commit).replaceAll('__PARSER_VERSION__',parserVersion);
    const target=template.endsWith('.targets')?path.join(out,'source','build',template):
      path.join(out,template.split('.')[0],template);
    metadata.packagingInputs.push({path:'eng/markdown/package/'+template,sha256:sha(input),stagePath:path.relative(out,target).replaceAll('\\','/'),stagedSha256:sha(Buffer.from(text))});
    write(target,text);
  }
  const readmeInput=blob(commit,'README.md');
  // Replace installation selections, not historical release statements.
  const readme=Buffer.from(readmeInput.toString()
    .replace(new RegExp('(dotnet add package Syntamark --version )'+versionPattern.source+'(?=\\s|$)','g'),(_,prefix)=>prefix+version)
    .replace(new RegExp('(<SyntamarkSourceVersion>)'+versionPattern.source+'(?=</SyntamarkSourceVersion>)','g'),(_,prefix)=>prefix+version)
    .replace(new RegExp('(<PackageReference Include="Syntamark.Source" Version="\\[)'+versionPattern.source+'(?=\\]")','g'),(_,prefix)=>prefix+version)
    .replace(/\]\((docs\/[^)]+|README(?:\.en)?\.md(?:#[^)]*)?)\)/g,(_,p)=>'](https://github.com/Htkym/syntamark/blob/'+commit+'/'+p+')'));
  metadata.readme={sourcePath:'README.md',packagePath:'README.md',sourceSha256:sha(readmeInput),sha256:sha(readme)};
  for(const kind of ['runtime','source']){
    writeJson(path.join(out,kind,'markdown/manifest.json'),metadata);
    write(path.join(out,kind,'README.md'),readme);
  }
  fs.mkdirSync(path.join(out,'feed'));fs.mkdirSync(path.join(out,'packages'));
  write(path.join(out,'NuGet.Config'),'<?xml version="1.0" encoding="utf-8"?>\n<configuration><packageSources><clear/><add key="pair-local" value="'+path.join(out,'feed').replaceAll('\\','/')+'"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="pair-local"><package pattern="Syntamark"/><package pattern="Syntamark.Source"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>\n');
  writeJson(path.join(out,'prepared.json'),{task:'MD-06',state:'PREPARED_NOT_PACKED',preparedAt:new Date().toISOString(),metadata,
    output:out,feed:path.join(out,'feed'),packages:path.join(out,'packages')});
  console.log(JSON.stringify({state:'PREPARED_NOT_PACKED',componentVersion:version,sourceCommit:commit,canonicalSourceHash:hash,files:entries.length,output:out}));
}
function checkStage(out){
  out=path.resolve(out);const {metadata:m}=json(path.join(out,'prepared.json'));
  for(const e of m.canonicalFiles){
    const relative=e.path.slice(component.length);
    const destinations=relative.startsWith('Portable/')?[path.join(out,'runtime',relative),path.join(out,'source','src',relative)]:[path.join(out,'source','contracts',path.basename(relative))];
    for(const p of destinations)assert(sha(fs.readFileSync(p))===e.sha256,'Staged canonical bytes changed: '+p);
  }
  for(const kind of ['runtime','source']){
    const p=kind==='runtime'?'Portable/MarkdownParserVersion.g.cs':m.generatedStamp.packagePath;
    assert(sha(fs.readFileSync(path.join(out,kind,p)))===m.generatedStamp.sha256,'Staged stamp changed');
    assert(JSON.stringify(json(path.join(out,kind,'markdown/manifest.json')))===JSON.stringify(m),'Staged metadata changed');
    assert(sha(blob(m.sourceCommit,m.icon.sourcePath))===m.icon.sha256&&sha(fs.readFileSync(path.join(out,kind,m.icon.packagePath)))===m.icon.sha256,'Staged icon changed');
    for(const e of m.licenses)assert(sha(fs.readFileSync(path.join(out,kind,e.packagePath)))===e.sha256,'Staged license changed');
    assert(sha(blob(m.sourceCommit,m.readme.sourcePath))===m.readme.sourceSha256&&sha(fs.readFileSync(path.join(out,kind,m.readme.packagePath)))===m.readme.sha256,'Staged README changed');
  }
  const expected=m.canonicalFiles.filter(e=>e.path.startsWith(component+'Portable/')).map(e=>e.path.slice(component.length));
  expected.push('Portable/MarkdownParserVersion.g.cs',...m.runtimeFiles.map(e=>e.stagePath));
  const actual=[];
  function sourceFiles(dir,relative=''){
    for(const item of fs.readdirSync(dir,{withFileTypes:true})){
      if(item.isDirectory()&&['bin','obj'].includes(item.name))continue;
      const p=relative+item.name;
      if(item.isDirectory())sourceFiles(path.join(dir,item.name),p+'/');
      else {assert(item.isFile(),'Unsupported stage entry');if(p.endsWith('.cs'))actual.push(p);}
    }
  }
  sourceFiles(path.join(out,'runtime'));
  assert(JSON.stringify(actual.sort())===JSON.stringify(expected.sort()),'Runtime Compile source set differs from selected Git files');
  for(const e of m.runtimeFiles)assert(sha(fs.readFileSync(path.join(out,'runtime',e.stagePath)))===e.sha256&&sha(blob(m.sourceCommit,e.path))===e.sha256,'Runtime-only source changed');
  for(const e of m.packagingInputs){
    const input=fs.readFileSync(path.join(root,e.path));assert(sha(input)===e.sha256,'Packaging recipe changed after prepare');
    const text=input.toString().replaceAll('__VERSION__',m.componentVersion).replaceAll('__COMMIT__',m.sourceCommit).replaceAll('__PARSER_VERSION__',m.parserVersion);
    const name=path.basename(e.path),p=name.endsWith('.targets')?path.join(out,'source','build',name):path.join(out,name.split('.')[0],name);
    assert(fs.readFileSync(p,'utf8')===text&&sha(fs.readFileSync(p))===e.stagedSha256,'Staged package project/target changed');
  }
  return m;
}
function seal(out){
  out=path.resolve(out);const metadata=checkStage(out);
  assert(!fs.existsSync(path.join(out,'pair-manifest.json')),'Never reseal/overwrite a pair');
  const artifacts={};
  for(let i=0;i<ids.length;i++){
    const kind=i===0?'runtime':'source',p=path.join(out,'feed',ids[i]+'.'+metadata.componentVersion+'.nupkg');
    const bytes=fs.readFileSync(p),z=zip(p),inside=JSON.parse(z.get('markdown/manifest.json').toString());
    assert(JSON.stringify(inside)===JSON.stringify(metadata),'Pair metadata mismatch');
    checkLicenses(z,metadata);
    assert(z.has(metadata.readme.packagePath)&&sha(z.get(metadata.readme.packagePath))===metadata.readme.sha256,'Packaged README changed');
    const nuspec=z.get(ids[i]+'.nuspec').toString();
    checkIcon(z,metadata,nuspec);
    checkParserDependencies(z,nuspec);
    assert(nuspec.includes('<id>'+ids[i]+'</id>')&&nuspec.includes('<version>'+metadata.componentVersion+'</version>'),'Package identity mismatch');
    if(kind==='source'){
      assert(![...z.keys()].some(p=>p.startsWith('lib/')||p.startsWith('buildTransitive/')||p.startsWith('contentFiles/')||p.includes('/Public/')||p.includes('/Properties/')||p.endsWith('AssemblyInfo.cs')),'Forbidden source payload');
      const expected=metadata.canonicalFiles.filter(e=>e.path.startsWith(component+'Portable/')).map(e=>['src/'+e.path.slice(component.length),e.sha256]);
      expected.push([metadata.generatedStamp.packagePath,metadata.generatedStamp.sha256]);
      const actual=[...z.keys()].filter(p=>p.endsWith('.cs'));
      assert(actual.length===expected.length,'Unexpected source files');
      for(const [name,hash] of expected)assert(z.has(name)&&sha(z.get(name))===hash,'Source byte mismatch: '+name);
      for(const e of metadata.canonicalFiles.filter(e=>e.path.startsWith(component+'Contracts/')))
        assert(z.has('contracts/'+path.basename(e.path))&&sha(z.get('contracts/'+path.basename(e.path)))===e.sha256,'Contract byte mismatch');
      const targets=z.get('build/Syntamark.Source.targets').toString();
      assert(targets.includes('SYNTAMARK_SOURCE')&&targets.includes(metadata.parserVersion),'Source target/stamp missing');
      assert(!/<dependencies>[\s\S]*<dependency /.test(nuspec),'Source parser must have no third-party package dependencies');
    }
    artifacts[kind]={packageId:ids[i],componentVersion:metadata.componentVersion,fileName:path.basename(p),sha256:sha(bytes),byteLength:bytes.length};
    if(kind==='runtime')artifacts[kind].assemblySha256=assemblyDigests(z,runtimeFrameworks);
  }
  writeJson(path.join(out,'pair-manifest.json'),{...metadata,state:'PACKED_NOT_HOST_VERIFIED',artifacts});
  console.log(JSON.stringify({state:'PACKED_NOT_HOST_VERIFIED',artifacts}));
}
function verifyRestored(out,canaryPath){
  out=path.resolve(out);const m=json(path.join(out,'pair-manifest.json')),c=json(canaryPath);
  assert(c.status==='PASS'&&c.componentVersion===m.componentVersion&&c.parserVersion===m.parserVersion,'Canary metadata mismatch');
  const expectedDigests=m.artifacts.runtime.assemblySha256;
  if(legacyAssemblyDigest(m)){
    assert(c.runtimeAssemblySha256===expectedDigests,'Runtime loaded DLL differs from nupkg');
  }else{
    assert(equalDigests(c.runtimeAssemblySha256,expectedDigests),'Runtime loaded DLL differs from nupkg');
    assert(JSON.stringify(c.runtimeConsumers.map(row=>row.framework))===JSON.stringify(runtimeFrameworks)&&
      c.runtimeConsumers.every(row=>row.status==='PASS'&&row.assemblySha256===expectedDigests[row.framework]),
      'Runtime consumer matrix differs from the sealed pair');
    const languages=c.sourceLanguageVersions;
    assert(Array.isArray(languages)&&languages.length>0&&new Set(languages).size===languages.length&&
      languages.every(language=>typeof language==='string'&&/^\d+(?:\.0)?$/.test(language)),'Invalid Source language matrix');
    const expectedSource=['netstandard2.0',...runtimeFrameworks].flatMap(framework=>languages.map(language=>framework+'/'+language));
    assert(JSON.stringify(c.sourceConsumers.map(row=>row.framework+'/'+row.languageVersion))===JSON.stringify(expectedSource)&&
      c.sourceConsumers.every(row=>row.status==='PASS'),'Source consumer matrix is incomplete');
  }
  assert(c.sourceParseCompiled&&c.noSourceFacade&&c.noSourceFriendMetadata&&c.expectedStampRejected&&c.noThirdPartyParserDependencies,'Required source host guards missing');
  assert(m.dependencies.length===0&&c.yamlProfileId===m.yamlProfileId,'Actual runtime/source YAML profile differs');
  const restored={};
  for(const [kind,a] of Object.entries(m.artifacts)){
    const p=path.join(out,'packages',a.packageId.toLowerCase(),m.componentVersion,a.packageId.toLowerCase()+'.'+m.componentVersion+'.nupkg');
    assert(sha(fs.readFileSync(p))===a.sha256,'Restored '+kind+' artifact hash mismatch');restored[kind]={sha256:a.sha256};
  }
  writeJson(path.join(out,'restored-verification.json'),{task:'MD-06',state:'PASS',checkedAt:new Date().toISOString(),componentVersion:m.componentVersion,
    sourceCommit:m.sourceCommit,canonicalSourceHash:m.canonicalSourceHash,parserVersion:m.parserVersion,restored,canary:c,
    scope:'Fixed local pair and actual Roslyn compiler-host verification'});
  console.log(JSON.stringify({state:'PASS',componentVersion:m.componentVersion,parserVersion:m.parserVersion,restored}));
}
function checkPair(out,expectedManifestHash){
  out=path.resolve(out);
  assert(/^[0-9a-f]{64}$/.test(expectedManifestHash),'Require the reviewed sealed manifest SHA256');
  const manifest=fs.readFileSync(path.join(out,'pair-manifest.json'));
  assert(sha(manifest)===expectedManifestHash,'Sealed manifest hash mismatch');
  const pair=JSON.parse(manifest.toString());
  const {state,artifacts,...metadata}=pair;
  assert(state==='PACKED_NOT_HOST_VERIFIED','Require a sealed pair manifest');
  assert(/^[0-9a-f]{40}$/.test(metadata.sourceCommit)&&/^[0-9a-f]{64}$/.test(metadata.canonicalSourceHash),'Invalid source identity');
  assert(metadata.parserVersion==='1/'+metadata.canonicalSourceHash,'Parser identity mismatch');
  assert(Object.keys(artifacts).sort().join(',')==='runtime,source','Unexpected artifact set');
  for(let i=0;i<ids.length;i++){
    const kind=i===0?'runtime':'source',a=artifacts[kind];
    assert(a.packageId===ids[i]&&a.componentVersion===metadata.componentVersion&&a.fileName===ids[i]+'.'+metadata.componentVersion+'.nupkg','Artifact identity mismatch');
    const bytes=fs.readFileSync(path.join(out,'feed',a.fileName));
    assert(bytes.length===a.byteLength&&sha(bytes)===a.sha256,'Sealed '+kind+' package hash mismatch');
    const z=zip(path.join(out,'feed',a.fileName));
    assert(JSON.stringify(JSON.parse(z.get('markdown/manifest.json').toString()))===JSON.stringify(metadata),'Packaged metadata mismatch');
    const nuspec=z.get(ids[i]+'.nuspec').toString();
    checkIcon(z,metadata,nuspec);
    checkParserDependencies(z,nuspec);
    assert(nuspec.includes('<id>'+ids[i]+'</id>')&&nuspec.includes('<version>'+metadata.componentVersion+'</version>'),'Packaged version mismatch');
    checkLicenses(z,metadata);
    assert(z.has(metadata.readme.packagePath)&&sha(z.get(metadata.readme.packagePath))===metadata.readme.sha256,'Packaged README mismatch');
    if(kind==='runtime'){
      if(legacyAssemblyDigest(pair))
        assert(assemblyDigests(z,['net10.0'])['net10.0']===a.assemblySha256,'Runtime assembly mismatch');
      else
        assert(equalDigests(a.assemblySha256,assemblyDigests(z,runtimeFrameworks)),'Runtime assembly mismatch');
    }
    else for(const e of metadata.canonicalFiles){
      const relative=e.path.slice(component.length),name=relative.startsWith('Portable/')?'src/'+relative:'contracts/'+path.basename(relative);
      assert(z.has(name)&&sha(z.get(name))===e.sha256,'Packaged canonical source mismatch');
    }
  }
  console.log(JSON.stringify({state:'SEALED_PAIR_BYTES_PASS',componentVersion:metadata.componentVersion,sourceCommit:metadata.sourceCommit,
    canonicalSourceHash:metadata.canonicalSourceHash,manifestSha256:expectedManifestHash,hostVerificationIncluded:false}));
}
if(action==='prepare'&&args.length===3)prepare(...args);
else if(action==='check-stage'&&args.length===1){const m=checkStage(args[0]);console.log(JSON.stringify({state:'STAGE_BYTES_PASS',componentVersion:m.componentVersion,canonicalSourceHash:m.canonicalSourceHash}));}
else if(action==='seal'&&args.length===1)seal(args[0]);
else if(action==='verify-restored'&&args.length===2)verifyRestored(...args);
else if(action==='check-pair'&&args.length===2)checkPair(...args);
else if(action==='check-published-package'&&args.length===2)checkPublishedPackage(...args);
else throw Error('Usage: New-ArtifactPair.mjs prepare <source SHA> <1.0.0|1.0.1|1.1.0|1.2.0|2.0.0[-preview.N]|3.0.0[-preview.N]> <new absolute stage>; check-stage <stage>; seal <stage>; verify-restored <stage> <canary JSON>; check-pair <artifact directory> <manifest SHA256>; check-published-package <sealed nupkg> <published nupkg>');
