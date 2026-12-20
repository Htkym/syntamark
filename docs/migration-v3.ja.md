# Syntamark 3.0.0 への移行

[English](migration-v3.md)

この記事は v3 当時の手順です。現行のパッケージを使う場合は [v4 への移行](migration-v4.ja.md) を参照してください。

1.x 系から移行する場合は、ネイティブ YAML、プロファイル、脚注、編集位置の変更もあわせて確認してください。[2.0 への移行](migration-v2.ja.md)

## ランタイム資産と SDK

| プロジェクト | 要件 |
|---|---|
| `Syntamark` 実行時パッケージを使う `net10.0` アプリ | .NET 10 SDK で `lib/net10.0/Syntamark.dll` を使ってビルドできます。.NET 10 上で実行してください。 |
| `Syntamark` 実行時パッケージを使う `net11.0` アプリ | .NET 11 SDK とランタイムを使ってください。NuGet は `lib/net11.0/Syntamark.dll` を選択します。 |
| `netstandard2.0` または `net10.0` を対象とする `Syntamark.Source` 利用側 | .NET 10 以降の SDK と C# 14 以降を使ってください。 |
| `net11.0` を対象とする `Syntamark.Source` 利用側 | .NET 11 SDK と C# 14 以降を使ってください。 |
| このリポジトリのビルド | ルートの `global.json` は `latestFeature` のロールフォワードを指定し、プレリリースを無効にした状態で SDK `11.0.100` を選択します。2 つの検証ターゲットを実行するには、.NET 10 のランタイムとビルドパックも必要です。 |

Source パッケージのコンパイルには C# 14 が必要です。実行時パッケージにはコンパイル済みのアセンブリが含まれます。このリポジトリとローカルの利用側検証行列では、Portable コードを `netstandard2.0` 向けにもビルドします。

## パッケージペアの更新

検証を通したペアを選び、そのフィードを指定してください。`/path/to/verified-pair/feed` は `.nupkg` ファイルが入ったフォルダーへ置き換えます。

```powershell
$feed = '/path/to/verified-pair/feed'
dotnet add package Syntamark --version 3.0.0 --source "$feed"
```

Source をコンパイルするプロジェクトでは、`PackageReference` と `SyntamarkSourceVersion` の正確なバージョンを一緒に更新してください。`SyntamarkIncludeSource` を有効にしたまま、同じペアのフィードから復元します。`SyntamarkExpectedParserVersion` を設定している場合は、同じペアの `pair-manifest.json` にある `parserVersion` から新しい値を取得します。解析結果のキャッシュキーにも新しいパーサースタンプを使ってください。[Source プロジェクトの設定例](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/README.md#導入)

ローカルの 3.0.0 確認では `net10.0` と `net11.0` 上で実行時パッケージを検証し、SDK 10 だけの環境で実行時パッケージを使う利用側も確認しました。Source パッケージは `netstandard2.0`、`net10.0`、`net11.0` 上で C# 14 と C# 15 の両方を使ってコンパイルしています。ローカルのフィードと検証記録が示すのは、その候補に対する確認結果です。`component.yml` による正式発行と NuGet.org への公開には、それぞれ別の証跡が必要です。

## C# 13 を使う Source 利用側の移行

`LangVersion=13.0` を指定して 3.0.0 の Source 利用側をローカルでビルドしたところ、次の 2 件のコンパイラー診断で失敗しました。以下は環境固有のパスを除いた実際の出力です。

```text
src/Portable/MarkdownOptions.cs(65,44): error CS0103: 現在のコンテキストに 'field' という名前は存在しません
src/Portable/MarkdownOptions.cs(77,52): error CS0103: 現在のコンテキストに 'field' という名前は存在しません
```

オプションハッシュのアクセサーがバッキングフィールドに C# 14 の `field` キーワードを使うためです。古い言語バージョンが選ばれる構成では、対応する SDK を選んだうえで `<LangVersion>14.0</LangVersion>` を設定してください。すでに C# 14 以降を選んでいる設定はそのまま維持できます。C# 13 のままビルドを続ける必要がある場合は、C# 13 に対応する検証済みの 2.x 系 Source ペアを引き続き使ってください。[Roslyn サンプルとホスト検証](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/roslyn-integration.ja.md)

## 検証

測定した割り当て削減と CommonMark の結果は、記録されたフィクスチャーに対するものです。両方の実行時ターゲットで資源制限の検査を実行して結果を読む手順は、検証ガイドにまとめています。[性能](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.ja.md) ・ [検証ガイド](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/formal-verification.ja.md)
