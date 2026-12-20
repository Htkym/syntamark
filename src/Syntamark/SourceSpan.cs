using System;

namespace Syntamark;

/// <summary>
/// A half-open range over source text in UTF-16 code units.
/// <see cref="Start"/> is 0-based and <see cref="Length"/> counts
/// <see langword="char"/> values, so surrogate pairs occupy two units.
/// Human-facing line/column rendering keeps the existing 1-based contract
/// via <see cref="TextCoordinateIndex"/>.
/// </summary>
public readonly record struct SourceSpan
{
    /// <summary>Creates a span.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/>, <paramref name="length"/> or the resulting end is outside the nonnegative Int32 range.</exception>
    public SourceSpan(int start, int length)
    {
        if (start < 0)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > int.MaxValue - start)
            throw new ArgumentOutOfRangeException(nameof(length));
        Start = start;
        Length = length;
    }

    /// <summary>An empty span.</summary>
    public static SourceSpan Empty { get; } = new(0, 0);

    /// <summary>0-based start offset in UTF-16 code units.</summary>
    public int Start { get; }

    /// <summary>Covered length in UTF-16 code units.</summary>
    public int Length { get; }

    /// <summary>Creates a span from a Markdig-style inclusive start/end pair.</summary>
    public static SourceSpan FromInclusiveStartEnd(int start, int end) =>
        end < start ? Empty : new SourceSpan(start, checked(end - start + 1));

    /// <summary>One past the last covered unit.</summary>
    public int End => Start + Length;

    /// <summary>Whether the span covers no units.</summary>
    public bool IsEmpty => Length == 0;

    /// <summary>Whether the offset falls inside the half-open range.</summary>
    public bool Contains(int offset) => offset >= Start && offset < End;

    /// <summary>Shifts the span by the given offset (for example, a body start offset).</summary>
    /// <remarks>Empty spans keep their zero length but move with the offset.</remarks>
    public SourceSpan Shift(int offset) => new(checked(Start + offset), Length);

}
