# Verify resource limits in Syntamark 4

English | [日本語](formal-verification.ja.md)

Run from the repository root with PowerShell 7 and both the .NET 10 and .NET 11 SDKs and runtimes. Check that `dotnet --version` selects the SDK in `global.json`.

```powershell
pwsh -NoProfile -File eng/Verify-Formal.ps1
dotnet test --project tests/Syntamark.Conformance -c Release
```

The first command restores the locked Safety project and runs its xUnit v3 tests with Microsoft.Testing.Platform. The script allows five minutes for both runtimes combined. The second command also checks coordinates and syntax containment. Use `dotnet test -c Release` for all five suites.

The [limits and stop reasons](safety.md) form the public contract. The five-project run already includes the 52 Safety cases across both runtimes.

## Bounded checks

[ResourceLimitTests](../tests/Syntamark.Safety/ResourceLimitTests.cs) uses both `commonmark/0.31.2` and `syntamark/4`. It checks 26 cases per runtime.

| Cases | What the test observes |
| ---: | --- |
| 2 | Nonpositive limits fail. Input budgets count original UTF-16 units, including a surrogate pair and CRLF. |
| 18 | For each grammar and output selection, test just below, at and just above the completion threshold for depth, output and scan budgets. |
| 2 | Cancellation before parsing and during a chunk read preserves the supplied token. A fresh request still works. |
| 2 | Nine inputs per profile cover reference labels, brackets, destinations, backticks, HTML and containers. A 64-unit scan budget stops each. |
| 2 | CsCheck generates 32 strings of 128 units per profile. Public fact ranges stay within the input and linear fragments match their source. |

The threshold search uses `AllFacts`, `All` and `Headings | Links`. It assumes monotone completion for the fixed examples. The search upper bounds are 200 levels, 1,024 output items and 16,777,216 scan units. A stop must identify its reason and report incomplete raw coverage. Surviving headings must agree with the completed parse.

The [coordinate property](../tests/Syntamark.Conformance/CoordinateTests.cs) checks 10,000 inputs per runtime with and without normalization. It uses independent UTF-8 counts, rune enumeration and line splits. The [container property](../tests/Syntamark.Conformance/ContainerTests.cs) checks 10,000 fragment combinations against the original length and parent spans.

These checks cover finite inputs. They do not prove universal termination, a memory ceiling, fixed cancellation latency or an elapsed-time bound for arbitrary documents. See [the API contract](safety.md).

## Interpret and reproduce a failure

The [v4 control record](../eng/formal/v4-mutation.json) contains local results for the parser and test trees identified there. In a disposable copy, replacing the configured nesting limit with a fixed 200 fails six cases per runtime. Restoring the original bytes recovers all 52 cases.

For CsCheck, set `CsCheck_Seed` in a temporary shell to replay the minimized example. Run the matching project with `-- --filter-method Class.Method`. Remove the variable after replay. Retain an input that demonstrates a defect in a focused regression test.

The [verification instructions](../.agents/skills/verify-markdown-resource-limits/SKILL.md) describe mutation checks and recovering a squash merge from [the object inventory](../eng/formal/sync.json). Local runs and hosted CI have separate evidence.
