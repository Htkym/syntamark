# Syntamark 4.0.1 への移行

[English](migration-v4.md) | 日本語

v4 では既定の文法、配布方法、原文の位置を扱う型が変わります。最初に利用側のパッケージ参照を切り替え、次に入力ごとに文法を選び、保存済みの索引を作り直してください。

## パッケージを切り替える

アプリ、アナライザー、ソースジェネレーターの参照先は共通で、`Syntamark` 4.0.1 です。`Syntamark.Source` の参照、`SyntamarkIncludeSource`、`SyntamarkSourceVersion`、ソース取り込み用のビルド設定を削除してください。`Syntamark.Compilation` の内部型を参照していた箇所には `Syntamark` 名前空間の公開型を使います。

```xml
<PropertyGroup>
  <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Syntamark" Version="[4.0.1]" />
</ItemGroup>
```

利用側で `dotnet restore --force-evaluate` を実行し、更新された `packages.lock.json` を確認してください。CI では `dotnet restore --locked-mode` を使います。以前のパッケージペアを検査する処理は不要です。解析に使ったパーサーのバージョンは `MarkdownDocument.ParserVersion` で確認できます。

Roslyn 用には `netstandard2.0` の DLL をアナライザーと同じディレクトリに配置します。[配置例とコンパイラーでの確認手順](roslyn-integration.ja.md) を参照してください。

## 文法を選ぶ

| v3 の設定 | v4 の移行先 |
| --- | --- |
| 既定の `lithosharp-markdown/1` | CommonMark が必要なら既定値を使います。拡張が必要なら `MarkdownFeatures` を指定します。 |
| `syntamark-docs/2` | `MarkdownProfile.Documentation` でフロントマター、脚注、ディレクティブなどを有効にします。 |
| `commonmark/0.31.2` | `MarkdownProfile.CommonMark` が既定です。 |

どの設定でもブロック、強調、生の HTML の認識には CommonMark の規則を使います。たとえば先頭の `---` を YAML の区切りとして認識するには、`FrontMatter` を有効にします。[各フラグの効果](profile-design.md) を確認し、代表的な文書で表示とリンク先を比較してください。

## 解析処理を置き換える

| v3 の利用箇所 | v4 での変更 |
| --- | --- |
| `RawSpan` 型 | `SourceSpan` に変更します。プロパティ名の `RawSpan` は残ります。 |
| `MarkdownParseSession` と `ApplyEdits` | 編集後のスナップショットと新しい `sourceVersion` で `Parse` または `Analyze` を呼びます。 |
| 内部ブロックやインライン型の参照 | `ParseWithSyntax` の `Root.Children` から公開の `MarkdownBlock` と `MarkdownInline` をたどります。 |
| インラインコードを探す構文木の再走査 | `CodeSpans` の `RawSpan`、`ContentSpan`、`Code` を読みます。 |
| 所属セクションの検索 | 各要素の `SectionLocalKey` を `MarkdownSection.LocalKey` と照合します。 |
| 見出し ID の独自採番 | `MarkdownHeading.Slug` と `MarkdownDocument.ResolveAnchor` を使います。 |
| `FrontMatter.GetYamlSyntax()` | `FrontMatter.YamlSyntax` を読みます。ノードと診断の位置は既に Markdown 原文の先頭が基準です。 |

```csharp
using System;
using System.Linq;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
const string source = "# Display\n\n`Show` [spec](#display)\n";
var parts = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Sections
          | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.CodeSpans;
var result = MarkdownParser.Analyze(source, parts, "docs", "guide.md", "7", options);
if (result.Status == MarkdownParseStatus.Complete)
{
    var code = result.CodeSpans!.Single();
    var section = result.Sections!.Single(s => s.LocalKey == code.SectionLocalKey);
    var target = result.Document.ResolveAnchor(result.Links!.Single().Target!);
    Console.WriteLine($"{code.Code} {section.LocalKey} {target?.Slug}");
}
```

出力は `Show section-0 display` です。フロントマターやフェンス、段落も索引に必要なら `MarkdownAnalysisParts.AllFacts` を指定します。`LMD003` を受け取った場合は不完全な範囲を呼び出し元に伝えます。同じ入力と制限で解析を繰り返しても、結果の完全性は回復しません。

## 索引を作り直す前に 1 文書で検証する

- YAML、表、生の HTML、同名の見出し 2 件を含む文書を両方の文法で解析します。公開 URL を変更する前に、見出し ID とリンク先を比較してください。
- BOM と CRLF を含む原文を返された位置で切り出します。実体参照、空の宛先、参照定義の範囲を照合してください。
- 編集後はバージョンを更新し、以前の入力に対して作った変更が適用されないことを確かめます。
- 走査量を制限し、部分結果が完全な索引を上書きしないことを確認します。

[利用側で確認する v4 の入出力例](contracts/markdown-consumer-conformance-v4.json) に、照合用の文字列と期待値があります。

## 保存済みのデータを更新する

`ContractVersion` は `4.0` です。`OptionsHash` には有効な機能のビット列も含みます。旧版のキャッシュと区別し、見出しの ID、参照先、原文の範囲を新しい解析結果から作り直してください。セクションのキーは 1 回の解析結果の中でのみ有効です。

[公開 API](public-features.ja.md) · [構文木](syntax-design.md) · [YAML](native-yaml.ja.md) · [性能測定](performance.ja.md)
