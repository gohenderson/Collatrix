# Target profile template

A target profile is the one document that says what is specific to a language, a platform and a
host collator. `spec/generator/SPEC.md` is the same for every target. Copy this file to the repository root (in this repository it is `TARGET-GENERATOR.md`), replace
each question with the answer for your target, and change nothing in the specification. A line in
the profile that makes a choice the specification leaves open is a requirement for that target.

## Generator

- **Language and version:** which language the generator is written in, and the compiler or
  runtime versions it must build and run on.
- **Platforms:** the operating systems and architectures that are required.
- **Dependencies:** what may be used beyond the standard library (none, by default).
- **Engine:** which build of a conforming engine the checks of generator SPEC.md section 9 and the
  simulated host of section 11.1 use, and how the generator loads it.
- **Deliverables:** the generator program, the simulated host adapter, the real host adapter, the
  test suite, and anything else this target needs.

## Host

- **Host:** the collator to observe, and the versions of it to run (generator SPEC.md 11.4). Mark which are
  required.
- **Where it runs:** how each host version is installed or selected where the runs take place.
- **Unicode version:** the version of Unicode each host version's data follows, for the default
  repertoire (generator SPEC.md section 4).
- **Identity:** how the adapter obtains the text it reports for `identity` (generator SPEC.md 2.2).

## Adapter

- **Language:** the language the adapter is written in, if it differs from the generator's.
- **Starting it:** the command line the generator runs, per host version.
- **Host calls:** which host operations the adapter calls for `open`, `rel` and `sort`, and
  nothing more (generator SPEC.md 2.1).
- **Strings:** the host's string encoding, how code points are converted, and which code points
  cannot be sent (unpaired surrogates, for example), which are then outside every repertoire.

## Meaning of settings

- **Host tags and settings:** what `host-tag` and `host-settings` in a run file are in the host's
  terms, and how the adapter applies them.
- **Levels:** how levels 1, 2, 3 and 4 map to the host's strengths, and which host settings
  correspond to the engine's shifted setting, if any.
- **Identical level:** what the host's identical level compares, and whether configurations may
  use `verify I` (generator SPEC.md 2.3).
- **Decomposition:** which host setting corresponds to each engine decomposition setting.

## Run file

- The run file (or files) to use for the Tier 2 runs: the configurations, their bases, and any
  `seeds` or `corpus` files.

## Notes

- Anything this platform needs for the notes of generator SPEC.md section 13: process limits, batching,
  how many adapter processes to run.
