# Verify Markdown resource limits

[日本語](formal-verification.ja.md)

An input larger than the UTF-16 limit must return `Failed` with reason `input`. A parse that would exceed a work limit must return `Partial` with a diagnostic for that resource and incomplete raw coverage. A session must enforce the same limits when an edit reuses a cached paragraph. A missing stop can make callers trust facts they should treat as incomplete. [Resource limits and cancellation](safety.md)

## Run from the repository root

Install PowerShell 7. As in CI, install the .NET 10 SDK and a .NET 11 SDK that satisfies `global.json` in the same .NET installation. The `dotnet` command needs local access to the runtimes, targeting packs and apphost packs required to build and run `net10.0` and `net11.0`. Run the same command on Windows, Linux or macOS.

```powershell
pwsh -NoProfile -File eng/Verify-Formal.ps1
```

The command performs a locked restore using the repository's NuGet configuration with no package feeds and runs the Safety executable on `net10.0` and `net11.0`. It has five minutes total and reports failure with a nonzero exit code. The `component.yml` verification matrix uses it on push and pull requests. Check the status for your PR separately from a local result.

## Recorded 3.0.0 candidate result

The accepted SM-07 review (A10) confirmed that the local Windows check passed on both target frameworks, failed on both after removing the scan charge from `MdParagraphReuse.TryParse`, and passed again after restoration. At a limit of 1,579 scan units, the mutation let the edited session report `Complete` while a fresh parse reported `Partial` with a `resource/scan` diagnostic. The restored source and both assemblies matched their clean hashes. The check found no counterexample in unmodified code within the tested corpus. Hosted CI and POSIX execution were still pending in the review. [Mutation record](../eng/formal/sm07-mutation.json)

## What the check exercises

The harness compiles the Portable C# source directly and runs it in all three supported Markdown profiles. It reuses the option, input, work-budget, cancellation and adversarial checks from `Syntamark.Safety`. The existing xorshift32 generator resets seed `0x534d3038` per profile and generates 32 strings of 128 UTF-16 code units each. The longest fixed scan fixture is 4,102 code units.

The session check tests an edit to the middle of three paragraphs, with LF, CRLF or CR line endings, an ASCII or emoji-containing prefix, and a shrinking or growing edit. It covers 12 combinations per profile in full-syntax and selected-text-regions sessions. It compares the status, diagnostics, raw coverage and text hash to a fresh parse of the edited text using the same options. The maximum input is 64 UTF-16 code units, with bounds of 4,096 scan units, 512 output items and nesting depth 200. The check tests both sides of each measured scan and output threshold and the threshold itself. It also checks input rejection after growth and confirms that a generous budget permits real reuse and rebasing. A pass applies to this corpus and these options. [Checked functions and sync revision](../.agents/skills/verify-markdown-resource-limits/SKILL.md)

## Follow up on a result

A session failure reports the initial text, replacement, profile, parse mode, limits and the two outcomes. Replay the input and edit to check whether the checker describes a valid execution. If a fresh parse stops and the session completes under the same budget, preserve the report and ask the initiating agent for a product and release decision. Handle the product fix in its own PR. If a restore, build, runtime or timeout prevents the checks from running, record the specific blocker.

When changing the checker, run the clean check, temporarily remove the scan charge in `MdParagraphReuse.TryParse` in a scratch copy, and run the same command again. Confirm the property failure, restore the original file bytes and run the restored control. Use the project skill's procedure to record the checksum and obtain an independent `no-comments` review for code changes. [SM-07 mutation record](../eng/formal/sm07-mutation.json)

## Maintain the check

Run the project skill when changing covered code. Run `/maintain-formal-verification-skill` after a merged change that skipped verification, after an SDK or TFM upgrade, and before issuing an official pair through `component.yml`. The project skill includes the maintenance steps and can be used on its own. After a squash merge, use the skill to find a sync revision in the history of an up-to-date `origin/main`. The commit's tracked Git objects must match every entry in the sync record. Record `blocked` if no commit matches.

Record `in sync`, `updated`, `bug` or `blocked`. Advance the sync revision only when the evidence supports it. If covered files changed after synchronization, require `in sync` or `updated` before issuing the pair. Stop issuance for a `bug` and get the user decision through the initiating agent. Merge verification updates before issuance and keep them in a PR separate from any product fix. Include the verification command in future Herdr checks for units that edit covered files. [Project verification skill](../.agents/skills/verify-markdown-resource-limits/SKILL.md)
