# Upgrade from Syntamark 3.x to 4.0.1

English | [日本語](migration-v3.ja.md)

Start with the [v4 migration checklist](migration-v4.md). Replace the old package pair with `Syntamark` 4.0.1, select a grammar explicitly and rebuild stored indexes.

Remove the source inclusion settings from compiler projects. Ship the `netstandard2.0` assembly alongside your analyzer or source generator and verify diagnostics in a real compiler build.

[Roslyn integration](roslyn-integration.md) · [Public API](public-features.md) · [Archived 3.x instructions](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/migration-v3.md)
