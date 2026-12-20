# Syntamark 4 で YAML ファイルと Markdown のフロントマターを解析する

[English](native-yaml.md) | 日本語

`YamlParser` は単一文書向けの `native-yaml/1` を実装しています。アプリとアナライザーで同じ `Syntamark` パッケージを使えます。YamlDotNet への依存はありません。構文とスカラーの意味を解析し、C# オブジェクトの生成やスキーマの検証は利用側で行います。

| 入力 | 呼び出し | 位置の基準 |
| --- | --- | --- |
| YAML 文字列 | `YamlParser.Parse` | 文字列の先頭 |
| UTF-8 ファイル | `YamlParser.ParseUtf8` | BOM を含めて復号した UTF-16 文字列の先頭 |
| Markdown のヘッダー | `MarkdownParser.Analyze` に `FrontMatter` と `MarkdownProfile.Documentation` を指定 | Markdown 文書全体の先頭 |

## マッピングの値を読む

```csharp
using System;
using Syntamark;

var yaml = YamlParser.Parse("title: Guide\ntags: [docs, api]\nenabled: true\n");
if (yaml.Status == MarkdownParseStatus.Complete && yaml.Root is { Kind: MarkdownYamlKind.Mapping } root)
{
    foreach (var entry in root.Entries)
        Console.WriteLine($"{entry.Key.Value}: {entry.Value.Kind}");
}
```

この例は `title: Scalar`、`tags: Sequence`、`enabled: Scalar` を原文の順に出力します。

## 対応する構文

ブロック形式とフロー形式のマッピング・シーケンス、入れ子、空のコレクション、引用符のないスカラー、単一引用符・二重引用符付きのスカラー、引用内のエスケープに対応します。リテラル形式・折りたたみ形式のブロックスカラーでは、インデントと末尾の改行を制御する chomping 指示子も扱います。

対応範囲は YAML 文法の一部です。ルートにはマッピング、シーケンス、スカラーを指定できます。文書境界の記号は単一文書の範囲で扱い、複数文書には診断を返します。空の入力で `Root` が `null` のまま正常に完了する場合と、Markdown にフロントマターの囲みがない場合は別の状態です。

マッピングの `Entries` は原文中の順序でキーと値の組を保持します。キーに使えるのは `null` 以外のスカラーです。重複の判定には Core のスカラー種別と正規化した値を使います。たとえば `true` と `True` は同じキーですが、整数の `1` と文字列の `"1"` は別のキーです。文字列には Unicode 正規化を行いません。

シーケンスの要素は `Children` にあります。スカラーからは復号した `Value`、`ScalarStyle`、`ScalarKind`、`Projection` を取得できます。コンテナの `Value` は `null` です。原文の該当部分を読むには、`YamlDocument.RawText` からノードの `RawSpan` が示す範囲を取り出します。

`ScalarKind` は YAML 1.2 Core の解釈に基づき、`String`、`Null`、`Boolean`、`Integer`、`Float`、`Unknown` を区別します。引用符付きの `"false"` と `"null"` は文字列です。日時のような値も文字列のままです。数値のビット幅、オーバーフロー、非有限値の扱いと、具体的な .NET 型への変換は利用側が決めます。パーサーが暗黙に型を選ぶことはありません。

アンカー、エイリアス、マージの展開、明示タグ、ディレクティブ、複雑なキーは対応範囲外です。通常の文字列キー `<<` は使用できますが、マージを展開する指示にはなりません。未対応の入力は原文を保持し、`Unsupported` の診断を返します。原文を保持できても、その構文を型付きの値として解釈できたことにはなりません。

## 診断と部分結果

`Status` は `Complete`、`Partial`、`Failed` のいずれかです。`Diagnostics`、`Root`、各ノードの `IsComplete` とあわせて確認してください。重複キーは別々のエントリーとして残り、診断が付きます。後の値で黙って上書きすることはありません。部分的に復元できた構文木はエディター表示に使えますが、項目や参照が存在しないことの根拠にはできません。

診断には `Kind`、`Reason`、`Message`、復号後の原文を指す `RawSpan` があります。`YamlDiagnosticKind` の値は次のとおりです。

| 種類 | 意味 |
|---|---|
| `Syntax` | 構文不正、重複キー、不正なキー、原文で許可されない文字 |
| `Unsupported` | エイリアスや明示タグなど、このプロファイルが扱わない構文 |
| `ResourceLimit` | 入力、深さ、ノード、スカラー、処理量の上限を超えた状態 |
| `Canceled` | 汎用 YAML パーサーがキャンセルを検出した状態 |
| `InvalidEncoding` | 不正な UTF-8、または対になる文字がない UTF-16 サロゲート |

この分類が表すのは解析の状態です。診断が空でも、利用側が要求するフィールドや型の条件を満たすとは限りません。

## キャンセル

単独の `YamlParser.Parse` と `ParseUtf8` がキャンセルを検出すると、`Status` が `Failed`、`Root` が `null` となり、`Canceled` の診断が付きます。フロントマターを含む Markdown の解析中にキャンセルを検出した場合は `OperationCanceledException` が発生します。

## 元のバイト列と位置

この例を実行する前に、作業ディレクトリに UTF-8 の `metadata.yaml` を用意してください。

```csharp
using System.IO;
using Syntamark;

var original = File.ReadAllBytes("metadata.yaml");
var yaml = YamlParser.ParseUtf8(original);
if (yaml.GetOriginalUtf8() is { } retained)
    File.WriteAllBytes("unchanged.yaml", retained);
```

`ParseUtf8` は厳密な UTF-8 として入力を読み、BOM、コメント、引用形式、キー順、改行形式を含む元のバイト列を保持します。保持するバイト列は呼び出し側の配列から分離され、取得するたびにコピーを返します。`HasOriginalUtf8` と `GetOriginalUtf8()` で保持できたかを確認してください。早い段階での入力拒否やキャンセルによっては保持されません。バイト数の上限を超えた入力は保持されません。保持したバイト列をそのまま出力すれば、未対応の構文も含めて元の文書を保存できます。ただし、未対応の構文を型付きの値として利用できるようにはなりません。

`Parse(string)` は受け取ったテキストを厳密な UTF-8 に符号化してバイト列を作ります。呼び出し側で既に復号したファイルの元の文字エンコーディングは復元できません。元ファイルのバイト列を保つ必要がある場合は `ParseUtf8` を使用してください。

ノードと診断の範囲は、保持された BOM も含めて、復号後の原文の UTF-16 位置を表します。バイト単位のオフセットではありません。復号前に入力を拒否した場合は `RawText` が空になり、診断の範囲が `[0, 0)` になることがあります。この範囲はバイト列中のエラー位置を表すものではありません。

`Projection.Map` は復号したスカラーの範囲を原文の範囲へ対応付け、精度を返します。引用内のエスケープでは、元のトークン全体が対象になる場合があります。折りたたみ形式やブロックスカラーで位置を特定できない場合の精度は `Unknown` です。[原文の位置と編集の例](public-features.ja.md) を参考に、編集前に `Precision` と `RawFragments` を確認してください。

この構文パーサーには、汎用の整形機能や任意箇所の YAML 編集機能はありません。無編集の文書は保持したバイト列を出力してください。対応する操作で範囲を編集するときは、元のスナップショットと期待する文字列を確認してから変更します。新しい YAML を書く利用側は引用形式とスカラーの型を明示し、再読込して結果を確認してください。

## 制限

単独の YAML 文書の解析には `YamlParseOptions` を使います。6 個の引数はいずれも正の整数で、`maxNestingDepth` の上限は 256 です。不正な値を指定すると、オプションの構築時に `ArgumentOutOfRangeException` が発生します。

| コンストラクター引数 / プロパティ | 既定値 | 意味 |
|---|---:|---|
| `maxInputBytes` / `MaxInputBytes` | 4,194,304 | BOM を含む入力の UTF-8 バイト数 |
| `maxInputUtf16` / `MaxInputUtf16` | 1,048,576 | 復号後の UTF-16 コード単位数 |
| `maxNestingDepth` / `MaxNestingDepth` | 128 | 構文ノードの深さ。ルートを 1 とし、スカラーのキーと値も数える |
| `maxNodes` / `MaxNodes` | 131,072 | 構文ノード数。蓄積する診断数とブロックスカラーの行数にも適用 |
| `maxScalarUtf16` / `MaxScalarUtf16` | 1,048,576 | 復号したスカラーの UTF-16 コード単位数 |
| `maxScanUnits` / `MaxScanUnits` | 16,777,216 | 数値キーの正規化も含む論理的な処理量 |

```csharp
using Syntamark;

var options = new YamlParseOptions(
    maxInputBytes: 1_048_576,
    maxInputUtf16: 262_144,
    maxNestingDepth: 64,
    maxNodes: 32_768,
    maxScalarUtf16: 65_536,
    maxScanUnits: 4_194_304);
var yaml = YamlParser.Parse("title: Guide\n", options);
```

これらは処理の制限であり、実時間や割り当てメモリの測定値ではありません。キャッシュでは `OptionsHash`、`ProfileId`、`ParserVersion` と、呼び出し側が持つ入力の識別情報を使って解析条件を区別します。資源上限で停止した結果を完全な文書として保存しないでください。

## Markdown のフロントマター

文書の先頭で YAML を認識するには `MarkdownProfile.Documentation` または `MarkdownFeatures.FrontMatter` を指定します。`MarkdownInputKind.Body` を選ぶと、先頭の区切りも本文として解析します。

Markdown のフロントマターにはマッピングのルートが必要です。`FrontMatter.Root` と `FrontMatter.YamlSyntax.Root` は同じマッピングを指します。構文に問題があっても一部の値が残るため、利用前に `FrontMatter.State` と `YamlSyntax` の診断を確認してください。YAML を解析していない場合、`YamlSyntax` は `null` です。

位置は BOM と元の改行を含む Markdown の先頭から数えます。`YamlSpan.Start` を足す必要はありません。次の例は原文から `😀` を取り出します。

```csharp
using System;
using Syntamark;

const string markdown = "\uFEFF---\r\ntitle: 😀\r\n---\r\n# Guide\r\n";
var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
var document = MarkdownParser.Parse(markdown, "site", "guide.md", options: options);
if (document.FrontMatter.State == MarkdownFrontMatterState.Parsed
    && document.FrontMatter.Root is { } root)
{
    var span = root.Entries[0].Value.RawSpan;
    Console.WriteLine(markdown.Substring(span.Start, span.Length));
}
```

`ScanFrontMatter` が調べるのは区切りと範囲だけです。本文を解析せずに YAML の値を読むには、`Analyze` で `MarkdownAnalysisParts.FrontMatter` だけを要求します。フロントマターの解析は Markdown の資源制限に従います。元のバイト列が必要な場合は、呼び出し元で Markdown ファイルのバイト列を保存してください。
