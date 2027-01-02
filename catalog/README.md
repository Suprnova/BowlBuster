# BowlBuster Catalog

This directory holds the YAML files BowlBuster reads to classify and describe the effects of Bowl Storage writes: the rules, hypotheses, vocabulary, and types that say what the game does when the write lands on a given spot in memory.

## Files

- [`vocabulary.yaml`](vocabulary.yaml): the names of costumes, levels, worlds and task slots, and the effect kinds and unknown reasons a rule's outcome can name. The file's opening comment is the guide to adding or changing a name: its shape, the naming conventions and the rules a name must meet.
- [`types.yaml`](types.yaml): the fields that split a type into subtypes, so a rule can be written for one subtype alone. Its opening comment says how a subtype is written.
- [`rules/`](rules): what a write does to each field, one file per type in a folder per region of memory.
- [`unknowns.yaml`](unknowns.yaml): what no rule explains yet, from every chain BowlBuster has simulated. Each entry is something to trace. It is generated, so don't edit it by hand.
- [`schema/`](schema): the JSON Schema of each kind of catalog file, generated from the shapes BowlBuster reads.

`dotnet test` reads every file and reports every problem it finds.

## Editor completion

Each catalog file names its schema in a comment, which editors using the YAML language server (such as VS Code with Red Hat's YAML extension) read to complete keys and closed values and to flag an unknown key as you type:

```yaml
# yaml-language-server: $schema=schema/vocabulary.schema.json
```

A rule file names `rules.schema.json` and a hypothesis `hypothesis.schema.json`, by a path relative to the file (`../../schema/rules.schema.json` for `rules/live/CNTR.yaml`). The schema helps you write a file; BowlBuster's own checks decide whether it is valid. The schemas are generated, so don't edit them by hand: a test fails when they fall out of date, and says how to regenerate them.

## License

Everything in this directory is licensed under [CC0 1.0 Universal](../LICENSES/CC0-1.0.txt), which dedicates it to the public domain. This differs from the rest of BowlBuster, which is under the [MIT License](../LICENSE).
