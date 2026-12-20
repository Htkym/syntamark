# Upgrade from Syntamark 2.x to 4.0.0

English | [日本語](migration-v2.ja.md)

Start with the [v4 migration checklist](migration-v4.md). Replace the old package pair with `Syntamark` 4.0.0, select a grammar explicitly and rebuild stored indexes.

Distinguish standalone YAML from a Markdown header. Choose `MarkdownProfile.Documentation` for documents with front matter. Positions in `FrontMatter.YamlSyntax` already refer to the original document. Remove any extra body offset.

[Native YAML](native-yaml.md) · [Profiles](profile-design.en.md) · [Archived 2.x instructions](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/migration-v2.md)
