[CmdletBinding()]
param(
    [string] $CandidateVersion,
    [string] $CandidateFeed,
    [ValidateSet('net10.0', 'net11.0')]
    [string[]] $Framework = @('net10.0', 'net11.0')
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$integration = Join-Path $PSScriptRoot 'Syntamark.Roslyn.Integration.csproj'
$compiler = Join-Path $PSScriptRoot 'CompilerHost/CompilerHost.csproj'
$outputRoot = Join-Path $root '.local/roslyn-canary'
$null = New-Item -ItemType Directory -Path $outputRoot -Force
if ([bool]$CandidateVersion -ne [bool]$CandidateFeed) {
    throw 'CandidateVersion and CandidateFeed must be specified together.'
}
$work = Join-Path $outputRoot 'project'
if ($CandidateVersion) {
    $work = Join-Path $outputRoot ([Guid]::NewGuid().ToString('N'))
}
$properties = @('--artifacts-path', $work)
if ($CandidateVersion) {
    $properties += "-p:SyntamarkCandidateVersion=$CandidateVersion"
    $feedPath = (Resolve-Path -LiteralPath $CandidateFeed).Path
    $escapedFeed = [System.Security.SecurityElement]::Escape($feedPath)
    $null = New-Item -ItemType Directory -Path $work
    $candidateConfig = Join-Path $work 'NuGet.Config'
    $configText = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="candidate" value="$escapedFeed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="candidate"><package pattern="Syntamark" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@
    [System.IO.File]::WriteAllText($candidateConfig, $configText, [System.Text.UTF8Encoding]::new($false))
    & dotnet restore $integration @properties --configfile $candidateConfig --packages (Join-Path $work packages)
}
else {
    & dotnet restore $integration @properties --locked-mode
}
if ($LASTEXITCODE -ne 0) { throw 'Analyzer integration restore failed.' }
& dotnet restore $compiler --locked-mode --artifacts-path $work
if ($LASTEXITCODE -ne 0) { throw 'Compiler-host restore failed.' }

function Invoke-Canary([string] $Action, [string[]] $DotnetArguments) {
    $wrapper = Join-Path $HOME '.agents/skills/rtk-dotnet-verify/scripts/Invoke-RtkDotNet.ps1'
    if (Test-Path -LiteralPath $wrapper) {
        & $wrapper -Action $Action -Arguments $DotnetArguments
    }
    else {
        & dotnet $Action @DotnetArguments
    }
    if ($LASTEXITCODE -ne 0) { throw "Canary $Action failed." }
}

foreach ($targetFramework in $Framework) {
    $output = Join-Path $outputRoot $targetFramework
    $null = New-Item -ItemType Directory -Path $output -Force
    Invoke-Canary test (@('--project', $integration, '-c', 'Release', '-f', $targetFramework, '--no-restore') + $properties)
    $analyzer = @(Get-ChildItem -LiteralPath (Join-Path $work 'bin/Syntamark.Roslyn') -Recurse -File -Filter Syntamark.Roslyn.dll)
    if ($analyzer.Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $analyzer[0].DirectoryName 'Syntamark.dll'))) {
        throw 'The analyzer output must contain the netstandard2.0 parser alongside the analyzer.'
    }
    $markdown = Join-Path $output 'snapshot.md'
    $sarif = Join-Path $output 'compiler.sarif'
    $buildArguments = @($compiler, '-c', 'Release', '-f', $targetFramework, '--no-restore', '--artifacts-path', $work, '-t:Rebuild',
        "-p:CanaryAnalyzerDirectory=$($analyzer[0].DirectoryName)", "-p:CanaryMarkdown=$markdown", "-p:CanaryErrorLog=$sarif")
    $utf8 = [System.Text.UTF8Encoding]::new($false)
    $snapshot = "`u{FEFF}---`r`ntitle: 😀`r`n---`r`n# TODO &amp;😀`r`n[x]()`r`n"
    $snapshot += "`r`n<div>`r`n# TODO Hidden`r`n[bad](/wrong)`r`n</div>`r`n`r`ntext <span>**bold** [x](/u)</span>`r`n"
    [System.IO.File]::WriteAllText($markdown, $snapshot, $utf8)
    Invoke-Canary build $buildArguments
    $results = (Get-Content -LiteralPath $sarif -Raw | ConvertFrom-Json).runs[0].results
    $todo = @($results | Where-Object ruleId -eq 'SMC001')
    $identity = @($results | Where-Object ruleId -eq 'SMC000')
    if ($todo.Count -ne 1 -or $identity.Count -ne 1 -or $identity[0].message.text -notmatch 'status=Complete; YAML=native-yaml/1;') {
        throw 'Real compiler host did not load the parser and native YAML or emit the expected diagnostics.'
    }
    if ($CandidateVersion -and !$identity[0].message.text.EndsWith("parser=$CandidateVersion", [StringComparison]::Ordinal)) {
        throw 'Actual compiler loaded parser stamp differs from the prepared candidate.'
    }
    if ($identity[0].message.text -notmatch 'profile=commonmark/0\.31\.2; syntax=Document; nodes=[1-9][0-9]*; HTML=3; YAMLstate=Parsed;') {
        throw 'Actual compiler did not execute the candidate standard syntax path and separate native YAML probe.'
    }
    $region = $todo[0].locations[0].physicalLocation.region
    if ($region.startLine -ne 4 -or $region.startColumn -ne 3 -or $region.endColumn -ne 15) {
        throw "Compiler diagnostic UTF-16 region differs: $($region | ConvertTo-Json -Compress)"
    }
    $initial = @{ startLine = $region.startLine; startColumn = $region.startColumn; endColumn = $region.endColumn }
    Copy-Item -LiteralPath $sarif -Destination (Join-Path $output 'compiler-original.sarif') -Force
    [System.IO.File]::WriteAllText($markdown, "# Done`r`n", $utf8)
    Invoke-Canary build $buildArguments
    $edited = (Get-Content -LiteralPath $sarif -Raw | ConvertFrom-Json).runs[0].results
    if (@($edited | Where-Object ruleId -eq 'SMC001').Count -ne 0) {
        throw 'Real compiler retained the edited snapshot diagnostic.'
    }
    $sdk = & dotnet --version
    @{
        status = 'PASS'; sdk = $sdk; framework = $targetFramework; packageVersion = $(if ($CandidateVersion) { $CandidateVersion } else { 'project reference' })
        compilerIdentityDiagnostic = $identity[0].message.text; originalRegion = $initial
        profileId = 'commonmark/0.31.2'
        syntaxRequested = $true; yamlProbeProfileId = 'syntamark/4'; yamlProfileId = 'native-yaml/1'
        driverRoslynVersion = '4.14.0'; host = 'dotnet build (UseSharedCompilation=false)'; ide = 'unverified'
    } | ConvertTo-Json | Tee-Object -FilePath (Join-Path $output 'result.json')
}
