# Syntamark

[English](https://github.com/Htkym/syntamark/blob/main/README.en.md) | 日本語

Syntamark は Markdown の見出しやリンク、コードを抽出し、原文中の位置を返す .NET ライブラリです。たとえば、見出しに含まれる `&` が原文の `&amp;` から来ている場合、元の 5 文字の範囲を特定できます。

## 導入

v4 ではアプリと Roslyn アナライザーに同じ `Syntamark` パッケージを使います。対象は `netstandard2.0`、`net10.0`、`net11.0` です。YAML の解析も含め、外部パッケージへの依存はありません。

```xml
<ItemGroup>
  <PackageReference Include="Syntamark" Version="[4.0.0]" />
</ItemGroup>
```

公開前に試す場合は、リポジトリのルートで `dotnet pack src/Syntamark -c Release -o .local/feed` を実行してください。利用側の NuGet ソースに、生成した `.local/feed` の絶対パスを追加します。

## リンク先の見出しとインラインコードを調べる

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# Guide\n\nSee [setup](#guide) and `Panel.Start`.";
var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.AllFacts, "site", "guide.md");
if (result.Status != MarkdownParseStatus.Complete)
    throw new InvalidOperationException(result.Diagnostics.First().Message);

var doc = result.Document;
var heading = doc.ResolveAnchor(doc.Links.Single().Target!)!;
var code = doc.CodeSpans.Single();
Console.WriteLine($"{heading.Slug} {code.Code} {code.SectionLocalKey}");
Console.WriteLine(raw.Substring(code.ContentSpan.Start, code.ContentSpan.Length));
```

出力の 1 行目は `guide Panel.Start section-0`、2 行目は `Panel.Start` です。`"site"` は文書群、`"guide.md"` はその中の文書を識別します。各 `SourceSpan` は原文の先頭を 0 とし、開始位置と長さを UTF-16 コード単位で表します。

## 用途に合わせて解析する

| 目的 | API |
| --- | --- |
| 見出し、リンク、所属セクションなどをまとめて取得する | `MarkdownParser.Parse` |
| 必要な項目だけを調べる | `MarkdownParser.Analyze` と `MarkdownAnalysisParts` |
| 構文木をたどって表示や変換を行う | `MarkdownParser.ParseWithSyntax` |
| YAML の範囲と本文の開始位置を調べる | `MarkdownParser.ScanFrontMatter` |
| 校正する文章を取り出す | `MarkdownDocument.ExtractProseSegments` |
| 行と列、UTF-16、UTF-8、Unicode スカラーの位置を変換する | `TextCoordinateIndex` |

既定の文法は CommonMark 0.31.2 です。表、タスクリスト、脚注、数式、YAML フロントマターなどをまとめて有効にするには `new MarkdownParseOptions(profileId: MarkdownProfile.Documentation)` を渡します。拡張を個別に選ぶには `MarkdownFeatures` を指定します。

解析結果を編集や索引の更新に使う前に、`Status`、`Coverage`、`Diagnostics` を確認してください。

## 関連資料

[移行ガイド](https://github.com/Htkym/syntamark/blob/main/docs/migration-v4.ja.md) · [公開 API](https://github.com/Htkym/syntamark/blob/main/docs/public-features.ja.md) · [構文木](https://github.com/Htkym/syntamark/blob/main/docs/syntax-design.md) · [YAML](https://github.com/Htkym/syntamark/blob/main/docs/native-yaml.ja.md) · [校正と座標変換](https://github.com/Htkym/syntamark/blob/main/docs/prose-consumer.md) · [Roslyn](https://github.com/Htkym/syntamark/blob/main/docs/roslyn-integration.ja.md) · [性能](https://github.com/Htkym/syntamark/blob/main/docs/performance.ja.md) · [資源制限の検証](https://github.com/Htkym/syntamark/blob/main/docs/formal-verification.ja.md) · [変更履歴](https://github.com/Htkym/syntamark/blob/main/CHANGELOG.ja.md)

Syntamark のライセンスは [MIT](https://github.com/Htkym/syntamark/blob/main/LICENSE) です。第三者のデータとライセンスは [THIRD-PARTY-NOTICES.md](https://github.com/Htkym/syntamark/blob/main/THIRD-PARTY-NOTICES.md) に記載しています。
