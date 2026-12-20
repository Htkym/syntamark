# Syntamark 4 · C# Markdown parser for .NET

[English](https://github.com/Htkym/syntamark/blob/main/README.en.md) · 日本語 · [NuGet](https://www.nuget.org/packages/Syntamark) · [API index for AI assistants](https://github.com/Htkym/syntamark/blob/main/llms.txt)

**Syntamark** is a dependency-free C# Markdown parser for .NET. Extract headings, links, inline code and YAML front matter, or traverse a CommonMark AST. UTF-16 source maps trace decoded text back to the original Markdown.

Syntamark は Markdown の構造と原文の位置を一緒に取得できる .NET ライブラリです。たとえば、校正ツールが見出しの `&` を指摘したとき、原文で直すべき `&amp;` の 5 文字を特定できます。文書検索の索引、リンク検査、エディターや Roslyn アナライザーの診断に使えます。

## Syntamark 4.0.0 を導入する

NuGet パッケージと名前空間はどちらも `Syntamark` です。アプリと Roslyn 用に `netstandard2.0`、`net10.0`、`net11.0` の DLL を同梱しています。YAML の解析を含め、外部パッケージへの依存はありません。

```shell
dotnet add package Syntamark --version 4.0.0
```

公開前に試す場合は、リポジトリのルートで `dotnet pack src/Syntamark -c Release -o .local/feed` を実行し、利用側の NuGet ソースに出力先の絶対パスを追加してください。

## C# で見出し、リンク先、インラインコードを取得する

次の例をコンソールアプリの `Program.cs` に貼り付けてください。`"site"` は文書群の ID、`"guide.md"` は文書の ID です。パーサーには原文そのものを渡します。

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# Guide\n\nSee [setup](#guide) and `Panel.Start`.";
var doc = MarkdownParser.Parse(raw, "site", "guide.md");
if (doc.Status != MarkdownParseStatus.Complete)
{
    foreach (var diagnostic in doc.Diagnostics)
        Console.Error.WriteLine(diagnostic.Message);
    return;
}

var heading = doc.ResolveAnchor(doc.Links.Single().Target!);
var code = doc.CodeSpans.Single();
Console.WriteLine($"{heading?.Slug} {code.Code} {code.SectionLocalKey}");
Console.WriteLine(raw.Substring(code.ContentSpan.Start, code.ContentSpan.Length));
```

```text
guide Panel.Start section-0
Panel.Start
```

見出しの重複には `-1`、`-2` などの連番が付きます。`SectionLocalKey` はこの解析結果の中で使うキーです。別ファイルへのリンクは呼び出し側で解決します。

## 復号した文字を原文の UTF-16 範囲に戻す

見出しの表示文字列は `A & B` です。先頭を 0 として 2 番目の位置にある `&` を選びます。

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# A &amp; B";
var doc = MarkdownParser.Parse(raw, "site", "guide.md");
var map = doc.Headings.Single().Text.Map(new SourceSpan(2, 1));
var range = map.RawFragments.Single();
Console.WriteLine($"{range.Start} {range.Length} {map.Precision}");
Console.WriteLine(raw.Substring(range.Start, range.Length));
```

```text
4 5 CoveringTokens
&amp;
```

`SourceSpan` は元の文字列の開始位置と長さを UTF-16 コード単位で表します。`CoveringTokens` は原文のトークン全体を指します。編集する前に、対応する範囲が複数ないか、原文のバージョンが変わっていないか確認してください。

## CommonMark と文書向けの拡張を選ぶ

`Parse`、`Analyze`、`ParseWithSyntax` の既定は CommonMark 0.31.2 です。既定の文法は仕様例 652 件で検証しています。YAML フロントマター、表、タスクリスト、取り消し線、自動リンク、GitHub アラート、脚注、ディレクティブ、数式を使うには、次の設定を渡します。

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
var result = MarkdownParser.Analyze("---\ntitle: Guide\n---\n# Intro",
    MarkdownAnalysisParts.FrontMatter, "site", "guide.md", options: options);
Console.WriteLine(result.FrontMatter?.State);
```

出力は `Parsed` です。フロントマターだけを要求すると、Markdown 本文の解析を省けます。`features:` を指定すると、その組み合わせだけが有効になります。解析が途中で止まった場合は `Status`、`Diagnostics`、`Coverage` を確認してください。

## 用途から API を探す

| 目的 | C# API | 解説 |
| --- | --- | --- |
| 見出し、リンク、所属セクションを索引にする | `MarkdownParser.Parse` | [公開 API](https://github.com/Htkym/syntamark/blob/main/docs/public-features.ja.md) |
| 必要な項目だけ抽出する | `MarkdownParser.Analyze` | [選択解析](https://github.com/Htkym/syntamark/blob/main/docs/selective-analysis.ja.md) |
| 描画や変換のために AST をたどる | `MarkdownParser.ParseWithSyntax` | [構文木](https://github.com/Htkym/syntamark/blob/main/docs/syntax-design.md) |
| GFM の一部や脚注を個別に選ぶ | `MarkdownFeatures` | [文法](https://github.com/Htkym/syntamark/blob/main/docs/profile-design.md) |
| フロントマターの境界を調べる | `MarkdownParser.ScanFrontMatter` | [YAML](https://github.com/Htkym/syntamark/blob/main/docs/native-yaml.ja.md) |
| YAML ファイルのバイト列を保存する | `YamlParser.ParseUtf8` | [単独の YAML](https://github.com/Htkym/syntamark/blob/main/docs/native-yaml.ja.md) |
| コードを除いた文章を取得する | `MarkdownDocument.ExtractProseSegments` | [校正](https://github.com/Htkym/syntamark/blob/main/docs/prose-consumer.md) |
| UTF-8、UTF-16、行と列を変換する | `TextCoordinateIndex` | [座標変換](https://github.com/Htkym/syntamark/blob/main/docs/prose-consumer.md) |
| SourceText から診断を出す | `MarkdownParser.Analyze` | [Roslyn](https://github.com/Htkym/syntamark/blob/main/docs/roslyn-integration.ja.md) |

## 移行と検証

[旧版から v4 への移行](https://github.com/Htkym/syntamark/blob/main/docs/migration-v4.ja.md) · [CommonMark 適合性](https://github.com/Htkym/syntamark/blob/main/docs/commonmark-support.md) · [入力の制限とキャンセル](https://github.com/Htkym/syntamark/blob/main/docs/safety.ja.md) · [性能測定](https://github.com/Htkym/syntamark/blob/main/docs/performance.ja.md) · [境界値の検証](https://github.com/Htkym/syntamark/blob/main/docs/formal-verification.ja.md) · [変更履歴](https://github.com/Htkym/syntamark/blob/main/CHANGELOG.ja.md)

[MIT ライセンス](https://github.com/Htkym/syntamark/blob/main/LICENSE) · [第三者のライセンス](https://github.com/Htkym/syntamark/blob/main/THIRD-PARTY-NOTICES.md)
