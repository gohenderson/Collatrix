# Target profile: table generator in C#

This is the target profile that `spec/generator/SPEC.md` refers to, for this repository. The
engine's own profile is `TARGET.md` and is unchanged. The generator specification is the same for
every target; this file says what is specific to this one.

## Generator

- **Language:** C#, with the settings of `Directory.Build.props` (nullable on, warnings as errors,
  the same `LangVersion`).
- **Target:** `net11.0` only. The generator is a tool run by the maintainers, not a library, so
  it does not multi-target. Override `TargetFrameworks` in its project instead of using
  `$(AllFrameworks)`.
- **Platforms:** Linux and Windows on x64 are required; macOS on arm64 should work.
- **Dependencies:** none beyond the base library and the Collatrix library.
- **Engine:** the Collatrix library in this repository, by project reference. The checks of
  generator SPEC.md section 9 and the simulated host use it. Tables are written with
  `TableWriter.WriteFull`, `WriteDelta` and `Compress`, and compared with
  `CollationTable.IsSameAs`. The model is turned into a table by writing table text and loading
  it with `CollationTable.Load` (generator SPEC.md section 13); no new public API in the library
  is needed for that.

## Projects

| Project | Path | What |
|---|---|---|
| `Collatrix.TableGenerator` | `tools/Collatrix.TableGenerator` | The generator: `generate`, `check`, `compare` (generator SPEC.md section 12) |
| `Collatrix.TableAdapters.Simulated` | `tools/Collatrix.TableAdapters.Simulated` | The simulated host of section 11.1, a console program that answers the protocol with the engine |
| `Collatrix.TableGenerator.Tests` | `tests/Collatrix.TableGenerator.Tests` | The results of section 11.2, run against the simulated host |

The three projects go into `Collatrix.slnx`.

## Hosts

- This profile covers the generator and the simulated host only. Each real host is described
  by its own *host profile*, written from the Host, Adapter, Meaning of settings and Run file
  sections of `spec/generator/TARGET-TEMPLATE.md`, and supplied with that host's adapter. No host
  profile or real adapter is part of this repository.
- An adapter is a separate program, built with whatever its host needs. The generator starts it
  from the command line given in its adapter option, so nothing of a host's is needed to build
  or test this repository.

## Notes

- **Volume.** One configuration is a few million probes. Run four adapter processes by default,
  more if the machine has the cores.
- **Unicode data.** Commit `UnicodeData.txt` and `Blocks.txt` for each Unicode version a host
  profile names under `spec/data/unicode/<version>/`; Unicode 15.1 is needed for the DUCET result.
- **Continuous integration.** The DUCET result of section 11.2 and the hand-made results run in
  the existing workflow on Linux, on `net11.0`. Runs against real hosts are not part of CI; they
  are run by hand, and their output folders are kept as release artefacts, not committed.
