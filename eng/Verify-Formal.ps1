$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tests/Syntamark.Safety/Syntamark.Safety.csproj'
$nugetConfig = Join-Path $PSScriptRoot 'formal/NuGet.Config'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$deadline = [TimeSpan]::FromMinutes(5)
$clock = [Diagnostics.Stopwatch]::StartNew()

function Invoke-DotNet([string[]] $Arguments) {
    if ($clock.Elapsed -ge $deadline) { throw 'Formal verification exceeded five minutes.' }

    $start = [Diagnostics.ProcessStartInfo]::new($dotnet)
    $start.WorkingDirectory = $root
    foreach ($argument in $Arguments) {
        $start.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($start)
    try {
        $remaining = [Math]::Max(0, [int][Math]::Floor(($deadline - $clock.Elapsed).TotalMilliseconds))
        if (!$process.WaitForExit($remaining)) {
            try { $process.Kill($true) }
            catch [InvalidOperationException] { if (!$process.HasExited) { throw } }
            throw 'Formal verification exceeded five minutes.'
        }
        return $process.ExitCode
    }
    finally {
        $process.Dispose()
    }
}

$restore = Invoke-DotNet @('restore', $project, '--locked-mode', '--configfile', $nugetConfig, '--disable-build-servers')
if ($restore -ne 0) { exit $restore }

$failed = $false
foreach ($framework in 'net10.0', 'net11.0') {
    Write-Output "Running Markdown resource verification on $framework"
    $code = Invoke-DotNet @('run', '--project', $project, '-c', 'Release', '-f', $framework,
        '--no-restore', '--disable-build-servers', '--', '--formal')
    if ($code -ne 0) {
        Write-Output "Markdown resource verification on $framework failed (exit $code)."
        $failed = $true
    }
}

if ($failed) { exit 1 }
