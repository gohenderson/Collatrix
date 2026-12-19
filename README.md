# Collatrix

A table-driven collation engine in C#. It compares strings and makes sort keys by rules that come
entirely from data tables; the engine itself knows no language or locale. It implements
[`spec/SPEC.md`](spec/SPEC.md) for the targets in [`TARGET.md`](TARGET.md): .NET Framework 4.6.2,
4.7.2 and 4.8, and .NET 6 to 11.

```csharp
using Collatrix;

var table = CollationTable.Load("spec/data/unicode/ducet-15.1.txt");
var bound = table.Bind();                       // strength 3, canonical decomposition

bound.Compare("cote", "côte");                  // -1
byte[] key = bound.Key("côte".AsSpan());        // keys order byte by byte as Compare does

var shifted = table.Bind(new CollationSettings
{
    Shifted = true,
    Strength = Strength.Quaternary,
});

// A delta table is loaded over the table it changes.
var tailored = CollationTable.Load("tailoring.txt", table);

// Elements, with the code units each one came from.
using var iterator = bound.IterateElements("côte".AsSpan());
while (iterator.MoveNext())
{
    Console.WriteLine($"{iterator.Start}..{iterator.End} {iterator.Current}");
}
```

A loaded table and a bound table never change, so one of each can serve every thread.

## Contents

| Path | What |
|---|---|
| `src/Collatrix` | The library |
| `tools/Collatrix.TableTool` | `strip`, `diff` and `apply` for table files (SPEC.md section 2.6) |
| `tests/Collatrix.Tests` | The test runner, with a second, plain implementation to check the engine against |
| `bench/Collatrix.Benchmark` | The benchmark |
| `spec` | The specification and its data |
| `RESULTS.md` | What was run, where, and what came out |
| `DECISIONS.md` | Choices made where the specification leaves one |
| `PROVENANCE.md` | Every outside source consulted |

## Building and testing

The .NET 11 SDK builds every target.

```
dotnet build Collatrix.slnx -c Release
dotnet run --project tests/Collatrix.Tests -c Release -f net11.0
dotnet run --project bench/Collatrix.Benchmark -c Release -f net11.0
dotnet run --project tools/Collatrix.TableTool -c Release -f net11.0 -- diff BASE FULL OUT --gzip
```

Running a target's tests needs that target's runtime; the .NET Framework ones need Windows.

## Licence

Mozilla Public License 2.0. The Unicode data files in `spec/data/unicode` are under the Unicode licence.
