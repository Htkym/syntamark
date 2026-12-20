# Syntamark 4 の CommonMark 0.31.2 適合性

[English](commonmark-support.en.md) | 日本語

Syntamark 4 は既定で `MarkdownProfile.CommonMark` を使います。リポジトリに固定した [CommonMark 0.31.2 の仕様例](../tests/Fixtures/CommonMark/0.31.2/README.md) は 652 件です。`net10.0`、`net11.0`、`netstandard2.0` の 3 種類の DLL で、652 件すべての構文木からテスト用に生成した HTML が仕様例の期待値と一致しました。

## 仕様例の期待値と比較する

[仕様例のテスト](../tests/Syntamark.Conformance/CommonMarkTests.cs) は SHA-256 と例番号で元のデータを確認したうえで、既定の文法で全文を解析します。検査の対象は親子の範囲、子の順序、原文の切り出しです。見出し、リンク、インラインコードについては選択解析の結果とも照合します。

[移植性のテスト](../tests/Syntamark.Portability/PackageTests.cs) は `netstandard2.0` の DLL を別の `AssemblyLoadContext` に読み込み、同じ 652 件の HTML を検査します。別の [比較テスト](../tests/Syntamark.Comparison/CommonMarkComparison.cs) では Markdig との差を記録します。合否の基準は仕様例にある期待値です。

リポジトリのルートで .NET 11 SDK を使い、.NET 10 と 11 の両ランタイムで全 5 スイートを実行します。

```powershell
dotnet restore Syntamark.slnx --locked-mode
dotnet test -c Release --no-restore
```

## 結果の読み方

HTML の生成は検証用です。製品の API は生の HTML をブロックやインラインのノードとして保持します。描画する側で、許可するタグや属性を決めてください。HTML の扱いによっては、解析が完了しても復号後の位置が一部不明になります。

`MarkdownProfile.Documentation` では [文書向けの拡張](profile-design.md) が有効になります。たとえば先頭の YAML はフロントマターとして扱われるため、同じ入力でも CommonMark だけを使う場合と構文木が変わります。652 件の一致は拡張を無効にした既定の文法での結果です。
