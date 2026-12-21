# Provenance

Every document from outside this repository that was consulted, and what the code was made from.

## Documents

| Date | Document | Used for |
|---|---|---|
| 2026-12-18 | UTS #10 revision 49 (UCA 15.1), <https://www.unicode.org/reports/tr10/tr10-49.html> | Steps S2.1.1 to S2.1.3, blocking, shifted weighting, implicit weights. Read through a tool that answers questions about a page, not as the full text. |
| 2026-12-18 | RFC 1952, <https://www.rfc-editor.org/rfc/rfc1952> | Member layout, trailer, the CRC-32 polynomial. Read the same way. |

UAX #15 (<https://www.unicode.org/reports/tr15/>) could not be fetched. Normalization is written
from SPEC.md section 3, which states the algorithm, and from `spec/data/unicode/ucd-norm.txt`.
ICU's user guide was not consulted.

For the table generator:

| Date | Document | Used for |
|---|---|---|
| 2026-12-19 | `UnicodeData.txt` and `Blocks.txt`, Unicode 15.1.0 | The repertoire and blocks. They were supplied with the specification in `spec/data/unicode/15.1/`; `ORIGIN.md` there names their source and SHA-256 sums, which the files match. They have not been compared with unicode.org, which could not be reached. |

No documentation of any host was read: the only host run so far is the simulated one.

## Existing collators

No source code of any collation library was searched for, opened or shown during this work, and no
other repository was added to the session. This holds for the engine and for the table generator.

The code was written by Claude, an AI model made by Anthropic. A model's training data is broad and
cannot be listed, so this file can say what was consulted while writing and not what the model had
met before. The comparison with existing collators that `CLAUDE.md` plans is still worth doing.

## Build tools

The .NET 11 SDK, the .NET 6 to 11 runtimes and Mono 6.12 came from conda-forge. The packages
`System.Memory` 4.5.5 and `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3 could not be fetched
from nuget.org there, so local packages of the same names were made from the assemblies that ship
with the .NET SDK and with Mono. None of this is in the repository.
