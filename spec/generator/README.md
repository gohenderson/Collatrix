# Table generator specification

The specification of the table generator: a program that observes how an existing collator
orders strings and writes tables for this repository's engine, with weights of its own, stamped
with the version of the collator it observed. It builds on the engine specification in
`spec/SPEC.md` and changes nothing in it.

## Contents

| Path | What |
|---|---|
| `SPEC.md` | The functional specification (version 1.0), neutral about language, platform and host: the adapter protocol, the run file, how the model is built from observed orderings, weight assignment, tables and deltas, the oracle, checks, manifest and version comparison, tests |
| `TARGET-TEMPLATE.md` | What a generator target profile must state. This repository's profile is `TARGET-GENERATOR.md` at the root |

The generator uses the engine's data in `spec/data/unicode/`. It also needs `UnicodeData.txt`
and `Blocks.txt` from unicode.org for each Unicode version a host follows (SPEC.md section 4);
commit them under `spec/data/unicode/<version>/` with their origin in `PROVENANCE.md`. The
Unicode 15.1 files, needed for the DUCET result, are supplied in `spec/data/unicode/15.1/`.

## Done means

- The DUCET result of SPEC.md section 11.2: a table generated from the simulated host loaded
  with `spec/data/unicode/ducet-15.1.txt` passes both UCA conformance files completely, as the
  engine's own table does.
- The other results of section 11.2 on hand-made tables.
- That is all for this repository. Runs against a real host (section 11.4) are made with that
  host's profile and adapter, outside this repository, and are not part of its definition of done.

## Not covered

- Reading a collator's rule text or data: the generator only observes orderings, by design.
- Packaging and publishing table sets; SPEC.md section 10 says which host versions a set may
  cover, not how it is shipped.
