using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

internal readonly struct TextSlice
{
    private readonly object source;
    private readonly int start;
    internal int Length { get; }
    internal bool Missing => source is null;

    internal int IndexOf(char c, int offset) => IndexOf(c, offset, Length - offset);
    internal int IndexOf(char c, int offset, int count)
    {
        var found = Slice(offset, count).IndexOf(c);
        return found < 0 ? -1 : found + offset;
    }

    private TextSlice(object source, int start, int length)
    {
        this.source = source;
        this.start = start;
        Length = length;
    }

    public static implicit operator TextSlice(string text) =>
        new(text ?? throw new ArgumentNullException(nameof(text)), 0, text.Length);

#if !NETSTANDARD2_0
    internal TextSlice(ReadOnlyMemory<char> memory)
    {
        Length = memory.Length;
        if (System.Runtime.InteropServices.MemoryMarshal.TryGetString(memory, out var text, out start, out _))
            source = text!;
        else
            source = memory;
    }

    internal bool IsContiguous => source is string or ReadOnlyMemory<char>;
    internal ReadOnlySpan<char> Span => source switch
    {
        string text => text.AsSpan(start, Length),
        ReadOnlyMemory<char> memory => memory.Span.Slice(start, Length),
        _ => ToString().AsSpan(),
    };
#endif

    internal TextSlice(int length, Func<int, char> charAt)
        : this(charAt ?? throw new ArgumentNullException(nameof(charAt)), 0, length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
    }

    internal TextSlice(int length, Action<int, char[], int, int> copyTo, CancellationToken token)
        : this(new Chunks(length, copyTo, token), 0, length) { }

    internal static TextSlice Prefix(int length, Action<int, char[], int, int> copyTo)
    {
        if (copyTo is null)
            throw new ArgumentNullException(nameof(copyTo));
        var unit = new char[1];
        return new TextSlice(length, offset =>
        {
            lock (unit)
            {
                copyTo(offset, unit, 0, 1);
                return unit[0];
            }
        });
    }

    private sealed class Chunks
    {
        private const int Size = 4096;
        private readonly int length;
        private readonly Action<int, char[], int, int> copyTo;
        private readonly CancellationToken token;
        private readonly Dictionary<int, char[]> buffers = new();

        internal Chunks(int length, Action<int, char[], int, int> copyTo, CancellationToken token)
        {
            if (length < 0)
                throw new ArgumentOutOfRangeException(nameof(length));
            this.length = length;
            this.copyTo = copyTo ?? throw new ArgumentNullException(nameof(copyTo));
            this.token = token;
        }

        internal char At(int offset)
        {
            var index = offset / Size;
            if (!buffers.TryGetValue(index, out var block))
            {
                token.ThrowIfCancellationRequested();
                var from = index * Size;
                block = new char[Math.Min(Size, length - from)];
                copyTo(from, block, 0, block.Length);
                token.ThrowIfCancellationRequested();
                buffers.Add(index, block);
            }
            return block[offset % Size];
        }
    }

    internal char this[int index]
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)index >= (uint)Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            var at = start + index;
            return source is string text ? text[at] : ReadAt(at);
        }
    }

    private char ReadAt(int at)
    {
#if !NETSTANDARD2_0
        if (source is ReadOnlyMemory<char> memory)
            return memory.Span[at];
#endif
        return source is Chunks chunks ? chunks.At(at) : ((Func<int, char>)source)(at);
    }

    public TextSlice Slice(int offset, int length)
    {
        if ((uint)offset > (uint)Length || (uint)length > (uint)(Length - offset))
            throw new ArgumentOutOfRangeException(nameof(offset));
        return new(source, start + offset, length);
    }

    internal string Substring(int offset, int length) => Slice(offset, length).ToString();

    public override string ToString()
    {
        if (Length == 0)
            return string.Empty;
        if (source is string text)
            return text.Substring(start, Length);
#if !NETSTANDARD2_0
        if (source is ReadOnlyMemory<char> memory)
            return memory.Span.Slice(start, Length).ToString();
        return string.Create(Length, this, static (buffer, slice) =>
        {
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] = slice[i];
        });
#else
        var buffer = new char[Length];
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = this[i];
        return new string(buffer);
#endif
    }

    internal TextSlice TrimStart(char a, char b)
    {
        var first = 0;
        while (first < Length && (this[first] == a || this[first] == b))
            first++;
        return Slice(first, Length - first);
    }

    internal TextSlice TrimEnd(char a, char b)
    {
        var end = Length;
        while (end > 0 && (this[end - 1] == a || this[end - 1] == b))
            end--;
        return Slice(0, end);
    }

    internal TextSlice Trim(char a, char b) => TrimStart(a, b).TrimEnd(a, b);
    internal bool Contains(char c) => IndexOf(c) >= 0;
    internal int IndexOf(char c)
    {
        if (source is string text)
        {
            var index = text.IndexOf(c, start, Length);
            return index < 0 ? -1 : index - start;
        }
        for (var i = 0; i < Length; i++)
            if (this[i] == c)
                return i;
        return -1;
    }

    internal bool StartsWith(string value, StringComparison comparison)
    {
        if (Length < value.Length)
            return false;
        if (source is string text)
            return string.Compare(text, start, value, 0, value.Length, comparison) == 0;
        if (comparison != StringComparison.Ordinal)
            return Substring(0, value.Length).Equals(value, comparison);
        for (var i = 0; i < value.Length; i++)
            if (this[i] != value[i])
                return false;
        return true;
    }

    internal bool Matches(SourceSpan span, TextSlice text, SourceSpan decoded)
    {
        if (span.Length != decoded.Length || span.End > Length)
            return false;
        if (source == text.source && start + span.Start == text.start + decoded.Start)
            return true;
        if (source is string original && text.source is string value)
            return string.CompareOrdinal(original, start + span.Start, value, text.start + decoded.Start, decoded.Length) == 0;
        for (var i = 0; i < span.Length; i++)
            if (this[span.Start + i] != text[decoded.Start + i])
                return false;
        return true;
    }

    internal System.Globalization.UnicodeCategory Category(int offset)
    {
        if (source is string text)
            return char.GetUnicodeCategory(text, start + offset);
        return char.IsHighSurrogate(this[offset]) && offset + 1 < Length
            ? char.GetUnicodeCategory(Substring(offset, 2), 0) : char.GetUnicodeCategory(this[offset]);
    }

    internal int IndexOf(string value, int offset, StringComparison comparison)
    {
        if (source is string text)
        {
            var match = text.IndexOf(value, start + offset, Length - offset, comparison);
            return match < 0 ? -1 : match - start;
        }
        for (var i = offset; i <= Length - value.Length; i++)
            if (Slice(i, value.Length).StartsWith(value, comparison))
                return i;
        return -1;
    }

    internal int IndexOfAny(string values, int offset = 0)
    {
        for (var i = offset; i < Length; i++)
            if (values.IndexOf(this[i]) >= 0)
                return i;
        return -1;
    }

    internal bool Adjacent(TextSlice next, int gap) => source == next.source && start + Length + gap == next.start;
    internal TextSlice Through(TextSlice last) => new(source, start, last.start + last.Length - start);
}
