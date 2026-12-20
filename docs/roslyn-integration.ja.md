# Syntamark 4 を Roslyn アナライザーで使う

[English](roslyn-integration.md) | 日本語

[MarkdownTodoAnalyzer](../samples/Syntamark.Roslyn/MarkdownTodoAnalyzer.cs) は `.md` ファイルの見出しを読み、確認が必要な見出しの原文位置に診断を付けます。アナライザーは `netstandard2.0` を対象とし、アプリと同じ `Syntamark` の公開 API を使います。

## アナライザーに依存 DLL を同梱する

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>12.0</LangVersion>
    <Nullable>enable</Nullable>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Syntamark" Version="[4.0.1]" PrivateAssets="all" />
    <PackageReference Include="Microsoft.CodeAnalysis.Common" Version="[4.14.0]" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

アナライザーを配布する際は、出力先の `Syntamark.dll` をアナライザー本体の隣に置きます。NuGet でアナライザーを配る場合は両方を `analyzers/dotnet/cs` に含めます。`PrivateAssets="all"` だけでは依存 DLL はアナライザーのパッケージに入りません。Roslyn 本体はホストが提供します。

[コンパイラー用の検証プロジェクト](../tests/Syntamark.Roslyn.Integration/CompilerHost/CompilerHost.csproj) は 2 つの DLL を `Analyzer` として指定し、検査する Markdown を `AdditionalFiles` に追加しています。

## 同じスナップショットから位置を求める

`AdditionalText.GetText(token)` が返す `SourceText` を `snapshot` として保持してください。`MarkdownParser.Analyze` に `snapshot.Length` と `index => snapshot[index]` を渡せば、部分テキストも全文を文字列に変換せずに読めます。文字をまとめてコピーする場合は `snapshot.CopyTo` を指定します。

見出しの `RawSpan` を `TextSpan` に変換し、そのスナップショットの `Lines.GetLinePositionSpan` で位置を求めます。Roslyn の行と列は 0 始まりです。編集でファイルが変わったら、新しい入力に対して解析と位置計算をやり直します。

サンプルは CommonMark の解析結果と、文書向けの文法でヘッダーだけを解析した結果を `SMC000` に記録します。`SMC001` は見出しの確認、`SMC002` は読み込み失敗を示します。構文木または見出しが不完全なときは `SMC001` を出しません。

## 入力を必要な範囲だけ読み取る

次の例では `SourceText.CopyTo` と同じ引数を受け取る `string.CopyTo` を使います。出力は `guide` です。アナライザーでは `GetText` が返すスナップショットを使い、解析時にキャンセルトークンを渡してください。

```csharp
using System;
using Syntamark;

const string snapshot = "# Guide\n";
var result = MarkdownParser.Analyze(snapshot.Length, snapshot.CopyTo,
    MarkdownAnalysisParts.Headings, "docs", "guide.md", "v1");
Console.WriteLine(result.Headings?[0].Slug);
```

## パッケージをコンパイラーで検証する

.NET 10 と 11 の SDK と PowerShell 7 を用意し、リポジトリのルートで実行します。

```powershell
dotnet pack src/Syntamark -c Release -o .local/roslyn-feed
pwsh -NoProfile -File tests/Syntamark.Roslyn.Integration/Verify.ps1 -CandidateVersion 4.0.1 -CandidateFeed .local/roslyn-feed
```

スクリプトは候補を専用のキャッシュに復元し、両ランタイムでドライバーと実コンパイラーを実行します。検証用の見出しに対する `SMC001` は SARIF で 4 行 3 列から 15 列の手前までです。ファイルを `# Done` に変更して再ビルドすると、この診断が消えることも確認します。

記録は `.local/roslyn-canary/<TFM>/result.json` と SARIF に残ります。引数を省略するとプロジェクト参照で実行します。IDE 内での実行はこの検査の範囲外です。
