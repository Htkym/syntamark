[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Package,
    [string] $ExpectedCommit
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$archive = Get-Item -LiteralPath $Package
$project = [xml](Get-Content -LiteralPath (Join-Path $root 'src/Syntamark/Syntamark.csproj') -Raw)
$version = $project.Project.PropertyGroup.Version
$zip = [IO.Compression.ZipFile]::OpenRead($archive.FullName)
try {
    $stream = $zip.GetEntry('Syntamark.nuspec').Open()
    $nuspec = [xml]::new()
    try { $nuspec.Load($stream) } finally { $stream.Dispose() }
    $metadata = $nuspec.package.metadata
    if ($metadata.id -cne 'Syntamark' -or $metadata.version -cne $version -or $archive.Name -cne "Syntamark.$version.nupkg") {
        throw 'Package ID, file name and project version must agree.'
    }
    if ($ExpectedCommit -and $metadata.repository.commit -cne $ExpectedCommit) { throw 'Unexpected package source revision.' }
    if ($nuspec.SelectNodes("//*[local-name()='dependency']").Count) { throw 'The package must have no dependencies.' }
    $assemblies = @($zip.Entries.FullName | Where-Object { $_ -like '*.dll' })
    $expected = @('netstandard2.0', 'net10.0', 'net11.0') | ForEach-Object { "lib/$_/Syntamark.dll" }
    if (Compare-Object $expected $assemblies -CaseSensitive) { throw 'Unexpected framework assets.' }
    $icon = $zip.GetEntry('icon.png')
    if ($metadata.icon -cne 'icon.png' -or !$icon.Length -or $icon.Length -gt 16000) { throw 'Invalid package icon.' }
    foreach ($path in 'README.md', 'LICENSE', 'licenses/THIRD-PARTY-NOTICES.md', 'licenses/Unicode.LICENSE.txt', 'licenses/WHATWG.LICENSE.txt') {
        if (!$zip.GetEntry($path).Length) { throw "Missing package file $path." }
    }
} finally {
    $zip.Dispose()
}

$consumer = Join-Path $root ".local/package-consumers/$([guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path "$consumer/feed"
Copy-Item -LiteralPath $archive.FullName -Destination "$consumer/feed"
$wrapper = Join-Path $HOME '.agents/skills/rtk-dotnet-verify/scripts/Invoke-RtkDotNet.ps1'
Push-Location -LiteralPath $consumer
try {
    Set-Content -LiteralPath NuGet.Config -Value @'
<configuration>
  <packageSources><clear/><add key="candidate" value="feed"/></packageSources>
</configuration>
'@
    Set-Content -LiteralPath Program.cs -Value @'
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Syntamark;

var assembly = typeof(MarkdownParser).Assembly;
if (assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName != $".NETCoreApp,Version=v{Environment.Version.Major}.0"
    || assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] != args[0]
    || assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Any(a => a.AssemblyName.StartsWith("LithoSharp", StringComparison.Ordinal)))
    throw new InvalidOperationException("Unexpected runtime assembly.");

const string raw = "---\r\ntitle: Package\r\n---\r\n# Guide\r\n# Guide\r\n\r\n😀 `Service` [link]()\r\n";
var analysis = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.AllFacts, "package", "guide.md",
    options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation));
var facts = analysis.Document;
if (analysis.Status != MarkdownParseStatus.Complete || analysis.Root != null || SyntamarkInfo.ParserVersion != args[0]
    || facts.ParserVersion != args[0] || facts.FrontMatter.State != MarkdownFrontMatterState.Parsed
    || facts.Headings.Count != 2 || facts.ResolveAnchor("#guide-1")?.Slug != facts.Headings[1].Slug
    || facts.CodeSpans.Single().Code != "Service" || facts.CodeSpans[0].SectionLocalKey != facts.Headings[1].SectionLocalKey
    || facts.Links.Single().TargetRawSpan != new SourceSpan(raw.IndexOf("()", StringComparison.Ordinal) + 1, 0)
    || MarkdownParser.ParseWithSyntax("# Guide", "package", "guide.md").Root?.Children.Count != 1)
    throw new InvalidOperationException("The package consumer lost Markdown facts, syntax or raw UTF-16 positions.");
Console.WriteLine($"Syntamark {facts.ParserVersion} on .NET {Environment.Version} passed.");
'@
    foreach ($major in 10, 11) {
        $framework = "net$major.0"
        @{ sdk = @{ version = "$major.0.100"; rollForward = 'latestFeature' } } | ConvertTo-Json | Set-Content -LiteralPath global.json
        Set-Content -LiteralPath Consumer.csproj -Value @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Syntamark" Version="[$version]" />
  </ItemGroup>
</Project>
"@
        dotnet restore Consumer.csproj --configfile NuGet.Config --packages "$consumer/packages" --force-evaluate
        if ($LASTEXITCODE) { throw "Package restore failed for $framework." }
        foreach ($language in 12, 13, 14) {
            Write-Output "Testing $framework with C# $language"
            $arguments = @('Consumer.csproj', '-c', 'Release', '--no-restore', '-t:Rebuild', "-p:LangVersion=$language.0")
            if (Test-Path -LiteralPath $wrapper) { & $wrapper -Action build -Arguments $arguments }
            else { dotnet build @arguments }
            if ($LASTEXITCODE) { throw 'Package consumer build failed.' }
            dotnet "bin/Release/$framework/Consumer.dll" $version
            if ($LASTEXITCODE) { throw 'Package consumer execution failed.' }
        }
    }
} finally {
    Pop-Location
}
