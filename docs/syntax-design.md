# Syntamark 4 の Markdown 構文木をたどる

[English](syntax-design.en.md) | 日本語

見出しやコードの位置だけなら、`MarkdownParser.Parse` の結果から取得できます。リストや引用の入れ子、表示名の中の強調などを調べるときは `ParseWithSyntax` を使います。

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
const string raw = "# Display\n\n- [x] Read [spec](guide.md)\n";
var syntax = MarkdownParser.ParseWithSyntax(raw, "site", "index.md", options: options);
if (syntax.Root is { } root)
{
    foreach (var node in root.DescendantsAndSelf())
    {
        if (node is MarkdownItemNode item)
            Console.WriteLine(item.Checked);
        if (node is MarkdownLinkNode link)
            Console.WriteLine($"{link.Url} {link.GetRawText()}");
    }
}
```

この例はタスクの状態 `True` と、リンク先と原文を並べた `guide.md [spec](guide.md)` を出力します。

## ノードと原文

`MarkdownSyntaxDocument.Facts` と `Root` は 1 回の解析から得られます。`Root` が `null` のときは `Facts.Status` と `Facts.Diagnostics` を確認してください。`Analyze` に `MarkdownAnalysisParts.Syntax` を指定した場合も同じ種類のノードを読み取れます。

`MarkdownSyntaxNode.Children` は直下の子、`DescendantsAndSelf()` は自身から始まる深さ優先の列挙です。`Kind` で構文の種類を判定できます。型ごとの情報は次のプロパティにあります。

| ノード | 主な情報 |
| --- | --- |
| `MarkdownHeadingNode`、`MarkdownParagraphNode` | `Inlines` に表示内容が並びます。見出しの `Level` は 1 から 6 です。 |
| `MarkdownListNode`、`MarkdownItemNode` | `Items`、`Ordered`、`Start`、`Tight` と、項目の `Checked`。通常の項目は `null` です。 |
| `MarkdownLinkNode` | `Label`、`Url`、`Title`、`Image`。参照形式の場合は定義側の `TargetRawSpan` を参照できます。 |
| `MarkdownCodeNode`、`MarkdownCodeSpanNode` | ブロックの `Text`、`Info`、`Meta` と、インラインコードの `Code` |
| `MarkdownMathNode`、`MarkdownMathInlineNode` | `Formula` に数式の内容が入ります。 |
| `MarkdownHtmlBlockNode`、`MarkdownHtmlInlineNode` | `Text` に生の HTML が入ります。出力時の許可やエスケープは利用側で決めます。 |

`RawSpan` の開始位置と長さは BOM、フロントマター、改行を含む元の UTF-16 文字列が基準です。`GetRawText()` はその範囲の原文を返します。区切りの内側などを単一範囲で表せる場合は `ContentRawSpan` も利用できます。復号した文字から元のトークンを特定するには `Content.Map` を使ってください。位置が不明な場合は `null` や `Unknown` が返ります。

## 編集の目的に応じて範囲を選ぶ

`[spec](guide.md)` のリンクノードが指す範囲は記法全体です。宛先だけを変更する場合は `TargetRawSpan` を使います。参照形式では複数のリンクが同じ宛先を共有することがあります。表示名の一部を選ぶときは、対応する投影を原文に戻し、返された各範囲を確認してください。`[spec]()` の空の宛先は長さ 0 の有効な範囲です。

## 表のセル

`MarkdownTableNode.Rows` の先頭は見出し行です。列の配置は `Align` で確認できます。各セルのインラインノードは `Rows` と `TableCells` のどちらからも読めます。

`TableCells` の要素は `MarkdownTableCellSyntax` です。行番号と列番号を 0 から数え、`Inlines` が `Rows` と同じノードを指します。補われたセルでは原文の位置が `null` の場合があります。

## ディレクティブと脚注

`MarkdownDirectiveNode` と `MarkdownAdmonitionNode` は `Name` と子ブロックを持ちます。`Directive` から読み取れるのはヘッダー、開始記号、終了記号、内容の範囲です。各属性には名前、値、引用符の範囲と値の投影があります。閉じていない場合の終了記号など、存在しない範囲は `null` です。

`MarkdownParser.AnalyzeFootnotes` は既定で文書向けの文法を使います。既に `Syntax` を要求している場合は `MarkdownFootnoteDocument.FromAnalysis(result)` で同じ構文木の定義と参照を取得します。`LabelSpan` は原文のラベル、`Span` は要素全体です。番号は最初に参照された順に付きます。重複した定義には `LMD030`、未解決の参照には `LMD031` が付きます。

## 編集後の扱い

元の入力と結果を対にして保持します。変更後は新しいスナップショットを解析してください。範囲を書き戻す前に文書の ID、バージョン、元の文字列を確認します。[リンクの編集例](public-features.ja.md) と [資源制限の検証](formal-verification.ja.md) を参照してください。
