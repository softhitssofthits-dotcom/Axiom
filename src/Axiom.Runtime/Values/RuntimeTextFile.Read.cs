using System.Buffers;
using System.Text;

namespace Axiom.Runtime;

public sealed partial class RuntimeTextFile
{
    private string ReadDecodedText(int? maxCharacters)
    {
        var startPosition = _position;

        if (maxCharacters is 0 || startPosition >= _length)
        {
            return string.Empty;
        }

        EnsureUtf16Alignment();
        _stream.Seek(startPosition, SeekOrigin.Begin);

        // Small reads need only stack scratch and the final string.
        // Larger reads can rent one bounded accumulator, with the original
        // 256-byte decode and cancellation boundaries left intact.
        var result = new DecodedTextAccumulator(stackalloc char[256],
            maxCharacters is null ? GetFullReadPoolCapacity(_length - startPosition)
                : GetBoundedReadPoolCapacity(_length - startPosition, maxCharacters.Value));
        try
        {
            var decoder = _strictEncoding.GetDecoder();
            Span<byte> byteBuffer = stackalloc byte[256];
            Span<char> charBuffer = stackalloc char[256];
            var consumedBytes = 0L;
            var pendingUtf8Bytes = 0;
            var remainingCharacters = maxCharacters;

            while (startPosition + consumedBytes < _length)
            {
                _checkCancellation?.Invoke();
                var remainingFileBytes = _length - (startPosition + consumedBytes);
                var bytesToRead = (int)Math.Min(byteBuffer.Length, remainingFileBytes);
                var bytesRead = _stream.Read(byteBuffer[..bytesToRead]);

                if (bytesRead == 0)
                {
                    break;
                }

                var bufferOffset = 0;

                while (bufferOffset < bytesRead)
                {
                    if (remainingCharacters == 0)
                    {
                        // Decoder.Convert can consume an incomplete next
                        // scalar without emitting it. Commit only bytes
                        // represented by the bounded result.
                        _position = startPosition + (IsUtf16 ? 2L * result.Length : consumedBytes - pendingUtf8Bytes);
                        _stream.Seek(_position, SeekOrigin.Begin);
                        return result.ToString();
                    }

                    var charCapacity = remainingCharacters.HasValue
                        ? Math.Min(charBuffer.Length, Math.Max(remainingCharacters.Value, 2))
                        : charBuffer.Length;
                    // Последний символ может занять два места UTF-16. Подача
                    // по одному байту не позволяет захватить следующий символ.
                    var bytesToConvert = remainingCharacters == 1
                        ? 1
                        : bytesRead - bufferOffset;

                    int bytesUsed;
                    int charsUsed;

                    try
                    {
                        decoder.Convert(
                            byteBuffer.Slice(bufferOffset, bytesToConvert),
                            charBuffer[..charCapacity],
                            flush: false,
                            out bytesUsed,
                            out charsUsed,
                            out _);
                    }
                    catch (DecoderFallbackException ex)
                    {
                        throw CreateInvalidTextReadException(startPosition + consumedBytes, ex);
                    }

                    if (bytesUsed == 0 && charsUsed == 0)
                    {
                        break;
                    }

                    if (charsUsed > 0)
                    {
                        result.Append(charBuffer[..charsUsed]);

                        if (remainingCharacters.HasValue)
                        {
                            remainingCharacters -= CountUnicodeScalars(charBuffer[..charsUsed]);
                            if (remainingCharacters == 0 && _strictEncoding.CodePage == 65001)
                                pendingUtf8Bytes = CountIncompleteUtf8Suffix(byteBuffer.Slice(bufferOffset, bytesUsed));
                        }
                    }

                    bufferOffset += bytesUsed;
                    consumedBytes += bytesUsed;
                }

                if (bufferOffset < bytesRead)
                {
                    _stream.Seek(bufferOffset - bytesRead, SeekOrigin.Current);
                }
            }

            FlushDecoder(decoder, ref result, charBuffer, ref remainingCharacters);
            _position = startPosition + (remainingCharacters == 0
                ? IsUtf16 ? 2L * result.Length : consumedBytes - pendingUtf8Bytes
                : consumedBytes);
            _stream.Seek(_position, SeekOrigin.Begin);
            return result.ToString();
        }
        catch
        {
            RestoreReadPosition(startPosition);
            throw;
        }
        finally
        {
            result.Dispose();
        }
    }

    private const int MaximumPooledTextLength = 1_048_576;

    private int GetFullReadPoolCapacity(long bytes)
    {
        var units = IsUtf16 ? (bytes + 1) / 2 : bytes;
        // UTF-8 needs at most one UTF-16 unit per input byte, but mixed
        // text can fit the cap even when its byte count exceeds it.
        if (units <= 256 || units > (_strictEncoding.CodePage == 65001
                ? 3L * MaximumPooledTextLength : MaximumPooledTextLength))
            return 0;
        return (int)Math.Min(units, MaximumPooledTextLength);
    }

    private int GetBoundedReadPoolCapacity(long bytes, int scalars)
    {
        const int maximumBoundedUnits = 32768;
        var units = IsUtf16 ? (bytes + 1) / 2 : bytes;
        var maximumUnits = Math.Min(units, _strictEncoding.IsSingleByte ? scalars : 2L * scalars);
        return maximumUnits is > 256 and <= maximumBoundedUnits ? (int)maximumUnits : 0;
    }

    private void FlushDecoder(Decoder decoder, scoped ref DecodedTextAccumulator result, scoped Span<char> charBuffer, ref int? remainingCharacters)
    {
        while (true)
        {
            if (remainingCharacters == 0)
            {
                return;
            }

            var charCapacity = remainingCharacters.HasValue
                ? Math.Min(charBuffer.Length, Math.Max(remainingCharacters.Value, 2))
                : charBuffer.Length;

            try
            {
                decoder.Convert(
                    ReadOnlySpan<byte>.Empty,
                    charBuffer[..charCapacity],
                    flush: true,
                    out _,
                    out var charsUsed,
                    out var completed);

                if (charsUsed > 0)
                {
                    result.Append(charBuffer[..charsUsed]);

                    if (remainingCharacters.HasValue)
                    {
                        remainingCharacters -= CountUnicodeScalars(charBuffer[..charsUsed]);
                    }
                }

                if (completed || charsUsed == 0)
                {
                    return;
                }
            }
            catch (DecoderFallbackException ex)
            {
                throw CreateInvalidTextReadException(_position, ex);
            }
        }
    }

    private ref struct DecodedTextAccumulator
    {
        private readonly Span<char> initial;
        private readonly int _poolCapacity;
        public DecodedTextAccumulator(Span<char> buffer, int poolCapacity)
        {
            initial = buffer;
            _poolCapacity = poolCapacity;
        }
        private int _length;
        private StringBuilder? _builder;
        private char[]? _pooled;
        public readonly int Length => _length;

        public void Append(scoped ReadOnlySpan<char> chunk)
        {
            var required = RuntimeStringLimits.Check((long)_length + chunk.Length);
            if (_builder is null && required <= initial.Length)
            {
                chunk.CopyTo(initial[_length..]);
            }
            else if (_builder is null && required <= _poolCapacity)
            {
                if (_pooled is null)
                {
                    _pooled = ArrayPool<char>.Shared.Rent(_poolCapacity);
                    initial[.._length].CopyTo(_pooled);
                }
                chunk.CopyTo(_pooled.AsSpan(_length));
            }
            else
            {
                if (_builder is null)
                {
                    _builder = new StringBuilder(256);
                    // Keep the rented prefix until the final string is created.
                    // Only the overflow belongs to the builder.
                    if (_pooled is null)
                        _builder.Append(initial[.._length]);
                }
                _builder.Append(chunk);
            }
            _length = required;
        }

        public void Dispose()
        {
            if (_pooled is { } buffer)
            {
                _pooled = null;
                ArrayPool<char>.Shared.Return(buffer, clearArray: true);
            }
        }

        public override readonly string ToString()
        {
            if (_builder is null)
                return _pooled is not null ? new string(_pooled, 0, _length) : new string(initial[.._length]);

            if (_pooled is null)
                return _builder.ToString();

            var prefixLength = _length - _builder.Length;
            return string.Create(_length, (Buffer: _pooled, Suffix: _builder, PrefixLength: prefixLength),
                static (destination, state) =>
                {
                    state.Buffer.AsSpan(0, state.PrefixLength).CopyTo(destination);
                    state.Suffix.CopyTo(0, destination[state.PrefixLength..], state.Suffix.Length);
                });
        }
    }

    private static int CountIncompleteUtf8Suffix(ReadOnlySpan<byte> bytes)
    {
        // Called only when strict UTF-8 decoding emitted the last requested
        // scalar. Any following incomplete sequence must start in this input.
        for (var index = bytes.Length - 1; index >= 0 && bytes.Length - index <= 3; index--)
        {
            var value = bytes[index];
            if ((value & 0xc0) == 0x80) continue;
            var width = value < 0x80 ? 1 : value < 0xe0 ? 2 : value < 0xf0 ? 3 : 4;
            var available = bytes.Length - index;
            return available < width ? available : 0;
        }
        return 0;
    }

    private static int CountUnicodeScalars(ReadOnlySpan<char> buffer)
    {
        // A surrogate pair represents one scalar, not two. Preserve the
        // enumerator's treatment of isolated code units as one replacement.
        if (buffer.Length >= 16 && buffer.IndexOfAnyInRange('\ud800', '\udfff') < 0)
            return buffer.Length;

        var count = buffer.Length;
        for (var index = 0; index + 1 < buffer.Length; index++)
        {
            if (char.IsSurrogatePair(buffer[index], buffer[index + 1]))
            {
                count--;
                index++;
            }
        }
        return count;
    }

    private InvalidOperationException CreateInvalidTextReadException(long position, Exception innerException)
    {
        var encodingName = _strictEncoding.CodePage switch
        {
            65001 => "UTF-8",
            1251 => "WINDOWS-1251",
            1200 => "UTF-16LE",
            1201 => "UTF-16BE",
            _ => _strictEncoding.WebName
        };
        return new InvalidOperationException(
            $"Текст с байтовой позиции {position} не удаётся прочитать как {encodingName}. Убедитесь, что позиция указывает на корректную границу символа.",
            innerException);
    }

    private void RestoreReadPosition(long position)
    {
        _stream.Seek(position, SeekOrigin.Begin);
        _position = position;
    }

}
