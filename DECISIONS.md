# Decisions

Where `spec/SPEC.md` or `TARGET.md` leaves a choice, or can be read in two ways, this is what the
engine does and what settled it. No test data contradicted the specification.

## Where TARGET.md and SPEC.md differ

**A file holding the same gzip member twice.** TARGET.md says the trailer check makes a second
member a load error. That holds when the platform joins the members (text follows `@end`) and when
the second member's text is different (the trailer does not match). It does not hold when a
decompressor stops after the first member and the second is an exact copy: the text is right and
the trailer matches. Mono's `GZipStream` behaves so, which is how this came up. SPEC.md 2.4 does
not require a loader to notice bytes after the member, so such a file may load. The test uses two
different members.

## Table format

* **Elements with fewer than three weights.** 2.1 shows `w1.w2.w3` and also says missing trailing
  weights are 0. The second is taken at its word: `[.1]` and `[.1.2]` load.
* **Whitespace.** Spaces and tabs, at the start of a line too. A carriage return counts only just
  before a line feed or at the very end of the file; inside a line, outside a comment, it is a load
  error, so that it cannot hide in `@source` text.
* **Space between elements** is allowed and not needed. Space inside the brackets is an error.
* **`@format`, `@levels` and other fixed values** are compared as text: `@levels 03` is an error.
* **`@unmapped uca BASE`** with a base so large that `base + (cp >> 15)` passes 32 bits is a load
  error, since the weights would wrap round.
* **Primary width (5.1.7).** "Every primary the unmapped rule can produce" is taken for all code
  points, whether or not the table maps them or other ranges cover them.
* **Two `@reorder-prevowels` lines that act alike** but with and without `; F` are different values
  when tables are compared.

## From code points to elements

* **"Consumed by a discontiguous match" (4.4)** means the marks the walk took. The contiguous part
  the walk started from stays visible to prefix contexts, as 4.3 marks only the former consumed.
* **`@case-first` on a tertiary above 16 bits** changes the bits C000 and leaves the others.

## Comparison

* **Skipping a shared start.** Code units the strings have in common are skipped, then the engine
  steps back to a code point that nothing before it can affect: a starter, whose decompositions
  begin with a starter, that continues no contraction or prefix context, follows no pre-vowel
  rule, and under shifted does not depend on a variable element before it. Level lists that are
  rebuilt (backwards, positions) are always built from the start of the strings.
* **Lower levels** are read again in a second pass only when they fall out of step with the first.

## Sort keys (6)

* Level 1 takes 2 or 4 bytes per weight, as the primary width says. Levels 2 to 4 take the fewest
  of 1, 2 or 4 that hold the table's largest weight. A level with `@position` takes 4, because its
  counts grow with the string.
* Under shifted, the largest quaternary is written as all ones, in 4 bytes when a variable primary
  reaches FFFF.

## Interface

* Names: `CollationTable` is a loaded table, `BoundTable` a table bound to settings.
* `table_free` has no counterpart: a table holds only managed memory.
* `Compare(string?, string?)` is added so that `BoundTable` can be passed to the base library's
  sorting methods, which require an order for null: it comes first.
* `strip` takes a delta table without its base and keeps it a delta.
* The optional binary table form is not defined. DUCET loads from text in about a tenth of a second.

# Table generator

Where `spec/generator/SPEC.md` (version 1.3) or `TARGET-GENERATOR.md` leaves a choice, reads in two
ways, or cannot be followed to the letter. The data that settled each is named; "DUCET" means the
simulated host with `ducet-15.1.txt`.

## Where the steps had to give way

* **The separator.** Two strings put side by side in a probe may contract, reorder or exchange
  marks, and then the probe asks about another string. The ignorable code point `i` of 5.7 is put between
  the parts of every string made up in 5.4 and 5.6 as well. DUCET needs it: the decomposition of 0140 is
  `006C 00B7`, which is a contraction. A host without such a code point is probed without it, and less can
  then be told about its contractions. It is the run file's `ignorable`, or by 1.3 the least such code
  point other than 0000; in DUCET that is 0001.
* **5.6, more than one weight in an expansion.** "New variables on its first CE" is not enough:
  246A sorts as 2460 twice and 01CA, 01CB and 01CC differ on the second letter. Each element is
  settled in turn against the members of its own letter's class, at level 2 and then at level 3; only
  a weight between two of them is a variable of its own.
* **5.6, the last case of "Extra secondary elements".** The text gives `e m` followed by an own
  element. That lies below `e m ω2`, though the probe has just shown `c` above it. The own element takes
  the place of `m`.
* **5.6, marks worth two** (FC5E to FC63) are found among the marks as expansions are among letters.
* **5.7, which parts are kept apart.** The text compares `s' y` with `s' i y`. The generator puts the
  ignorable code point between all the units the model reads `s` as, which is the same for two code
  points. For three, `x y z` where `y z` is a contraction already differs from `x y i z`, without being
  a contraction itself.
* **5.7, what counts as a difference.** The model may expect one even between a string and its parts kept
  apart, where letters are read backwards or a pre-vowel moves. Only another answer than the model's
  shows a contraction.
* **5.7, discontiguous matching.** For a host that normalizes, `x m y` and `x y m` are one string. The
  generator also compares `x m y` with the contraction and the mark kept apart, and keeps the setting
  with which the engine agrees more often.
* **5.8, which of the two moves.** `rel(c y, y c)` is the same question for `c` and for `y`, so every
  Thai consonant would pass for a pre-vowel. `c` is one only if `c y` begins with the primaries of `y`.
* **5.8 runs before 5.7**, so that pairs the directive explains are not also found as contractions.
* **5.9, a hidden atom** is variable when, under shifted, its expansion equals what comes before it at
  level 1.
* **5.9, weights behind a variable element.** The weight that tells 2474 from its parts may lie on the
  bracket, and then nothing is known about the digit. The shifted host is asked about the visible part.
* **5.11 and 6.2, primaries above the unmapped code points.** DUCET puts FFFD above everything. Atoms
  that the host orders above the code points outside the repertoire get primaries from FC00 on, or
  FC000000 in 32 bits. An implicit part does not reach across that line.
* **6.4, which code point an atom stands for.** 6.4 asks for the atom's *representative* to have the
  common weights, and the representative is the least member of the class (section 1). In DUCET the
  class of 4E00 is led by 2F00, the Kangxi radical, which has a tertiary variant; read that way, no Han
  atom with a radical qualifies, and 4E00 to 9FFF fall apart into short parts, though 6.4 says that
  radicals do not stop an atom from qualifying. The generator takes the least member that has the atom
  as its only element and the common weights, and the implicit range covers that code point. DUCET:

  | Code point taken | Primaries | Code points in implicit ranges | Table |
  |---|---|---|---|
  | the representative | 26,130 | 102,402 | 955 KB |
  | the least member with the common weights | 16,155 | 112,355, all 97,668 unified ideographs among them | 715 KB |

* **6.1 and 6.2, the room below the common weight** is checked before any atom is tested for 6.4. By rank,
  when weights lie below the common one, no atom that no fact orders has the common weight, so the check
  would otherwise never be reached, and the report would not say why there are no implicit ranges.
* **The `ignorable` key.** One that is not of combining class 0 fails the configuration before its first
  probe; one that 5.2 does not find completely ignorable fails it after 5.2. Both are reported as
  section 3 says for anchors.
* **6.2 and 6.3, the common weights with a base.** When a table has implicit ranges and the base's values
  would give the common variable another weight than 20 or 2, the level is numbered by 6.2.

## Smaller choices

* **More candidates in 5.7:** the canonical decompositions of the repertoire (0418 0306 has a primary of
  its own), and other forms of the first or last letter of a contraction found.
* **Blocks larger than the limit P** are left out of 5.8 as of 5.7: Extension B alone would take 1.8
  billion probes.
* **5.2, a mark that contracts with an anchor** is asked about again with the separator, or it would
  pass for a letter. The configuration is still reported, as section 3 asks.
* **5.4, two hidden atoms in one gap** without the same `π` are ordered as their expansions are.
* **5.5** also compares `z1 z1 m` with `z1 m z1`, for hosts whose letters all have one secondary weight.
* **5.6, letters read backwards** (`@backwards-chars`) are compared pair by pair, `x y` with the two kept
  apart, because there, and only there, the order of two letters' secondary weights shows.
* **6.1, order facts** are also read from the sorted corpora, and all facts are read again at the end,
  since a step may have moved a weight to another element of a string.
* **7.1 and leading zeros.** 7.1 asks for weights without them, and TARGET-GENERATOR.md for
  `TableWriter`, which writes at least four digits. The target profile is followed.
* **9.1 and deltas.** A delta is loaded over the base's table and must be the same table as the full
  one (ENGINE 2.6). The oracle is then not run a second time.
* **10.3, oracle lines that differ** are the strings to take out for the rest to be in the same order
  with the same relations.
* **11.3, the cache** is read along in the order it was written, up to the first question it does not
  answer. The identity for a run without an adapter comes from the manifest.

## Consequences of the specification worth knowing

* **Ranks start at the bottom (6.1).** When a host puts any variant below the plain letter at level 3, as
  an uppercase-first tailoring does, the common weight has rank 1 or more, and every letter that no fact
  orders has rank 0, with that variant. Then no atom has the common weights, there are no implicit ranges,
  and primaries need 32 bits. DUCET with every tertiary 0008 changed to 0001, generated by 1.3 and by the
  1.2 code (ranks counted from the common weight):

  | | Generator 1.3 | Generator 1.2 | The host's table |
  |---|---|---|---|
  | Primaries | 128,492 in 32 bits | 28,103 in 16 bits | 16 bits |
  | Implicit ranges | none | 100,426 code points | |
  | Table | 3.9 MB | 1.0 MB | |
  | Key bytes, ASCII words | 58.3 | 41.4 | 41.4 |

  Both tables are conforming. 11.2 measures DUCET only, which has nothing below the common weights, so the
  target does not show this.
* **Letters can join an implicit part.** A run is any sequence of qualifying atoms with increasing code
  points, so in a hand-made table the Latin letters before 4E00 joined the ideographs' part. A tailoring
  that moves one code point of a part then changes the mappings of everything that the part loses, and
  its delta is larger than the one change.

## What order alone does not tell

Section 5.4 names one such case. Random tables show more: a letter of which every form has an extra
secondary weight, a primary that no single has anywhere but at the end of an expansion, and some
weights that lie next to a variable element or in a contraction. The checks find and report these.

## For the next version of the specification

* 6.1 could count ranks from the common weight, so that a variable that no fact orders against it shares
  it (the 1.2 code did; see the table above).
* 6.4 could define the code point an atom stands for, as above.
* DUCET leaves room for about 15,900 more primaries in 16 bits at STEP 2. A host that tailors many more
  ideographs apart will use a smaller STEP, which leaves 6.3 less room, or 32 bits.
