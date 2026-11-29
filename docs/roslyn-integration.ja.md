# Roslyn の AdditionalFiles から使う

[English](roslyn-integration.md) | 日本語

サンプルのアナライザーは Markdown を Roslyn の `AdditionalFile` として読み込み、`TODO` を含む見出しに警告を出します。Roslyn 用のアダプターはアナライザー側が実装し、Syntamark 本体は Roslyn に依存しません。[サンプルプロジェクト](../samples/Syntamark.Roslyn/)

## Source パッケージとホスト要件

このアナライザーは `netstandard2.0` を対象とし、C# 14 でコンパイルされ、`Microsoft.CodeAnalysis.Common` 4.14.0 を参照します。3.0.0 の Source を C# 14 以降でコンパイルするには .NET 10 以降の SDK を使います。リポジトリの統合検証ハーネスは `global.json` で指定された SDK `11.0.100` を使い、`net10.0` と `net11.0` で実行します。互換性を確認するときは、Roslyn API の参照バージョン、SDK のコンパイラー、アナライザーを実行するホストを区別してください。[SDK 要件と C# 13 の診断](migration-v3.ja.md)

既定では、サンプルはチェックアウト内の `Portable/**/*.cs` をコンパイルします。候補モードでは `Syntamark.Source` を選択し、`SyntamarkIncludeSource` を有効にして `SyntamarkSourceVersion` に正確なパッケージバージョンを指定します。Portable Markdown とネイティブ YAML は YamlDotNet を必要とせずアナライザーのアセンブリへ直接コンパイルされます。アダプターからは内部の `Syntamark.Compilation` API を呼び出し、Roslyn のアセンブリはホスト側に任せてください。

検証スクリプトは CLI コンパイラーと Roslyn アナライザードライバーを対象にします。IDE 統合、Visual Basic、.NET Framework のコンパイラーホストはこの検証行列の対象外です。

## スナップショットと診断位置

`AdditionalText.GetText(cancellationToken)` を呼び、取得したスナップショットを一度だけ文字列へ変換します。診断位置の算出にはその同じスナップショットの `snapshot.Lines.GetLinePositionSpan()` を使ってください。raw オフセットはスナップショット内の UTF-16 コード単位数です。Roslyn の `SourceText` と `Syntamark.Compilation.SourceText` は別の型です。

読めないファイルに対してサンプルは `SMC002` を報告します。固定のスコープ ID を使い、ソース ID には大文字・小文字や相対パスを維持したまま Roslyn から渡されたパスを使います。

構文を使うルールは `commonmark/0.31.2` プロファイルと必要な `MdAnalysisParts` を指定して `MdParser.Analyze` を呼び出します。見出しノードを探し、raw 範囲が一致する見出し facts に対してデコード済みテキストを検査します。予算停止などで構文が使えない場合は、構文を要するルールをスキップします。`Partial` と `Failed` は不完全な結果として扱ってください。

見出し投影の `Map` 結果が返す断片のうち、最初を診断の主位置、残りを `additionalLocations` に使います。引用接頭辞などの隙間を除けるよう断片を分けたままにし、位置や修正案の提示にはマッピング精度を使ってください。サンプルは `Unknown` に精密な位置を付けず、`CoveringTokens` に自動修正を提供しません。

`SMC000` はパーサースタンプ、解析状態、プロファイル、構文・HTML ノード数、YAML の状態を報告します。別の互換プロファイルによる検査でネイティブ YAML（`native-yaml/1`）とフロントマターを確認し、CommonMark の解析ではフロントマターを `Absent` として報告します。

## 統合チェックの実行

リポジトリのルートから、.NET 10 と .NET 11 のランタイムおよびビルドパックが入った環境で PowerShell 7 を使って実行します。

```powershell
pwsh -File tests/Syntamark.Roslyn.Integration/Verify.ps1
```

ローカルの 3.0.0 ペアをテストする場合は、`/path/to/verified-pair` を `pair-manifest.json` と `feed` ディレクトリが入ったディレクトリへ置き換えてください。スクリプトは、コンパイラーがそのマニフェストにあるパーサースタンプを読み込んだかを検証します。

```powershell
$pair = '/path/to/verified-pair'
$feed = Join-Path $pair 'feed'
$manifest = Get-Content -LiteralPath (Join-Path $pair 'pair-manifest.json') -Raw | ConvertFrom-Json
pwsh -File tests/Syntamark.Roslyn.Integration/Verify.ps1 -CandidateVersion 3.0.0 -CandidateFeed "$feed" -ExpectedParserVersion $manifest.parserVersion
```

チェックでは警告を解消する編集、削除、リネーム、`.md` に一致しなくなったファイル、読込不能な入力、資源停止、キャンセルを扱います。ローカル候補の結果が対象にするのは、検証した CLI とドライバー上のこれらのケースです。正式発行と公開パッケージの提供にはそれぞれ別の記録が必要です。

[AdditionalText.GetText](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.additionaltext.gettext?view=roslyn-dotnet-4.14.0) · [RegisterAdditionalFileAction](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.registeradditionalfileaction?view=roslyn-dotnet-4.14.0) · [Location.Create](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.location.create?view=roslyn-dotnet-4.14.0)
