# Instructions for this repository

This repository implements the engine specified in `spec/SPEC.md`, for the language and
platforms named in `TARGET.md` (the specification's target profile), from that
specification and the data in `spec/data/` alone. It also implements the table generator
specified in `spec/generator/SPEC.md`, for the target named in `TARGET-GENERATOR.md` and the host profile supplied with each adapter; the rules
for it are in the section "Table generator" below and add to the ones before it. The point of the exercise is that nothing here
is derived from any existing collator's source code, so these rules are the ones that matter most:

## Sources

- Read `spec/SPEC.md` and the files it names. Read UTS #10 and UAX #15 from
  unicode.org, and RFC 1952 (gzip) from rfc-editor.org. You may read ICU's user guide as documentation (ICU is under the Unicode licence,
  which is compatible with this repository's MPL 2.0).
- Do not read, fetch, search for, quote or ask about the source code of any existing
  collation library, in any language, or of any port, translation or decompilation of one.
  That includes code shown in search results, blog posts, answers on forums, and AI-generated
  summaries of such code. If one appears in front of you, close it, do not use it, and write
  the event down in `PROVENANCE.md`.
- Do not add any other repository to this session.
- Write the engine from the specification. Where the specification is unclear, decide from the
  test data, and record the decision and the data that settled it in `DECISIONS.md`. Do not fill
  gaps by looking at how some other implementation did it.
- Every external document you consult goes into `PROVENANCE.md` with its URL and the date.
  Create `PROVENANCE.md` and `DECISIONS.md` in the first commit.

## Engineering

- `TARGET.md` names the language, the required targets, the string encoding and the platform's
  conventions. Follow it; where it and `spec/SPEC.md` seem to disagree about behaviour, the
  specification wins, and the disagreement goes into `DECISIONS.md`.
- The deliverables are the ones `TARGET.md` lists. Nothing allocates on the compare path for
  ordinary strings; strings are code units with a length, never terminated by a zero unit;
  tables are immutable after load.
- The conformance targets in `spec/SPEC.md` section 8 are the definition of done. The two UCA
  conformance files are in this repository and must pass completely. Write unit tests from the
  rules of sections 4 to 6 (hand-made tables, every
  directive) so that each rule is exercised.
- A reviewer who has not read this repository will compare the finished code against existing
  collators' for structure, names and comments. Write it in your own shape: name things after the
  specification's terms, not after any API you may know.
- Commit messages: a short summary line in sentence case, then a body explaining why.

## Table generator

The generator writes tables derived only from how a host collator orders strings. Nothing in it,
and nothing in the tables it writes, comes from any collator's source code or rule data.

- Read `spec/generator/SPEC.md`, `TARGET-GENERATOR.md` and the files they name. Fetch
  `UnicodeData.txt` and `Blocks.txt` from unicode.org for Unicode 15.1, and for the version
  each host profile names.
- For an adapter only: read the host's public documentation of the operations the adapter calls
  (creating a collator for a configuration, setting its strength and decomposition, comparing
  two strings) and of the settings it passes. Nothing else of the host's.
- The rule on source code above covers every host: do not read the source code of the collator
  an adapter observes, or of its runtime's collation classes.
- Do not read, print, export, save or ask about a host's rule text, tailoring strings, data files
  or internal tables, through any interface. An adapter calls only the operations
  its host profile lists, and its protocol carries orderings and nothing else
  (`spec/generator/SPEC.md` section 2). No reflection, no element iterators, no rule getters, no
  key bytes leaving the adapter.
- Keep adapters small: they turn protocol requests into host calls and answers back, with no
  logic of their own. Everything else is in the generator.
- Where the generator specification is unclear, decide from the simulated host's results, and
  record the decision in `DECISIONS.md` as for the engine.
- The results of `spec/generator/SPEC.md` section 11 are the generator's definition of done.
  Build the simulated host first, and make the DUCET result pass before any real host is run.
- The generator's output is deterministic: no time, path, thread count or random number in a
  table or an oracle, and no dependence on hash order or thread timing.
- Name things after the generator specification's terms, as for the engine.
