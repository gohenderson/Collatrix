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

Where `spec/generator/SPEC.md` (version 1.2) or `TARGET-GENERATOR.md` leaves a choice, reads in two
ways, or cannot be followed to the letter. The data that settled each is named; "DUCET" means the
simulated host with `ducet-15.1.txt`.

## Where the steps had to give way

* **The separator.** Two strings put side by side in a probe may contract, reorder or exchange
  marks, and then the probe asks about another string. The ignorable code point `i` of 5.7 is put between
  the parts of every string made up in 5.4 and 5.6 as well. DUCET needs it: the decomposition of 0140 is
  `006C 00B7`, which is a contraction. A host without such a code point is probed without it, and less can
  then be told about its contractions. Following 1.2, `i` is the least one; earlier versions preferred
  034F. In DUCET the least is 0000, so an adapter must pass strings with a length and not end them at a
  zero unit.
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
* **6.1, merging.** The text merges two variables when no fact orders them *and* all others are ordered
  the same way against both. That is not enough for what 6.2, 6.4 and 11.2 build on it. The common
  variable has facts with the variants of 0061 and with the marks, and a letter without variants has
  none, so the two never merge; and the variants of different letters seldom do. On DUCET:

  | Merging | Primaries | Level-3 weights | In implicit ranges | Key bytes, ASCII words |
  |---|---|---|---|---|
  | as written | 128,492 in 32 bits | 5,008 | 0 | not measured |
  | as written, and with the common variable | 28,103 in 16 bits | 1,816 | 100,426 | 48.9 |
  | as implemented | 28,103 in 16 bits | 16 | 100,426 | 41.4 |
  | the supplied table | 16 bits | one byte | | 41.4 |

  The second row is 18% over the supplied table, because level 3 does not fit in a byte of the key. So the
  generator leaves out the second condition: variables that no fact orders, directly or through others,
  may share a weight. Which of them do is fixed by the facts alone. Every variable that no fact puts above
  or below the common one shares its weight, taken in ascending order; any other gets the weight nearest
  to the common one that its facts allow, which is the length of the longest chain of facts between them.
  Every fact still holds. What is lost is the same as before: where no probe compared two weights, the
  table's answer is a guess, now "equal" and before "in the order of the defining strings". To see what
  that costs, the table was compared with the supplied one on 18 million random strings that were not
  probed, most of them with equal primaries, plain and shifted: no difference. The same comparison finds
  a table with one wrong tertiary weight.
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
* **6.4, qualifying atoms** are those with one use in the whole table. Characters that a radical or a
  circled form shares its primary with do not qualify, and they cut runs short: of the 20,992
  ideographs from 4E00 to 9FFF, 9,707 are in implicit ranges, and of all 97,668, 86,383.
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

## What order alone does not tell

Section 5.4 names one such case. Random tables show more: a letter of which every form has an extra
secondary weight, a primary that no single has anywhere but at the end of an expansion, and some
weights that lie next to a variable element or in a contraction. The checks find and report these.

## For the next version of the specification

* 6.1 could say what the generator does now, or whatever rule is meant to bring level 3 down to a byte.
* 6.4 could let other strings use the primary of an implicit atom, written as its two implicit elements,
  as `allkeys.txt` does. This was tried: DUCET then has 16,155 primaries and not 28,103, 112,355 code points
  in implicit ranges, and a table of 715 KB and not 1,003 KB, with no disagreement either. It is not what
  6.4 says and not needed for the targets, so it was taken out again.
* DUCET leaves room for about 4,100 more primaries in 16 bits at STEP 2. A host that tailors many more
  ideographs apart will use STEP 1, which leaves 6.3 no room, or 32 bits.
