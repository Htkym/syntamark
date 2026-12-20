using System;
using System.Collections.Generic;
using System.Text;

namespace Syntamark;

/// <summary>Indexes original UTF-16 offsets, one-based lines and columns, Unicode scalars and UTF-8 bytes.</summary>
public sealed class TextCoordinateIndex
{
    private readonly string raw;
    private readonly int[] lineStarts;
    private readonly Boundary[] boundaries;
    private readonly bool normalize;
    private readonly bool malformed;

    private readonly record struct Boundary(int Utf16, int Scalar, int Utf8);
    private enum Unit { Utf16, Scalar, Utf8 }

    /// <summary>With normalization, omit one initial BOM and count CRLF and CR as LF in text, scalar and byte coordinates.</summary>
    public TextCoordinateIndex(string raw, bool normalize = false)
    {
        this.raw = raw ?? throw new ArgumentNullException(nameof(raw));
        this.normalize = normalize;
        var start = normalize && raw.Length != 0 && raw[0] == '\uFEFF' ? 1 : 0;
        var lines = new List<int> { start };
        List<Boundary>? changes = null;
        StringBuilder? normalized = null;
        var copyStart = start;
        var scalars = 0;
        var bytes = 0;
        for (var offset = start; offset < raw.Length;)
        {
            var first = offset;
            var c = raw[offset++];
            var width = c < 0x80 ? 1 : c < 0x800 ? 2 : 3;
            if (c is '\r' or '\n')
            {
                var pair = c == '\r' && offset < raw.Length && raw[offset] == '\n';
                if (normalize && c == '\r')
                {
                    normalized ??= new StringBuilder(raw.Length - start);
                    normalized.Append(raw, copyStart, first - copyStart).Append('\n');
                    if (pair)
                        offset++;
                    copyStart = offset;
                }
                if (normalize || !pair)
                    lines.Add(offset);
            }
            else if (char.IsSurrogate(c))
            {
                if (char.IsSurrogatePair(raw, first))
                {
                    offset++;
                    width = 4;
                }
                else if (normalize)
                    throw new ArgumentException("Normalization requires well-formed Unicode.", nameof(raw));
                else
                    malformed = true;
            }
            scalars++;
            bytes = checked(bytes + width);
            if (width != 1 || offset - first != 1)
                (changes ??= new()).Add(new(offset, scalars, bytes));
        }
        Text = normalized is null ? start == 0 ? raw : raw.Substring(start)
            : normalized.Append(raw, copyStart, raw.Length - copyStart).ToString();
        lineStarts = lines.ToArray();
        boundaries = changes?.ToArray() ?? Array.Empty<Boundary>();
        UnicodeScalarLength = scalars;
        Utf8ByteLength = bytes;
    }

    /// <summary>The original string or its normalized view.</summary>
    public string Text { get; }

    public int LineCount => lineStarts.Length;
    public int UnicodeScalarLength { get; }
    public int Utf8ByteLength { get; }

    /// <summary>Resolves an original UTF-16 offset. In unnormalized CRLF, the LF occupies the last column of the preceding line.</summary>
    public MarkdownLinePosition GetLinePosition(int utf16Offset)
    {
        ValidateOffset(utf16Offset);
        var line = Array.BinarySearch(lineStarts, utf16Offset);
        if (line < 0)
            line = ~line - 1;
        return new(line + 1, utf16Offset - lineStarts[line] + 1);
    }

    /// <summary>Resolves a one-based line and UTF-16 column to the original UTF-16 offset.</summary>
    public int GetUtf16Offset(MarkdownLinePosition position)
    {
        if (position.Line < 1 || position.Line > LineCount || position.Column < 1)
            throw new ArgumentOutOfRangeException(nameof(position));
        var start = lineStarts[position.Line - 1];
        var last = position.Line < LineCount ? lineStarts[position.Line] - 1 : raw.Length;
        if (position.Column - 1 > last - start)
            throw new ArgumentOutOfRangeException(nameof(position));
        var offset = start + (position.Column - 1);
        ValidateOffset(offset);
        return offset;
    }

    /// <summary>Returns the original UTF-16 extent of a one-based line, excluding the line terminator.</summary>
    public SourceSpan ToRawLine(int oneBasedLine)
    {
        if (oneBasedLine < 1 || oneBasedLine > LineCount)
            throw new ArgumentOutOfRangeException(nameof(oneBasedLine));
        var start = lineStarts[oneBasedLine - 1];
        var end = raw.Length;
        if (oneBasedLine < LineCount)
        {
            end = lineStarts[oneBasedLine] - 1;
            if (raw[end] == '\n' && end > start && raw[end - 1] == '\r')
                end--;
        }
        return new(start, end - start);
    }

    /// <summary>Maps a zero-based Unicode scalar range to the original UTF-16 extent.</summary>
    public SourceSpan ToRaw(int scalarStart, int scalarLength)
    {
        var start = ToUtf16Offset(scalarStart);
        if (scalarLength < 0 || scalarLength > UnicodeScalarLength - scalarStart)
            throw new ArgumentOutOfRangeException(nameof(scalarLength));
        return new(start, ToUtf16Offset(scalarStart + scalarLength) - start);
    }

    /// <summary>Maps a zero-based Unicode scalar boundary in Text to an original UTF-16 offset.</summary>
    public int ToUtf16Offset(int unicodeScalarOffset)
    {
        if (unicodeScalarOffset < 0 || unicodeScalarOffset > UnicodeScalarLength)
            throw new ArgumentOutOfRangeException(nameof(unicodeScalarOffset));
        var point = Find(unicodeScalarOffset, Unit.Scalar);
        return point.Utf16 + (unicodeScalarOffset - point.Scalar);
    }

    /// <summary>Maps an original UTF-16 scalar boundary to a zero-based Unicode scalar offset in Text.</summary>
    public int ToUnicodeScalarOffset(int utf16Offset)
    {
        var point = AtScalarBoundary(utf16Offset);
        return point.Scalar + (utf16Offset - point.Utf16);
    }

    /// <summary>Maps an original UTF-16 scalar boundary to a zero-based UTF-8 byte offset in Text.</summary>
    public int ToUtf8ByteOffset(int utf16Offset)
    {
        var point = AtScalarBoundary(utf16Offset);
        return point.Utf8 + (utf16Offset - point.Utf16);
    }

    /// <summary>Maps a zero-based UTF-8 byte boundary in Text to the original UTF-16 offset. Continuation bytes are rejected.</summary>
    public int FromUtf8ByteOffset(int byteOffset)
    {
        if (byteOffset < 0 || byteOffset > Utf8ByteLength)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        var point = Find(byteOffset, Unit.Utf8);
        var offset = point.Utf16 + (byteOffset - point.Utf8);
        if (offset > raw.Length || ToUtf8ByteOffset(offset) != byteOffset)
            throw new ArgumentException("The byte offset splits a UTF-8 sequence.", nameof(byteOffset));
        return offset;
    }

    private void ValidateOffset(int utf16Offset)
    {
        if (utf16Offset < lineStarts[0] || utf16Offset > raw.Length)
            throw new ArgumentOutOfRangeException(nameof(utf16Offset));
        if (normalize && utf16Offset > 0 && utf16Offset < raw.Length
            && raw[utf16Offset] == '\n' && raw[utf16Offset - 1] == '\r')
            throw new ArgumentException("The offset splits a normalized CRLF.", nameof(utf16Offset));
    }

    private Boundary AtScalarBoundary(int utf16Offset)
    {
        ValidateOffset(utf16Offset);
        if (utf16Offset < raw.Length && char.IsLowSurrogate(raw[utf16Offset]))
            throw new ArgumentException("The offset splits a surrogate pair.", nameof(utf16Offset));
        return Find(utf16Offset, Unit.Utf16);
    }

    private Boundary Find(int offset, Unit unit)
    {
        if (malformed)
            throw new InvalidOperationException("Scalar and byte conversions require well-formed Unicode.");
        var low = 0;
        var high = boundaries.Length;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            var point = boundaries[mid];
            var value = unit switch
            {
                Unit.Utf16 => point.Utf16,
                Unit.Scalar => point.Scalar,
                _ => point.Utf8,
            };
            if (value <= offset)
                low = mid + 1;
            else
                high = mid;
        }
        return low == 0 ? new(lineStarts[0], 0, 0) : boundaries[low - 1];
    }
}
