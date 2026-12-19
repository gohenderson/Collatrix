# Table-driven collation engine: functional specification

Version 1.0, 2026-12-18. This document is the behavioural specification for a collation engine
whose collation rules come entirely from data tables. It is written for an implementer who has not
read, and must not read, the source code of any existing collator or of any port of one. Everything
below is stated as observable behaviour, checked by the test data that comes with this document.
Where the text and the test data disagree, the test data wins, and the text has a bug: report it.

This document does not say which programming language, runtime or operating system the engine
is written for. Those come from a *target profile*: a short separate document, handed over with
this one, that names the language and the platforms to support, the string encoding the
interface uses (section 1), and the conventions of that platform for the interface of section 9
and the notes of section 10. One engine is built for one profile; two engines built for
different profiles give the same results for the same tables, settings and strings.

Where this document allows a choice of means ("may use the platform's decompressor"), a profile
may make the choice for its target ("use this one, and write no other"). Such a line in a
profile is a requirement for engines built to that profile. A profile never changes what a
table means or what a comparison returns.

## 0. Scope, sources and ground rules

**What the engine does.** Given a *table* (a data file in the format of section 2) and *run-time
settings* (section 7), it:

1. turns a string into a sequence of *collation elements* (sections 3 and 4);
2. compares two strings, giving less, equal or greater (section 5);
3. produces a *sort key*, a byte string whose unsigned byte-by-byte order equals the comparison
   order (section 6);
4. optionally, iterates a string's elements while reporting which code points produced each one
   (section 9).

**Conformance targets.** Tier 1 is required. Tier 2 is optional.

* **Tier 1: Unicode DUCET 15.1.** Loaded with `data/unicode/ducet-15.1.txt`, the engine must
  pass the UTS #10 conformance tests in `data/unicode/CollationTest_*_SHORT.txt`.
* **Tier 2: other tables.** The format and switches below are meant to express other
  collations (CLDR tailorings, for example) as tables. None are supplied and nothing here
  requires them.

**Sources you may use.** Only these, and only these:

* UTS #10, Unicode Collation Algorithm (<https://www.unicode.org/reports/tr10/>).
* UAX #15, Unicode Normalization Forms (<https://www.unicode.org/reports/tr15/>).
* RFC 1952 (gzip), for the format of compressed tables (section 2.4)
  (<https://www.rfc-editor.org/rfc/rfc1952>).
* The Unicode Character Database files supplied in `data/unicode/`.
* ICU's user guide, for understanding UCA (ICU is under the Unicode licence, compatible with
  MPL 2.0). Do not copy code from it; the engine is to be written fresh.
* This package: this document and the data files.

**Sources you must not use.** The source code of any existing collation library, in any
language, in any form: not the originals, not ports or translations of them, not decompiled
classes, not excerpts in blog posts, forum answers or search results, and not AI-generated
summaries of them. If a search result shows you such code, close it and note the event in
`PROVENANCE.md` (see the project instructions).

**Record what you read.** Keep a log of every external document consulted, with its URL and
date, in `PROVENANCE.md` in the implementation repository.

## 1. Terms

* **Code point:** an integer 0 to 10FFFF. Strings arrive in the encoding the target profile
  names, as code units with a length. For UTF-16: a well-formed surrogate pair
  is one code point, and an unpaired surrogate is a code point of its own value (D800 to DFFF).
  The engine never rejects or alters unpaired surrogates. For UTF-32, each unit is a code point,
  surrogate values included. A profile that names another encoding (UTF-8, say) must also say
  which code points an ill-formed sequence stands for, because the engine never rejects a
  string; the supplied tests give strings as code points and do not depend on the encoding.
  Where this document says "unit" or "UTF-16 unit" for a position in a string, read "code unit
  of the profile's encoding".
* **Collation element (CE):** a tuple of weights, one per level, plus a *variable* flag. Tables
  have 3 or 4 weighted levels, called primary (level 1), secondary (2), tertiary (3) and
  quaternary (4). Weights are unsigned integers; 0 means "ignorable at this level". A CE is
  *zero* when every weight is 0. A CE is *primary-ignorable* when its primary is 0.
* **Identical level (level 5):** not a weight; a comparison of the normalized code points, used
  only when the run-time strength asks for it.
* **Strength:** a run-time setting saying how many levels take part (section 7).
* **Expansion:** one code point mapped to more than one CE. **Contraction:** more than one code
  point mapped to one CE sequence.

## 2. Table file format

A table is a UTF-8 text file, optionally gzip-compressed (section 2.4). Lines are processed in order.
A UTF-8 byte order mark at the very start is skipped. Lines end with a line feed; a carriage
return before it counts as whitespace. Text that is not valid UTF-8 inside a comment does not
matter; anywhere else it is a load error.

* A `#` and everything after it on the line is a comment. Blank lines are ignored.
* A line starting with `@` is a **directive**: `@name` or `@name argument`.
* Any other line is a **mapping**: `lhs ; ce ce …`.

### 2.1 Mapping lines

`lhs` is one or more code points in hex separated by whitespace; any run of spaces
or tabs separates tokens, and whitespace around `;` and `|` is ignored (DUCET lines have two
spaces before `;`). Hex digits are accepted in either case, here and everywhere else in the
file. With one code
point the mapping is simple; with more it is a contraction. `lhs` may also be `before | cp`: a
*prefix context*, meaning "cp, when immediately preceded by the code points `before`"
(section 4.4). A prefix context's right side is one code point.

Each CE is written `[` *flag* *w1* `.` *w2* `.` *w3* [ `.` *w4* ] `]`, with hex weights and no
spaces inside the brackets. Missing trailing weights are 0. The flag is one of:

* `.` ordinary;
* `*` variable (UTS #10's variable collation element);
* `+` ordinary, and this CE begins a new *element group* (section 5.1.4);
* `*+` variable, and this CE begins a new element group.

Where no `+` appears, every CE of a mapping belongs to one group. A `+` on the first CE of a
mapping changes nothing: the first CE always begins the mapping's first group.

A mapping with no CEs, written `cps ;` followed by nothing, is a load error. To make a code
point ignorable, map it to `[.0.0.0]`. Weights may need 32 bits. The same `lhs` never appears
twice in one file; a second mapping for the same `lhs` (including the same `before | cp`) is a
load error. A CE with more weights than `@levels` is a load error; the weights counted are those
written, so `[.1.2.3.0]` in a 3-level table is a load error although its fourth weight is 0.
Any code point from 0 to 10FFFF may appear in an `lhs`, surrogates D800 to DFFF included: such a
mapping is found for an unpaired surrogate in a string (section 1).

The engine looks up whatever code points it has after normalization (section 3): with
`canonical` or `full` decomposition those are NFD or NFKD, so the table's NFD entries are the
ones found; with `none` they are the input as given. A table that should also work on
un-normalized input with decomposition `none` therefore lists precomposed characters too
(DUCET has `00E9` as well as `0065 0301`, for example).

### 2.2 Directives

| Directive | Meaning | Default |
|---|---|---|
| `@format collatrix 0` | Format version. Reject other versions. | required |
| `@source text` | Free text: where the table came from. | |
| `@levels N` | Number of weighted levels, 3 or 4. | 3 |
| `@unmapped uca [base]` | What a code point with no mapping gets (section 4.5). `base` is hex, default FBC0. | `uca` |
| `@compare levels` | Comparison method (section 5); `levels` is the only value. | `levels` |
| `@key levels` | Key layout (section 6); `levels` is the only value. | `levels` |
| `@backwards 2` | The whole secondary level is read right to left (section 5.1.3). | off |
| `@backwards-chars L set` | Per-character backward direction at level L (section 5.1.4). `set` is hex code points and ranges `A..B`, space-separated. `L` from 1 to `@levels`. | none |
| `@reorder-prevowels P ; F` | Pre-vowel reordering: code points in set P are moved after the next code point when that code point is in set F (section 4.1). The `; F` part is optional; without it, any next code point that is not itself in P. | off |
| `@contractions contiguous` \| `discontiguous` | Contraction matching (section 4.3). | `contiguous` |
| `@implicitweights A..B; BASE` | As in `allkeys.txt` (section 4.5). May repeat. | |
| `@han-core ranges`, `@han-other ranges` | Code point ranges that get the FB40 and FB80 implicit bases (section 4.5). | |
| `@position L` | Position level at level L (section 5.1.6). `L` from 1 to `@levels`. | off |
| `@case-first off` \| `lower` \| `upper` | Case bits in the tertiary (section 5.1.5). | `lower` |
| `@reorder-leads XX>YY …` | Primary lead-byte permutation (section 5.1.7). | none |
| `@variable-top W` | Informational: the largest variable primary. | |
| `@end` | End marker: the last line of every table (see below). No argument. | required |
| `@base text` | This file is a *delta table* (section 2.5). `text` is free text naming the base. | not a delta |
| `@base-mappings N` | Delta tables only: the base must have exactly N mappings (decimal). | no check |
| `@remove lhs` | Delta tables only: the base's mapping for `lhs` is removed. May repeat. | |
| `@unset name [L]` | Delta tables only: the base's directive `name` goes back to its default. May repeat. | |

An unknown directive, an unknown value, or a level argument outside its range is a load error.

Each directive appears at most once, except `@implicitweights` (any number of times),
`@backwards-chars` (at most once for each level), and in a delta table `@remove` and `@unset`
(any number of lines, each naming a different `lhs` or a different directive; section 2.5). A repeat is a load error; no directive
overrides an earlier one.

A set argument (`@backwards-chars`, both sets of `@reorder-prevowels`, `@han-core`,
`@han-other`) is one or more code points or ranges `A..B` with `A` not above `B`; ranges may
overlap or touch, and only the resulting set of code points matters. An empty set is a load
error, including an `@reorder-prevowels P ;` with nothing after the semicolon; a directive that
should do nothing is left out (in a delta, `@unset`). `@reorder-leads` needs at least one pair;
a pair `XX>XX` is allowed and changes nothing. The range of `@implicitweights` may also be a
single code point. The text of `@source` and `@base` is trimmed of whitespace at both ends, and
an empty `@source` is the same as none.

**The end marker.** Every table, full or delta, ends with the line `@end`. It is required, it
appears once, and it is the last line that is not blank or a comment: a mapping or directive
after it is a load error, and so is a table without it. An argument on the line is a load
error. Blank lines and comment lines may follow it. The marker is what makes a table that has
been cut short fail to load, wherever the cut falls and however the table was stored (a table
cut at a line end is otherwise a smaller, valid table), so a loader must not treat a missing
`@end` as a warning. It carries no count or checksum: it shows that the end of the text was
reached, not that the text is undamaged.

Apart from `@end`, directives and mappings may come in any order: `@format` is required but need not be the first
line, and `@levels` may follow mappings. Checks that depend on `@levels` (level arguments, the
number of weights in a CE) are therefore made against the whole file, at the end of the load.
The comment rule has no exception: a `#` ends the text of `@source` too.

### 2.3 Supplied tables

* `data/unicode/ducet-15.1.txt` is the only supplied table. For development, write small tables
  by hand from the directives above and the rules in sections 4 to 6.
* `ducet-15.1.txt` is supplied as plain text with its comments, so that it can be read.
* `ducet-15.1.txt` is `allkeys.txt` for UCA 15.1 with a header added and `@end` as its last line. Uses
  `@levels 3`, `@unmapped uca FBC0`, `@compare levels`, `@key levels`,
  `@contractions discontiguous`, the `@implicitweights` lines of `allkeys.txt`, and `@han-core`
  / `@han-other`.

### 2.4 Compressed tables

A table file may be gzip-compressed (RFC 1952). The loader looks at the first two bytes: `1F 8B`
means gzip, and the text form is what the stream decompresses to; anything else is the text form
itself. No file name or extension is consulted, and the rule is the same for a full table and a
delta table. Data that starts with `1F 8B` and does not decompress, or decompresses to something
that is not a valid table, is a load error. Only one layer is recognised (a gzip of a gzip is a
load error, since the inner data is not a table).

A table file is one gzip member holding the whole text, and nothing else; the table tool and
any other writer must produce exactly that. The loader decompresses with the platform's
decompressor (the target profile names it) and needs no reader of its own. What that
decompressor rejects is a load error. The member's checksum is always checked: a member whose
decompressed text does not have the CRC-32 and the length (modulo 2^32) recorded in the
member's trailer is a load error on every platform. Where the platform's decompressor does not
promise that check on every supported runtime, the loader makes it itself, comparing the text
with the last eight bytes of the file (CRC-32, then length, both little-endian, RFC 1952); the
target profile says which applies. A loader that makes the check this way rejects a file with
bytes after its member, which the next paragraph allows. Data cut short is caught by the end marker of section 2.2 even where the
decompressor returns the part it could read without complaint, because the text then has no
`@end`.

Bytes after the member are not a valid table file, but a loader is not required to notice
them, since platform decompressors differ: some ignore what follows a member, some join a second
member's contents to the first (which then fails, because text follows `@end`). So a file with
anything after its one member may be rejected by one conforming engine and loaded by another;
every conforming engine loads a file that is exactly one member holding a valid table, and
every one rejects a file whose text is cut short. An engine that reads the member itself and
rejects trailing bytes conforms.

Compression is for storage and shipping; a loaded table is the same whichever way it was read.

For scale: `ducet-15.1.txt` is 2,004,826 bytes as supplied and 325,170 gzipped. More than half
of the text is comments: without them it is 997,179 bytes, and 178,168 gzipped.

### 2.5 Delta tables

Tables for related collations mostly repeat one another: a tailoring of DUCET for one language
typically changes a few hundred mappings out of tens of thousands. A *delta table* holds only
what differs from another table, its *base*. It is a table file like any other (same syntax, same
`@format collatrix 0`, same `@end`, may be gzip-compressed) that has an `@base` directive.

**Loading.** A delta table is loaded together with an already loaded base table, which the
caller supplies (section 9); the engine does not find or open the base itself, and the text of
`@base` is for people, and may be empty. Loading a delta table without a base, or a table that has no `@base` with
one, is a load error. The base may itself have been loaded from a delta. The base is not changed
and stays usable; the two loaded tables are independent of each other afterwards, and each is
immutable.

**Meaning.** The loaded table is exactly the table that the *equivalent full text* would give,
where the equivalent full text is the base's mappings and directives with these changes:

* **Mappings.** A mapping line whose `lhs` the base has replaces the base's mapping for it
  (all of its CEs); one whose `lhs` the base lacks is added. `lhs` is compared as a sequence
  of code points, with `before | cp` different from the plain `cp` and from any other `before`.
* **`@remove lhs`.** The base's mapping for `lhs` is taken out, so that the code points fall to
  shorter matches or to the unmapped rule (4.5). `lhs` is written as on a mapping line, prefix
  contexts included. Removing an `lhs` the base does not have is a load error, and so are a
  delta that both removes and maps the same `lhs`, and the same `lhs` on two `@remove` lines.
* **What "has a directive" means.** A loaded table has a directive when its value differs from
  the default in the table of section 2.2. In a full table, a directive written out with its
  default value (`@case-first lower`, `@contractions contiguous`, `@unmapped uca FBC0`) gives
  the same table as leaving it out, and two tables are compared by value (2.6). `@compare` and
  `@key` have a single value, so no table "has" them in this sense, and the tool never needs
  to write them. `@variable-top` has no default value: a table has it when the line is there.
* **Directives.** A directive line in the delta sets that directive's value in the result,
  whatever the base has and whatever the value is: `@case-first lower` in a delta over a base
  with `@case-first upper` gives `lower`, exactly as `@unset case-first` would. In the same
  way a `@reorder-leads` line replaces the base's whole map: the default is the identity map,
  so `@reorder-leads 10>10` in a delta, whose pairs change nothing, sets the identity and
  clears the base's map, as `@unset reorder-leads` would. Pairs are never merged with the
  base's. A
  directive the delta does not have keeps the base's value. `@implicitweights` is replaced as a
  set: if the delta has any `@implicitweights` line, the base's are all dropped. A
  `@backwards-chars L` line replaces the base's set for level L only.
* **`@unset name`.** The base's directive goes back to its default from the table in this
  section, as if the base had never had it. `name` is written without the `@`:
  `@unset backwards`, `@unset reorder-leads`, `@unset implicitweights` (drops them all), and
  with a level for `@unset backwards-chars L`. Unsetting a directive the base does not have
  changes nothing and is allowed, and so is `@unset compare` or `@unset key`, which have nothing
  to go back to. `format`, `levels`, `source`, `end` and the delta-only directives
  cannot be unset (load error), and a delta that both sets and unsets the same directive (the
  same level, for `backwards-chars`) is a load error whatever value it sets. That includes
  `@compare levels` or `@key levels` beside `@unset compare` or `@unset key`: each is harmless
  alone, and the pair is rejected like any other, so that the rule has no exception. So are the same `@unset` twice (the same
  level, for `backwards-chars`), a name written with its `@` (`@unset @backwards`), an unknown
  name, and an `@unset backwards-chars L` with `L` outside 1 to `@levels`.
* **`@levels`.** A delta has the base's number of levels. It may repeat `@levels` with the same
  value; a different value is a load error.
* **`@source`** is the delta's own (empty if it has none); **`@variable-top`** is inherited
  like any directive.
* **`@base-mappings N`**, when present, is checked before anything else is applied: the base
  must have exactly N mappings, otherwise a load error. It catches a delta applied to the wrong
  base, or to another version of the right one. The table tool (2.6) always writes it.

All the checks of sections 2.1 and 2.2 then apply to the result as they would to the equivalent
full text: a CE with more weights than `@levels`, a level argument out of range, a
`@reorder-leads` map that is not a permutation. The primary width (5.1.7) and the key widths
(section 6) are those of the result, not of the base, so a delta that adds one 32-bit primary to
a 16-bit base gives a 32-bit table.

`@remove`, `@unset` and `@base-mappings` in a table that has no `@base` are load errors. Within
a delta the same `lhs` never appears on two mapping lines, as in any table. A delta with no
mapping and no directive beyond `@format`, `@base` and `@end` is valid and gives a copy of the base.

Everything after loading (sections 3 to 9) sees only the result. No rule of those sections
knows whether a table came from a delta.

### 2.6 The table tool

A command-line program, built with the library, that reads and writes table files. Its input
may be gzip-compressed (2.4), and with `--gzip` so is its output (one member, as 2.4 requires). Every table it writes ends with `@end`. It writes one mapping or
directive per line with no comments: directives first, then mappings in ascending order of `lhs`
(by the code points matched, code point by code point, a shorter sequence before a longer one
it begins; the prefix contexts for a `cp` come straight after the plain mapping for `cp`, in the
order of their `before` compared the same way, and before any contraction that begins with
`cp`: `0061`, `0062 | 0061`, `0063 0062 | 0061`, `0061 0062`, `0062`). Running the tool twice on the same input gives the
same bytes.

* `strip TABLE OUT`: the same table without comments and spare whitespace. Loads identically.
* `diff BASE FULL OUT`: writes the delta table that turns `BASE` into `FULL`, with
  `@base` (the base's `@source` text, or its file name) and `@base-mappings`. It contains a
  mapping line for each `lhs` that `FULL` has and `BASE` lacks or maps to different CEs (flags
  included), an `@remove` for each `lhs` only `BASE` has, each directive whose value differs,
  an `@unset` for each directive only `BASE` has, and `FULL`'s `@source` if it has one. `BASE` and `FULL` must have the same
  `@levels`.
* `apply BASE DELTA OUT`: writes the equivalent full text of `DELTA` over `BASE`. `BASE` is a
  full table; to flatten a chain of deltas, apply one step at a time.

For every pair of valid tables with the same `@levels`: the table loaded from `FULL`, the table
loaded from `diff`'s output over `BASE`, and the table loaded from `apply`'s output over that,
are the same table: the same mappings, directives, widths, and therefore the same elements,
comparisons and keys for every string and setting. Two tables are *the same* in this sense when
they have the same `lhs` set, the same CEs for each `lhs` (weights and flags, a `+` on a first
CE not counting, missing trailing weights being 0), and the same value for every directive
(code point sets compared as sets, `@implicitweights` as a list of ranges with bases,
`@reorder-leads` as a map, `@source` as text). The library should offer this comparison, since
the tests need it.

## 3. Normalization

The engine normalizes by itself, from the supplied data, so that results do not depend on the
host platform. `data/unicode/ucd-norm.txt` has one line per code point that has a non-zero
canonical combining class or a decomposition: `CP;CCC;DECOMPOSITION`, where `DECOMPOSITION` is
empty, or a space-separated list of hex code points, optionally preceded by a `<tag>` marking a
compatibility decomposition. Code points not listed have class 0 and no decomposition. The file
is Unicode 15.1. It also has a line for each of the 11,172 Hangul syllables AC00 to D7A3, with
its full two- or three-jamo decomposition. Those lines agree with the arithmetic below and are
redundant: an engine may skip them at load, and a unit test can check the arithmetic against
them.

The run-time *decomposition* setting is one of `none`, `canonical` (NFD) or `full` (NFKD).

* `none`: the code points are used as they are.
* `canonical`: UAX #15 NFD. Apply canonical decompositions recursively (a decomposition's
  code points may decompose further), decompose Hangul syllables AC00 to D7A3 arithmetically
  into 2 or 3 jamo, then apply the canonical ordering algorithm: within each run of code points
  with non-zero combining class, reorder into non-decreasing class, keeping the original order of
  equal classes (a stable sort).
* `full`: the same with compatibility decompositions applied too.

Unpaired surrogates have class 0 and no decomposition; they pass through unchanged, and they
break a run of combining marks. The engine must not throw on them.

The normalized code points feed section 4, and also the identical level (sections 5 and 6).

## 4. From code points to collation elements

Input: the normalized code points `c[0..n)`. Output: a CE list. Pre-vowel reordering (4.1) is
one pass over the whole sequence. Then a single left-to-right loop builds the list: at each
position, the lookup of 4.2 (using 4.3 and 4.4) or, when nothing matches, the unmapped rule of
4.5.

### 4.1 Pre-vowel reordering (`@reorder-prevowels P ; F`)

Scan left to right. When `c[i]` is in P and `c[i+1]` exists and is in F (or, with no F, is not in
P), swap `c[i]` and `c[i+1]`, then continue from `i+2`. So with `@reorder-prevowels 0E40..0E44 ; 0E01..0E2E`, in
`0E40 0E40 0E01` only the second pre-vowel is swapped: the result is `0E40 0E01 0E40`.

### 4.2 Lookup

At position `i`, find the longest mapping that matches: first the contractions that begin with
`c[i]` (section 4.3), longest first, then the simple mapping for `c[i]`. A prefix context
(section 4.4) is checked before either, when the table has any. If nothing matches, the code
point is *unmapped* (section 4.5). Append the mapping's CEs to the output and move past the
code points consumed.

### 4.3 Contractions

`contiguous`: a contraction `c[i] c[i+1] … c[i+k]` matches only if those code points appear
consecutively. The longest match wins. No other matching is done.

In both modes a contraction is matched as a whole: its shorter prefixes need not be mappings
themselves (DUCET has `0FB2 0F71 0F80` without `0FB2 0F71`), and a match is never required to
go through them. The usual structure is a trie keyed from the first code point, or a per-first-
code-point list tried longest first.

`discontiguous`: UTS #10 steps S2.1.1 to S2.1.3, in its section "Produce Collation Element
Arrays" (7.2 in recent revisions; cite UTS #10 by step and section title, since its section
numbers have moved between revisions). After the longest contiguous
match `S` (possibly just `c[i]`; `c[i]` need not have a mapping of its own, so the walk is made
even when nothing has matched yet, and `c[i] + C` is tried for each unblocked `C`), walk forward over the following code points while they have
non-zero combining class, trying each in turn. A code point is *blocked* if a code point skipped
earlier in this walk had an equal or higher class. For each unblocked code point `C`: if `S + C`
is a mapping, take it: `S` becomes `S + C`, `C` is marked consumed, and the walk continues.
Otherwise `C` is skipped (it stays for later lookups, and it now counts as skipped for blocking)
and the walk continues with the next code point. Blocked code points are skipped the same way.
Stop at the first starter (class 0). Consumed code points are skipped by later lookups: they
are out of the sequence for everything that follows, the rest of the same walk, later contiguous
matches and prefix contexts (4.4) alike. So two code points that have become neighbours because
the one between them was consumed can form a contiguous contraction. Combining classes are
looked up in the same way under every decomposition setting: with `none` the string is not
reordered, but "non-zero class" and "blocked" mean what they mean. (DUCET
and other UCA tables.)

Each extension step is `S + C` for the current match `S` and one code point `C`, and `S + C`
must itself be a mapping (step S2.1.2): an extension never passes through a sequence that is
not a mapping. A code point that does not extend the match does not end the walk. Example: with
mappings `x y` and `x y z` but no `x z`, take the string `x z y` where `z` and `y` are marks and
`z`'s class is lower than `y`'s. `z` is tried first; `x z` is not a mapping, so `z` is skipped.
`y` is not blocked (the only skipped class, `z`'s, is lower), and `x y` is a mapping, so the
match becomes `x y` and `y` is consumed. `z` then gets its own CEs. The whole-contraction rule
above applies to the contiguous match that starts the walk, not to the extension steps. The
DUCET conformance files exercise this: a walk that stops at the first code point that does not
extend the match puts 24 pairs of the non-ignorable file and 20 of the shifted file out of order.

### 4.4 Prefix contexts

A mapping `before | cp` applies when `cp` is at position `i` and the code points just before
position `i` end with `before`. Those code points are taken from the normalized, reordered
sequence with every code point consumed by an earlier discontiguous match removed (a code point
before `i` can only have been consumed by a match that started before it). Code points taken by
an ordinary contiguous match stay visible. The longest matching `before` wins. A prefix-context
mapping is tried before contractions and simple mappings for `cp`; when one matches, its CEs are
used for `cp` alone, and no contraction or discontiguous walk starts from that position. The supplied DUCET table has none.

### 4.5 Unmapped code points

* `@unmapped uca BASE`: UTS #10 implicit weights ("Derived Collation Elements", 10.1 in recent
  revisions), two CEs:
  `[AAAA.20.2][BBBB.0.0]`, where:
  * for a code point in an `@implicitweights A..B; BASE` range: `AAAA = BASE`,
    `BBBB = (cp − origin) | 8000`, with `origin` the smallest `A` among the ranges that share
    this BASE (the Tangut Supplement range 18D00..18D8F counts from 17000);
  * otherwise `AAAA = base + (cp >> 15)` and `BBBB = (cp & 7FFF) | 8000`, where `base` is
    FB40 for a code point in `@han-core`, FB80 for one in `@han-other`, and the directive's BASE
    (FBC0) for anything else, including unassigned code points, noncharacters and surrogates.

The `@implicitweights` ranges are tried first, in file order, and the first range that contains
the code point decides; then `@han-core`, then `@han-other`, then the `@unmapped` base. (The
supplied table's ranges do not overlap. Because file order can matter, two tables with the same
ranges in a different order are not the same table in the sense of 2.6.) The two CEs then go
through the per-CE steps of section 5 like any others, apart from the exception of 5.1.7: the
lead implicit CE's tertiary is changed by `@case-first upper`, for example.

The first CE of the pair is the *lead* implicit CE and the second the *trail* implicit CE
(5.1.7 treats them differently).

## 5. Comparison

Each string's CE list is built (section 4) with the run-time settings; the comparison then
uses as many levels as the strength asks for. Section 5.1 defines the result. Section 5.2
requires that the engine reach that result without reading more of the strings than it needs,
which changes how the lists are built and never what the comparison returns.

### 5.1 Level-by-level comparison

UTS #10, "Form Sort Keys" and "Compare Sort Keys" (7.3 and 7.4 in recent revisions). Build each string's sort key as a list of weight lists, one per level, then
compare level by level: at each level compare the weight lists lexicographically as unsigned
integers; a shorter list that is a prefix of the other is less; the first level that differs
decides. If all levels are equal and strength is identical, compare the NFD code point sequences
of the two strings as integers, a proper prefix being less. (This is NFD regardless of the
run-time decomposition setting.)

The levels that take part are `min(strength, L)`, where `L` is `@levels`, plus one more
(the quaternary) when the *shifted* setting is on and strength is at least 4. So strength 4 on
a 3-level table without shifted compares exactly as strength 3 does. The shifted
setting is defined for 3-level tables only; with `@levels 4` the table's fourth weight is the
quaternary and a request for shifted is an error. The error is raised when the settings are bound
to the table (creating the object that compares), never during a comparison.

For each CE of the list, in order, with weights `w1..w4` (missing ones 0):

#### 5.1.1 Non-ignorable (shifted off)

Append each non-zero `wk` to level `k`'s list. Zero weights add nothing.

#### 5.1.2 Shifted (shifted on)

UTS #10, "Variable Weighting" (section 4 in recent revisions), option "Shifted". Keep a flag *after-variable*, initially false. The
rule looks at each CE's weights after case-first (5.1.5) has been applied to its tertiary, and
only at levels 1 to 3: here a CE is *zero* when those three weights are all 0. So with
`@case-first off`, a CE `[.0.0.8000]` is a zero CE.

* A zero CE adds nothing and leaves the flag alone, whatever its flag.
* A variable CE (flag `*`) that is not zero: its quaternary becomes its primary, and levels 1 to
  3 add nothing; set after-variable. This holds for a variable CE whose primary is 0 as well (it
  then adds nothing at any level, and still sets the flag).
* A primary-ignorable CE while after-variable is set: adds nothing at any level.
* Any other CE: clear after-variable when its primary is non-zero; its quaternary is the
  maximum weight (larger than any primary: use 2^32 − 1; lead-byte reordering never applies to
  it); levels 1 to 3 as in 5.1.1.

Quaternary weights go to level 4's list, which then takes part when strength is at least 4.

#### Order of the level transforms

Per CE, before its weights are appended: case-first (5.1.5) on the tertiary; then, when shifted
is on, the shifted rule (5.1.2) on the result; then lead-byte reordering (5.1.7) on the primary,
or on the quaternary that came from a variable primary. A weight that is 0 after these steps adds
nothing (so a tertiary that `@case-first off` turns into 0 adds nothing). Then, on each level's finished
list, in this order: `@backwards-chars` (5.1.4), whole-level backwards (5.1.3), `@position`
(5.1.6). Each step works on the result of the one before.

#### 5.1.3 `@backwards 2`, or the run-time backwards setting

After the lists are built, reverse level 2's list, weight by weight (UTS #10's backward
secondary). The run-time backwards setting, when set, replaces `@backwards 2` only; it does not
change `@backwards-chars`. The element groups (5.1.4) are reversed with the list, so 5.1.6 sees
them in the new order.

#### 5.1.4 `@backwards-chars L set`

An *element group* is a run of CEs produced by one step of the loop in section 4, owned by one
code point:

* the CEs of one mapping form one group, owned by the first code point of the match (for a
  contraction, the first code point of its `lhs`, including after a discontiguous match; for a
  prefix context, `cp`);
* a `+` or `*+` flag ends the current group and begins a new one with the same owner;
* the CEs of an unmapped code point form one group, owned by that code point.

After the level L list is built, find each maximal run of consecutive groups whose owner is in
`set` (groups with no weight at level L still count as members, and still bound the run), and
reverse the order of the groups in the run, keeping each group's own weights in their order.
Groups outside such runs stay where they are.

#### 5.1.5 `@case-first`

The tertiary weight's two highest bits (of 16) are case bits. With `off`, clear them before
use. With `upper`, invert them (XOR C000). With `lower`, the default, use them as they are. A tertiary of 0
stays 0.

#### 5.1.6 `@position L`

After the steps before it (see the order above), rebuild level L's list, grouped as in 5.1.4, as: for each element group
that has at least one weight at level L, first the number `1 + k`, where `k` is the number of
groups immediately before it with no weight at level L (counting from the previous group that
had one, or from the start), then its weights. Groups with no weight contribute nothing of their
own.

#### 5.1.7 `@reorder-leads`

The table's *primary width* is 16 bits when every primary it lists, and every primary its
unmapped rule (4.5) can produce, fits in 16 bits; otherwise 32. A primary's *lead byte* is its
top 8 bits at that width (so `0052` has lead byte `00` and `FB40` has `FB` in a 16-bit table).
Each `XX>YY` replaces lead byte `XX` with `YY` and keeps the rest of the weight. Apply the map to
every non-zero primary, and to every quaternary that came from a variable primary, before the
weights are appended, with one exception: the trail implicit CE of an unmapped code point (the
`BBBB` of 4.5) is never mapped. Its primary only orders code points under one lead implicit CE,
and the lead implicit CE (`AAAA`) is mapped like any other primary. The maximum quaternary of
5.1.2 is not mapped either.

The map must be a permutation: no `XX` twice, no `YY` twice, and the set of `YY` equal to the set
of `XX`; otherwise it is a load error. Lead byte `00` must not appear on either side, which is
also a load error: mapping a lead byte to `00` could turn a primary such as `0300` into 0, and a
weight of 0 means "ignorable". Lead bytes not listed are unchanged.

In a table with 32-bit primaries, every primary below `01000000` has lead byte `00` and so
cannot be moved. That is intended, and it includes the implicit weights of 4.5 when their bases
are 16-bit values (`FB40`, `FB80`, the default `FBC0`): they then sort below every primary of
`01000000` or more, as they did before any reordering. A 32-bit table that wants its unmapped
code points elsewhere, or movable, gives full-width bases in `@unmapped` and `@implicitweights`
(`@unmapped uca FBC00000`, for example); `base + (cp >> 15)` then has lead byte `FB`. The
`@han-core` and `@han-other` bases are fixed at `FB40` and `FB80` and are not widened.

### 5.2 Deciding early (must)

Most comparisons in a sort are decided by the first few characters, so a comparison must not
cost a pass over both strings when the primary level settles it near the start.

**The rule.** When level 1 has no list transform (the table has neither `@backwards-chars 1`
nor `@position 1`), `compare` builds the two strings' primary weights side by side, a step of
section 4 at a time, and returns as soon as the two primary lists differ: at the first position
where both have a weight and the weights differ, or where one string has ended and the other
has a further primary. The work done is then bounded by how far into the strings that position
lies, not by their length. Only when the primary lists are equal to the end does the engine
need the whole of both strings, and the lower levels.

**Why this is safe.** By 5.1 the first level that differs decides, and level 1 is compared
first, front to back. Nothing after the first primary difference can change the result: every
per-CE step (case-first, the shifted rule, lead-byte reordering) acts on one CE as it is
produced, and the steps of section 4 only look a bounded distance ahead (to the end of a
contraction, of a run of combining marks, or one code point for pre-vowel reordering). The list
transforms of levels 2 to 4 do not matter here, because those levels are reached only when
level 1 is equal throughout.

**What it needs.**

* Normalization (section 3) and pre-vowel reordering (4.1) done piecewise, up to the next
  point that later text cannot affect (a starter that follows the current run of marks), and
  no further than the lookup needs. Normalizing or decoding the whole of a string first does
  not meet the rule.
* The weights of the lower levels may be kept as they go by, or rebuilt in a second pass when
  level 1 turns out equal; either way, which is the implementer's choice, they must not be the
  reason the whole string is read.
* When level 1 does have a list transform, the rule does not apply and both lists are built
  in full.

The rule is about `compare`. Sort keys (section 6) are built in full by their nature, and keys
and comparisons still agree for every table and setting. No speed is required in absolute
terms, and none relative to any other collator: what is required is that the cost of a
comparison follows the position of the first primary difference.

## 6. Sort keys

The key is the concatenation, level by level in order, of each level's weights as big-endian
integers of a fixed width per level, followed by a separator smaller than any weight (a zero of
that width) between levels. The identical level, when present, appends the NFD code points as
big-endian 24-bit integers after a final separator. Byte-wise unsigned comparison of two keys
must give the same order as section 5. (The exact width is the implementer's choice, as long
as the order is preserved and the same table always gives the same key.)

## 7. Run-time settings

| Setting | Values | Notes |
|---|---|---|
| strength | 1 primary, 2 secondary, 3 tertiary, 4 quaternary, 5 identical | Quaternary (4) is only meaningful with shifted or a 4-level table. |
| decomposition | none, canonical, full | |
| shifted | off, on | 3-level tables only (section 5.1). |
| backwards | unset, off, on | Overrides `@backwards 2` when set. |

When the caller sets nothing, the settings are: strength 3 (tertiary), decomposition canonical,
shifted off, backwards unset. A value outside the table above (a strength of 0, say) is an error
raised when the settings are bound to the table, like shifted with a 4-level table.

A table plus settings must be usable from several threads at once without shared mutable
state, so that one loaded table serves a whole process.

## 8. Conformance data and checks

### 8.1 UCA conformance

`data/unicode/CollationTest_NON_IGNORABLE_SHORT.txt` and `CollationTest_SHIFTED_SHORT.txt`
(Unicode, UCA 15.1). Each non-comment line is a string as space-separated hex code points,
possibly followed by `;` and a comment. With the DUCET table, decomposition canonical,
strength 3 and shifted off for the first file, strength 4 and shifted on for the second, each
line must compare greater than or equal to the line before it; when equal, the NFD code point
sequences must be in non-decreasing order (the test's tie-break). Required: 180,158 and 196,497
ordered pairs respectively, all in order, and on both files the keys must order exactly as
`compare` does.

### 8.2 Unit tests

Everything the DUCET table does not exercise is checked by unit tests on small hand-made
tables: every directive of section 2.2 and every load error named in section 2 (those of 2.4
and 2.5 included), every rule of
sections 4 to 6, what `elements` reports under each setting and the iterator offsets
(section 9), the binary form if there is one, and use from several threads.

Deciding early (5.2) needs a test that a correct but full-pass comparison fails. With the DUCET
table and default settings, take a string `X` of 200,000 lower-case letters and the string `Y`
that is `X` in upper case, and compare (a) `"a" + X` with `"b" + Y`, which differ at level 1 in
the first code point, and (b) `X` with `Y`, which are equal at level 1 from start to end and
differ only at level 3, so that every engine has to read the whole of both. The two strings of
(b) have no code unit in common, so an engine that skips text the strings share (section 10)
gains nothing there, and the test measures only what 5.2 requires. Time many repetitions of
each. Comparison (a) must be at least 100 times faster than comparison (b); an engine that
follows 5.2 is thousands of times faster, so the test has a wide margin and does not depend on
the machine. Repeat with a combining mark after every letter of `X` and `Y`, and with decomposition
`none`. Also check that (a) allocates nothing. The
tests of sections 4 to 6 on hand-made tables each run through `compare` as well as through
keys, so that the early path is checked against the full one for every rule, with pairs that
differ at the first primary, at a later primary, only at a lower level, and not at all.

The end marker (2.2) needs, at least: a table without `@end`; with a mapping, a directive or a
second `@end` after it; with an argument on it; with comments and blank lines after it (valid);
and the supplied DUCET table cut at several line ends and in the middle of a line, as plain
text and gzip-compressed from the cut text, never loading. A gzip file cut short at several
byte positions must not load either.

Compressed and delta tables (2.4 to 2.6) need, at least:

* the supplied DUCET table gzip-compressed in memory by the test: it loads, has the same number
  of mappings, and gives the same key as the plain load for every string of both conformance
  files (or passes 8.1 again);
* a hand-made delta over a hand-made base for each rule of 2.5: replace, add, `@remove` (of a
  simple mapping, a contraction and a prefix context), a replaced directive, `@unset`,
  `@implicitweights` replaced as a set, `@backwards-chars` per level, a width change, and each
  load error; in each case compared with the equivalent full text written out by hand;
* a delta whose base was itself loaded from a delta;
* a delta over the supplied DUCET table that changes a few mappings, to show that a large base
  is not disturbed: deltas are loaded on one thread while another compares with the base, and
  the base passes a sample of 8.1 throughout and afterwards;
* the tool's round trip of 2.6 on hand-made pairs and on DUCET against a changed copy of it,
  and `strip` of DUCET loading identically to DUCET.

## 9. Required interface

Written without regard to language; the target profile says how these operations are spelled
on its platform (names, types, how errors are reported, how a table is freed).

* `table_load(bytes or path) → table`; `table_free`. The data may be gzip-compressed (2.4).
* `table_load(bytes or path, base table) → table` for a delta table (2.5). The base is a loaded
  table, not a path.
* `elements(table, settings, string) → CE list`, and an iterator form that also yields, for each
  CE, the index of the first UTF-16 unit of the code point sequence that produced it (its
  mapping's `lhs`, after reordering and consumption) and the index just past it. Substring
  matching with a collation (finding one string in another, prefix and suffix tests) needs
  those offsets. The offsets refer to the original string, not the normalized one: a code point that
  came from a decomposition maps to the unit range of the code point it came from. When a
  mapping consumed code points that are not adjacent in the original string (a discontiguous
  contraction, or code points moved by pre-vowel reordering), report the smallest range of
  original units that covers every code point consumed. No supplied data checks offsets;
  unit tests do.

  Both forms report each CE as the bound settings leave it after the per-CE steps of section 5
  (case-first, the shifted rule, lead-byte reordering, in that order), so that a caller matching
  substrings sees the weights that `compare` uses:
  * weights 1 to 3 are the transformed ones (a variable CE under shifted has all three 0, and so
    does a primary-ignorable CE silenced by the after-variable flag);
  * with shifted on, the fourth weight is the quaternary of 5.1.2: the (mapped) primary for a
    variable CE, the maximum weight for a CE of the "any other" kind, and 0 for a CE that adds
    nothing; with shifted off it is the weight the table gives, so 0 in a 3-level table;
  * the variable flag is reported as the table gives it. "Begins a group" is reported for the
    first CE of every mapping and of every unmapped pair, as well as for a CE flagged `+` or
    `*+`, so that a caller can rebuild the element groups of 5.1.4. All CEs of one mapping
    report the same range; for a prefix context that is the range of `cp` alone;
  * a CE that ends up all zero is still reported, with its offsets, so the ranges cover every
    code point of the string;
  * the steps that work on a level's finished list (5.1.3, 5.1.4, 5.1.6) are not applied, and
    strength does not remove weights: the caller ignores the levels it does not want.
* `compare(table, settings, a, b) → −1 | 0 | 1`.
* `key(table, settings, string) → bytes`.

Keys and comparisons must agree with each other for every table and every setting.

## 10. Notes for the implementation

These hold for every target. They are suggestions, not requirements, except where marked
*must*. The target profile adds the platform's own way of meeting them, and may turn a
suggestion into a requirement for its target.

* **Table representation.** Parse the text form once into flat arrays of fixed-width integers:
  a two-level index by code point giving an offset and count into one array of CEs; a
  contraction trie keyed by first code point; a small record of the directives. A versioned
  binary form of the same content, loadable with one read and no parsing, is welcome; define it
  yourself, version it, and keep the text form as the interchange format.
* **Delta tables.** The requirement is the result, not how it is reached. The simple way is to
  keep, in a loaded table, the parsed mappings and directives it was built from, merge the
  delta into a copy and build the flat arrays again; for a table the size of DUCET that is
  quick. Sharing the base's arrays and overlaying only the changed entries saves memory
  when many deltas of one base are loaded, and is welcome if it stays invisible: no lock, no
  mutable state shared between tables, and the same results. Do not hold the compressed bytes
  after load.
* **No allocation on the compare path.** Comparing two ordinary strings should not allocate
  from the heap: take the strings as views of the caller's memory without copying them, build
  CEs into a buffer on the stack or from a pool, and grow only for long strings. Stopping
  at the first primary difference is required (section 5.2). The same idea is welcome on the
  lower levels where they have no list transform, as a suggestion. A fast path for text whose
  code points all have simple one-CE mappings (plain ASCII or Latin, typically) helps more than
  anything else on ordinary data and is also a suggestion. Normalize lazily: a string whose code points are all below 0080 needs no
  decomposition, and many strings are such. (Not below 0300: 53 of 00C0..00FF have canonical
  decompositions, and 14 of 00A0..00BF have compatibility ones, which matter only under `full`.)
* **Where the time goes (informative).** These three observations come from measuring
  implementations of this specification. None is a requirement, and no speed is required.
  * *Shared prefixes are the expensive case.* Strings being sorted are often alike at the
    start: names, paths, titles, identifiers. Stopping early (5.2) does not help two strings
    until they differ, so for such data the time is the cost of each code point on the way
    there, in both strings. That cost per code point matters more than the fixed cost of
    starting a comparison. Measure it on its own (the time for two long strings that differ
    only at the end, divided by their length), and look there first: the decode, the
    normalization check, the table lookup and the append of one CE should each be a few
    instructions for a code point that has a simple mapping and needs no decomposition.
  * *A fast path for simple text.* Most text in most uses is plain ASCII or Latin letters,
    each with a single CE, no contraction starting from it and no decomposition. A loop that
    handles a run of such code points directly, and falls back to the general step at the
    first code point that is anything else, pays for itself many times over. Which code points
    qualify can be worked out from the table at load. A comparison can also skip a common
    prefix of identical code units cheaply before any lookup, provided it then backs up to a
    point that later text cannot affect (the start of the last contraction, run of combining
    marks or prefix context it may have cut into).
  * *Keys want their own straight path.* The piecewise reading that 5.2 needs costs more per
    code point than a single pass, and a sort key always needs the whole string. If keys are
    built by running the comparison's incremental reader to the end, they will be slower than
    they need to be. A plain whole-string pass for keys (and for `elements`) alongside the
    incremental one for `compare` is worth the second code path; the tests of section 8 already
    require that the two agree.
* **Keys.** Write into a buffer the caller supplies and return the number of bytes needed, so
  that the caller can retry with a larger one; also offer a convenience form that allocates the
  key.
* **Inner loops.** Keep them free of whatever is slow on the platform: dynamic dispatch,
  closures, per-element allocation, bounds checks that can be hoisted. CEs are plain values,
  not objects with identity.
* **Thread safety (must).** A loaded table is immutable after load; all per-call state is on
  the stack or in caller-owned or pooled buffers.
* **Strings (must).** Input is a run of code units with a length, never terminated by a zero
  unit, which is a legal character. In UTF-16, unpaired surrogates are ordinary.
* **Errors (must).** Malformed tables are rejected at load with a message; strings are never
  rejected.
* **Targets (must).** The target profile names the language, the runtime or compiler versions
  and the platforms to support. Every one it marks as required is built and tested: the test
  runner runs on each, and the results of section 8 are reported for each and not only for the
  newest. If one cannot be run where the tests run, say so in the results rather than leaving
  it out silently. The engine needs no dependency beyond the platform's standard library,
  unless the profile allows one.
* **Build.** No warnings at the strictest setting the profile names, a test runner that reads
  the files of section 8 and prints the counts in the same form as this document's conformance
  targets, and a benchmark that reports compares per second and keys per second, and the two timings of the
  early-decision test of section 8.2. Random words differ in their first letter or two and
  flatter any engine that stops early, so the benchmark should also have a corpus of strings
  that share prefixes (sorted names or paths, or one list of words compared with a copy whose
  last letters are changed) and should report the cost per code point there.
