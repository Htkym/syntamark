# Syntamark 4 で校正する文章を抽出して原文の位置に戻す

[English](prose-consumer.en.md) | 日本語

`MarkdownDocument.ExtractProseSegments()` は、見出し、段落、表のセルから校正する文章を文書順に取り出します。引用やリストの中の段落、リンクの表示名も対象です。各断片の `Map` に断片内の UTF-16 範囲を渡すと、元の Markdown 上の位置が分かります。

```csharp
using System;
using System.Linq;
using Syntamark;

var document = MarkdownParser.Parse("# A &amp; B", "editor", "guide.md");
var prose = document.ExtractProseSegments();
var heading = prose[0];
var mapping = heading.Map(new SourceSpan(2, 1));
var span = mapping.RawFragments.Single();
Console.WriteLine($"{heading.Text} {span.Start} {span.Length} {mapping.Precision}");
```

出力は `A & B 4 5 CoveringTokens` です。`heading.Text` は `A & B` です。ここで選んだ `&` の原文は `&amp;` で、`mapping.RawFragments` は開始位置 4、長さ 5 の範囲を含みます。精度は `CoveringTokens` です。引用の改行などをまたぐと、戻り値が複数の範囲に分かれることもあります。自動修正の前に、精度と原文のバージョンを確認してください。

## 校正対象を絞る

`ProseExtractionOptions` の各項目は既定で `true` です。次の例では見出しと表のセルを残し、段落とリンクの表示名を除きます。

```csharp
using Syntamark;

var document = MarkdownParser.Parse("# Guide\n\nRead [this](guide.md).", "editor", "guide.md");
var selection = document.ExtractProseSegments(new ProseExtractionOptions
{
    IncludeParagraphs = false,
    IncludeLinkLabels = false,
});
```

見出しと表のセルもそれぞれ `IncludeHeadings` と `IncludeTableCells` で切り替えられます。

コード、画像の代替テキスト、自動リンク、HTML のブロックとタグ、数式、脚注の参照記号は常に対象外です。リンク先や参照定義、ディレクティブの属性も含みません。インライン HTML のタグの間にある本文は残ります。

除外した箇所の前後は別の断片です。たとえば ``A`x`B![](/image)C`` からは `A`、`B`、`C` の 3 つを取り出します。空白だけの断片を除き、前後の空白はそのまま残します。

既定の `MarkdownProfile.CommonMark` では先頭の YAML らしい記述や表に見える段落も Markdown の本文です。囲みのない URL も本文に残る場合があります。先頭の YAML を除外し、GFM の表をセルごとに校正する場合は、解析時に `MarkdownProfile.Documentation` を指定してください。

```csharp
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
const string markdown = "---\ntitle: Guide\n---\n| 項目 |\n| --- |\n| 本文 |";
var guide = MarkdownParser.Parse(markdown, "editor", "guide.md", options: options);
var segments = guide.ExtractProseSegments();
```

`Parse` は散文の抽出に必要な構造を保持します。`Analyze` を使う場合は [要求する項目](selective-analysis.ja.md) を確認してください。`Exclusions` に除外理由と原文の範囲が入ります。構文木を取得できなければ `HasSyntax` は `false` で、理由は `syntax-unavailable` です。除外する構文の位置が不明なら、断片を返しません。文字列と原文との対応が不明な部分も選択から外します。結果が空のときは、文書の `Status` と `Coverage` を確認してください。

## UTF-16、UTF-8、Unicode スカラー、行と列

`document.Coordinates` で原文の `TextCoordinateIndex` を取得できます。オフセットは 0 始まりです。行と列は 1 始まりで、列を UTF-16 コード単位で数えます。索引の作成時に改行と文字幅が変わる位置を記録し、位置の変換には二分探索を使います。

| 変換先 | 原文の UTF-16 オフセットから変換 | 原文の UTF-16 オフセットに戻す |
|---|---|---|
| 行と列 | `GetLinePosition` | `GetUtf16Offset` |
| Unicode スカラー数 | `ToUnicodeScalarOffset` | `ToUtf16Offset` |
| UTF-8 バイト数 | `ToUtf8ByteOffset` | `FromUtf8ByteOffset` |

スカラーとバイトの変換では、サロゲートペアや UTF-8 の文字の途中を指定できません。原文の改行が CRLF の場合、索引は LF に前の行の最後の列を割り当てます。原文の CR と LF を区別するためです。従来の `MarkdownDocument.GetLinePosition` は LF を次の行の先頭として扱います。

校正ツールが先頭の BOM を 1 個除き、CRLF と CR を LF にそろえる場合は、`normalize: true` で索引を作ります。`Text`、スカラー数、バイト数は正規化後の値です。UTF-16 オフセットは常に元の文字列を指します。取り除いた BOM や CRLF の途中は指定できません。

```csharp
using System;
using Syntamark;

var index = new TextCoordinateIndex("\uFEFFA😀\r\nB\rC\n", normalize: true);
var emoji = index.ToRaw(1, 1);
var newline = index.ToRaw(2, 1);
var firstLine = index.ToRawLine(1);
Console.WriteLine($"{emoji.Start} {newline.End} {firstLine.Length}");
```

出力は `2 6 3` です。`emoji` は元の UTF-16 範囲 `[2, 4)`、`newline` は CRLF 全体の `[4, 6)`、`firstLine` は改行を含まない `[1, 4)` です。

## Yomiyasu で校正する

[サンプル](../samples/Syntamark.Prose/) は引数を省くと、架空の日本語原稿で断片の内容と原文の位置を検証します。この実行に Python は不要です。

```powershell
dotnet run --project samples/Syntamark.Prose/Syntamark.Prose.csproj -c Release
```

Yomiyasu を使う場合は、Python と `yomiyasu_lint.py` のパスを指定してください。入力ファイルは厳密な UTF-8 として読み、先頭の BOM を原文に残します。ファイルを省くとサンプルの原稿を使います。

```powershell
dotnet run --project samples/Syntamark.Prose/Syntamark.Prose.csproj -c Release -- --yomiyasu python /path/to/yomiyasu_lint.py guide.md
```

`YomiyasuBridge` は文書用のプロファイルで選んだ断片を一つずつ標準入力に渡します。`--json --no-words -` を指定するため、プロジェクトの用語一覧は読み込みません。複数の断片にまたがる規則や文書全体の規則は、この方法では検査できません。

形式 2 の JSON にある行番号から、その行全体を `ToRawLine` と `Map` で原文に戻します。行単位の診断の精度は最大でも `CoveringTokens` です。出力には入力の識別子、内容から計算した `sourceVersion`、解析状態、除外理由、診断が入ります。サンプルは修正を適用しません。

各呼び出しの制限時間は 30 秒です。終了コードが 0 以外なら処理を中止します。未対応の JSON 形式や不正な行番号もエラーです。
