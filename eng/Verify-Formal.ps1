$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tests/Syntamark.Safety/Syntamark.Safety.csproj'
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

$restore = Invoke-DotNet @('restore', $project, '--locked-mode', '--disable-build-servers')
if ($restore -ne 0) { exit $restore }

$code = Invoke-DotNet @('test', '--project', $project, '-c', 'Release', '--no-restore')
exit $code
