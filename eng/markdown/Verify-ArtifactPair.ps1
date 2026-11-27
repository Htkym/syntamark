[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Stage,
    [ValidatePattern('^\d+(?:\.0)?$')][string[]] $SourceLanguageVersions = @('14', '15'),
    [switch] $Sdk10Only
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$stagePath = (Resolve-Path -LiteralPath $Stage).Path
$manifestPath = Join-Path $stagePath 'pair-manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$manifestHash = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
$producer = Join-Path $PSScriptRoot 'New-ArtifactPair.mjs'
& node $producer check-pair $stagePath $manifestHash
if ($LASTEXITCODE -ne 0) { throw 'The sealed pair did not pass byte verification.' }
$legacyDigest = $manifest.artifacts.runtime.assemblySha256 -is [string]
$runtimeFrameworks = if ($legacyDigest) { @('net10.0') } else { @('net10.0', 'net11.0') }
$consumers = Join-Path $stagePath $(if ($Sdk10Only) { 'consumers-sdk10' } else { 'consumers' })
if (Test-Path -LiteralPath $consumers) { throw 'Use a fresh consumer directory; preserve prior verification evidence.' }
$null = New-Item -ItemType Directory -Path $consumers
$utf8 = [Text.UTF8Encoding]::new($false)
$version = $manifest.componentVersion
$config = Join-Path $stagePath 'NuGet.Config'
$packages = Join-Path $stagePath 'packages'

function Build([string] $Project) {
    $wrapper = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)) '.agents/skills/rtk-dotnet-verify/scripts/Invoke-RtkDotNet.ps1'
    $buildArguments = @($Project, '-c', 'Release', '--no-restore')
    if (Test-Path -LiteralPath $wrapper) { & $wrapper -Action build -Arguments $buildArguments }
    else { & dotnet build @buildArguments }
    if ($LASTEXITCODE -ne 0) { throw "Consumer build failed: $Project" }
}

$program = @'
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
#if SOURCE_HOST
using Parser = Syntamark.Compilation.MdParser;
using Parts = Syntamark.Compilation.MdAnalysisParts;
using Options = Syntamark.Compilation.MdOptions;
using Yaml = Syntamark.Compilation.MdYamlParser;
using AnalysisResult = Syntamark.Compilation.MdAnalysisResult;
using TextEdit = Syntamark.Compilation.MdTextEdit;
using Span = Syntamark.Compilation.MdRawRange;
using SourceSnapshot = Syntamark.Compilation.MdSourceSnapshot;
using LinkEdits = Syntamark.Compilation.MdLinkEdits;
#else
using Parser = Syntamark.MarkdownParser;
using Parts = Syntamark.MarkdownAnalysisParts;
using Options = Syntamark.MarkdownParseOptions;
using Yaml = Syntamark.YamlParser;
using AnalysisResult = Syntamark.MarkdownAnalysisResult;
using TextEdit = Syntamark.MarkdownTextEdit;
using Span = Syntamark.RawSpan;
using SourceSnapshot = Syntamark.SourceSnapshot;
using LinkEdits = Syntamark.MarkdownLinkEdits;
#endif

const string markdown = "---\r\ntitle: Pair\r\n---\r\n# Pair 😀\r\n\r\n[guide](guide.md)\r\n\r\nText[^note].\r\n\r\n[^note]: Footnote.\r\n\r\nAlpha\r\n\r\nBeta\r\n\r\nGamma\r\n\r\nTerm {#old}\r\n";
var analysis = Parser.Analyze(markdown, Parts.All, "package-pair", "pair.md", "1",
    new Options(profileId: "syntamark-docs/2"), CancellationToken.None);
if (analysis.Status.ToString() != "Complete" || analysis.Root is null || analysis.ProfileId != "syntamark-docs/2")
    throw new InvalidOperationException("The packaged Markdown documentation profile did not complete.");
const Parts selection = Parts.UnsupportedSyntax;
#if SOURCE_HOST
var session = Syntamark.Compilation.MdParseSession.CreateForAnalysis(markdown, selection,
    "package-pair", "pair.md", "1", new Options(profileId: "syntamark-docs/2"), CancellationToken.None);
#else
var session = Parser.CreateAnalysisSession(markdown, selection, "package-pair", "pair.md", "1",
    new Options(profileId: "syntamark-docs/2"), CancellationToken.None);
#endif
var savedSelection = JsonSerializer.Serialize(SelectedSnapshot(session.Analysis));
var betaStart = markdown.IndexOf("Beta", StringComparison.Ordinal);
const string replacement = "Beta {#edit}";
var changedText = markdown.Remove(betaStart, 4).Insert(betaStart, replacement);
var updated = session.ApplyEdits(session.Analysis.TextHash,
    new[] { new TextEdit(new Span(betaStart, 4), replacement) }, "2", null, CancellationToken.None);
foreach (var selected in new[] { session.Analysis, updated.Analysis })
    if ((int)selected.RequestedParts != 128 || selected.Root is not null
        || selected.GetAvailability(Parts.Syntax).ToString() != "NotRequested"
        || selected.GetAvailability(Parts.UnsupportedSyntax).ToString() != "Complete")
        throw new InvalidOperationException("The analysis session lost its selected output mask or exposed an unrequested root.");
if (updated.Mode.ToString() != "Delta" || updated.ReusedBlocks != 2 || updated.RebasedBlocks != 1)
    throw new InvalidOperationException("The packaged analysis session did not reuse the isolated prefix and rebase the suffix.");
var candidates = updated.Analysis.UnsupportedSyntax!;
var expectedTokens = new[] { "{#edit}", "{#old}" };
if (candidates.Count != expectedTokens.Length)
    throw new InvalidOperationException("The delta did not retain both introduced and shifted unsupported candidates.");
for (var i = 0; i < candidates.Count; i++)
    if (candidates[i].RawSpan.Start != changedText.IndexOf(expectedTokens[i], StringComparison.Ordinal)
        || candidates[i].RawSpan.Length != expectedTokens[i].Length
        || changedText.Substring(candidates[i].RawSpan.Start, candidates[i].RawSpan.Length) != expectedTokens[i])
        throw new InvalidOperationException("An unsupported candidate retained a stale source position.");
if (savedSelection != JsonSerializer.Serialize(SelectedSnapshot(session.Analysis)))
    throw new InvalidOperationException("Applying an edit mutated the previous selected snapshot.");
#if SOURCE_HOST
var bodyStart = updated.Analysis.BodySpan?.Start ?? throw new InvalidOperationException("The selected analysis lost its body envelope.");
if (session.Analysis.Blocks is null || updated.Analysis.Blocks is null || bodyStart <= 0
    || updated.Analysis.Blocks[0].Span.Start != 0
    || !updated.Analysis.Blocks.OfType<Syntamark.Compilation.LithoParagraph>().Any(block =>
        block.Span.Start == changedText.IndexOf("Gamma", StringComparison.Ordinal) - bodyStart))
    throw new InvalidOperationException("The Source analysis session lost body-relative rendering blocks.");
#endif
var analysisSessionSnapshot = new
{
    mask = (int)selection,
    initial = new { mode = session.Mode.ToString(), fallback = session.Fallback.ToString(), session.ReusedBlocks,
        session.RebasedBlocks, session.ParsedBlocks, session.ScanUnits, session.OutputItems, analysis = SelectedSnapshot(session.Analysis) },
    updated = new { mode = updated.Mode.ToString(), fallback = updated.Fallback.ToString(), updated.ReusedBlocks,
        updated.RebasedBlocks, updated.ParsedBlocks, updated.ScanUnits, updated.OutputItems, analysis = SelectedSnapshot(updated.Analysis) },
};
var yamlSnapshots = new[] { "type: concept\nvalues: [\"false\", true, 0x2A]\n", "a: 1\na: 2\n", "a: *alias\n" }
    .Select(raw =>
    {
        var parsed = Yaml.Parse(raw);
        return new
        {
            status = parsed.Status.ToString(), parsed.ProfileId,
            entries = parsed.Root?.Entries.Select(entry => new
            {
                key = entry.Key.Value, value = entry.Value.Value,
                kind = entry.Value.Kind.ToString(), scalarKind = entry.Value.ScalarKind.ToString(),
                entry.Key.RawSpan.Start, entry.Key.RawSpan.Length,
                children = entry.Value.Children.Select(child => new { child.Value, kind = child.ScalarKind.ToString() }),
            }),
            diagnostics = parsed.Diagnostics.Select(diagnostic => new
            {
                kind = diagnostic.Kind.ToString(), diagnostic.Reason, diagnostic.RawSpan.Start, diagnostic.RawSpan.Length,
            }),
        };
    }).ToArray();
if (yamlSnapshots[0].status != "Complete" || yamlSnapshots[1].status != "Partial" || yamlSnapshots[2].status == "Complete")
    throw new InvalidOperationException("The packaged YAML parser lost complete, duplicate or unsupported states.");
var linkEditSnapshots = new List<object>();
foreach (var profile in new[] { "lithosharp-markdown/1", "commonmark/0.31.2", "syntamark-docs/2" })
{
    const string raw = "\uFEFF[a][r] ![b][r]\r\n\r\n[r]: <old.md> \"keep\"\r\n";
    const string destination = "https://example.test/a (b)<c>\\😀?x=1&copy;=2|3%2f#節";
    var source = new SourceSnapshot("links.md", "r1", raw);
    var options = new Options(profileId: profile);
    var links = Parser.Analyze(raw, Parts.Links, "pair-edits", source.SourceId, source.Version, options, CancellationToken.None);
    if (!LinkEdits.TryCreateDestinationEdit(source, links, 0, destination, out var edit, out var reason)
        || reason.ToString() != "None" || !edit!.IsApplicable(source))
        throw new InvalidOperationException("The packaged destination editor did not create an applicable edit.");
    var range = edit.Target.Span;
    var changed = raw.Remove(range.Start, range.Length).Insert(range.Start, edit.Replacement);
    var reparsed = Parser.Analyze(changed, Parts.Links, "pair-edits", source.SourceId, "r2", options, CancellationToken.None);
    if (reparsed.Links!.Count != 3 || reparsed.Links.Any(link => link.Target != destination || link.Title != "keep"))
        throw new InvalidOperationException("The packaged edit changed a shared reference or its decoded destination.");
    if (LinkEdits.TryCreateDestinationEdit(new SourceSnapshot("links.md", "r2", raw), links, 0, destination, out _, out var stale)
        || stale.ToString() != "SnapshotMismatch")
        throw new InvalidOperationException("The packaged destination editor accepted a stale snapshot.");
    if (LinkEdits.TryCreateDestinationEdit(source, links, 0, "", out _, out var empty) || empty.ToString() != "EmptyDestination")
        throw new InvalidOperationException("The packaged destination editor lost its empty-destination policy.");
    linkEditSnapshots.Add(new { profile, range.Start, range.Length, edit.ExpectedText, edit.Replacement,
        stale = stale.ToString(), empty = empty.ToString(), links = reparsed.Links.Select(link => new { link.Target, link.Title }) });
}
var parserAssembly = typeof(Parser).Assembly;
var noRetiredDependencies = !parserAssembly.GetReferencedAssemblies().Any(reference =>
    reference.Name is "YamlDotNet" or "SkiaSharp" || reference.Name?.StartsWith("SkiaSharp.NativeAssets", StringComparison.Ordinal) == true);
if (!noRetiredDependencies)
    throw new InvalidOperationException("The consumer loaded a retired dependency.");
var snapshot = new
{
    analysis.ParserVersion, analysis.ProfileId, analysis.YamlProfileId, analysis.ContractVersion,
    status = analysis.Status.ToString(), syntax = analysis.Root.DescendantsAndSelf()
        .Select(node => new { kind = node.Kind.ToString(), start = node.RawSpan?.Start, length = node.RawSpan?.Length }),
    yaml = yamlSnapshots,
    analysisSession = analysisSessionSnapshot,
    linkEdits = linkEditSnapshots,
};
#if SOURCE_HOST
var sourceParseCompiled = parserAssembly.GetType("Syntamark.Compilation.MdParser") is not null;
var noSourceFacade = parserAssembly.GetType("Syntamark.MarkdownParser") is null;
var noSourceFriendMetadata = !parserAssembly.GetCustomAttributes<InternalsVisibleToAttribute>().Any();
if (!sourceParseCompiled || !noSourceFacade || !noSourceFriendMetadata)
    throw new InvalidOperationException("The Source package payload escaped its compiler-host boundary.");
Console.WriteLine(JsonSerializer.Serialize(new
{
    status = "PASS", parserVersion = analysis.ParserVersion, yamlProfileId = analysis.YamlProfileId,
    sourceParseCompiled, noSourceFacade, noSourceFriendMetadata,
    sourceBodyRelativeBlocks = true,
    noThirdPartyParserDependencies = noRetiredDependencies, snapshot,
}));
#else
var loadedVersion = parserAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
if (args.Length != 1 || loadedVersion != args[0])
    throw new InvalidOperationException("The runtime consumer loaded a different package version.");
Console.WriteLine(JsonSerializer.Serialize(new
{
    status = "PASS", parserVersion = analysis.ParserVersion, yamlProfileId = analysis.YamlProfileId,
    runtimeFrameworkVersion = Environment.Version.ToString(),
    runtimeAssemblyFramework = parserAssembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName,
    runtimeAssemblySha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(parserAssembly.Location))).ToLowerInvariant(),
    noThirdPartyParserDependencies = noRetiredDependencies, snapshot,
}));
#endif

static object SelectedSnapshot(AnalysisResult result) => new
{
    result.ScopeId, result.SourceId, result.SourceVersion, result.ParserVersion, result.ProfileId, result.YamlProfileId,
    result.ContractVersion, result.OptionsHash, result.TextHash, result.AnalysisHash, result.AnalysisSchemaVersion,
    mask = (int)result.RequestedParts, status = result.Status.ToString(), rootAbsent = result.Root is null,
    bodySpan = result.BodySpan is { } body ? new { body.Start, body.Length } : null,
    availability = Enumerable.Range(0, 8).Select(bit => result.GetAvailability((Parts)(1 << bit)).ToString()).ToArray(),
    candidates = result.UnsupportedSyntax?.Select(candidate => new
    {
        kind = candidate.Kind.ToString(), candidate.Reason, candidate.RawSpan.Start, candidate.RawSpan.Length,
    }).ToArray(),
    diagnostics = result.Diagnostics.Select(diagnostic => new
    {
        diagnostic.Id, severity = diagnostic.Severity.ToString(), diagnostic.Origin, diagnostic.Reason,
        diagnostic.Message, start = diagnostic.RawSpan?.Start, length = diagnostic.RawSpan?.Length,
    }).ToArray(),
    coverage = new { raw = result.Coverage.RawPositions.ToString(), decoded = result.Coverage.DecodedMapping.ToString(), result.Coverage.Reasons },
};
'@

function Test-Consumer([string] $Kind, [string] $Framework, [string] $Language) {
    $directory = Join-Path $consumers "$Kind-$Framework-cs$Language"
    $null = New-Item -ItemType Directory -Path $directory
    $project = Join-Path $directory 'Consumer.csproj'
    $isSource = $Kind -eq 'source'
    $isLibrary = $Framework -eq 'netstandard2.0'
    $outputType = if ($isLibrary) { 'Library' } else { 'Exe' }
    $reference = if ($isSource) {
        "<PackageReference Include=`"Syntamark.Source`" Version=`"[$version]`" PrivateAssets=`"all`" IncludeAssets=`"build`" />"
    }
    else {
        "<PackageReference Include=`"Syntamark`" Version=`"[$version]`" />"
    }
    $sourceProperties = if ($isSource) {
        "<DefineConstants>SOURCE_HOST</DefineConstants><SyntamarkIncludeSource>true</SyntamarkIncludeSource><SyntamarkSourceVersion>$version</SyntamarkSourceVersion><SyntamarkExpectedParserVersion>$($manifest.parserVersion)</SyntamarkExpectedParserVersion>"
    } else { '' }
    $projectText = "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>$outputType</OutputType><TargetFramework>$Framework</TargetFramework><LangVersion>$Language</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>$sourceProperties</PropertyGroup><ItemGroup>$reference</ItemGroup></Project>"
    [IO.File]::WriteAllText($project, $projectText, $utf8)
    $code = if ($isLibrary) {
        @'
internal static class SourceProbe
{
    public static string ReadParserVersion() => Syntamark.Compilation.MdParser.Analyze(
        "# Packaged Source", Syntamark.Compilation.MdAnalysisParts.All, "source", "probe.md", "1",
        new Syntamark.Compilation.MdOptions(), System.Threading.CancellationToken.None).ParserVersion;
}
'@
    } else { $program }
    [IO.File]::WriteAllText((Join-Path $directory 'Program.cs'), $code, $utf8)
    & dotnet restore $project --configfile $config --packages $packages | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Consumer restore failed: $project" }
    Build $project | Out-Host
    if ($isSource) {
        $guardOutput = & dotnet msbuild $project -t:CheckSyntamarkSourceArtifact -p:SyntamarkExpectedParserVersion=wrong-parser-stamp -p:Configuration=Release 2>&1
        $guardExit = $LASTEXITCODE
        [IO.File]::WriteAllText((Join-Path $directory 'wrong-stamp.log'), ($guardOutput -join "`n"), $utf8)
        if ($guardExit -eq 0 -or ($guardOutput -join "`n") -notmatch 'Selected Markdown parser stamp differs from the expected pair manifest') {
            throw "The actual Source package target did not reject a mismatched parser stamp: $project"
        }
    }
    if ($isLibrary) {
        return [pscustomobject]@{ status = 'PASS'; framework = $Framework; languageVersion = $Language }
    }
    $output = & dotnet (Join-Path $directory "bin/Release/$Framework/Consumer.dll") $version
    if ($LASTEXITCODE -ne 0) { throw "Consumer execution failed: $project" }
    [IO.File]::WriteAllText((Join-Path $directory 'result.json'), ($output -join "`n"), $utf8)
    $result = ($output -join "`n") | ConvertFrom-Json
    if ($result.status -cne 'PASS' -or $result.parserVersion -cne $manifest.parserVersion -or
        $result.yamlProfileId -cne $manifest.yamlProfileId -or !$result.noThirdPartyParserDependencies) {
        throw "Consumer did not load the expected parser and YAML profile: $project"
    }
    if ($isSource) {
        if (!$result.sourceParseCompiled -or !$result.noSourceFacade -or !$result.noSourceFriendMetadata -or !$result.sourceBodyRelativeBlocks) {
            throw "Source consumer did not preserve the compiler-host boundary: $project"
        }
    }
    else {
        $expectedDigest = if ($legacyDigest) { $manifest.artifacts.runtime.assemblySha256 } else { $manifest.artifacts.runtime.assemblySha256.$Framework }
        $targetVersion = $Framework.Substring(3)
        if ($result.runtimeAssemblySha256 -cne $expectedDigest -or
            $result.runtimeAssemblyFramework -cne ".NETCoreApp,Version=v$targetVersion" -or
            !$result.runtimeFrameworkVersion.StartsWith("$targetVersion.", [StringComparison]::Ordinal)) {
            throw "Runtime consumer did not load the sealed $Framework asset on its matching runtime."
        }
    }
    return $result
}

$savedPackages = $env:NUGET_PACKAGES
if ($Sdk10Only) {
    $packages = Join-Path $consumers 'packages'
    $config = Join-Path $consumers 'NuGet.Config'
    $feed = [Security.SecurityElement]::Escape((Join-Path $stagePath 'feed'))
    [IO.File]::WriteAllText($config, "<configuration><packageSources><clear/><add key=`"pair-local`" value=`"$feed`" /></packageSources></configuration>", $utf8)
}
$env:NUGET_PACKAGES = $packages
try {
    if ($Sdk10Only) {
        Push-Location -LiteralPath $consumers
        try {
            $sdks = @(& dotnet --list-sdks)
            if ($LASTEXITCODE -ne 0 -or !$sdks.Count -or @($sdks | Where-Object { $_ -notmatch '^10\.' }).Count) {
                throw 'The SDK 10 consumer requires a host with only .NET 10 SDKs.'
            }
            $runtimes = @(& dotnet --list-runtimes)
            if ($LASTEXITCODE -ne 0 -or !($runtimes -match '^Microsoft\.NETCore\.App 10\.') -or
                @($runtimes | Where-Object { $_ -notmatch '^Microsoft\.\S+ 10\.' }).Count) {
                throw 'The SDK 10 consumer requires a host with only .NET 10 runtimes.'
            }
            $sdk = & dotnet --version
            if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.') { throw 'The consumer did not select SDK 10.' }
            $result = Test-Consumer runtime net10.0 13
            @{
                status = 'PASS'; sdk = $sdk; installedSdks = $sdks; installedRuntimes = $runtimes; framework = 'net10.0'
                componentVersion = $version; sourceCommit = $manifest.sourceCommit; manifestSha256 = $manifestHash
                runtimeFrameworkVersion = $result.runtimeFrameworkVersion; runtimeAssemblySha256 = $result.runtimeAssemblySha256
            } | ConvertTo-Json | Tee-Object -FilePath (Join-Path $consumers 'sdk10-verification.json')
        }
        finally { Pop-Location }
        return
    }

    if (!$SourceLanguageVersions.Count -or @($SourceLanguageVersions | Select-Object -Unique).Count -ne $SourceLanguageVersions.Count) {
        throw 'Specify distinct Source consumer language versions.'
    }
    $digests = [ordered]@{}
    $runtimeResults = @{}
    $runtimeConsumers = foreach ($framework in $runtimeFrameworks) {
        $result = Test-Consumer runtime $framework 13
        $runtimeResults[$framework] = $result
        $digests[$framework] = $result.runtimeAssemblySha256
        @{ framework = $framework; languageVersion = '13'; status = $result.status
            assemblySha256 = $result.runtimeAssemblySha256; runtimeVersion = $result.runtimeFrameworkVersion }
    }
    $runtime = $runtimeResults['net10.0']
    $snapshot = $runtime.snapshot | ConvertTo-Json -Depth 32 -Compress
    foreach ($result in $runtimeResults.Values) {
        if (($result.snapshot | ConvertTo-Json -Depth 32 -Compress) -cne $snapshot) {
            throw 'Restored runtime TFMs produced different Markdown/YAML facts, diagnostics or positions.'
        }
    }
    $sourceConsumers = foreach ($framework in (@('netstandard2.0') + $runtimeFrameworks)) {
        foreach ($language in $SourceLanguageVersions) {
            $result = Test-Consumer source $framework $language
            if ($framework -ne 'netstandard2.0' -and ($result.snapshot | ConvertTo-Json -Depth 32 -Compress) -cne $snapshot) {
                throw "Restored runtime and Source ($framework / C# $language) produced different Markdown/YAML facts, diagnostics or positions."
            }
            @{ framework = $framework; languageVersion = $language; status = $result.status }
        }
    }
    & (Join-Path $root 'tests/Syntamark.Roslyn.Integration/Verify.ps1') -CandidateVersion $version -CandidateFeed (Join-Path $stagePath 'feed') -ExpectedParserVersion $manifest.parserVersion
    if ($LASTEXITCODE -ne 0) { throw 'The candidate failed the actual Roslyn compiler-host path.' }
    $canary = @{
        status = 'PASS'; componentVersion = $version; parserVersion = $runtime.parserVersion
        runtimeAssemblySha256 = $(if ($legacyDigest) { $digests['net10.0'] } else { $digests })
        runtimeConsumers = @($runtimeConsumers); sourceConsumers = @($sourceConsumers); sourceLanguageVersions = $SourceLanguageVersions
        sourceParseCompiled = $true; noSourceFacade = $true; noSourceFriendMetadata = $true; expectedStampRejected = $true
        noThirdPartyParserDependencies = $true; sourceBodyRelativeBlocks = $true
        yamlProfileId = $runtime.yamlProfileId; analysisSession = $runtime.snapshot.analysisSession
    }
    $canaryPath = Join-Path $consumers 'canary.json'
    [IO.File]::WriteAllText($canaryPath, ($canary | ConvertTo-Json -Depth 8), $utf8)
    & node $producer verify-restored $stagePath $canaryPath
    if ($LASTEXITCODE -ne 0) { throw 'Restored package verification failed.' }
}
finally {
    $env:NUGET_PACKAGES = $savedPackages
}
