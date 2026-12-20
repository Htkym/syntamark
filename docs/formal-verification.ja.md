# Syntamark 4 の資源制限を検証する

[English](formal-verification.md) | 日本語

PowerShell 7 と .NET 10・11 の SDK とランタイムを用意してください。リポジトリのルートで `dotnet --version` を実行し、`global.json` に合う SDK が選ばれることを確認します。

```powershell
pwsh -NoProfile -File eng/Verify-Formal.ps1
dotnet test --project tests/Syntamark.Conformance -c Release
```

最初のコマンドは Safety プロジェクトをロックファイルどおりに復元し、Microsoft.Testing.Platform で xUnit v3 のテストを実行します。制限時間は復元と両ランタイムのテストを合わせて 5 分です。次のコマンドでは座標変換と構文木の範囲も確認できます。5 スイートをまとめて実行するには `dotnet test -c Release` を使ってください。

Safety の 52 件は全 5 スイートの実行結果にも含まれます。[設定値と停止理由](safety.ja.md) を確認してから結果を読み取ってください。

## 検査の範囲

[ResourceLimitTests](../tests/Syntamark.Safety/ResourceLimitTests.cs) は `commonmark/0.31.2` と `syntamark/4` を対象に、各ランタイムで 26 件を実行します。

| 件数 | 検査する内容 |
| ---: | --- |
| 2 | 正の整数以外の設定を拒否すること。入力長にサロゲートペアと CRLF の UTF-16 コード単位を含めること |
| 18 | 深さ、出力数、走査量ごとに、解析が完了する最小値とその前後の値で結果が切り替わること |
| 2 | 解析前とチャンク読み取り中のキャンセルで指定したトークンが保たれ、次の解析が正常に動くこと |
| 2 | 参照ラベル、括弧、リンク先、バッククォート、HTML、入れ子を含む 9 種類の入力が、走査上限 64 で停止すること |
| 2 | 各プロファイルで長さ 128 の文字列を 32 件生成し、原文の範囲と `Linear` 区間の内容が正しいこと |

境界の検査では `AllFacts`、`All`、見出しとリンクの 3 通りを使います。固定した入力について、制限を一つずつ緩めると一度完了した解析はその後も完了すると仮定します。探索範囲の上限は深さ 200、出力 1,024 件、走査 16,777,216 単位です。停止理由、原文の位置情報が不完全であること、残った見出しと完了時の見出しが一致することを確認します。

[座標変換の検査](../tests/Syntamark.Conformance/CoordinateTests.cs) では各ランタイムで 1 万件の入力を生成し、正規化の有無の両方で検査します。比較の基準は .NET の UTF-8 バイト数、Unicode スカラー列挙、改行での分割です。[入れ子の検査](../tests/Syntamark.Conformance/ContainerTests.cs) は 1 万通りの断片の組み合わせで、各ノードが原文と親の範囲に収まるかを調べます。

これらの検査が対象とするのは、指定した範囲の入力です。任意の入力での停止、メモリ使用量や応答時間の上限を証明するものではありません。[資源制限の仕様](safety.ja.md) も参照してください。

## 失敗の再現

[v4 の検査記録](../eng/formal/v4-mutation.json) には対象コード、テスト、ローカルでの結果を記載しています。隔離したコピーでネスト制限を固定値 200 に変えると、各ランタイムで 6 件が失敗しました。元のファイルを復元すると 52 件すべてが成功しました。

CsCheck が反例を報告したら、一時的なシェルで `CsCheck_Seed` に表示された値を設定します。対象のテストに `-- --filter-method Class.Method` を指定して再現し、実行後は変数を削除してください。不具合を示す入力は回帰テストに残します。

[検証手順](../.agents/skills/verify-markdown-resource-limits/SKILL.md) には検出能力の確かめ方と、マージ後に [Git オブジェクトの一覧](../eng/formal/sync.json) から対象を照合する手順があります。ローカルの結果と CI の結果は別々に記録します。
