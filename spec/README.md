# Collation engine specification package

The input to an implementation of a generic, table-driven collation engine: the collation rules
come from data tables, and the engine knows no language or locale of its own.

## Contents

| Path | What | Origin |
|---|---|---|
| `SPEC.md` | The functional specification (version 1.0), neutral about language and platform: table format, normalization, element generation, comparison, sort keys, settings, conformance checks, interface, implementation notes | Written for this package |
| `CLAUDE.md` | Project instructions for the implementation repository: sources and working rules, the same for every target | Written for this package |
| `TARGET.md` | The target profile: language, required platforms, string encoding and platform conventions. The one supplied is for C# on .NET; replace it to build for another target | Written for this package |
| `data/unicode/ucd-norm.txt` | Combining classes and decompositions, Unicode 15.1 (the Hangul syllables' lines included, though the engine decomposes those by arithmetic) | Python 3.13 `unicodedata` |
| `data/unicode/ducet-15.1.txt` | `allkeys.txt` for UCA 15.1 with a header and the `@end` line the format requires; Han ranges from `PropList.txt` | Unicode |
| `data/unicode/CollationTest_*_SHORT.txt` | UCA 15.1 conformance tests | Unicode |

Licences: the Unicode files are under the Unicode licence, which is compatible with MPL 2.0.
The specification is MPL 2.0.

## How to use it

1. Create a new, empty repository with an MPL 2.0 `LICENSE` file. Copy this folder into it as
   `spec/`, and `CLAUDE.md` and `TARGET.md` to the root. The implementing environment must be
   able to reach `www.unicode.org` and `www.rfc-editor.org`, which `CLAUDE.md` names as sources.
   To build for another language or platform, write a different `TARGET.md` (the supplied one
   shows what a profile covers) and change nothing else.
2. Implement `spec/SPEC.md` there, in a project that has no other repository attached and has
   never had any collator's source code in its context.
3. Done means: the two UCA conformance files pass (SPEC.md 8.1) and unit tests on hand-made
   tables cover every rule (8.2).
4. Keep `PROVENANCE.md` and `DECISIONS.md` with the result.

## Not covered

- Building a table from rule text at run time; a rule compiler that emits this format would be
  a separate specification.
- Choosing a table for a language tag; the caller does that.
