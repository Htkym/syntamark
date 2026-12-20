# Syntamark 4 の解析上限とキャンセル

[English](safety.md) | 日本語

`MarkdownParseOptions` で 1 回の解析に使える量を指定します。`Parse`、`ParseWithSyntax`、`Analyze` は同じ制限を使い、呼び出しごとに最初から数えます。

| 設定 | 既定値 | 上限を超えた場合 |
| --- | ---: | --- |
| `MaxInputUtf16` | 1,048,576 | 入力の長さが上限を超えると `LMD002`（`input`）で失敗する |
| `MaxNestingDepth` | 200 | ブロック、インライン、フロントマターの入れ子が深すぎると `depth` で停止する。設定範囲は 1～200 |
| `MaxScanUnits` | 16,777,216 | 走査に必要な処理量が残量を超えると `scan` で停止する |
| `MaxOutputItems` | 131,072 | 停止時の診断用に枠を確保し、出力の上限に達すると `output` で停止する |

各設定には正の整数を使います。走査量と経過時間、メモリ使用量は別の指標です。要求する項目によって、最初に達する上限が変わります。

## 結果の扱い

- `Failed` の場合は診断を表示し、索引の更新を見送ります。対応する相手がないサロゲートには `LMD001` が付きます。
- 深さ、走査量、出力量の制限で止まると `Partial` になり、`LMD003` が付きます。残った見出しは表示に使えます。結果にない要素が文書中に存在しないとは限りません。
- `Complete` でも原文の位置を復元できない箇所があります。編集前には個別の `Map` の精度、原文、文書 ID、バージョンを確認します。

フロントマターを有効にした文書で `ScanFrontMatter` または `Analyze(FrontMatter)` を使うと、入力の長さは先頭の読み取り範囲で判定します。本文の妥当性は別に確認してください。後者では `TextHash` が `null` になり、`RawText` や座標へのアクセスで本文を読み取ることがあります。

## 部分結果を扱う例

検索プレビューでは警告を添えて取得済みの見出しを表示できます。索引を保存する場合は、次の解析が完了するまで直前の正常な索引を保持してください。同じ上限で再試行すると、同じ場所で止まることがあります。

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(maxScanUnits: 1);
var doc = MarkdownParser.Parse("# Guide\n", "docs", "guide.md", options: options);
Console.WriteLine(doc.Status);
foreach (var diagnostic in doc.Diagnostics)
    Console.WriteLine(diagnostic.Id);
```

この例では走査量の制限に達し、`Partial` と `LMD003` が出力されます。

## キャンセル

Markdown の解析中にキャンセルを検出すると、指定したトークンを持つ `OperationCanceledException` が発生します。キャンセルにかかる時間の上限は定めていません。解析結果を使う間は入力バッファーやコールバックの参照先を変更しないでください。

単独の [YAML 解析](native-yaml.ja.md) には独自の 6 種類の上限があり、キャンセルは診断として返ります。Markdown 内の YAML は Markdown の処理量に含まれます。

[境界値の検証](formal-verification.ja.md) · [選択解析](selective-analysis.ja.md)
