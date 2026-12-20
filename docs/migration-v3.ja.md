# Syntamark 3.x から 4.0.0 に移行する

[English](migration-v3.md) | 日本語

[v4 の移行手順](migration-v4.ja.md) に沿って、パッケージ参照を `Syntamark` 4.0.0 にまとめます。文法を選んでから保存済みの索引を作り直してください。

コンパイラー用に取り込んでいたソースとビルド設定を外します。アナライザーやソースジェネレーターに `netstandard2.0` の DLL を同梱し、実際のコンパイラーで診断位置を照合してください。

[Roslyn との連携](roslyn-integration.ja.md) · [公開 API](public-features.ja.md) · [3.x 当時の手順](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/migration-v3.ja.md)
