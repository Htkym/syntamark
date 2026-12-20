[CmdletBinding()]
param([Parameter(Mandatory)][string[]] $Reports)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$inputs = @($Reports | ForEach-Object { Get-Content -LiteralPath $_ -Raw | ConvertFrom-Json })
if (!$inputs.Count -or $inputs.Count % 2 -ne 1) { throw 'Supply an odd number of reports.' }

function Get-Median([double[]] $Values) {
    $sorted = @($Values | Sort-Object)
    $sorted[[int][Math]::Floor($sorted.Count / 2)]
}

$first = $inputs[0]
foreach ($inputReport in $inputs) {
    foreach ($key in 'framework','os','cpu','affinity','logicalProcessors','serverGc','tieredCompilation',
        'warmupRounds','measuredRounds','retention','order','v3','v4','markdig','guides','design','middleGuideUtf16') {
        if (($inputReport.$key | ConvertTo-Json -Compress) -cne ($first.$key | ConvertTo-Json -Compress)) {
            throw "Inconsistent comparison input $key."
        }
    }
    if ($inputReport.measuredRounds -lt 5 -or $inputReport.measuredRounds % 2 -ne 1) { throw 'Expected at least five rounds and an odd sample count.' }
    if (Compare-Object $first.rows.Name $inputReport.rows.Name -CaseSensitive) { throw 'Workloads differ.' }
}
if (@($inputs.utc | Sort-Object -Unique).Count -ne $inputs.Count) { throw 'Duplicate run.' }

foreach ($workload in $first.rows) {
    $rows = @($inputs.rows | Where-Object Name -CEQ $workload.Name)
    if ($rows.Count -ne $inputs.Count) { throw "Expected one row per report for $($workload.Name)." }
    foreach ($row in $rows) {
        if ($row.Operations -ne $workload.Operations -or $row.TimeSamples.Count -ne $first.measuredRounds -or
            $row.AllocationSamples.Count -ne $first.measuredRounds -or (Get-Median $row.TimeSamples) -ne $row.Milliseconds.Median -or
            (Get-Median $row.AllocationSamples) -ne $row.Bytes.Median) { throw "Invalid sample summary for $($row.Name)." }
    }
    $times = $rows.Milliseconds.Median
    [pscustomobject]@{
        Workload = $workload.Name
        MedianMs = Get-Median $times
        MinMedianMs = ($times | Measure-Object -Minimum).Minimum
        MaxMedianMs = ($times | Measure-Object -Maximum).Maximum
        MedianBytes = Get-Median $rows.Bytes.Median
        MinSampleMs = ($rows.TimeSamples | Measure-Object -Minimum).Minimum
        MaxSampleMs = ($rows.TimeSamples | Measure-Object -Maximum).Maximum
    }
}
