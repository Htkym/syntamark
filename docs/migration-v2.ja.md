# Syntamark 2.x から 4.0.0 に移行する

[English](migration-v2.md) | 日本語

[v4 の移行手順](migration-v4.ja.md) に沿って、パッケージ参照を `Syntamark` 4.0.0 にまとめます。文法を選んでから保存済みの索引を作り直してください。

単独の YAML と Markdown 内の YAML を区別してください。フロントマターを読む文書には `MarkdownProfile.Documentation` を明示します。`FrontMatter.YamlSyntax` の位置は文書の先頭が基準です。以前の本文オフセットを重ねて加えないでください。

[YAML](native-yaml.ja.md) · [文法の選び方](profile-design.md) · [2.x 当時の手順](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/migration-v2.ja.md)
