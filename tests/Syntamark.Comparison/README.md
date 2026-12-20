# Syntamark 4 と Markdig の出力を比較する

このテストでは見出しやリンクから取得した値と、その値が原文のどこにあるかを比較します。CommonMark への適合性は [固定した仕様例](../Fixtures/CommonMark/0.31.2/README.md) の期待値で判定します。

リポジトリのルートから次のコマンドを実行すると、.NET 10 と .NET 11 の両方で比較テストが動きます。

```powershell
dotnet test --project tests/Syntamark.Comparison -c Release
```

Syntamark は既定の CommonMark プロファイルを使います。Markdig 1.5.1 では `UsePreciseSourceLocation()` を有効にします。

- 見出し、リンク、画像の 5 つの入力で、両パーサーが返す値と原文の UTF-16 範囲を照合します。参照リンクの宛先は定義側の位置と照合します。
- 空の宛先では `[x]()` と `[y](<>)` の内容が始まる位置を調べます。Syntamark は長さ 0 の範囲を返します。Markdig では位置が不明な場合と、山括弧を含む範囲を返す場合があります。
- `&amp;` では Syntamark の `Map` が原文の 5 文字を指すことと、Markdig が変換前後の文字列を保持することを確認します。
- CommonMark 0.31.2 の公式 652 例では Syntamark の公開構文木を HTML に変換し、仕様の期待値と照合します。Markdig と HTML が異なる例の番号はテストの出力に残ります。

処理時間とメモリ使用量の測定手順は [比較ベンチマーク](../../benchmarks/Syntamark.Comparison/README.md) にあります。
