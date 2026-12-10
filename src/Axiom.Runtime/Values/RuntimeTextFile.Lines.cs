using System.Buffers;
using System.Text;

namespace Axiom.Runtime;

public sealed partial class RuntimeTextFile
{
    private byte[]? _lineReadBuffer;
    private char[]? _lineCharacters;
    private long _lineReadBufferStart = -1;
    private int _lineReadBufferLength;

    private string ReadLineCore(bool skip = false)
    {
        EnsureUtf16Alignment();
        var start = _position;
        var bytes = _lineReadBuffer ??= new byte[4096];
        var characters = _lineCharacters ??= new char[4098];
        // A complete line in one block needs neither an incremental decoder
        // nor a temporary accumulator. Rent storage only for multi-block lines;
        // a very large line falls back to the chunked builder.
        Decoder? decoder = null;
        StringBuilder? result = null;
        char[]? pooled = null;
        var pooledLength = 0;
        var unitSize = IsUtf16 ? 2 : 1;
        long consumed = 0;
        try
        {
            while (true)
            {
                _checkCancellation?.Invoke();
                var absolutePosition = start + consumed;
                if (absolutePosition < _lineReadBufferStart || absolutePosition >= _lineReadBufferStart + _lineReadBufferLength)
                {
                    _stream.Position = absolutePosition;
                    _lineReadBufferStart = absolutePosition;
                    // Не оставлять прежний блок действительным, если новое чтение откажет.
                    _lineReadBufferLength = 0;
                    _lineReadBufferLength = _stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
                }
                var bufferOffset = (int)(absolutePosition - _lineReadBufferStart);
                var count = _lineReadBufferLength - bufferOffset;
                if (count % unitSize != 0)
                    throw new InvalidOperationException("UTF-16-файл заканчивается неполной двухбайтовой единицей.");
                var block = bytes.AsSpan(bufferOffset, count);
                var end = count;
                var terminator = -1;
                if (unitSize == 1)
                {
                    var found = block.IndexOfAny((byte)'\r', (byte)'\n');
                    if (found >= 0)
                    {
                        end = found;
                        terminator = block[found];
                    }
                }
                else
                {
                    // Search complete UTF-16 units, not individual bytes.
                    // Match native-endian representations of CR and LF.
                    var nativeOrder = (_strictEncoding.CodePage == 1200) == BitConverter.IsLittleEndian;
                    var cr = nativeOrder ? (ushort)'\r' : (ushort)0x0d00;
                    var lf = nativeOrder ? (ushort)'\n' : (ushort)0x0a00;
                    var units = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(block);
                    var found = units.IndexOfAny(cr, lf);
                    if (found >= 0)
                    {
                        end = found * 2;
                        terminator = units[found] == cr ? '\r' : '\n';
                    }
                }

                var complete = terminator >= 0 || count == 0;
                var input = bytes.AsSpan(bufferOffset, end);
                var written = decoder is null && complete
                    ? _strictEncoding.GetChars(input, characters)
                    : (decoder ??= _strictEncoding.GetDecoder()).GetChars(input, characters, flush: complete);
                if (!skip && (!complete || result is not null || pooled is not null))
                    AppendLineChunk(ref pooled, ref pooledLength, ref result, characters.AsSpan(0, written));
                consumed += end;
                if (terminator >= 0)
                {
                    consumed += unitSize;
                    if (terminator == '\r')
                    {
                        // Only CR needs a stream lookahead. LF uses the
                        // final position update below; preserve CR I/O errors.
                        _stream.Position = start + consumed;
                        var next = IsUtf16 ? ReadUtf16Unit() : _stream.ReadByte();
                        if (next == '\n') consumed += unitSize;
                    }
                }
                if (complete)
                {
                    _position = start + consumed;
                    _stream.Position = _position;
                    if (skip) return string.Empty;
                    return result is not null ? result.ToString()
                        : pooled is not null ? new string(pooled, 0, pooledLength)
                        : new string(characters, 0, RuntimeStringLimits.Check(written));
                }
            }
        }
        catch (DecoderFallbackException error)
        {
            RestoreReadPosition(start);
            throw CreateInvalidTextReadException(start, error);
        }
        catch
        {
            RestoreReadPosition(start);
            throw;
        }
        finally
        {
            if (pooled is not null)
                ArrayPool<char>.Shared.Return(pooled, clearArray: true);
        }
    }

    private const int MaximumPooledLineLength = 32_768;

    private static void AppendLineChunk(ref char[]? pooled, ref int length,
        ref StringBuilder? builder, ReadOnlySpan<char> chunk)
    {
        if (builder is not null)
        {
            RuntimeStringLimits.Append(builder, chunk);
            return;
        }

        var required = RuntimeStringLimits.Check((long)length + chunk.Length);
        // Keep pooling bounded. A very large line uses the existing chunked
        // builder instead of retaining a large rented array in the shared pool.
        if (required > MaximumPooledLineLength)
        {
            builder = new StringBuilder();
            if (pooled is not null)
            {
                RuntimeStringLimits.Append(builder, pooled.AsSpan(0, length));
                var previous = pooled;
                pooled = null;
                ArrayPool<char>.Shared.Return(previous, clearArray: true);
            }
            RuntimeStringLimits.Append(builder, chunk);
            return;
        }

        if (pooled is null || pooled.Length < required)
        {
            var capacity = Math.Min(MaximumPooledLineLength, Math.Max(required, pooled is null ? 8192 : pooled.Length * 2));
            var previous = pooled;
            pooled = ArrayPool<char>.Shared.Rent(capacity);
            if (previous is not null)
            {
                previous.AsSpan(0, length).CopyTo(pooled);
                ArrayPool<char>.Shared.Return(previous, clearArray: true);
            }
        }
        chunk.CopyTo(pooled.AsSpan(length));
        length = required;
    }
}
