# 変更履歴

[English](CHANGELOG.md) | 日本語

## v4.0.0（未公開）

- アプリとコンパイラーホストの参照先を `Syntamark` に統一しました。対象は `netstandard2.0`、`net10.0`、`net11.0` です。`Syntamark.Source` とパッケージペアの検証は廃止しました。
- 既定の文法を CommonMark 0.31.2 に変更しました。文書向けの `syntamark/4` を使う場合は `MarkdownProfile.Documentation`、拡張を個別に選ぶ場合は `MarkdownFeatures` を指定してください。
- Markdown と YAML の位置を原文の UTF-16 を基準にした `SourceSpan` に統一しました。構文木は公開型で取得できます。内部型の外部公開と編集セッションは廃止しました。
- `Analyze` は要求に応じて解析処理を省きます。インラインコード、所属セクション、見出しのスラグ、文書内のリンク先を解析結果から取得できます。
- 文字位置を指定して読み取る入力とチャンク入力、座標変換、散文抽出に対応しました。原文の逆引きには二分探索を使います。Markdown のネスト上限に指定できる値は 1 から 200 です。

[移行手順](docs/migration-v4.ja.md) · [性能測定](docs/performance.ja.md) · [検証手順](docs/formal-verification.ja.md)

## v3.0.0

- `Syntamark` 実行時パッケージに、`lib/net10.0/Syntamark.dll` と並んで `lib/net11.0/Syntamark.dll` を追加しました。
- `Syntamark.Source` の破壊的変更として、利用側のプロジェクトに C# 14 以降が必要になりました。C# 13 を指定したローカルビルドでは、`field` キーワードに対して `CS0103` エラーが発生しました。Roslyn サンプルは引き続き `netstandard2.0` を対象とし、Roslyn API 4.14.0 を参照しています。[3.0.0 への移行](docs/migration-v3.ja.md)
- 測定対象のフィクスチャーにおいて、Markdown のインデント処理、表の行分割、YAML ブロックスカラーの割り当てを減らしました。厳格な CommonMark モードは、2 つの実行時ターゲットと `netstandard2.0` ビルドのいずれでも 652 件すべての例を通過しました。[性能測定](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.ja.md)
- 資源制限と、編集セッションで段落を再利用する際の処理予算の再生を調べる有界の検査を追加しました。ローカルの Windows 環境での検査は .NET 10 と .NET 11 の両方で通過し、スキャン課金を意図的に外した変更も検出しました。[検証ガイド](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/formal-verification.ja.md)

ここに記載した検証結果はローカルの候補に対するものです。正式発行と NuGet.org への公開には、それぞれ別のリリース記録が必要です。
