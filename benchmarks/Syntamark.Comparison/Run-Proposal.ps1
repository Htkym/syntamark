[CmdletBinding()]
param([string] $Output)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$baseline = '41d47084b7bf20dccafce107601fecc272a04ca6'
$work = Join-Path $root ".local/comparison/$([guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path $work
if (!$Output) { $Output = Join-Path $work 'summary.json' }
if (Test-Path -LiteralPath $Output) { throw "Select an unused output path. Found $Output." }
$wrapper = Join-Path $HOME '.agents/skills/rtk-dotnet-verify/scripts/Invoke-RtkDotNet.ps1'

function Build-BenchmarkProject([string] $Project, [string[]] $Properties) {
    dotnet restore $Project --locked-mode @Properties
    if ($LASTEXITCODE) { throw "Restore failed for $Project." }
    $arguments = @($Project, '-c', 'Release', '-f', 'net11.0', '--no-restore') + $Properties
    if (Test-Path -LiteralPath $wrapper) { & $wrapper -Action build -Arguments $arguments }
    else { dotnet build @arguments }
    if ($LASTEXITCODE) { throw "Build failed for $Project." }
}

git -C $root archive --format=zip --output "$work/v3.zip" $baseline Directory.Build.props global.json src/Syntamark
if ($LASTEXITCODE) { throw "Could not extract $baseline. Use a checkout with the v3 commit." }
[IO.Compression.ZipFile]::ExtractToDirectory("$work/v3.zip", "$work/v3")
$source = (Resolve-Path -LiteralPath "$work/v3").Path
Build-BenchmarkProject "$source/src/Syntamark" @('-p:AssemblyName=Syntamark.V3', '-p:Version=3.0.0',
    "-p:SourceRevisionId=$baseline", "-p:PathMap=$source=/_/v3")
Build-BenchmarkProject $PSScriptRoot "-p:SyntamarkV3=$work/v3/src/Syntamark/bin/Release/net11.0/Syntamark.V3.dll"
$tiered = $env:DOTNET_TieredCompilation
try {
    $env:DOTNET_TieredCompilation = '0'
    dotnet "$PSScriptRoot/bin/Release/net11.0/Syntamark.Comparison.dll" --proposal $Output
    if ($LASTEXITCODE) { throw 'Comparison failed.' }
} finally {
    $env:DOTNET_TieredCompilation = $tiered
}
