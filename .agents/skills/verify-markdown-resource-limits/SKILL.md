---
name: verify-markdown-resource-limits
description: Verify Syntamark Markdown input, scan, output and depth stops, cancellation and source ranges after parser or test changes.
metadata:
  repository-root: .
---

# Verify Markdown resource limits

## When to run

Use this repository check for changes to parsing, selection, original coordinates, resource accounting, the SDK or the verification harness. The [contract](../../../docs/safety.md) covers one snapshot. There are no sessions or reused paragraph charges in v4.

## Run the checks

From the repository root, confirm that `dotnet --version` selects the .NET 11 SDK specified by `global.json`. Install .NET 10 and 11 SDKs and runtimes together. Use PowerShell 7 and the configured NuGet sources or a complete local package cache.

```powershell
pwsh -NoProfile -File eng/Verify-Formal.ps1
```

The script restores the locked Safety project and runs its xUnit v3 tests through Microsoft.Testing.Platform on both runtimes. It enforces a shared five-minute deadline. The Linux `verify` job in `component.yml` runs the same command. A checkout needs no application, browser, credentials or test service.

Run `dotnet test --project tests/Syntamark.Conformance -c Release` when coordinates or container positions change. Run `dotnet test -c Release` for the five suites after a contract change. The full run includes the additional generated properties below. Use the host's .NET verification wrapper when required.

## Coverage

| Implementation under `src/Syntamark` | Check |
| --- | --- |
| `MarkdownOptions.cs` and `MarkdownParser.cs` | Positive limits, maximum depth 200, input size, resource diagnostics, availability and coverage |
| `BlockParser*.cs`, `InlineParser.cs` and `MarkdownFootnotes.cs` | Depth and scan charges, cancellation, container bounds and original UTF-16 positions |
| `MarkdownFrontMatterScan.cs`, `MarkdownFrontMatter.cs` and `MarkdownYaml.cs` | Prefix recognition, shared work budget and original YAML offsets |
| `MarkdownFacts.cs`, `MarkdownSourceMapping.cs` and `TextCoordinateIndex.cs` | Decoded spans, exact fragments and UTF-16, scalar, UTF-8 and line coordinates |
| `tests/SourceAssertions.cs` relative to the repository root | Public fact ranges, decoded segment coverage and linear text equality |

`ResourceLimitTests` exercises both profiles. The threshold search varies depth, output and scan limits independently for `AllFacts`, `All` and `Headings | Links`. It assumes monotone completion on those fixed inputs. It tests the first completing value and both neighbors. Separate cases cover UTF-16 length, cancellation before and during a read, and nine adversarial fixtures. Check the [guide](../../../docs/formal-verification.md) for bounds and exclusions.

## Generated inputs

The two test projects pin CsCheck 5.0.2. The [sync record](../../../eng/formal/sync.json) identifies the verified source and tests. No fixed seed belongs in source.

| Project under `tests` | Property | Samples per runtime |
| --- | --- | --- |
| `Syntamark.Safety` | `ResourceLimitTests.GeneratedMarkdownPreservesSourceRanges` | 32 strings of 128 units per profile. Check original bounds and linear segments. |
| `Syntamark.Conformance` | `CoordinateTests.UnicodeBoundariesRoundTrip` | 10,000 inputs of 0–24 fragments. Compare both normalization modes with rune counts, UTF-8 counts and line splits. |
| `Syntamark.Conformance` | `ContainerTests.NestedRangesStayInsideTheirContainers` | 10,000 inputs of 1–22 fragments. Check nested ranges against the parent and input length. |

## Failures and cleanup

A timeout, a failed restore or zero selected tests leaves the check blocked. Record the SDK, runtime, tested commit, changed files, selector, counts and exit status. Record hosted CI separately.

For a generated counterexample, set `CsCheck_Seed` from the failure in a temporary shell. Replay the named method with `-- --filter-method Class.Method` once, then remove the variable. Trace the minimized input to the public contract. Keep a real regression case. Never weaken an assertion to match the implementation.

When changing the checker, first run the unchanged harness. In a disposable copy, replace the configured depth check in `ParseContext.Depth` with a fixed 200. Expect the six depth cases on each runtime to fail. Restore the original bytes, rebuild, and require a clean check. Recheck edited generated properties with discriminating controls. Stop only owned processes and remove only owned scratch data after retaining the evidence.

During code verification, invoke `no-comments` by name. Run `Get-AddedComments.ps1 -Base <review-base>` and request independent review of changed source, generated files, scripts and workflows. If that skill is unavailable, inspect the diff and new files independently. Record protected exceptions separately from property results.

## Keep the record current

Before editing the harness, inspect all pinned paths and their callers, including renamed files. Record each check as `in sync`, `updated`, `bug` or `blocked`. Preserve prior evidence for blocked checks. A feature-branch result establishes local verification only.

To find the original revision or its squash equivalent, compare every Git object. Use the candidate revision directly for a local check. After integration, resolve the matching commit on the first-parent history of `origin/main`.

```powershell
$record = Get-Content -Raw eng/formal/sync.json | ConvertFrom-Json -AsHashtable
function Test-SyntamarkRevision([string] $Revision) {
    foreach ($entry in $record.objects.GetEnumerator()) {
        $object = git rev-parse --verify --quiet "${Revision}:$($entry.Key)"
        if ($LASTEXITCODE -ne 0 -or $object -cne $entry.Value) { return $false }
    }
    return $true
}
Test-SyntamarkRevision $record.sourceRevision
$sync = git rev-list --first-parent refs/remotes/origin/main |
    Where-Object { Test-SyntamarkRevision $_ } | Select-Object -First 1
```

If the history is unavailable or no object set matches, mainline confirmation remains blocked. Capture each verified object with `git rev-parse "${revision}:$path"`. Keep directory pins for the parser and test projects. Exclude the sync record itself. After a squash, update the revision to the matching mainline commit. Require matching main CI before publishing.

[English guide](../../../docs/formal-verification.md) · [日本語](../../../docs/formal-verification.ja.md)
