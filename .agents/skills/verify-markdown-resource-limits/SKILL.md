---
name: verify-markdown-resource-limits
description: Check Portable Markdown resource stops and paragraph-budget replay after changes to input limits, scan or output charging, nesting, parser sessions, or the Safety harness.
---

# Verify Markdown resource limits

An oversized UTF-16 snapshot must return `Failed` with reason `input`, and an exhausted work budget must return `Partial` with a matching resource diagnostic and incomplete raw coverage, including when an edit reuses paragraphs. Missing a stop can exceed a caller's work budget and expose incomplete facts as complete.

## Run the check

Install PowerShell 7 and the .NET 10 and .NET 11 SDKs side by side in the same .NET installation, as CI does. An offline build with an empty NuGet cache needs both frameworks' targeting packs and the apphost packs for the current OS and architecture. Running the checks also requires both .NET runtimes. From the repository root, confirm that `dotnet --version` selects the .NET 11 SDK allowed by `global.json`, then run:

```powershell
pwsh -NoProfile -File eng/Verify-Formal.ps1
```

The script restores `Syntamark.Safety` in locked mode with a NuGet configuration that clears configured feeds. The SDK can still use its installed packs. The script then runs `--formal` on both `net10.0` and `net11.0` within a single five-minute deadline. The `verify` matrix in `component.yml` runs the same command on push and pull requests. Record local results and CI status for the actual candidate.

## Check coverage against the code

| File under `src/Syntamark/Portable` | Functions and contract |
| --- | --- |
| `MarkdownOptions.cs` | `MdOptions` validates positive limits. `MdParseContext.Scan`, `Emit` and `Depth` enforce work limits. |
| `MarkdownParser.cs` | `MdParser.ParseCore` rejects oversized input. `FactsBuilder.Failed` and `FactsBuilder.Parse` publish the applicable status, diagnostic and coverage. `Parse` and `ParseWithSyntax` run without session reuse. `AnalyzeWithBlocks` is the fresh selected-analysis entry point. |
| `MarkdownSession.cs` | `MdParseSession.Create`, `CreateForAnalysis`, `ApplyEdits`, `Isolated` and `Parse` select reusable paragraphs and fall back when work stops. `MdAnalysisSession.ApplyEdits` uses that same path. `MdParagraphFragment.Rebase` retains charges as positions shift. `MdParagraphReuse.CaptureRaw`, `CaptureResolved`, `TryParse` and `TryResolve` record and replay the charges. |
| `LithoBlockParser.cs` | `LithoBlockParser.ParseFactsBlocks`, `Parser.ParseRange` and `ResolveInlines` charge or reuse blocks and resolved inline payloads. |
| `LithoInlineParser.cs` | `LithoInlineParser.Parse` and `Scanner.Scan` exercise the scan budget and cancellation at a reference lookup. |
| `MarkdownAnalysis.cs` | `MdAnalysisResult.PublishSelected` exposes the selected facts that the harness compares. |

The [resource contract](../../../docs/safety.md) describes the expected behavior. `tests/Syntamark.Safety/Program.cs` checks limit validation, boundary inputs, resource diagnostics, retained headings and cancellation. `ResourceLimitChecks.RunSessions` exercises the compiled Portable source and compares each edited session to a fresh parse of the same text with the same options. It requires actual reuse of both unchanged paragraphs and rebasing of the suffix in the generous control. It also requires each tested budget to stop at least one edit of a complete session in every profile and mode. It finds each canonical threshold by observing fresh parses as the limit changes.

The bounded corpus uses `lithosharp-markdown/1`, `commonmark/0.31.2` and `syntamark-docs/2`. The existing Safety generator resets xorshift32 seed `0x534d3038` per profile and generates 32 strings of 128 UTF-16 code units from its fixed alphabet. Its longest fixed scan fixture is 4,102 code units. The session check enumerates 12 single-edit cases per profile and mode from LF, CRLF or CR, an ASCII or emoji-containing prefix, and a shrink or growth of the middle paragraph. It uses full syntax and selected text regions, with an input cap of 64 UTF-16 code units, 4,096 scan units, 512 output items and the default depth of 200. It tests the observed completion threshold and each adjacent limit, plus input rejection when the edit grows beyond the original UTF-16 length. The direct-source result covers these fixtures and limits. Other edit sequences, output selections, parser surfaces and arbitrary inputs need their own evidence.

The threshold search assumes completion is monotone when one work limit rises and all other options stay fixed. Sessions start with well-formed UTF-16, use unchanged options across the edit and replace text within one line. The existing cancellation check exercises a separate reference-lookup fixture.

## Sync revision and squash recovery

The initial verification used Portable source at `f2627e4a6c3ff3f03086d1e840c612ae98be1b3e`, which predates the checker. The [sync record](../../../eng/formal/sync.json) pins the complete Portable and Safety project trees, the contract, build inputs, verification script, CI workflow and this skill. The Safety tree includes files compiled by the SDK's default rules, so a new source file changes its tree ID.

From a checkout with an up-to-date `origin/main` and its mainline history, run the following to find the sync point. Prefer the recorded revision when it is on that history and all pinned objects match. Otherwise search the same history for the newest exact match, including a squash merge with a different commit ID.

```powershell
$record = Get-Content -Raw eng/formal/sync.json | ConvertFrom-Json -AsHashtable
function Test-SyncBytes([string] $Revision) {
    $PSNativeCommandUseErrorActionPreference = $false
    foreach ($entry in $record.objects.GetEnumerator()) {
        $object = git rev-parse --verify --quiet "${Revision}:$($entry.Key)"
        if ($LASTEXITCODE -ne 0 -or $object -cne $entry.Value) { return $false }
    }
    return $true
}

$mainline = @(git rev-list --first-parent refs/remotes/origin/main)
if ($LASTEXITCODE -ne 0 -or !$mainline.Count) { throw 'blocked: origin/main history is unavailable' }
if ($mainline -ccontains $record.sourceRevision -and (Test-SyncBytes $record.sourceRevision)) {
    $sync = $record.sourceRevision
} else {
    $sync = $mainline | Where-Object { Test-SyncBytes $_ } | Select-Object -First 1
}
if (!$sync) { throw 'blocked: no main revision has all recorded Git objects' }
$sync
```

Use the returned commit as the baseline and inspect changes from it to the candidate across every pinned path. A missing exact match is `blocked`. Preserve the record until the missing evidence is recovered. To advance it, capture the verified objects with `git rev-parse "${revision}:$path"`. After integration, run the lookup above and record the matching mainline commit as `sourceRevision`. Keep both directory entries when updating the inventory. The sync record itself is outside the pinned paths.

## Changes, failures and releases

- Run the check on the current candidate before editing the harness. Inspect the log and diff since the sync revision for every covered path. Trace moved functions and additional callers that charge the same budgets. Update the harness for implementation drift and cite the approved change if the contract itself changes.
- If a property fails, reproduce it from the reported profile, limits, source and edit. Compare the session with a fresh parse and check the diagnostic and coverage against `docs/safety.md`. Fix a fixture or oracle error in the verification. Preserve a real counterexample and refer it to the initiating agent for the product and CI decision. Keep product fixes in a separate PR.
- For a changed checker, first run clean in a scratch copy. Save the exact bytes of `src/Syntamark/Portable/MarkdownSession.cs` and then change `context.Scan(fragment.ParseScan);` in `MdParagraphReuse.TryParse` to `context.Scan(0);`. Run the same command and check for a `session-resource-limits` failure with canonical `Partial` and session `Complete`. Restore the saved bytes even on failure, verify the checksum and rerun the clean control. Keep the three results in order. The [SM-07 record](../../../eng/formal/sm07-mutation.json) holds the initial experiment.
- During verification of a code change, invoke `no-comments` by name. Have an independent reviewer inspect added comments in the scoped implementation, harness, scripts, workflow and delivered generated code. With the installed skill, run `Get-AddedComments.ps1 -Base $reviewBase` from the worktree and inspect candidates and unsupported formats against the diff. Without it, independently inspect the scoped tracked and new files against the review base. Record the candidate, scope, reason for each protected exception, and `PASS`, `BLOCKED` or open findings separately from the property result. A run-only check needs no comment review.
- Invoke `/maintain-formal-verification-skill` after a merged change to covered code that skipped verification, after SDK or TFM upgrades, and before formally issuing a pair through `component.yml`. If the personal skill is unavailable, use the steps above. Record `in sync`, `updated`, `bug` or `blocked` for each check. Advance the sync revision only with evidence that the check describes the code at that revision.
- Before issuing the official pair, require `in sync` or `updated` if covered files changed since the sync point. Stop issuance for a `bug` and ask the user through the initiating agent whether to fix it and whether to wait or change CI handling. Merge verification updates to `main` before issuance. Subsequent Herdr handoffs must include the command in the check for every unit that edits covered files.

Read the [English guide](../../../docs/formal-verification.md) or the [Japanese guide](../../../docs/formal-verification.ja.md) for the same workflow.
