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
