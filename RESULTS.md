# Results

The engine was run on 2026-12-18 on Ubuntu 24.04, x64, two cores. Every target was built from the same source with
the .NET 11 SDK, with warnings as errors and none reported.

## Tests

The conformance columns give ordered pairs / pairs out of order / pairs where keys and `compare`
disagree; SPEC.md 8.1 requires 180,158 and 196,497 pairs, all in order. "Model" is the number of
comparisons on random tables that agree with the test project's second implementation, each checked
by `compare` both ways round and by key. "Early" is the smallest ratio measured of the four in
section 8.2, where 100 is required.

| Target | Ran on | Non-ignorable | Shifted | Model | Early | Tests passed / failed |
|---|---|---|---|---|---|---|
| `net462` | Mono 6.12.0.199 (see below) | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 115,200 | 86,345 | 74 / 0 |
| `net472` | Mono 6.12.0.199 (see below) | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 115,200 | 78,524 | 74 / 0 |
| `net48` | Mono 6.12.0.199 (see below) | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 115,200 | 77,952 | 74 / 0 |
| `net6.0` | .NET 6.0.36 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 153,403 | 74 / 0 |
| `net7.0` | .NET 7.0.20 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 120,887 | 74 / 0 |
| `net8.0` | .NET 8.0.34 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 133,197 | 74 / 0 |
| `net9.0` | .NET 9.0.23 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 157,145 | 74 / 0 |
| `net10.0` | .NET 10.0.15 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 203,965 | 74 / 0 |
| `net11.0` | .NET 11.0.0 | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 197,454 | 74 / 0 |

The Mono rows are from builds compiled against the reference assemblies that come with Mono. Mono is
another implementation of the same interfaces, so the .NET Framework builds were then run on .NET
Framework itself, 4.8.9366.0 on Windows Server 2025, by the `framework` job of the GitHub workflow
(run 50433668753, 2026-12-19, commit 4781598):

| Target | Non-ignorable | Shifted | Model | Early | Tests passed / failed |
|---|---|---|---|---|---|
| `net462` | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 63,644 | 74 / 0 |
| `net472` | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 87,055 | 74 / 0 |
| `net48` | 180,158 / 0 / 0 | 196,497 / 0 / 0 | 432,000 | 63,239 | 74 / 0 |

That machine has .NET Framework 4.8 only, so the `net462` and `net472` builds ran on 4.8 as well.

A longer run of the random tables on .NET 11, with 16,000 tables, also agreed on all 2,304,000
comparisons.

To see whether the tests can fail, 23 faults were put into copies of the engine one at a time, most
of them in the fast paths. The first version of the tests caught 19. Tests were added for the other
four, and each of those is now caught too.

## Benchmark

```
.NET 11.0.0, Ubuntu 24.04.5 LTS X64
DUCET loaded in 96 ms, first time

Corpus                                  compares/s     keys/s   key bytes
random ASCII words                         159.48 M   10.54 M         41.4
random ASCII words, shifted                126.44 M    9.30 M         57.3
random French-like words                    34.68 M    5.69 M         45.3
random Greek words                         111.43 M   11.19 M         41.4
random Han words                            11.52 M    2.93 M         56.3
random Hangul words                         14.81 M    2.66 M         78.8
sorted paths, neighbours                    46.27 M    2.37 M        246.1
sorted paths, neighbours, shifted           27.60 M    1.62 M        309.0
words against copies, last letter changed   26.98 M    2.33 M        246.1

Two long strings that differ at the end     ns per code point of each
the same units up to there                      0.06
ASCII, lower against upper case                 5.56
ASCII with spaces, lower against upper          4.82
the same, shifted                              13.73
French, lower against upper                    20.81
Greek, lower against upper                      5.50
Hangul, syllables against jamo                 38.77
marks, two orders of the same                  25.80

Deciding early (section 8.2)                          (a)          (b)      ratio
decomposition Canonical                            6.8 ns      1116 us     164446
decomposition None                                 6.6 ns      1140 us     171757
decomposition Canonical, with marks                6.8 ns     20065 us    2963725
decomposition None, with marks                     6.6 ns     18081 us    2720431
```

## Table generator

Version 1.5 of the generator specification, run on 2026-12-22 on the same kind of machine, with .NET
11.0.0 and the default of four adapter processes unless stated. Only simulated hosts have been observed;
no real host has been run.

### DUCET (generator SPEC.md 11.2)

| | With seeds | Without seeds (informative) |
|---|---|---|
| Contractions tested | 10,999,570 | 10,998,897 |
| Contractions found | 933, of these 8 only from seeds | 927 |
| Disagreements: oracle | 0 of 1,681,408 pairs | 4 of 1,676,819 |
| Disagreements: probes | 0 of 21,207,758 | 4 of 21,202,310 |
| Disagreements: shifted oracle | 0 of 1,681,408 | 4 of 1,676,819 |
| Disagreements: shifted probes | 0 of 1,939,981 | 4 of 1,935,392 |
| `CollationTest_NON_IGNORABLE_SHORT.txt` | 180,158 pairs, 0 out of order | 30 out of order |
| `CollationTest_SHIFTED_SHORT.txt` | 196,497 pairs, 0 out of order | 30 out of order |
| Report | conforming | not conforming |

The run with seeds made 23,147,739 probes in 95 s. Its folder takes 770 MB, nearly all of it probe logs.
DUCET has 939 contractions; those not found have a part with a canonical decomposition, and no check or
conformance file shows a difference without them. The disagreements without seeds are about Tibetan vowel
signs (0F77, 0F79 and the contractions of 0FB2 and 0FB3).

The size of the table by version:

| | 1.1 | 1.2 | 1.3 | 1.4 | 1.5 |
|---|---|---|---|---|---|
| Primaries | 32 bits | 28,103 in 16 bits | 16,155 in 16 bits | 17,997 in 16 bits | 16,851 in 16 bits |
| Weights of level 2 / level 3 | | 261 / 16, in 16 bits | 261 / 16, in 16 bits | 261 / 16, in 16 bits | 261 / 16, in 16 bits |
| Code points in implicit ranges | 0 | 100,426 | 112,355 | 110,518 | 111,684, in 43 parts and 62 lines |
| Table | 4.3 MB | 1.0 MB | 715 KB | 760 KB | 733 KB |
| Key bytes, the benchmark's ASCII words (41.4 with the supplied table) | 97.7 | 41.4 | 41.4 | 41.4 | 41.4 |
| Key bytes, the benchmark's Han words (56.3 with the supplied table) | | 41.4 | 56.3 | 56.3 | 56.3 |
| Key bytes, the benchmark's paths (246.1 with the supplied table) | 589.1 | 246.1 | 246.1 | 246.1 | 246.1 |

Keys are as long as the supplied table's in every corpus of the benchmark, where 11.2 allows 10% more. All
97,668 unified ideographs are in implicit ranges. 1.4 kept runs in one block, which left Extension D
(222 code points) too small for a part; by 1.5 a part that fills its block is implicit at any size,
which brings in Extension D and 944 code points of other small blocks.

The run was repeated with two adapter processes instead of four: table, oracles and probe log were the
same byte for byte.

Beyond section 11.2, the generated table and the supplied one were compared at each strength on 18 million
pairs of random strings that the generator had not probed, plain and shifted. No pair differed.

### DUCET, uppercase first (11.2)

The host is DUCET with every tertiary 0008 made 0001. The generated table is conforming, with primaries in
16 bits, the same implicit ranges as plain DUCET. Its keys are as long as those of the
host's own table in every corpus of the benchmark (41.4 bytes for ASCII words). Under 1.3 the same host
gave 32-bit primaries, no implicit ranges and 58.3 bytes.

### The other results

All 61 tests of `tests/Collatrix.TableGenerator.Tests` pass in 253 s, among them every hand-made
table, the determinism, comparing and protocol results of 11.2, and both DUCET results.

### Random hosts

This goes beyond section 11.2. 300 random tables that mix every feature as no real collation does
were observed: **275 were reproduced, 25 were not, and each of the 25 was reported as not conforming.**
22 of the 25 have variable letters, mostly within expansions and contractions. These are limits of the
probes and of this generator, and a real host that did such things could meet them. The test that runs
by default takes 100 such tables and fails if more than 15 are not reproduced (9 were).
