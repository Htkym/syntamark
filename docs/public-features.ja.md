# Syntamark 4 の公開 API

[English](public-features.md) | 日本語

## 入力と解析結果

`Syntamark` は `netstandard2.0`、`net10.0`、`net11.0` を 1 つのパッケージで提供します。名前空間はすべて `Syntamark` です。

| 呼び出し | 結果 | 用途 |
| --- | --- | --- |
| `MarkdownParser.Parse` | `MarkdownDocument` | 見出し、セクション、リンク、フェンス、文章、コード、ディレクティブ、フロントマターを取得する |
| `MarkdownParser.Analyze` | `MarkdownAnalysisResult` | `MarkdownAnalysisParts` で必要な項目を指定する |
| `MarkdownParser.ParseWithSyntax` | `MarkdownSyntaxDocument` | `Facts` と `Root` から同じ入力の解析結果と構文木を読む |
| `MarkdownParser.ScanFrontMatter` | `MarkdownFrontMatterScanResult` | YAML を解析せずに区切りと本文の範囲を調べる |
| `MarkdownParser.AnalyzeFootnotes` | `MarkdownFootnoteDocument` | 脚注の定義と参照を文書順に読む |
| `YamlParser.Parse`、`YamlParser.ParseUtf8` | `YamlDocument` | 単独の YAML 文書を解析する |

Markdown 文書には `scopeId` と `sourceId` を指定します。どちらも空文字列は使えません。バージョンを管理する場合は `sourceVersion` も渡します。

文字列のほか、文字数と文字を読む関数 `Func<int, char>`、または文字数と `CopyTo` 形式の関数を渡せます。.NET 10 と 11 では `ReadOnlyMemory<char>` も使えます。解析結果が入力を参照するため、結果を使い終わるまで元の配列や参照先を変更しないでください。`RawText` や `TextHash` などを初めて読む際に全文の文字列が必要になることがあります。

## 文法と取得する項目

文法は `MarkdownParseOptions` で選びます。既定値は CommonMark 0.31.2 に対応する `MarkdownProfile.CommonMark` です。`MarkdownProfile.Documentation` は文書向けの拡張をすべて有効にします。必要な拡張を絞る場合は `features` に使う機能をすべて指定してください。[プロファイルと各機能](profile-design.md) に組み合わせの例があります。

`GitHubAlerts` を有効にすると、引用の先頭行で[アラートのタイトル](profile-design.md#アラートのタイトル)と折りたたみ記号を使えます。

`Analyze` で各項目をまとめて取得するときは `MarkdownAnalysisParts.AllFacts`、構文木も必要なときは `All` を指定します。未対応の構文候補を調べるには `UnsupportedSyntax` の追加が必要です。各項目の `GetAvailability` を確認すると、未要求の項目と、要求した結果が空だった項目を区別できます。

索引を作る場合は `Analyze` に `AllFacts` を渡すと、コードと所属先を一度に取得できます。構文木をたどるには `Syntax` を加えるか `ParseWithSyntax` を使ってください。`TextRegions` を指定すると、公開の `Root` を要求しなくても散文抽出用の構造が残ります。[選択解析の手順](selective-analysis.ja.md) に用途別の指定例があります。

## 所属セクションとリンク

`Headings` からは見出しのレベル、文字列、原文の範囲、`Slug` を取得できます。スラグが重複すると `-1`、`-2` の順に空いている番号を付けます。`ResolveAnchor("#guide")` の検索範囲は同じ文書内の見出しです。別のファイルの探索や相対 URL の解決は利用側で行います。

見出しより前の部分は `preamble` です。各見出しから新しいセクションが始まります。見出し、リンク、フェンス、文章、コード、ディレクティブの `SectionLocalKey` は、同じ結果の `Sections` に含まれる `LocalKey` を指します。`DirectBodySpan` は次の見出しまでの本文、`SubtreeSpan` は見出しと子セクションを含む範囲です。

インラインコードの `RawSpan` は区切り記号を含み、`ContentSpan` はその内側の原文を指します。`Code` は CommonMark の空白と改行の規則を適用した値です。フェンス内のコードは `Fences` で取得します。

`ResolveAnchor` に渡すのは `#` で始まる文字列です。URI のフラグメントを復号し、大文字と小文字を区別して照合します。一致する見出しがなければ `null` が返ります。選択解析で使う場合は `Headings` を要求してください。

## 復号後の文字から原文へ戻る

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# A &amp; B\n\n[spec]()";
var doc = MarkdownParser.Parse(raw, "site", "page.md");
var map = doc.Headings.Single().Text.Map(new SourceSpan(2, 1));
var span = map.RawFragments.Single();
Console.WriteLine($"{map.Precision} {raw.Substring(span.Start, span.Length)}");
Console.WriteLine(doc.Links.Single().TargetRawSpan?.Length);
```

1 行目は `CoveringTokens &amp;`、2 行目は `0` です。空のリンク先の長さは 0 です。位置を特定できない場合は `TargetRawSpan` が `null` になります。

| `MarkdownMappingPrecision` | 意味 |
| --- | --- |
| `Exact` | 文字に対応する原文の範囲が分かる |
| `CoveringTokens` | 実体参照など、文字を含むトークン全体の範囲が分かる |
| `Partial` | 要求範囲の一部だけが分かる |
| `Unknown` | 対応する原文の範囲を特定できない |

`MarkdownTextProjection.Map` に復号後の UTF-16 範囲を渡すと、原文の範囲が `RawFragments` に入ります。複数の変換をたどる場合は `SourceMap.Compose` を使ってください。いずれの逆引きも二分探索で最初の候補を探してから該当する区間を調べます。

座標変換に使う索引は `document.Coordinates` です。`document.ExtractProseSegments()` はコード、HTML トークン、数式、画像の代替テキストを除いて文章を抽出します。[校正と座標変換の例](prose-consumer.md) も参照してください。

## バージョンを確認してリンク先を変更する

```csharp
using System;
using Syntamark;

var snapshot = new SourceSnapshot("page.md", "v1", "[spec](old.md)");
var analysis = MarkdownParser.Analyze(snapshot.Text, MarkdownAnalysisParts.Links,
    "site", snapshot.SourceId, snapshot.Version);
if (MarkdownLinkEdits.TryCreateDestinationEdit(snapshot, analysis, 0, "new.md",
    out var edit, out var failure) && edit!.IsApplicable(snapshot))
{
    var range = edit.Target.Span;
    var updated = snapshot.Text.Remove(range.Start, range.Length).Insert(range.Start, edit.Replacement);
    Console.WriteLine(updated);
}
else
    Console.WriteLine(failure);
```

`TryCreateDestinationEdit` にはリンクを取得した解析結果と、同じ文書 ID、版、内容を持つ `SourceSnapshot` を渡します。参照形式のリンクでは、複数の利用箇所が共有する定義のリンク先が変更対象になります。書き込む直前に最新のスナップショットを `IsApplicable` で確認してください。

## 解析を続けられない場合

`Status` が `Partial` のときは `Coverage` と `Diagnostics` を確認し、得られなかった要素を「存在しない」とは判断しないでください。`Failed` の結果からは索引を作成できません。Markdown の解析中にキャンセルを検出すると `OperationCanceledException` が発生します。

[移行](migration-v4.ja.md) · [構文木](syntax-design.md) · [YAML](native-yaml.ja.md) · [Roslyn](roslyn-integration.ja.md) · [資源制限](safety.ja.md) · [性能](performance.ja.md)
