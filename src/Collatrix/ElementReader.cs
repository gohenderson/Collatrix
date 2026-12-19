// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace Collatrix;

/// <summary>
/// Reads a string's collation elements from front to back (SPEC.md section 4), looking no further
/// ahead than the current lookup needs. Normalized code points wait in a queue that starts on the
/// caller's stack and moves to a pooled array only for long runs of marks.
/// </summary>
internal ref struct ElementReader
{
    /// <summary>A queue length that ordinary text does not exceed.</summary>
    public const int UsualQueue = 16;

    /// <summary>Runs of marks longer than this are sorted by counting and searched by bisection.</summary>
    private const int LongRun = 32;

    private readonly TableLayout _layout;
    private readonly ReadOnlySpan<char> _text;
    private readonly uint _notPlain;
    private readonly Decomposition _decomposition;
    private readonly int _firstDecomposed;
    private readonly bool _isShifted;
    private readonly bool _hasPrevowels;

    private Span<QueuedPoint> _queue;
    private QueuedPoint[]? _rented;

    // [0, _head) is kept only for prefix contexts; [_head, _ready) can be looked up; [_ready,
    // _count) is normalized but still has to pass pre-vowel reordering. _position is the first
    // unit not yet in the queue.
    private int _head;
    private int _ready;
    private int _count;
    private int _position;

    // The latest long run of marks, in canonical order.
    private int _longRunStart;
    private int _longRunEnd;

    // The elements of the current match that have not been handed out.
    private int _next;
    private int _remaining;
    private bool _isUnmapped;
    private bool _isFirstOfMatch;
    private CollationElement _lead;
    private CollationElement _trail;
    private bool _afterVariable;

    public ElementReader(BoundTable table, ReadOnlySpan<char> text, int position, Span<QueuedPoint> queue)
        : this(table.Layout, text, position, queue, table.Decomposition, table.IsShifted, table.NotPlain)
    {
    }

    public ElementReader(
        TableLayout layout,
        ReadOnlySpan<char> text,
        int position,
        Span<QueuedPoint> queue,
        Decomposition decomposition,
        bool isShifted,
        uint notPlain)
    {
        this = default;
        _layout = layout;
        _text = text;
        _position = position;
        _queue = queue;
        _decomposition = decomposition;
        _firstDecomposed = decomposition == Decomposition.Full ? NormalizationData.FirstFull : NormalizationData.FirstCanonical;
        _isShifted = isShifted;
        _notPlain = notPlain;
        _hasPrevowels = layout.Rules.Prevowels is not null;
    }

    /// <summary>The first unit of the original string that the latest element came from.</summary>
    public int Start { get; private set; }

    /// <summary>The position just past the last unit that the latest element came from.</summary>
    public int End { get; private set; }

    /// <summary>The code point that owns the latest element's group (section 5.1.4).</summary>
    public int Owner { get; private set; }

    /// <summary>Gives back the pooled array, if one was taken.</summary>
    public void Dispose()
    {
        if (_rented is { } rented)
        {
            _rented = null;
            _queue = default;
            ArrayPool<QueuedPoint>.Shared.Return(rented);
        }
    }

    /// <summary>The next non-zero weight of a level, or 0 at the end of the string.</summary>
    public uint NextWeight(int level)
    {
        while (true)
        {
            CollationElement element;
            int plain = NextPlain();
            if (plain >= 0)
            {
                element = _layout.Elements[plain];
                if (level == 4 && _isShifted)
                {
                    return uint.MaxValue;
                }
            }
            else if (!NextElement(out element))
            {
                return 0;
            }

            uint weight = level switch
            {
                1 => element.W1,
                2 => element.W2,
                3 => element.W3,
                _ => element.W4,
            };
            if (weight != 0)
            {
                return weight;
            }
        }
    }

    /// <summary>
    /// When the next code point is plain and nothing is waiting, the index of its element, which
    /// under the shifted setting has the largest quaternary; otherwise -1, with nothing read.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int NextPlain()
    {
        if (_remaining != 0 || _head != _count || _position >= _text.Length)
        {
            return -1;
        }

        uint cell = _layout.CellOf(_text[_position]);
        if (!_layout.IsPlainAt(_text, _position, cell, _notPlain))
        {
            return -1;
        }

        // A plain code point is in no prefix context, so nothing before it matters again.
        _head = _ready = _count = 0;
        _position++;
        _afterVariable = false;
        return (int)(cell & TableLayout.IndexMask);
    }

    /// <summary>The next element after the per-element steps of section 5.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NextElement(out CollationElement element)
    {
        if (_remaining == 0 && !MatchNext())
        {
            element = default;
            return false;
        }

        _remaining--;
        if (_isUnmapped)
        {
            element = _isFirstOfMatch ? _lead : _trail;
        }
        else
        {
            element = _layout.Elements[_next++];
        }

        if (_isFirstOfMatch)
        {
            _isFirstOfMatch = false;
            element = element.WithBeginsGroup(true);
        }

        if (_isShifted)
        {
            element = Shift(element);
        }

        return true;
    }

    /// <summary>The next code point after normalization alone, or -1 at the end of the string.</summary>
    public int NextNormalized()
    {
        if (_head == _count)
        {
            if (_position >= _text.Length)
            {
                return -1;
            }

            _head = _count = 0;
            FillSegment();
        }

        return _queue[_head++].CodePoint;
    }

    /// <summary>The shifted rule of section 5.1.2.</summary>
    private CollationElement Shift(CollationElement element)
    {
        if ((element.W1 | element.W2 | element.W3) == 0)
        {
            return new CollationElement(0, 0, 0, 0, element.IsVariable, element.BeginsGroup);
        }

        if (element.IsVariable)
        {
            _afterVariable = true;
            return new CollationElement(0, 0, 0, element.W1, true, element.BeginsGroup);
        }

        if (element.W1 != 0)
        {
            _afterVariable = false;
        }
        else if (_afterVariable)
        {
            return new CollationElement(0, 0, 0, 0, false, element.BeginsGroup);
        }

        return new CollationElement(element.W1, element.W2, element.W3, uint.MaxValue, false, element.BeginsGroup);
    }

    /// <summary>One step of the loop of section 4: the next match, or the unmapped rule.</summary>
    private bool MatchNext()
    {
        if (_head == _count && _position < _text.Length)
        {
            char unit = _text[_position];
            uint cell = _layout.CellOf(unit);
            if (_layout.IsPlainAt(_text, _position, cell, _notPlain))
            {
                // A plain code point is in no prefix context, so nothing before it matters again.
                _head = _ready = _count = 0;
                Start = _position;
                End = ++_position;
                Owner = unit;
                TakeElements((int)(cell & TableLayout.IndexMask), 1);
                return true;
            }
        }

        DropUsed();
        if (!Prepare(_head))
        {
            return false;
        }

        MatchQueued();
        return true;
    }

    private void MatchQueued()
    {
        var first = _queue[_head];
        Start = first.Start;
        End = first.End;
        Owner = first.CodePoint;

        uint cell = _layout.CellOf(first.CodePoint);
        if ((cell & TableLayout.IsOpening) != 0)
        {
            var opening = _layout.OpeningOf(first.CodePoint);
            if (opening.Contexts >= 0 && MatchContext(opening.Contexts))
            {
                Advance(_head);
                return;
            }

            if (MatchSequence(opening.Sequences))
            {
                return;
            }
        }
        else
        {
            int count = (int)((cell >> TableLayout.CountShift) & TableLayout.CountMask);
            if (count != 0)
            {
                TakeElements((int)(cell & TableLayout.IndexMask), count);
                Advance(_head);
                return;
            }
        }

        _layout.Unmapped(first.CodePoint, out _lead, out _trail);
        _isUnmapped = true;
        _isFirstOfMatch = true;
        _remaining = 2;
        Advance(_head);
    }

    private void TakeElements(int start, int count)
    {
        _next = start;
        _remaining = count;
        _isUnmapped = false;
        _isFirstOfMatch = true;
    }

    /// <summary>The longest prefix context that ends just before the head (section 4.4).</summary>
    private bool MatchContext(int node)
    {
        int longest = -1;
        for (int i = _head - 1; i >= 0; i--)
        {
            if (_queue[i].IsConsumed)
            {
                continue;
            }

            node = _layout.Follow(node, _queue[i].CodePoint);
            if (node < 0)
            {
                break;
            }

            if (_layout.Nodes[node].ElementCount != 0)
            {
                longest = node;
            }
        }

        if (longest < 0)
        {
            return false;
        }

        TakeElements(_layout.Nodes[longest].ElementStart, _layout.Nodes[longest].ElementCount);
        return true;
    }

    /// <summary>Contractions and the simple mapping from the head onwards (section 4.3).</summary>
    private bool MatchSequence(int node)
    {
        int matched = node;
        int last = _head;
        for (int at = _head; _layout.Nodes[node].EdgeCount != 0;)
        {
            at = After(at);
            if (at < 0)
            {
                break;
            }

            node = _layout.Follow(node, _queue[at].CodePoint);
            if (node < 0)
            {
                break;
            }

            if (_layout.Nodes[node].ElementCount != 0)
            {
                matched = node;
                last = at;
            }
        }

        for (int at = _head + 1; at <= last; at++)
        {
            if (!_queue[at].IsConsumed)
            {
                Cover(_queue[at]);
            }
        }

        if (_layout.Rules.Discontiguous && _layout.Nodes[matched].EdgeCount != 0)
        {
            matched = ExtendOverMarks(matched, last);
        }

        var result = _layout.Nodes[matched];
        if (result.ElementCount == 0)
        {
            return false;
        }

        TakeElements(result.ElementStart, result.ElementCount);
        Advance(last);
        return true;
    }

    /// <summary>UTS #10 steps S2.1.1 to S2.1.3: marks that extend the match past others.</summary>
    private int ExtendOverMarks(int matched, int last)
    {
        byte highestSkipped = 0;
        int at = last;
        while (_layout.Nodes[matched].EdgeCount != 0)
        {
            at = After(at);
            if (at < 0 || _queue[at].CombiningClass == 0)
            {
                break;
            }

            if (_queue[at].CombiningClass <= highestSkipped)
            {
                at = LastBlocked(at, highestSkipped);
                continue;
            }

            int extended = _layout.Follow(matched, _queue[at].CodePoint);
            if (extended >= 0 && _layout.Nodes[extended].ElementCount != 0)
            {
                matched = extended;
                _queue[at].IsConsumed = true;
                Cover(_queue[at]);
            }
            else
            {
                highestSkipped = _queue[at].CombiningClass;
            }
        }

        return matched;
    }

    /// <summary>
    /// A blocked position from which the walk can go on: in a long ordered run, the last one whose
    /// class is not above the highest skipped, so that a walk does not visit each mark of the run.
    /// </summary>
    private readonly int LastBlocked(int at, byte highestSkipped)
    {
        if (at < _longRunStart || at >= _longRunEnd)
        {
            return at;
        }

        int low = at;
        int high = _longRunEnd - 1;
        while (low < high)
        {
            int middle = (low + high + 1) >> 1;
            if (_queue[middle].CombiningClass <= highestSkipped)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    private void Cover(in QueuedPoint point)
    {
        Start = Math.Min(Start, point.Start);
        End = Math.Max(End, point.End);
    }

    /// <summary>The next queued position not consumed out of order, or -1 at the end.</summary>
    private int After(int at)
    {
        do
        {
            at++;
            if (!Prepare(at))
            {
                return -1;
            }
        }
        while (_queue[at].IsConsumed);
        return at;
    }

    /// <summary>Moves the head past the end of a match and past code points already consumed.</summary>
    private void Advance(int last)
    {
        _head = last + 1;
        while (_head < _count && _queue[_head].IsConsumed)
        {
            _head++;
        }
    }

    /// <summary>Makes sure a queue position holds a code point ready for lookup, if the string has one.</summary>
    private bool Prepare(int at)
    {
        while (at >= _ready)
        {
            if (_ready == _count)
            {
                if (_position >= _text.Length)
                {
                    return false;
                }

                FillSegment();
            }

            if (_hasPrevowels)
            {
                ReorderPrevowel();
            }
            else
            {
                _ready = _count;
            }
        }

        return true;
    }

    /// <summary>One step of the scan of section 4.1.</summary>
    private void ReorderPrevowel()
    {
        if ((_layout.RolesOf(_queue[_ready].CodePoint) & TableLayout.Prevowel) != 0)
        {
            if (_ready + 1 == _count && _position < _text.Length)
            {
                FillSegment();
            }

            if (_ready + 1 < _count && TakesPrevowel(_queue[_ready + 1].CodePoint))
            {
                var prevowel = _queue[_ready];
                _queue[_ready] = _queue[_ready + 1];
                _queue[_ready + 1] = prevowel;
                _ready++;
            }
        }

        _ready++;
    }

    private readonly bool TakesPrevowel(int codePoint)
    {
        byte roles = _layout.RolesOf(codePoint);
        return _layout.Rules.PrevowelFollowers is null
            ? (roles & TableLayout.Prevowel) == 0
            : (roles & TableLayout.PrevowelFollower) != 0;
    }

    /// <summary>Frees the part of the queue that no later step can look at.</summary>
    private void DropUsed()
    {
        int kept = _layout.LongestContext;
        if (_head == _count && kept == 0)
        {
            _head = _ready = _count = 0;
            return;
        }

        if (_head <= kept + (_queue.Length / 2))
        {
            return;
        }

        int from = _head;
        for (int left = kept; from > 0 && left > 0;)
        {
            from--;
            left -= _queue[from].IsConsumed ? 0 : 1;
        }

        int to = 0;
        for (int i = from; i < _head; i++)
        {
            if (!_queue[i].IsConsumed)
            {
                _queue[to++] = _queue[i];
            }
        }

        _queue.Slice(_head, _count - _head).CopyTo(_queue.Slice(to));
        int moved = _head - to;
        _head = to;
        _ready -= moved;
        _count -= moved;
        _longRunStart = Math.Max(to, _longRunStart - moved);
        _longRunEnd -= moved;
    }

    /// <summary>
    /// Normalizes up to the next point that later text cannot affect: with decomposition, a starter
    /// and the marks after it; without, one code point.
    /// </summary>
    private void FillSegment()
    {
        int begin = _count;
        bool isOrdered = true;
        while (_position < _text.Length)
        {
            int codePoint = CodePoints.Read(_text, _position, out int next);
            if (_decomposition == Decomposition.None)
            {
                Enqueue(codePoint, NormalizationData.ClassOf(codePoint), next);
                _position = next;
                return;
            }

            if (codePoint < _firstDecomposed)
            {
                if (_count > begin)
                {
                    break;
                }

                Enqueue(codePoint, 0, next);
            }
            else if (NormalizationData.IsHangulSyllable(codePoint))
            {
                if (_count > begin)
                {
                    break;
                }

                NormalizationData.DecomposeHangul(codePoint, out int leading, out int vowel, out int trailing);
                Enqueue(leading, 0, next);
                Enqueue(vowel, 0, next);
                if (trailing != 0)
                {
                    Enqueue(trailing, 0, next);
                }
            }
            else
            {
                var points = NormalizationData.Decompose(codePoint, _decomposition == Decomposition.Full);
                byte combiningClass = NormalizationData.ClassOf(points.IsEmpty ? codePoint : points[0]);
                if (combiningClass == 0 && _count > begin)
                {
                    break;
                }

                if (points.IsEmpty)
                {
                    isOrdered &= EnqueueOrdered(codePoint, combiningClass, next, begin);
                }

                foreach (int point in points)
                {
                    isOrdered &= EnqueueOrdered(point, NormalizationData.ClassOf(point), next, begin);
                }
            }

            _position = next;
        }

        if (!isOrdered || _count - begin > LongRun)
        {
            OrderMarks(begin);
        }
    }

    private bool EnqueueOrdered(int codePoint, byte combiningClass, int next, int begin)
    {
        bool follows = combiningClass == 0 || _count == begin || _queue[_count - 1].CombiningClass <= combiningClass;
        Enqueue(codePoint, combiningClass, next);
        return follows;
    }

    private void Enqueue(int codePoint, byte combiningClass, int next)
    {
        if (_count == _queue.Length)
        {
            Grow();
        }

        _queue[_count++] = new QueuedPoint(codePoint, combiningClass, _position, next);
    }

    private void Grow()
    {
        var larger = ArrayPool<QueuedPoint>.Shared.Rent(Math.Max(UsualQueue, _queue.Length * 2));
        _queue.Slice(0, _count).CopyTo(larger);
        if (_rented is { } rented)
        {
            ArrayPool<QueuedPoint>.Shared.Return(rented);
        }

        _rented = larger;
        _queue = larger;
    }

    /// <summary>The canonical ordering algorithm over the queue from a position on (UAX #15).</summary>
    private void OrderMarks(int begin)
    {
        int at = begin;
        while (at < _count)
        {
            if (_queue[at].CombiningClass == 0)
            {
                at++;
                continue;
            }

            int end = at + 1;
            while (end < _count && _queue[end].CombiningClass != 0)
            {
                end++;
            }

            var run = _queue.Slice(at, end - at);
            if (run.Length > LongRun)
            {
                OrderByCounting(run);
                if (!_hasPrevowels)
                {
                    _longRunStart = at;
                    _longRunEnd = end;
                }
            }
            else
            {
                OrderByInsertion(run);
            }

            at = end;
        }
    }

    private static void OrderByInsertion(Span<QueuedPoint> run)
    {
        for (int i = 1; i < run.Length; i++)
        {
            var point = run[i];
            int to = i;
            while (to > 0 && run[to - 1].CombiningClass > point.CombiningClass)
            {
                run[to] = run[to - 1];
                to--;
            }

            run[to] = point;
        }
    }

    private static void OrderByCounting(Span<QueuedPoint> run)
    {
        Span<int> starts = stackalloc int[257];
        starts.Clear();
        foreach (ref readonly var point in run)
        {
            starts[point.CombiningClass + 1]++;
        }

        for (int i = 1; i < starts.Length; i++)
        {
            starts[i] += starts[i - 1];
        }

        var ordered = ArrayPool<QueuedPoint>.Shared.Rent(run.Length);
        foreach (ref readonly var point in run)
        {
            ordered[starts[point.CombiningClass]++] = point;
        }

        ordered.AsSpan(0, run.Length).CopyTo(run);
        ArrayPool<QueuedPoint>.Shared.Return(ordered);
    }
}

/// <summary>A normalized code point with the units of the original string it came from.</summary>
internal struct QueuedPoint
{
    public readonly int CodePoint;
    public readonly int Start;
    public readonly int End;
    public readonly byte CombiningClass;

    /// <summary>Whether a discontiguous match that began earlier has taken it.</summary>
    public bool IsConsumed;

    public QueuedPoint(int codePoint, byte combiningClass, int start, int end)
    {
        CodePoint = codePoint;
        Start = start;
        End = end;
        CombiningClass = combiningClass;
        IsConsumed = false;
    }
}
