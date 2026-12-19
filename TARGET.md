# Target profile: C# on .NET

This is the target profile that `spec/SPEC.md` refers to: what is specific to one language and
platform. The specification itself is the same for every target. To build the engine for
another language or platform, replace this file and leave the specification as it is.

## Language and targets

- **Language:** C#, with nullable reference types on and warnings treated as errors.
- **Required targets:** the library multi-targets nine frameworks, and all nine are required:
  `net462`, `net472` and `net48` (.NET Framework 4.6.2, 4.7.2 and 4.8), and `net6.0`,
  `net7.0`, `net8.0`, `net9.0`, `net10.0` and `net11.0`. Do not drop one because it is out of
  support, and do not replace any of them with a .NET Standard target: there is no
  `netstandard` build.
- **One source, the same results:** every target is built from the same source and gives the
  same results for the same tables, settings and strings. A target may use a faster API that
  only it has, behind `#if`, as long as that holds. No build needs a package or an API newer
  than its own target.
- **Language version:** set `LangVersion` in the project, the same for every target. Left to
  its default, a .NET Framework target compiles as C# 7.3, which has no nullable reference
  types.
- **Building:** use the .NET 11 SDK, which builds all nine. Away from Windows, the .NET
  Framework targets build against the `Microsoft.NETFramework.ReferenceAssemblies` package,
  which is needed only at build time.
- **Testing each target (SPEC.md section 10, Targets):** the test runner and the benchmark
  multi-target the same nine frameworks, and the test runner is run for each, with the results
  of SPEC.md section 8 reported for each. The six .NET targets each need their own runtime
  installed where the tests run. The three .NET Framework targets are covered below. If a
  target cannot be run where the tests run, say so in the results.
- **End-of-life warning:** the SDK warns that the older .NET targets are out of support
  (NETSDK1138). Set `CheckEolTargetFramework` to `false` rather than dropping a target or the
  warnings-as-errors rule.
- **Dependencies:** none beyond the base library, except the `System.Memory` package for the
  three .NET Framework builds, which brings spans and `ArrayPool<T>` there.
- **Native AOT and ReadyToRun** should need nothing special beyond avoiding reflection.

## Why a managed engine

The engine is written in C# for speed with the language's low-level features, not in C behind
an interop layer: a managed engine avoids per-call interop with the UTF-16 strings the caller
holds, native binaries per platform and a second toolchain, and loses little once allocation is
out of the compare path.

## Strings (SPEC.md section 1)

- **Encoding:** UTF-16. Strings are `ReadOnlySpan<char>`: code units with a length, never
  terminated by `\u0000`. Unpaired surrogates are ordinary code points, as section 1 says.
- Offsets reported by the element iterator (section 9) are indexes of `char`s.

## Interface (SPEC.md section 9)

- Spans in, spans out. `compare` takes two `ReadOnlySpan<char>`; `key` writes into a
  caller-supplied `Span<byte>` and returns the bytes needed, with an allocating overload.
- Load errors are exceptions that carry the message, with the line number where there is one.
  Strings never cause an exception.
- `table_free` has no counterpart if a loaded table holds only managed memory.
- Name things after the specification's terms.

## Notes (SPEC.md section 10)

- **Table representation:** flat arrays such as `uint[]`, or an array of a `struct` CE.
- **No allocation on the compare path:** `stackalloc` or pooled buffers (`ArrayPool<T>`),
  growing only for long strings.
- **Inner loops:** no LINQ, no closures, no interface dispatch; `struct` CEs; `ref` locals;
  `[MethodImpl(MethodImplOptions.AggressiveInlining)]` where it measurably helps.

## Gzip (SPEC.md section 2.4)

These are requirements for this target, not options.

- Read and write with `System.IO.Compression.GZipStream`, which is in the base library of
  every target. The engine contains no hand-written decompressor.
- Make the checksum check of section 2.4 in the loader: after decompressing, compute the CRC-32
  of the text and compare it, and the length modulo 2^32, with the last eight bytes of the
  file. What `GZipStream` checks by itself differs between .NET Framework and current .NET, so
  the engine does not depend on it. The CRC-32 is a few lines and needs no package.
- `GZipStream` can return the readable part of data that was cut short without an error. The
  table's end marker (`@end`, section 2.2) and the check above are what catch that.
- On current runtimes `GZipStream` joins the contents of a second member to the first, and it
  ignores other bytes after a member. With the check above both are load errors here, which
  section 2.4 allows.

## .NET Framework

The `net462`, `net472` and `net48` builds run only on Windows, so run the test runner for them
on a Windows machine or a Windows CI runner. .NET Framework 4.x is installed in place, one
version to a machine: a machine with 4.8 runs all three builds on the 4.8 runtime, which is
enough for this profile. Say in the results which .NET Framework version the three builds ran
on. If no Windows machine is available, say in the results that the .NET Framework builds were
compiled but not run.

## Deliverables

One library, one console test runner, one benchmark, and the table tool of SPEC.md section 2.6
(which also converts to the optional binary form of section 10, if one is defined).
