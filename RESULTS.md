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

Run on 2026-12-19 and 2026-12-20 on the same kind of machine, with .NET 11.0.0 and the
default of four adapter processes unless stated. Only simulated hosts have been observed; no real host has been run.

### DUCET (generator SPEC.md 11.2)

| | With seeds | Without seeds (informative) |
|---|---|---|
| Contractions tested | 10,999,570 | 10,998,897 |
| Contractions found | 933, of these 8 only from seeds | 927 |
| Disagreements: oracle | 0 of 1,681,408 pairs | 4 of 1,676,819 |
| Disagreements: probes | 0 of 32,308,107 | 4 of 32,301,719 |
| Disagreements: shifted oracle | 0 of 1,681,408 | 4 of 1,676,819 |
| Disagreements: shifted probes | 0 of 1,939,981 | 4 of 1,935,392 |
| `CollationTest_NON_IGNORABLE_SHORT.txt` | 180,158 pairs, 0 out of order | 30 out of order |
| `CollationTest_SHIFTED_SHORT.txt` | 196,497 pairs, 0 out of order | 30 out of order |
| Report | conforming | not conforming |

The run with seeds made 34,248,088 probes in 101 s. Its folder takes 1.1 GB, nearly all of it probe
logs, and the table 4.3 MB. DUCET has 939 contractions; those not found have a part with a canonical
decomposition, and no check or conformance file shows a difference without them. The disagreements without seeds are about Tibetan vowel
signs (0F77, 0F79 and the contractions of 0FB2 and 0FB3).

The run was repeated with two adapter processes instead of four: table, oracles and probe log were the
same byte for byte, and `compare` answered `same`.

Sort keys of the generated table are longer than DUCET's: in the benchmark, 97.7 bytes against 41.4
for ASCII words and 589.1 against 246.1 for paths. DECISIONS.md gives the reason.

### The other results

All 49 tests of `tests/Collatrix.TableGenerator.Tests` pass in 135 s, among them every hand-made
table, the determinism, comparing and protocol results of 11.2, and the DUCET result.

### Random hosts

This goes beyond section 11.2. 300 random tables that mix every feature as no real collation does
were observed: **275 were reproduced, 25 were not, and each of the 25 was reported as not conforming.**
22 of the 25 have variable letters, mostly within expansions and contractions. These are limits of the
probes and of this generator, and a real host that did such things could meet them. The test that runs
by default takes 100 such tables and fails if more than 15 are not reproduced (9 were).
