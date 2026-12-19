# Results

Run on 2026-12-18 on Ubuntu 24.04, x64, two cores. Every target was built from the same source with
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

**The three .NET Framework builds have not been run on .NET Framework.** It runs only on Windows,
and no Windows machine was available. They were compiled for .NET Framework 4.6.2, 4.7.2 and 4.8
against the reference assemblies that come with Mono, and run on Mono, which is another
implementation of the same interfaces. That is a useful check and not the one TARGET.md asks for. The
`framework` job in `.github/workflows/ci.yml` runs them on Windows; that workflow has not run yet.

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
