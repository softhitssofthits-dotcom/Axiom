namespace Axiom.Runtime;

public sealed partial class RuntimeTextFile
{
    public void Seek(long position)
    {
        EnsureNotDisposed();

        if (Mode == RuntimeTextFileMode.Append)
        {
            throw new InvalidOperationException($"File '{Path}' is open in APPEND mode and does not support explicit positioning.");
        }

        if (position < 0 || position > _length - _contentStart)
        {
            throw new ArgumentOutOfRangeException(nameof(position), position, "Position must stay within the file bounds.");
        }

        if (Mode is RuntimeTextFileMode.Output)
        {
            FlushWriteBuffer();
        }

        position += _contentStart;
        _stream.Seek(position, SeekOrigin.Begin);
        _position = position;
    }

    public void Rewind()
    {
        Seek(0);
    }

    private long CountLinesBeforePosition(long position)
    {
        EnsureUtf16Alignment();
        var savedPosition = _stream.Position;

        try
        {
            var scanStart = position < _lineScanPosition ? _contentStart : _lineScanPosition;
            _stream.Seek(scanStart, SeekOrigin.Begin);
            var lineNumber = position < _lineScanPosition ? 1L : _lineScanNumber;
            var previousWasCarriageReturn = position >= _lineScanPosition && _lineScanPreviousWasCarriageReturn;

            // Keep the 4096-byte cancellation cadence and scan only the
            // requested prefix. Do not disturb the independent READLINE cache.
            Span<byte> buffer = stackalloc byte[4096];
            var utf16 = IsUtf16;
            var nativeOrder = (_strictEncoding.CodePage == 1200) == BitConverter.IsLittleEndian;
            var cr = nativeOrder ? (ushort)'\r' : (ushort)0x0d00;
            var lf = nativeOrder ? (ushort)'\n' : (ushort)0x0a00;
            for (long index = scanStart; index < position;)
            {
                _checkCancellation?.Invoke();
                var requested = (int)Math.Min(buffer.Length, position - index);
                var count = _stream.ReadAtLeast(buffer[..requested], requested, throwOnEndOfStream: false);
                if (count == 0) break;
                var block = buffer[..count];
                if (utf16)
                {
                    if ((count & 1) != 0)
                        throw new InvalidOperationException("UTF-16-файл заканчивается неполной двухбайтовой единицей.");
                    CountLineTerminators<ushort>(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(block),
                        cr, lf, ref lineNumber, ref previousWasCarriageReturn);
                }
                else
                {
                    CountLineTerminators<byte>(block, (byte)'\r', (byte)'\n',
                        ref lineNumber, ref previousWasCarriageReturn);
                }
                index += count;
                if (count < requested) break;
            }

            _lineScanPosition = position;
            _lineScanNumber = lineNumber;
            _lineScanPreviousWasCarriageReturn = previousWasCarriageReturn;
            return lineNumber;
        }
        finally
        {
            _stream.Seek(savedPosition, SeekOrigin.Begin);
        }
    }

    private static void CountLineTerminators<T>(ReadOnlySpan<T> block, T cr, T lf,
        ref long lineNumber, ref bool previousWasCarriageReturn) where T : unmanaged, IEquatable<T>
    {
        if (block.IsEmpty) return;
        var offset = 0;
        while (offset < block.Length)
        {
            var relative = block[offset..].IndexOfAny(cr, lf);
            if (relative < 0) break;
            var index = offset + relative;
            if (block[index].Equals(cr)
                || !(index == 0 ? previousWasCarriageReturn : block[index - 1].Equals(cr)))
                lineNumber++;
            offset = index + 1;
        }
        // CRLF may be split by a block boundary or two LINENUMBER calls.
        previousWasCarriageReturn = block[^1].Equals(cr);
    }
}
