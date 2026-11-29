# 変更履歴

[English](CHANGELOG.md) | 日本語

## 3.0.0

- `Syntamark` 実行時パッケージに、`lib/net10.0/Syntamark.dll` と並んで `lib/net11.0/Syntamark.dll` を追加しました。
- `Syntamark.Source` の破壊的変更として、利用側のプロジェクトに C# 14 以降が必要になりました。C# 13 を指定したローカルビルドでは、`field` キーワードに対して `CS0103` エラーが発生しました。Roslyn サンプルは引き続き `netstandard2.0` を対象とし、Roslyn API 4.14.0 を参照しています。[3.0.0 への移行](docs/migration-v3.ja.md)
- 測定対象のフィクスチャーにおいて、Markdown のインデント処理、表の行分割、YAML ブロックスカラーの割り当てを減らしました。厳格な CommonMark モードは、2 つの実行時ターゲットと `netstandard2.0` ビルドのいずれでも 652 件すべての例を通過しました。[性能測定](docs/performance.ja.md)
- 資源制限と、編集セッションで段落を再利用する際の処理予算の再生を調べる有界の検査を追加しました。ローカルの Windows 環境での検査は .NET 10 と .NET 11 の両方で通過し、スキャン課金を意図的に外した変更も検出しました。[検証ガイド](docs/formal-verification.ja.md)

ここに記載した検証結果はローカルの候補に対するものです。正式発行と NuGet.org への公開には、それぞれ別のリリース記録が必要です。
