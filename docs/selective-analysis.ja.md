# Syntamark 4 で解析する項目を選ぶ

[English](selective-analysis.md) | 日本語

`MarkdownParser.Analyze` の第 2 引数は、返す情報を選ぶ `MarkdownAnalysisParts` です。入力の文法は `MarkdownParseOptions` で決めます。次の例では見出しとリンクだけを取得します。

```csharp
using System;
using Syntamark;

var parts = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links;
var result = MarkdownParser.Analyze("# Guide\n\n[Next](next.md)", parts, "site", "guide.md");
Console.WriteLine(result.GetAvailability(MarkdownAnalysisParts.Headings));
Console.WriteLine(result.GetAvailability(MarkdownAnalysisParts.Fences));
```

出力は `Complete` と `NotRequested` です。`result.Fences` は `null`、`result.Document.Fences` は空のコレクションになります。要求しなかった項目と、解析した結果 0 件だった項目を区別するには `GetAvailability` にフラグを 1 個渡します。

## 要求する項目と処理範囲

| フラグ | 解析する内容 |
| --- | --- |
| `FrontMatter` のみ | 文書の先頭を調べて YAML を解析する。本文の解析と全文のハッシュ計算を省く |
| `Headings`、`Sections`、`Fences` | ブロック構造と参照定義を読む。必要な見出しを解決し、段落、リスト本文、表のセルのインライン解析を省く |
| `Links`、`CodeSpans` | リンク記号、URL の先頭、バッククォートなどから候補を絞り、前後の構文を含めて解析する |
| `TextRegions` | 段落やセルの表示文字列と原文との対応を作る。散文の抽出に必要な構造も保持する |
| `Directives` | 有効にしたディレクティブの詳細を取得する |
| `Syntax` | 公開構文木を `Root` または `Blocks` から参照できるようにする |
| `AllFacts` | 上記のうち構文木を除く 8 項目を要求する |
| `All` | `AllFacts` と `Syntax` を要求する |
| `UnsupportedSyntax` | 脚注、定義リスト、属性、罫線表などの候補を調べる。`All` にも含まれないため個別に指定する |

参照リンクの定義は文書末尾にある場合があります。複数行のリンクやコードスパンを解決するにはブロック全体の情報も必要です。要求する項目が変わると、到達する上限や診断が変わることがあります。

## YAML だけを読む

区切りを探す `ScanFrontMatter` の既定は文書向けの文法です。値も必要な場合は `Analyze` に `FrontMatter` を指定し、`MarkdownProfile.Documentation` または `MarkdownFeatures.FrontMatter` を有効にします。

文書の先頭だけを解析するときは、入力上限を先頭の読み取り範囲に適用します。本文全体が上限を超えていても先頭の解析は完了する場合があります。`TextHash` は `null` です。後から `RawText` や `Coordinates` を参照すると、本文を読み取る場合があります。

## 取得できた範囲を判断する

| 結果 | 読み方 |
| --- | --- |
| `NotRequested` | 要求に含めていない |
| `Complete` | その項目を取得できた。空なら該当する要素は 0 件 |
| `Partial` | 一部を取得できた。欠落の可能性がある |
| `Unavailable` | 解析が失敗したか、要求した構文木を取得できない |

編集前には `Status`、`Coverage.RawPositions`、`Coverage.DecodedMapping` と対象範囲の `Map` の精度を確認します。

同じ入力の中で所属先を特定するには `SectionLocalKey`、見出しリンクには `MarkdownHeading.Slug` を使います。脚注を再利用するには `Syntax` を指定してください。校正で見出しと本文を扱う場合は `Headings` と `TextRegions` を選びます。参照定義やフロントマターの除外理由も調べる場合は `Links` と `FrontMatter` を加えてください。

キャッシュには入力の識別子、バージョン、パーサーのバージョン、`AnalysisHash` を使います。`AnalysisHash` にはオプションと要求項目が反映されます。編集後は新しい入力を解析してください。

[公開 API](public-features.ja.md) · [解析上限](safety.ja.md) · [構文木](syntax-design.md)
