# Syntamark 4 · .NET 向けの C# Markdown パーサー

[English](README.md) · 日本語 · [NuGet](https://www.nuget.org/packages/Syntamark) · [AI 向け API 索引](llms.txt)

Syntamark は Markdown の構造と原文の位置を一緒に取得できる .NET ライブラリです。たとえば、校正ツールが見出しの `&` を指摘したとき、原文で直すべき `&amp;` の 5 文字を特定できます。文書検索の索引、リンク検査、エディターや Roslyn アナライザーの診断に使えます。

## Syntamark 4.1.0 を導入する

NuGet パッケージと名前空間はどちらも `Syntamark` です。アプリと Roslyn 用に `netstandard2.0`、`net10.0`、`net11.0` の DLL を同梱しています。YAML の解析を含め、外部パッケージへの依存はありません。

```shell
dotnet add package Syntamark --version 4.1.0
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
| 見出し、リンク、所属セクションを索引にする | `MarkdownParser.Parse` | [公開 API](docs/public-features.ja.md) |
| 必要な項目だけ抽出する | `MarkdownParser.Analyze` | [選択解析](docs/selective-analysis.ja.md) |
| 描画や変換のために AST をたどる | `MarkdownParser.ParseWithSyntax` | [構文木](docs/syntax-design.md) |
| GFM の一部や脚注を個別に選ぶ | `MarkdownFeatures` | [文法](docs/profile-design.md) |
| フロントマターの境界を調べる | `MarkdownParser.ScanFrontMatter` | [YAML](docs/native-yaml.ja.md) |
| YAML ファイルのバイト列を保存する | `YamlParser.ParseUtf8` | [単独の YAML](docs/native-yaml.ja.md) |
| コードを除いた文章を取得する | `MarkdownDocument.ExtractProseSegments` | [校正](docs/prose-consumer.md) |
| UTF-8、UTF-16、行と列を変換する | `TextCoordinateIndex` | [座標変換](docs/prose-consumer.md) |
| SourceText から診断を出す | `MarkdownParser.Analyze` | [Roslyn](docs/roslyn-integration.ja.md) |

Documentation プロファイルで `MarkdownParseOptions.ExternalFootnoteLabels` に OKF の `sources[].id` などを渡せます。大文字と小文字を区別して一致した参照では `LMD031` を出しません。本文の脚注定義や番号は変わりません。コード中の診断位置は `fence.Content.Text` を起点とする UTF-16 範囲を `fence.MapContentSpan(range)` に渡して、原文の範囲に戻せます。編集前にすべての断片を確認してください。

## 対応範囲

既定の文法は CommonMark 0.31.2（全 652 例）です。入力長、出力件数、入れ子の深さ、走査量に上限を設定できます。HTML の生成と DOM のサニタイズは利用側で行います。編集セッションは保持しないため、変更後は新しい原文を解析してください。

## 日本語ガイド 45 件の解析

合成した 45 件（UTF-16 で計 96,946 単位）の合計です。Syntamark 4.1.0 は構文木と索引用の情報を返します。Markdig は拡張機能と位置情報を有効にして構文木を作ります。YAML の行はフロントマターだけを読み取る場合の値です。

### .NET 10

| 処理 | Windows (ms) | Ubuntu (ms) | 割り当て B（Windows / Ubuntu） |
| --- | ---: | ---: | ---: |
| ParseWithSyntax | 0.67667 | 0.76857 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.82574 | 0.93269 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.06329 | 0.06960 | 140,760 |

### .NET 11

| 処理 | Windows (ms) | Ubuntu (ms) | 割り当て B（Windows / Ubuntu） |
| --- | ---: | ---: | ---: |
| ParseWithSyntax | 0.60373 | 0.74066 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.75815 | 0.95513 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.05706 | 0.06715 | 140,760 |

## 移行と検証

[旧版から v4 への移行](docs/migration-v4.ja.md) · [CommonMark 適合性](docs/commonmark-support.md) · [入力の制限とキャンセル](docs/safety.ja.md) · [性能測定](docs/performance.ja.md) · [境界値の検証](docs/formal-verification.ja.md) · [変更履歴](CHANGELOG.ja.md)

[MIT ライセンス](LICENSE) · [第三者のライセンス](THIRD-PARTY-NOTICES.md)
