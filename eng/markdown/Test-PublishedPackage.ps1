[CmdletBinding()]
param([Parameter(Mandatory)][string] $Package)

$ErrorActionPreference = 'Stop'
$local = Get-Item -LiteralPath $Package
if ($local.Name -cnotmatch '\ASyntamark\.([0-9]+\.[0-9]+\.[0-9]+)\.nupkg\z') { throw 'Unexpected package name.' }
$version = $Matches[1]
$index = Invoke-RestMethod 'https://api.nuget.org/v3/index.json' -TimeoutSec 30
$base = ($index.resources | Where-Object '@type' -eq 'PackageBaseAddress/3.0.0' | Select-Object -First 1).'@id'
if (!$base -or ([uri]$base).Scheme -cne 'https') { throw 'Missing NuGet package source.' }
$url = "$($base.TrimEnd('/'))/syntamark/$version/$($local.Name.ToLowerInvariant())"
$download = Join-Path $env:RUNNER_TEMP 'published.nupkg'
$status = curl --silent --show-error --location --proto '=https' --connect-timeout 15 --max-time 120 --max-filesize 8388608 --output $download --write-out '%{http_code}' $url
if ($LASTEXITCODE) { throw 'Failed to query NuGet.org.' }
if ($status -eq '404') { return $false }
if ($status -ne '200') { throw "NuGet.org returned HTTP $status." }

$expected = [IO.Compression.ZipFile]::OpenRead($local.FullName)
$published = [IO.Compression.ZipFile]::OpenRead($download)
try {
    $entries = @($published.Entries | Where-Object FullName -cne '.signature.p7s')
    if ($entries.Count -ne $expected.Entries.Count) { throw 'The published package has different entries.' }
    foreach ($item in $expected.Entries) {
        $found = $published.GetEntry($item.FullName)
        if (!$found -or $item.Length -ne $found.Length) { throw "Published asset differs at $($item.FullName)." }
        $left = $item.Open()
        $right = $found.Open()
        try {
            $before = [byte[]]::new($item.Length)
            $after = [byte[]]::new($found.Length)
            $left.ReadExactly($before, 0, $before.Length)
            $right.ReadExactly($after, 0, $after.Length)
            if (![Linq.Enumerable]::SequenceEqual($before, $after)) { throw "Published asset differs at $($item.FullName)." }
        } finally {
            $left.Dispose()
            $right.Dispose()
        }
    }
} finally {
    $expected.Dispose()
    $published.Dispose()
}
return $true
