# Syntamark

[English](README.en.md) | 日本語

Syntamark は Markdown と YAML の構文、見出し、リンク、本文、元テキストの位置を取り出すライブラリです。HTML の描画やサイトの規則、C# 型へのバインドは利用側で行います。`Syntamark` 実行時パッケージは .NET 10 と .NET 11 に対応し、`Syntamark.Source` は C# 14 以降を前提として `netstandard2.0` のコンパイラーホストプロジェクトで利用できます。

## 導入

以下の例では検証を通したパッケージペアのバージョンを使っています。使用するペアに合わせてバージョンを指定し、`/path/to/verified-pair/feed` は `.nupkg` ファイルを入れたディレクトリへ置き換えてください。ローカルでの検証、正式発行、NuGet.org への公開には、それぞれ別の根拠が必要です。詳しくは [3.0.0 への移行ガイド](docs/migration-v3.ja.md) とリポジトリの `CHANGELOG.ja.md` を参照してください。

```powershell
$feed = '/path/to/verified-pair/feed'
dotnet add package Syntamark --version 3.0.0 --source "$feed"
```

```csharp
using Syntamark;

var document = MarkdownParser.Parse("# Hello", "example", "hello.md");
Console.WriteLine(document.Status);
Console.WriteLine(document.Headings.Count);
```

`scopeId` と `sourceId` は呼び出し元が指定する入力の識別子です。位置の offset と長さは元入力の UTF-16 code unit を使います。結果の `Status`、`Coverage`、`Diagnostics` を確認して、解析できた範囲を判断してください。

`Syntamark.Source` は portable source を明示的に `Compile` へ追加するパッケージです。同じ検証を通したフィードから復元するよう利用側の NuGet ソースを設定し、実行時パッケージと併用する場合は同じ不変ペアにそろえてください。C# 14 に対応する .NET 10 以降の SDK が必要で、`net11.0` を対象にする場合は .NET 11 SDK を使います。このパッケージは内部の Portable API を提供し、ネイティブ YAML 実装を含むため YamlDotNet への依存はありません。

```xml
<PropertyGroup>
  <LangVersion>14.0</LangVersion>
  <SyntamarkIncludeSource>true</SyntamarkIncludeSource>
  <SyntamarkSourceVersion>3.0.0</SyntamarkSourceVersion>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Syntamark.Source" Version="[3.0.0]"
                    PrivateAssets="all" IncludeAssets="build" />
</ItemGroup>
```

## 解析方法

既定の Markdown プロファイルは `lithosharp-markdown/1` です。標準 Markdown には `commonmark/0.31.2`、脚注とディレクティブ属性を含む文書向けの構文には `syntamark-docs/2` を明示的に選んでください。各プロファイルの対応範囲は [公開機能ガイド](docs/public-features.ja.md#profiles) で確認できます。

```csharp
var options = new MarkdownParseOptions(profileId: "syntamark-docs/2");
var syntax = MarkdownParser.ParseWithSyntax("# Guide\n", "docs", "guide.md", options: options);
```

`Parse` は facts、`ParseWithSyntax` は同じ解析から facts と読み取り専用の構文を返します。必要な情報だけを取得する `Analyze`、header の区切りだけを調べる `ScanFrontMatter`、すでに変換済みの本文を渡す `MarkdownInputKind.Body`、編集差分を渡す `CreateSession` も利用できます。解析が完了したことと、すべての構文や位置情報が完全であることは別です。

| 目的 | ガイド |
|---|---|
| 全公開機能、英日ガイド、API と例の対応 | [公開機能](docs/public-features.ja.md) |
| 選択解析、Body 入力、header scan、増分解析 | [選択解析と編集](docs/public-features.ja.md#analysis) |
| 構文の探索、内容・ラベル・属性の位置 | [構文 API](docs/syntax-design.md) |
| .NET 11 向け資産と C# 14 要件 | [3.0.0 への移行](docs/migration-v3.ja.md) |
| 脚注、profile、位置対応、依存の移行 | [2.0 への移行](docs/migration-v2.ja.md) |
| 汎用 YAML、原文保持、診断、制限 | [Native YAML](docs/native-yaml.ja.md) |
| 本文の抽出、Yomiyasu の明示実行、診断位置の復帰 | [校正連携](docs/public-features.ja.md#prose) |
| compiler host と Source package | [Roslyn 統合](docs/roslyn-integration.ja.md) |
| 処理予算、キャンセル、入力の制限 | [資源制限とキャンセル](docs/public-features.ja.md#resources) |
| 編集セッションで段落を再利用する際の資源制限と予算再生 | [検証ガイド](docs/formal-verification.ja.md) |
| 3.0.0 の割り当て測定と問い合わせ費用 | [性能](docs/performance.ja.md) |

プロジェクトのライセンスは MIT です。著作権と第三者データの通知は `LICENSE`、`THIRD-PARTY-NOTICES.md`、`licenses/` に記載しています。
