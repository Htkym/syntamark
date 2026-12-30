# Syntamark の変更履歴

[English](CHANGELOG.md) | 日本語

## v4.1.0

Documentation プロファイルで `MarkdownParseOptions.ExternalFootnoteLabels` に OKF の `sources[].id` などを渡せます。大文字と小文字を区別して一致した参照では `LMD031` を出しません。本文の脚注定義や番号は変わりません。コード中の診断位置は `fence.Content.Text` を起点とする UTF-16 範囲を `fence.MapContentSpan(range)` に渡して、原文の範囲に戻せます。編集前にすべての断片を確認してください。

ハッシュ計算で UTF-8 バッファーを再利用し、リンクの復号、HTML タグの走査、原文位置の変換で一時的に作る文字列や配列を減らしました。

## v4.0.2

`GitHubAlerts` を有効にすると、`> [!WARNING] Deprecated` の `Deprecated` が `MarkdownAdmonitionNode.Title` に入ります。マーカーの直後に `+` または `-` を 1 つ付ける書き方にも対応しました。[アラートのタイトル](docs/profile-design.md#アラートのタイトル)に例があります。

## v4.0.1

GitHub と NuGet パッケージで [英語版 README](README.md) を既定にしました。[日本語版](README.ja.md) と [AI 向けの索引](llms.txt) からも同じ使用例を参照できます。解析動作と公開 API に変更はありません。パーサーが返すバージョンは `4.0.1` です。

## v4.0.0

Syntamark 4 では、アプリ、アナライザー、ソースジェネレーターが同じ NuGet パッケージと公開構文木を使います。既存のプロジェクトには [移行ガイド](docs/migration-v4.ja.md) を用意しました。

### 破壊的変更

- 参照するパッケージは `Syntamark` だけです。`netstandard2.0`、`net10.0`、`net11.0` を同梱し、ソースの取り込みとパッケージ間の一致検査を廃止しました。
- 文書解析の既定を CommonMark 0.31.2 に変更しました。YAML フロントマターなどを使う場合は [文書向けの文法](docs/profile-design.md) または個別の拡張を指定してください。
- 編集セッションを廃止しました。編集後は最新の原文を解析します。公開構文木の `MarkdownBlock` と `MarkdownInline` を使い、原文の UTF-16 範囲を `SourceSpan` で扱います。
- 契約バージョンが `4.0` に変わるため、索引を作り直してください。入れ子の上限は 1～200 です。無効な範囲や桁あふれを起こす移動は例外になります。

### 追加した機能

- [選択解析](docs/selective-analysis.ja.md) でインラインコードと所属セクションを一緒に取得できます。見出しの重複を考慮した `Slug` と `ResolveAnchor` を追加しました。
- 文字を位置で読み取る関数と、指定範囲をまとめてコピーする関数を入力に使えます。[Roslyn での利用例](docs/roslyn-integration.ja.md) を参照してください。
- [座標変換と散文抽出](docs/prose-consumer.md) で校正結果を原文に戻せます。ソースマップから対象の区間を探す処理に二分探索を使います。

### 検証結果

[CommonMark の仕様例](docs/commonmark-support.md) · [性能測定](docs/performance.ja.md) · [資源制限の検証](docs/formal-verification.ja.md) · [以前の変更履歴](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/CHANGELOG.ja.md)
