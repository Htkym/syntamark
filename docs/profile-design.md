# Syntamark 4 で Markdown の文法を選ぶ

[English](profile-design.en.md) | 日本語

`MarkdownParseOptions` の既定値は `MarkdownProfile.CommonMark` です。仕様にある Markdown だけを扱うときはオプションを省略できます。文書サイトの表、脚注、フロントマターなどをまとめて使うときは `MarkdownProfile.Documentation` を選びます。

| プリセット | `ProfileId` | 拡張の既定値 |
| --- | --- | --- |
| `MarkdownProfile.CommonMark` | `commonmark/0.31.2` | `MarkdownFeatures.None` |
| `MarkdownProfile.Documentation` | `syntamark/4` | `MarkdownFeatures.All` |

どちらのプリセットでも、`features` を指定するとその組み合わせだけが有効になります。たとえば、表とタスクリストだけを有効にする場合は次のように書きます。

```csharp
using System;
using Syntamark;

var extensions = MarkdownFeatures.Tables | MarkdownFeatures.TaskLists;
var options = new MarkdownParseOptions(features: extensions);
var doc = MarkdownParser.Parse("- [x] Done\n", "notes", "work.md", options: options);
Console.WriteLine(doc.Features);
```

## 拡張ごとの対象

| フラグ | 有効にすると認識する構文 |
| --- | --- |
| `Tables` | パイプで区切った表と列の配置 |
| `TaskLists` | リスト項目の `[ ]`、`[x]`、`[X]` |
| `Strikethrough` | 取り消し線 |
| `Autolinks` | 山括弧のない `http://`、`https://`、`www.` で始まるリンク |
| `GitHubAlerts` | 引用内の `[!NOTE]` などのアラート |
| `Footnotes` | 脚注の定義と参照 |
| `Directives` | `:::` で囲んだコンテナと属性 |
| `Math` | `$` と `$$` を使う数式 |
| `FrontMatter` | 文書先頭で `---` に囲まれた YAML |

出力は `Tables, TaskLists` です。拡張を 1 つでも有効にすると `ProfileId` は `syntamark/4` になります。実際に選んだ機能は `Features` で確認してください。同じプロファイルでも拡張の組み合わせは変わるため、キャッシュには `OptionsHash` も使います。

## アラートのタイトル

`GitHubAlerts` を有効にすると、引用の先頭行で `[!NOTE]`、`[!TIP]`、`[!INFO]`、`[!WARNING]`、`[!DANGER]`、`[!CAUTION]`、`[!IMPORTANT]` を使えます。大文字と小文字は区別しません。

```markdown
> [!WARNING] 廃止予定
> 新しいエンドポイントを使ってください。

> [!NOTE]+ Limits &amp; quotas
> 1 日の上限を確認してください。
```

タイトルは `MarkdownAdmonitionNode.Title` で取得できます。パーサーはエスケープと文字参照を元の文字に戻すので、2 番目の例では `Limits & quotas` が返ります。先頭行は本文やリンク一覧に含まれません。

`]` の直後には折りたたみ記号の `+` または `-` を 1 つ付けられます。開閉状態は保存しません。タイトルの前には空白かタブが必要です。タイトルを省略した `[!TIP]` の場合は `tip` が返ります。`[!WARNING]x` で始まる引用は通常の引用として扱います。

## フロントマターと本文を分ける

`ScanFrontMatter` が既定で調べるのは文書向けの文法で認識した区切りと範囲です。YAML の値も必要な場合は `Analyze` に `MarkdownAnalysisParts.FrontMatter` を渡し、対応する文法を明示してください。`MarkdownInputKind.Body` を指定すると、先頭も本文として扱います。

閉じる区切りがない場合は `LMD004` が付きます。`MarkdownFrontMatterRecovery.TreatAsBody` を指定すると、診断を残して先頭から本文として解析できます。

[CommonMark の検証](commonmark-support.md) · [YAML](native-yaml.ja.md) · [公開 API](public-features.ja.md)
