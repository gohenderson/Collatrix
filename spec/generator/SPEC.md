# Collation table generator: functional specification

Version 1.5, 2026-12-22. This document is the behavioural specification for a *table generator*:
a program that observes how an existing collator orders strings and writes tables that the
table-driven collation engine loads. The engine and its table format are specified in
`spec/SPEC.md` (the *engine specification*, version 1.0, cited below as ENGINE with its section
numbers). This document does not restate the table format; where it says "table", it means a
table file as ENGINE section 2 defines it.

This document does not say which programming language, runtime or operating system the
generator is written for, nor which collator it observes. Those come from a *target profile*: a
short separate document, handed over with this one, that names the language and platforms of
the generator, the collator to observe and the versions of it to run, how that collator is
reached, and what its settings mean. In this repository the profile is `TARGET-GENERATOR.md`
at the root. One generator is built for one profile. Two generators built for different profiles, observing
collators that order every string the same way, write the same tables byte for byte, apart from
the `@source` line (section 7.2).

Where this document allows a choice of means, a profile may make the choice for its target. A
profile never changes what a table, an oracle file or a report means.

## 0. Scope, sources and ground rules

**What the generator does.** Given a *run file* (section 3) naming one or more *configurations*
of a *host collator*, it:

1. reaches the host only through an *adapter* (section 2), which answers questions about the
   order of strings and nothing else;
2. for each configuration, builds a *model* of the host's ordering from those answers
   (section 5) and assigns weights of its own to it (section 6);
3. writes the model as a table, and, for a configuration that names a base, also as a delta
   table over the base's table (section 7);
4. writes an *oracle*: strings in the order the host gives them, with the level at which each
   differs from the one before (section 8);
5. loads each table into an engine that conforms to ENGINE, checks it against the oracle and
   against every answer the host gave, and writes a report (section 9);
6. stamps everything with the identity of the host it ran against, and writes a manifest that
   lets two runs against different host versions be compared (section 10).

**Observation only.** The generator learns about the host from the order it gives strings, and
from nothing else. A table it writes contains the generator's own weights, chosen by the
generator to reproduce that order; no weight, key byte, rule text, tailoring string or internal
table of the host reaches the output, or the generator at all. This is enforced by the shape of
the adapter protocol (section 2), which can carry orderings and nothing else, and it is the rule
of this specification that matters most. An adapter that exposes anything more does not conform,
even if the generator ignores it.

**Conformance targets.** Tier 1 is required. Tier 2 is what the generator is for.

* **Tier 1: simulated hosts.** The generator's test suite includes a *simulated host*: an
  adapter that answers the protocol of section 2 by loading a table into a conforming engine
  (section 11.1). Run against the simulated host loaded with `spec/data/unicode/ducet-15.1.txt`,
  the generator must write a table that passes the UCA conformance checks of ENGINE 8.1. Run
  against simulated hosts loaded with hand-made tables, it must recover their structure
  (section 11.2).
* **Tier 2: real hosts.** Run against the host the target profile names, for each version and
  configuration the profile lists, the generator writes tables, oracles and a report; a table is
  *conforming* when its report shows no disagreement (section 9).

**Sources you may use.** Only these:

* This document, `spec/SPEC.md` and the data files in `spec/data/`.
* UTS #10, Unicode Collation Algorithm (<https://www.unicode.org/reports/tr10/>), and UAX #15,
  Unicode Normalization Forms (<https://www.unicode.org/reports/tr15/>).
* Unicode Character Database files from <https://www.unicode.org/Public/>: `UnicodeData.txt`
  and `Blocks.txt` for the Unicode version the profile names (section 4).
* RFC 1952 (gzip) (<https://www.rfc-editor.org/rfc/rfc1952>), if the generator writes
  compressed tables itself.
* The host's public documentation of the operations the adapter calls and of the settings it
  passes: how to create a collator for a configuration, how to set its strength and
  decomposition, how to compare two strings. Not documentation of the host's rule syntax, and not
  any rule text or data the host ships.

**Sources you must not use.** The source code of any existing collation library, in any language,
in any form, the host's included: not the originals, ports, translations or decompiled code, and
not excerpts or AI-generated summaries of them. The host's rule text, tailoring strings, data
files and internal tables, through any interface or file, the adapter's included. If such
material appears in front of you, close it, do not use it, and note the event in `PROVENANCE.md`.

**Record what you read.** Keep a log of every external document consulted, with its URL and
date, in `PROVENANCE.md` in the implementation repository.

## 1. Terms

* **Host:** the existing collator being observed, as the target profile names it. One *host
  version* is one release of it, identified by the text the adapter reports (section 2.3).
* **Configuration:** one way of creating a host collator (a language tag and settings, in the
  host's own terms), together with the engine settings that are to reproduce it. Section 3.
* **Probe:** one question to the host through the adapter, and its answer.
* **Relation:** the answer to "how does `a` compare with `b`": `=` when the host finds them equal
  at every level the configuration verifies, otherwise `<k` or `>k`, where `k` is the first level
  at which they differ: `1`, `2`, `3`, `4` (quaternary, only under shifted settings) or `I`
  (identical). `a ≡k b` means the relation is `=` or differs only at a level above `k`; `a <k b`
  means the relation is `<j` with `j ≤ k`.
* **Single:** a string of one code point. **Representative:** of a set of strings, the one whose
  code point sequence is least (code point by code point, shorter first).
* **Primary class:** a maximal set of singles that the host finds equal at level 1, in the sort of
  section 5.3. **Atom:** a primary class that has a primary of its own (section 5.4).
* **Weight variable:** a weight the model needs at one level, before section 6 gives it a value.
  **Order fact:** a probe result read as `u < v`, `u = v` or `u > v` between two weight variables
  of one level.
* **Model:** for each mapped string, a list of CEs whose weights are weight variables, plus the
  table directives of section 5.
* **Run:** one execution of the generator against one host version, writing one *output folder*.

## 2. The host adapter

### 2.1 Role

The adapter is a separate program, the only code that touches the host. It is small and has no
logic of its own beyond turning the requests below into calls on the host and the answers back
into lines: it does not cache, normalize, reorder or second-guess. The target profile names the
language it is written in, which may differ from the generator's, and how the generator starts
it. The generator talks to it over its standard input and output. More than one adapter process
may run at once (section 12).

### 2.2 Protocol

Requests and responses are lines of UTF-8 text ending in a line feed. A request is answered by
exactly one response, in the order the requests were sent; the generator may send many requests
before reading the answers. A response is `ok` followed by its fields, or `error` followed by a
message.

A *string* on a line is written as code points in hex (either case accepted, upper case
written), separated by single spaces; the empty string is written as `-`. The adapter passes each
string to the host with its length, never as zero-terminated text, so that every code point it
can send, U+0000 included, reaches the host as written. Two strings in one
request are separated by ` ; `.

| Request | Response | Meaning |
|---|---|---|
| `hello 1` | `ok 1` | Protocol version. Any other version: `error`. |
| `identity` | `ok TEXT` | The host's identity: product, vendor and version, as the host itself reports them where it can. One line, no `#`. |
| `open TAG ; SETTINGS` | `ok` | Create the collator for a configuration. `TAG` and `SETTINGS` are opaque text from the run file (section 3), meaningful only to the adapter and the profile. Replaces any collator already open. |
| `rel LEVELS A ; B` | `ok R` | The relation of `A` to `B` (section 1). `LEVELS` is the highest level to examine: `3`, `4` or `I`. |
| `sort LEVELS N` | `ok` | Followed by `N` request lines, each one string. Then `N` response lines follow the `ok`, each `INDEX R`: the strings' indexes (from 0, in input order) in ascending host order, with `R` the relation of that string to the one on the line before (`*` on the first line). |
| `quit` | `ok` | The adapter exits. |

Nothing else is in the protocol, and an adapter answers any other request with `error`. In
particular no request returns a weight, a key, an element, a rule or any other data of the host.
The adapter may use the host's sort keys internally to answer `sort` faster; they never leave
the adapter.

`rel` is computed by comparing at level 1, then, while equal, at the next level up to `LEVELS`.
What "level 1", "level 2" and so on mean on the host, and how its identical level is ordered,
are named in the profile (section 2.3); a configuration that is not to verify a level never
asks for it. Strings the host finds equal at every level asked for are `=`, and `sort` puts such
strings next to each other in any order: the generator orders each run of `=` strings by code
points itself.

### 2.3 What the profile says about the host

The target profile states, for the host:

* how a level of this specification maps to the host's strengths, and whether the host has a
  quaternary level under its shifted settings;
* what the host's identical level compares (the engine compares NFD code points, ENGINE 5.1),
  so that a configuration verifies `I` only where the two agree;
* the string encoding the host takes, how the adapter turns code points into it, and what
  happens to code points it cannot carry (an unpaired surrogate, say). Code points that cannot be
  sent are outside every repertoire (section 4);
* which Unicode version the host's data follows, for section 4.

### 2.4 Errors and determinism

An `error` response to `open` ends that configuration, with the message in the report. An
`error` to `rel` or `sort` is retried once, and then ends the configuration. The adapter must
answer the same request the same way every time within one run; the generator checks a sample of
repeated probes (section 9.2) and reports any that differ.

## 3. The run file

A UTF-8 text file. `#` starts a comment, blank lines are ignored, and the rest is blocks:

```
config ID
  host-tag TEXT
  host-settings TEXT
  host-settings-shifted TEXT
  engine-decomposition none | canonical | full
  verify 3 | I
  base ID
  repertoire PATH
  seeds PATH
  corpus PATH
  anchors HEX HEX
  primary-width 16 | 32
  ignorable HEX
end
```

* `ID` names the configuration in file names: letters, digits, `-` and `_`. Each `ID` appears
  once in a run file.
* `host-tag` and `host-settings` (required) are passed to `open` as they are. They are the
  host's terms for a language and settings, defined by the profile.
* `host-settings-shifted` (optional) names host settings that correspond to the engine's
  shifted setting on (ENGINE 5.1.2) at strength 4. With it, the generator marks variable CEs
  (section 5.9) and verifies the shifted settings too.
* `engine-decomposition` (required) is the engine's decomposition setting that is to reproduce
  the host's (ENGINE 3). The table is written for that setting.
* `verify` (default `3`): the highest level the oracle records and the checks compare: `3`, or
  `I` where the profile says the host's identical level agrees with the engine's.
* `base` (optional) names another configuration of the same run, which must come before this
  one. Weights are then assigned relative to the base's (section 6.3), and a delta over the base's
  table is written as well as the full table (section 7.3).
* `repertoire` (default: the generator's default repertoire, section 4) names a file of code
  points and ranges `A..B`, in hex, any number per line.
* `seeds` (optional): a file of candidate contractions, one per line as hex code points. Section
  5.7.
* `corpus` (optional): a file of extra strings for the oracle, one per line, as text in UTF-8.
  Section 8.
* `anchors` (default `0061 0062`): two code points used as plain base letters in probes
  (section 5.2). They must be in the repertoire, have a primary of their own and take part in no
  contraction; the generator checks this and reports a configuration whose anchors fail.
* `primary-width` (default: section 6.2) forces the width of the table's primaries. A
  configuration with a `base` always has its base's width, and may not set it.
* `ignorable` (default: section 5.7) names the completely ignorable code point the contraction
  test puts between parts. It must be completely ignorable (5.2) and of combining class 0.

An unknown key, a missing required key, a repeated key, a `base` that is not an earlier `ID`, or a
file that cannot be read is an error before any probe is made.

## 4. The repertoire

The *repertoire* of a configuration is the set of code points the generator probes, maps
explicitly in the table and puts in the oracle. The default repertoire is every code point that
`UnicodeData.txt` of the host's Unicode version (section 2.3) lists as assigned (its ranges
included), except: surrogates D800..DFFF, private-use code points, noncharacters, and any code
point the adapter cannot send (section 2.3). The generator reads `UnicodeData.txt` and
`Blocks.txt` from a folder named in its options; it does not fetch them itself.

Code points outside the repertoire are covered by the table's unmapped rule (section 5.11) and
checked by sample.

## 5. Building the model

### 5.0 Principle and order

The generator's task is a table that, loaded into the engine with the configuration's engine
settings, orders strings as the host does. Sections 5.1 to 5.11 give the steps and the probes
each one requires. The *required outcome* is the check of section 9; the steps say how to reach
it. Where a step leaves a choice, the implementer makes it, and records it with the data that
settled it in `DECISIONS.md`. A step may add probes beyond those named; it may not leave out a
named one.

The steps run in the order given, each using the results of the ones before. All of them use
`rel` and `sort` through the adapter opened with the configuration's `host-settings`, except
5.9, which also uses `host-settings-shifted`.

### 5.1 Decomposition check

For each code point `c` of the repertoire that has a canonical decomposition in
`spec/data/unicode/ucd-norm.txt`, probe `rel(c, NFD(c))`; with `engine-decomposition full`,
do the same for compatibility decompositions with `NFKD(c)`.

* With `canonical` or `full`, the engine never looks `c` up (ENGINE 2.1), so `c` needs no mapping
  if the relation is `=` (or `<I`/`>I` only). A different relation means the host does not treat
  `c` and its decomposition alike, which no table can reproduce under that setting: the report
  lists every such `c`, and the configuration should use `engine-decomposition none`.
* With `none`, every code point is mapped, and these probes serve only as candidate explanations
  in 5.6.

The code points that need no mapping are left out of every later step except the oracle.

### 5.2 Ignorable code points

Let `z1` and `z2` be the two anchors. For each code point `c` of the repertoire, probe
`rel(z1, z1 c)`, `rel(z1, c z1)`, `rel(z2, z2 c)` and `rel(z2, c z2)`.

* `c` is *ignorable at level k* when all four relations are `≡k`. Its *first level* is the lowest
  level at which it is not ignorable: 1 for an ordinary character, 2 for one that adds only a
  secondary weight (a *mark*, in what follows), 3 for one that adds only a tertiary weight, and
  none for a *completely ignorable* code point.
* If the four relations do not agree on the first level, `c` may contract with an anchor; it is
  marked for 5.7 and treated as having the lowest first level the probes show.

A completely ignorable code point is mapped to `[.0.0.0]` (ENGINE 2.1).

### 5.3 Order of the singles

Probe `sort` with every single whose first level is 1, at the configuration's `verify` level.
The result is a sequence of singles with the relation of each to the one before. The maximal runs
joined by relations other than `<1` are the *primary classes*, in ascending order; within a
class, the relations give the order at levels 2 and 3 (and `I`).

Marks (first level 2) are sorted the same way after the anchor: `sort` of the strings `z1 m`.
Their relations give the order of their secondary and tertiary weights. Code points of first
level 3 are sorted the same way and give the order of their tertiary weights.

### 5.4 Primary structure

The host may give one code point several primaries (an *expansion*): such a code point sorts
strictly between primary classes and forms a class of its own in 5.3. This step finds, for each
primary class, its list of primaries in terms of atoms.

Let `D` be the expansion depth limit (an option, default 32; the longest expansion in DUCET has
18 primaries). Let `ω` be the representative of the greatest primary class, written `D + 1`
times: a string that, after any atom, sorts above that atom followed by anything shorter. For a
list of atoms `π`, write `π` also for the string of their representatives.

The step has two passes, because an expansion's later primaries may belong to atoms that sort
after it (`æ` needs `e`, which comes after `æ`).

**Pass 1: find the atoms.** Take the classes in ascending order, keeping the atoms found so far.
For a class with representative `c`: if there is no atom yet, or `c >1 p ω` where `p` is the
greatest atom so far, the class is an atom, with a primary of its own, `[c]`. Otherwise it is an
*expansion*, and its primaries begin with `p`'s; record `p` with it. (An expansion's first primary
cannot belong to a later atom: that atom would sort below the expansion.)

**Pass 2: resolve the expansions.** With every atom of pass 1 known, take the expansions in
ascending order. For an expansion `c` recorded with `p`, set `π = [p]` and repeat, at most `D`
times: find, by binary search over all the atoms with `rel(π q, c)` at level 1, the greatest atom
`q` with `π q ≤1 c`.

* If `π q ≡1 c`, `c`'s primaries are `π q`. Stop.
* If `c <1 π q ω`, `c`'s primaries begin with `π q`: set `π = π q` and repeat.
* Otherwise `c` lies between `π q ω` and `π q⁺`, where `q⁺` is the atom after `q`. Its primaries
  are `π x`, where `x` is a *hidden atom*: a primary that no single has. Insert `x` into the atom
  order between `q` and `q⁺` (before the first atom, if there is no `q`). Stop.

Hidden atoms have no single to stand for them, so they are never used as `q` in a probe. Two hidden
atoms inserted into the same gap are ordered by `rel` of their defining expansions where those have
the same `π`; otherwise the implementer decides, and records the rule in `DECISIONS.md`.

Reaching `D` without stopping is an error for that class, listed in the report, and the
configuration is not conforming.

The atoms, hidden ones included, are the primary weight variables, and their order is the
primary order. Every class's members share its primaries.

The method cannot tell an atom `[x]` from an expansion `[x y]` whose first primary no single
has; the oracle strings of section 8 that join two singles show the difference, and a class that
fails there is listed in the report.

### 5.5 Direction of each level

At level 2 and level 3, for each primary class that has two members `c < c'` differing at that
level (and equal below it), probe `rel(c c', c' c)` at that level. With the level read forward
the relation is `<`; read backward (ENGINE 5.1.3), it is `>`.

* If every such class reads level 2 backward, the table has `@backwards 2`.
* If some classes read a level backward and others forward, the table has `@backwards-chars L`
  with the members of the backward classes (ENGINE 5.1.4).
* A level that every class reads forward needs nothing. Classes with fewer than two members at a
  level follow the majority.
* Level 1 is probed the same way with two atoms `c < c'`: `rel(c c', c' c)` must be `<1`; any
  other result is listed in the report and the configuration is not conforming.

Every later step reads its probes in the direction found here.

### 5.6 Secondary and tertiary weights

Each mapped single gets a list of CEs: one CE for each primary of its structure (5.4), or one CE
with primary 0 for a mark or a code point of first level 3. Each CE has a level-2 and a level-3
weight variable.

**Explanation by equality.** Before giving `c` variables of its own, the generator tries to
explain it by other singles already modelled. The candidates are `NFD(c)` and `NFKD(c)` (fully
decomposed, from `ucd-norm.txt`), and the string of representatives of `c`'s primaries. For the
first candidate `e`, in that order, with `rel(c, e)` equal at levels 1 to 3, `c`'s CEs are a copy
of `e`'s model. Otherwise, for the candidate with the greatest `k` such that `c ≡k e` and `k ≥ 1`,
`c` takes `e`'s CEs with new variables of its own at the levels above `k`, on its first CE. With no
candidate, `c`'s first CE has new variables of its own at levels 2 and 3, and its other CEs have
the *common* variables: those of the anchor `z1`. Singles are modelled in an order in which every
candidate's code points come before `c` (marks and code points without a decomposition first).

**Extra secondary elements.** A code point may carry more secondary weights than it has primaries:
`ø` sorts between `ó` and `ọ` at level 2, so its level-2 list must be the base letter's followed by
a mark's, which no single variable on its first CE can give. So before falling back to variables of
its own at level 2, when the best candidate `e` has `c ≡1 e` and `c >2 e`, the generator searches
for marks to append, as 5.4 does for primaries. Let `ω2` be the greatest mark in the level-2 order
of 5.3, written `D` times. Repeat, at most `D` times: find, by binary search over the marks in
their level-2 order with `rel(e m, c)` at level 2 (read in the direction of 5.5), the greatest mark
`m` with `e m ≤2 c`.

* If `e m ≡2 c`, `c`'s CEs are `e`'s followed by a copy of `m`'s, and `e m` is the candidate for
  level 3 as above. Stop.
* If `c <2 e m ω2`, set `e = e m` and repeat.
* Otherwise `c`'s CEs are `e m`'s followed by one CE with primary 0 and a level-2 variable of its
  own, placed between `m` and the next mark by the order facts below. Stop.

If there is no such `m` (`c` sorts below `e` followed by the least mark), `c` gets a level-2
variable of its own on its first CE, as before. Contractions (5.7) are searched the same way.

**Order facts.** A probe whose two strings have, under the model, equal weight lists below level
`k`, and level-`k` lists that first differ (in the direction of 5.5) at a position where one has
variable `u` and the other `v`, gives the order fact `u < v`, `u = v` or `u > v` from its relation
at level `k`. These probes are required:

* the relations within each class and among the marks, from the sorts of 5.3;
* for each level-2 variable `u` of a single `c` with first level 1, its place among the marks'
  variables: binary search over the marks `m` in their level-2 order with `rel(m c, c m)`, which
  compares `m`'s variable with `u`; and the same for the common variable with `c = z1`;
* the same at level 3, using the code points of first level 3 and those marks whose level-2
  variable equals the one being placed.

Two variables joined by `=` become one. A set of facts at one level that contains a cycle cannot be
reproduced: the report lists the probes involved and the configuration is not conforming. Two
variables that no fact orders, directly or through others, are ordered by the rule of 6.1: the
host gives no string pair in which the order shows.

### 5.7 Contractions

A *contraction* is a sequence of code points that the host orders differently from the
concatenation of its parts' models.

**Candidates.** The pairs `x y` where `x` and `y` are in the same block of `Blocks.txt`, `x` has
first level 1, and `y` has first level 1 or 2, in blocks with at most `P` code points of the
repertoire (an option, default 2,000); every sequence in the `seeds` file; and the pairs marked in
5.2.

**Test.** Let `i` be the run file's `ignorable`, or by default the least completely ignorable code
point of combining class 0 (5.2) other than U+0000, or U+0000 if it is the only one. For a
candidate `s = s' y`, where `y` is its last code point, probe `rel(s, s' i y)` at the configuration's
`verify` level. The ignorable code point keeps `y` from joining `s'`, and changes nothing else, so a
relation other than `=` (or only `<I`/`>I`) means `s` is a contraction. A host that has no
completely ignorable code point of class 0 uses this test instead: take from the model (with
contractions found so far) the strings it orders immediately below and immediately above `s` at
each level, made by replacing `y` with the representatives of the neighbouring classes, and probe
`rel` of `s` against each; never compare `s` with itself. If any relation differs from the
model's, `s` is a contraction. The report says which test was used.

**Model.** A contraction is modelled as a single would be, treating `s` as one unit: its primaries
by 5.4 against the atoms, its lower weights by 5.6, with the concatenation of its parts as the
first candidate explanation. A primary it needs that no atom has is a hidden atom.

**Longer contractions.** For each contraction `s` found, `s y` is a candidate for each `y` that
made a candidate pair with `s`'s last code point, up to length `D`.

**Discontiguous matching.** If some contraction ends in a code point of non-zero combining class
`y`, probe `x m y` against `x y m` for marks `m` of a lower combining class. If the host treats them
alike (ENGINE 4.3, discontiguous), the table has `@contractions discontiguous`; otherwise it has
the default.

**Prefix contexts.** A contraction `x y` whose CEs are `x`'s CEs followed by others may also be
written as the prefix context `x | y` (ENGINE 4.4). The generator writes the contraction form, and
switches to the prefix-context form only for a contraction whose oracle strings fail in the first
form and pass in the second.

The report gives the counts of candidates tested and contractions found, and whether the `seeds`
file supplied any contraction that the search did not.

### 5.8 Pre-vowel reordering

A pre-vowel rule usually applies only before letters of its own script, so the anchors cannot
detect it. For each single `c` of first level 1, probe `rel(c y, y c)` for `y` the anchor `z1` and
the representative of each atom in `c`'s block of `Blocks.txt` other than `c`'s own. If any of
these relations is `≡3`, `c` is a *pre-vowel* candidate: the host orders it as if it came after the
following code point. For each candidate, the set `F` of followers is the atoms `y` with
`rel(c y, y c)` `≡3`, probed for the representative of every atom.

If every candidate has the same `F`, the table has `@reorder-prevowels P ; F` with `P` the
candidates (ENGINE 4.1), with `F` left out when it is every code point not in `P`. The engine
allows only one such rule per table, so when the candidates' sets differ (pre-vowels of several
scripts, each reordering only before its own consonants), the table has no
`@reorder-prevowels`, and each pair `c y`, for `c` a candidate and `y` in its `F`, is written as a
contraction whose CEs are `y`'s followed by `c`'s, modelled and checked as in 5.7. (UCA's own table
writes its pre-vowels this way.) The report gives the number of such pairs.

### 5.9 Variable elements

Only for a configuration with `host-settings-shifted`. Reopen the adapter with those settings.
Variable is a property of a primary, not of a code point. An atom is *variable* when its
representative `c` has `rel(z1, z1 c)` and `rel(z1, c z1)` both `≡3` and not `=` at level 4 under
the shifted settings. Every CE whose primary is a variable atom gets the variable flag
(ENGINE 2.1), in every mapping: a single, an expansion or a contraction. So `⑴`, whose primaries are
those of `(`, `1` and `)`, has its first and last CEs flagged and its middle one not. A hidden atom
is variable when its defining expansion, with its other CEs taken as already decided, orders under
the shifted settings as a variable CE in that position would; the implementer records the probe in
`DECISIONS.md`. The table has `@variable-top` with the greatest primary value given to a variable
CE (section 6).

The engine's shifted rule (ENGINE 5.1.2) orders variable CEs at level 4 by their primary, and
treats a primary-ignorable CE after a variable one as ignorable. The oracle of the shifted settings
(section 8) checks both.

### 5.10 Directives the generator does not write

The generator writes no `@case-first`, `@reorder-leads`, `@position`, `@han-core` or
`@han-other`. What those express, it expresses in the weights it chooses. It writes
`@implicitweights` only for the implicit ranges of 6.4. `@levels` is always 3.

### 5.11 Code points outside the repertoire

The table has `@unmapped uca BASE` with a base above every primary the table uses (section 6.2,
and above the bases of 6.4),
so that the engine orders code points outside the repertoire after all mapped ones, by code point,
with the implicit weights of ENGINE 4.5. The generator checks a sample of them (an option, default
1,000, drawn by a fixed rule from each plane that has code points outside the repertoire): their
`sort` with a sample of the repertoire must agree with that rule. A host that orders them
otherwise is reported; the profile may then name a larger repertoire.

The implicit CEs carry fixed lower weights (ENGINE 4.5, `20` and `2`). These matter only where a
string mixes an unmapped code point with marks, and the oracle includes such strings.

## 6. Assigning weights

### 6.1 Order of the variables

At each level, the weight variables are ordered by the order facts (5.4 at level 1, 5.6 at levels 2
and 3), as ranks (below). A variable's *defining string* is the representative of the strings that
introduced it. The result depends only on the probe results, never on hash order, thread timing or
memory addresses.

**Joining the common variable (must).** At levels 2 and 3, before ranks are counted, each
variable that no fact orders against the common variable, directly or through others, joins it:
they become one variable. The variables are taken in an order that agrees with the facts: a
variable comes after every variable that a fact puts below it, and variables that no fact orders
against each other are taken in the order of their defining strings (host order of 5.3, then code
points). Each is checked against the common variable as it stands after the ones before have
joined, since a variable that joins brings its facts with it. Because nothing below a variable is
still waiting when it joins, a joining variable never pulls one that should stay at the common
weight below it. (Taken in the order of defining strings alone, a tertiary variable of U+1F111
joins first in DUCET and puts lowercase `b` and 1,235 other letters below the common weight.) So a letter that no probe orders against the common
weight gets the common weight, whatever lies below the common weight (uppercase, on a host that
sorts it first).

**Sharing values (must).** At each level, the variables are numbered by *rank*, not one by one:
a variable's rank is the length of the longest chain of `<` facts that ends at it (0 for a variable
with nothing below it), and variables of equal rank share one value. No two variables joined by a
`<` fact, directly or through others, have the same rank, so every order the host showed is kept;
variables of equal rank are ones no fact orders against each other. A shared value's defining
string is the least of its variables'. The order of 6.2 is then the order of ranks.

This matters for the size of sort keys. Section 5.6 gives most letters a level-2 and a level-3
variable of their own, and no probe orders most of them against the common variables. Numbered one
by one, each would become a weight of its own, a level would need more than 16 bits, and every key
would grow. By rank, they share the common value. Two variables that no probe compared come out
equal rather than in an arbitrary order; neither is observed, and the checks of section 9 test the
probed pairs and the oracle alike.

### 6.2 Values

For a configuration without a base, the variables of rank `i` (6.1) at a level get the value
`START + i × STEP`. Each level is 16 bits wide when its values fit, and 32 bits otherwise:

| Level | 16 bits: START, STEP, limit | 32 bits: START, STEP, limit |
|---|---|---|
| 1 | 0100, 2, below `FBC0` | 00100000, 100, below `FBC00000` |
| 2 | 0010, 10, `FFFF` | 00100000, 100, `FFFFFFFF` |
| 3 | 0004, 4, `FFFF` | 00100000, 100, `FFFFFFFF` |

A level uses 16 bits when every value fits below its limit with the 16-bit STEP; otherwise it uses
the largest 16-bit STEP that fits, down to 1; and only when even STEP 1 does not fit, 32 bits. A
smaller STEP leaves less room for 6.3, which the report shows. `primary-width` in the run file
overrides the choice for level 1. With 16-bit primaries, the unmapped base of 5.11 is `FBC0`; with
32-bit primaries it is `FBC00000`.

**Common weights.** When the table has implicit ranges (6.4), the engine gives their code points
the fixed lower weights `20` and `2` (ENGINE 4.5), so the common variables of levels 2 and 3 must
have exactly those values. (Code points outside the repertoire get the same fixed weights from
the unmapped rule; 5.11 covers them.) The
variables below a common variable then get the values below it, evenly spaced from 1, and those
above it start one STEP above it. If more variables lie below a common variable than its value
leaves room for, the table has no implicit ranges (6.4), and the report says so.

The gaps leave room for 6.3.

### 6.3 Weights relative to a base

For a configuration with a `base`, each level's variables are matched to the base's: two variables
*correspond* when their defining strings are the same. The generator takes the longest sequence of
corresponding variables that is in the same order in both configurations (among the longest, the
one whose base positions, read in order, are least), and gives each of them the base's value. Every
other variable gets a value between those of its kept neighbours: the floor of their mean, taking
variables between the same two kept neighbours in order and dividing the gap evenly among them. A
level where some gap has no room is numbered by 6.2 instead, as if it had no base, and the report
says so.

So a configuration that differs from its base in a few places gets a table that differs in a few
mappings, and its delta (7.3) is small.

### 6.4 Implicit ranges

Large scripts (Han, for one) often sort in code point order, each code point with a primary of its
own and the common lower weights. Mapping each of them explicitly costs table
size and, by taking up primary values, pushes the primaries past 16 bits. The engine's implicit
weights (ENGINE 4.5) give exactly that order without a mapping, so the generator uses them where
the host's order allows.

**Runs.** An atom's *implicit member* is the least member of its class whose lower variables are
the common ones (after 6.1). An atom *qualifies* when it has an implicit member; it is not a hidden atom; no pre-vowel uses its primary; and it is not variable (5.9). Other
members of its class, and expansions and contractions that use its primary, do not stop it from
qualifying (Han radicals and circled ideographs share the primaries of the ideographs they stand
for, and a radical can be its class's least member, as U+2F00 is in 4E00's). A *run* is a maximal
sequence of qualifying atoms that are consecutive in the primary order, whose implicit members'
code points increase and lie in one block of `Blocks.txt`. Split each run again wherever a code
point is `8000` or more above the first code point of the current part. (Keeping a run to one block
stops letters that happen to sort just before a block of ideographs from joining its part, which a
tailoring of those letters would then break, making its delta large.)

**Parts.** A part with at least 256 code points (an option), or one whose implicit members are
every repertoire code point of its block, is *implicit*. It takes the place of its
atoms in the primary order as one primary variable, numbered by 6.2 like any other, and that value
is its base. It is written as one `@implicitweights A..B; BASE` line for each maximal interval of
consecutive implicit members' code points in it, in ascending order of `A`, and its implicit
members get no mapping line.
The engine then gives each code point `[BASE.20.2][(cp − first) | 8000]` (ENGINE 4.5), with `first`
the part's first code point, which orders the part's code points by code point, in the part's
place. A smaller part is mapped explicitly, atom by atom.

**Other uses of an implicit primary.** Every mapping that uses the primary of a code point `x` in an
implicit part (another member of `x`'s class, or an expansion or contraction with `x`'s primary
among its own) writes that primary as the two CEs the engine gives `x`: `[BASE.σ.τ][(x − first) |
8000.0.0]`, with the mapping's own level-2 and level-3 weights `σ` and `τ` on the first, as
`allkeys.txt` writes such mappings. Its other CEs are written as usual.

Implicit parts may be anywhere in the primary order, not only at the top: in DUCET the replacement
character sorts above all of Han, and that does not stop Han from being implicit. The trailing CE's
primary is only ever compared with another trailing CE of the same part, because the two strings'
leading CEs are equal there.

**Conditions.** The common weights of 6.2 must hold; if they do not, no part is implicit. An
interval contains only code points of the part, so no code point outside the repertoire falls into
an `@implicitweights` range. The checks of section 9 cover the result like any other table.

The report gives the number of parts, of `@implicitweights` lines and of code points left to them.

## 7. Writing tables

### 7.1 Form

Each table is written in the form the engine's table tool writes (ENGINE 2.6): directives first,
then mappings in ascending order of `lhs`, one per line, no comments, ending with `@end`, with
`@format` as ENGINE 2.2 requires. Weights are written in upper-case hex with no leading zeros. With
the `--gzip` option, tables are also written gzip-compressed, as one member (ENGINE 2.4). A
generator may produce the text through the engine library's table tool.

### 7.2 The stamp

Every table has one `@source` line:

```
@source table-generator VERSION; host IDENTITY; config ID; tag TAG; settings SETTINGS
```

with the generator's version, the adapter's `identity` text, and the configuration's `ID`,
`host-tag` and `host-settings`. A `#` or a control character in any of them is written as `?`. The
`@source` line is the only place a table differs between two runs whose hosts order every probed
string the same way.

### 7.3 Delta tables

For a configuration with a `base`, the generator also writes the delta table that turns the base's
table into this one (ENGINE 2.6 `diff`), with `@base` and `@base-mappings`. Loading the delta over
the base's table gives the same table as loading the full one (ENGINE 2.6); the check of section 9
loads it that way.

### 7.4 Determinism

Given the same probe results, the same run file and the same generator version, every output file
of sections 7 and 8 is the same, byte for byte. No time, date, path, thread count or random number
is written into a table or an oracle. They go in the report and the manifest only.

## 8. The oracle

### 8.1 Corpus

For each configuration the generator builds a corpus of strings:

* every code point of the repertoire as a single, those of 5.1 included;
* for every single `c` of first level 1, the strings `z1 c`, `c z1`, `c c` and `c m` for the
  greatest and least mark `m`;
* for every mark and every code point of first level 3, `z1 m`, `m z1` and `z1 m m'` for the
  neighbouring mark `m'` in level-2 order;
* every contraction, and each contraction extended by one code point of each candidate pair that
  contained its last code point, and by each mark;
* for every class with more than one member, each pair of members joined, in both orders;
* every pre-vowel candidate followed by each atom of `F`, and by a mark;
* the sample of 5.11, alone and followed by a mark;
* every string of the `corpus` file.

Duplicates are removed. The corpus is a function of the model and the run file only.

### 8.2 File format

The oracle is the corpus sorted by the host (`sort`, at the configuration's `verify` level), as a
UTF-8 text file:

```
@oracle 1
@config ID
@host IDENTITY
@settings ENGINE-SETTINGS
@verify LEVEL
R HEX HEX …
…
@end
```

`ENGINE-SETTINGS` is the engine's run-time settings that reproduce the configuration
(ENGINE 7), written `decomposition=canonical strength=3 shifted=off`. Each line after the header
is a relation and a string: `*` on the first, then the relation of the string to the one before,
`<1`, `<2`, `<3`, `<4`, `<I` or `=`. Runs of `=` are in code point order (2.2). The `@end` line is
required, as in a table.

A configuration with `host-settings-shifted` has a second oracle, from the same corpus sorted with
those settings at level 4, with `shifted=on strength=4` in its header.

## 9. Checks and the report

### 9.1 Oracle check

Load the table (and, for a configuration with a base, also the delta over the base's table) into a
conforming engine, bind the oracle's engine settings, and compute, for each pair of consecutive
oracle lines, the engine's relation of the second string to the first, up to the `@verify` level.
Each pair whose relation differs from the oracle's is a *disagreement*.

### 9.2 Probe replay

Every probe the configuration made is logged as `R LEVELS A ; B` (section 11.3). Recompute each with
the engine and compare, as in 9.1. A probe whose answer the model was built from must agree; a
disagreement here points at the step that read it. Also re-send a sample of the logged probes to
the adapter (an option, default 1%, drawn by a fixed rule) and report any whose answer changed
(2.4).

### 9.3 Conformance

A table is conforming when 9.1 and 9.2 find no disagreement and no earlier step reported the
configuration as not conforming. A table that is not conforming is still written, so that it can
be studied; the manifest marks it.

### 9.4 Report

One UTF-8 text file per run, `report.txt`, written for people. For each configuration: the
repertoire size; the counts of primary classes, atoms, hidden atoms, expansions, marks, completely
ignorable code points, level-2 and level-3 variables, contractions found and tested, prefix
contexts, pre-vowels, variable code points; the directives written; the probe count and time; the
oracle sizes; the number of disagreements, with the first 100 of each check in full (both strings,
host relation, engine relation, and the step that modelled the strings); and every item that earlier
sections say the report lists. Then a summary line per configuration: `ID conforming` or
`ID not conforming (N disagreements)`.

## 10. Table sets and host versions

### 10.1 Output folder

```
manifest.tsv
report.txt
tables/ID.table          (and ID.table.gz with --gzip)
tables/ID.delta          for a configuration with a base
oracles/ID.oracle        (and ID.shifted.oracle)
probes/ID.log            (and ID.shifted.log)
```

### 10.2 Manifest

`manifest.tsv` is UTF-8, tab-separated, with a header line. The first lines are `#`-comments with the
generator version, the host identity, the run file's SHA-256 and the start and end times in UTC. Then
one row per configuration with these columns: `config`, `conforming` (`yes` or `no`), `mappings`,
`table-sha256`, `fingerprint`, `oracle-sha256`, `oracle-lines`, `disagreements`.

The *fingerprint* of a table is the SHA-256 of its text in the form of 7.1 with the `@source` line
removed (for a delta, of the full table it gives over its base). Two runs whose fingerprints and
oracle hashes are equal for a configuration observed hosts that agree on every string of that
configuration's corpus, and wrote the same table.

### 10.3 Comparing runs

`compare RUN_A RUN_B` reads two output folders and writes, for each configuration they share,
`same` when fingerprint and oracle hash are equal, and otherwise `different`, with the number of
mappings that differ (as ENGINE 2.6 `diff` would write them) and the number of oracle lines whose
relation or order differs. Configurations in only one run are listed as such.

So versions of a host are compared by running the same run file against each and comparing the
outputs. A published table set covers every host version whose run compares `same` for every
configuration, and lists them all; a version that compares `different` starts a new set.

## 11. Tests and the definition of done

### 11.1 Simulated host

An adapter, delivered with the generator and written in the generator's language, that speaks the
protocol of section 2 by loading a table into a conforming engine. Its `identity` is
`simulated; table SHA256`. `open TAG ; SETTINGS` takes the table's path as `TAG` and engine settings
as `SETTINGS` (`decomposition=… shifted=…`). `rel` and `sort` use the engine's comparison. It is a
test fixture: it knows nothing a real adapter does not.

### 11.2 Required results

* **DUCET.** The simulated host with `spec/data/unicode/ducet-15.1.txt`, decomposition canonical,
  with shifted settings, repertoire the assigned code points of Unicode 15.1, and as `seeds` the
  `lhs` of every contraction in that file. The generated table, loaded into the engine, must pass
  both conformance files of ENGINE 8.1 completely, and its report must show no disagreement. The
  report of the same run without `seeds` is kept and its contraction counts stated in the results
  (informative). The generated table's primaries are 16 bits wide, Han is covered by implicit ranges
  (6.4), and on the engine benchmark's word list its sort keys at default settings average no more
  than 10% longer than those of the supplied DUCET table.
* **DUCET, uppercase first.** The same with a simulated host whose table is a copy of the
  supplied one, made by the test, with every tertiary weight `0008` (uppercase) replaced by `0001`,
  so that uppercase sorts below the common weight: no disagreement, primaries 16 bits wide, Han
  implicit, and keys no more than 10% longer than those of that host's own table. (`@case-first
  upper` would not do: it changes every tertiary alike, and DUCET's order stays as it was.)
* **Hand-made tables.** A simulated host for each of: expansions of two and three primaries; a
  primary that appears only inside an expansion; contractions of two and three code points,
  including one whose two-code-point prefix is not a contraction (found through `seeds`);
  discontiguous contractions; a prefix context; `@backwards 2`; `@backwards-chars 2` on one script
  only; `@reorder-prevowels`; variable code points under shifted; completely ignorable and
  tertiary-only code points; a base table and a tailoring of it that moves one letter, adds a
  contraction and changes one tertiary order. For each: no disagreement, the same contractions and
  expansion lengths as the source table, the same direction directives, and for the tailoring, a
  delta whose number of mappings is no more than three times the number of mappings the tailoring
  changed.
* **Determinism.** Two runs of the same run file give byte-identical tables and oracles; a run with
  a different number of adapter processes does too.
* **Comparing.** Two runs against simulated hosts with the same table compare `same`; with the
  tailoring and its base, `different`, with the counts the tailoring implies.
* **Protocol.** An adapter that returns a malformed line, an `error`, or a different answer to a
  repeated probe is reported as section 2.4 says.

### 11.3 Probe log

Each line of `probes/ID.log` is `R LEVELS A ; B` for a `rel`, in the order made, and a `sort` is
logged as the pairs of consecutive results it gave. The log is also a cache: given the same run
file and generator version, a run with the logs of an earlier run in its output folder makes no
probe that the log answers, so that a model can be rebuilt without the host.

### 11.4 Real hosts

For each host version and configuration the profile lists, run the generator and keep the output
folders. The results state, per version, the count of conforming configurations and, for each
configuration that is not, the disagreements and the step they trace to.

## 12. Required interface

Written without regard to language; the target profile says how it is spelled and started.

* `generate RUNFILE OUTDIR [options]`: sections 3 to 10 for every configuration.
* `check OUTDIR`: sections 9.1 and 9.2 again from the files, without the host (the adapter sample
  of 9.2 left out).
* `compare RUN_A RUN_B`: section 10.3.

Options: the adapter command, the number of adapter processes, the folder of Unicode data files,
`--gzip`, and the limits named above (`D`, `P`, the sample sizes). Each option's value goes into the
report. A run that stops part way leaves its probe logs, so that a second run continues from them.

## 13. Notes for the implementation

These are suggestions, except where marked *must*.

* **Probe volume.** The default repertoire is about 150,000 code points. The sort of 5.3 is one
  request; the steps of 5.2, 5.4 and 5.6 are a few to a few dozen `rel` probes per code point. Send
  probes in batches without waiting for each answer, and spread independent probes over several
  adapter processes, which must give the same results (*must*, 11.2).
* **Engine.** The checks of section 9 need a conforming engine; the profile names which build. The
  generator may also use the engine during modelling, to find what the model predicts for a string
  (5.7), by writing the model so far as a table and loading it.
* **Memory.** Keep the model as flat arrays indexed by class and variable, not as one object per
  string.
* **Errors (must).** A malformed run file or Unicode data file is rejected before any probe, with a
  message and a line number. An adapter failure ends one configuration, not the run.
* **Targets (must).** The profile names the generator's language and the platforms to support, and
  each host version to run. Every one it marks as required is built and run, and section 11's
  results are reported for each.

## Changes

**1.5.** 6.1: variables join the common variable in an order that agrees with the facts, ties broken
by defining strings. 6.4: a part that fills its whole block is implicit whatever its size (Han
Extension D has 222 code points).

**1.4.** 6.1: at levels 2 and 3, variables that no fact orders against the common variable join it
before ranks are counted, so that a host with weights below the common one (uppercase first) keeps
16-bit primaries and short keys. 6.4: a class's implicit member is its least member with the common
weights, not its least member; a run stays within one Unicode block. 11.2: an uppercase-first
DUCET result.

**1.3.** 2.2: adapters pass strings with their length. 3 and 5.7: the contraction test's ignorable
code point is not U+0000 by default, and the run file can name it. 6.1: variables are numbered by
rank, so that variables no fact orders share a value (replacing 1.2's merge rule, which merged too
little to meet the key-size target). 6.4: an atom whose primary is also used by other mappings can
be implicit; those mappings write it as the two implicit CEs.

**1.2.** 5.7: contractions are tested by putting a completely ignorable code point between the
parts; the neighbour test, which could compare a contraction with itself, is the fallback. 5.8: when
pre-vowels of several scripts have different followers, they are written as contractions. 6.1:
variables that no probe tells apart are merged. 6.2: 16-bit levels where they fit, fixed common
weights where implicit weights are used, and `primary-width` in the run file. 6.4 (new): implicit
ranges. 11.2: the DUCET result has a key-size target.

**1.1.** 5.4: atoms are found first, then expansions resolved against all of them; the default depth
limit is 32, and reaching it makes the configuration not conforming. 5.6: extra secondary-only
elements. 5.8: pre-vowels are probed against atoms of their own block. 5.9: the variable flag is set
per CE, by primary.
