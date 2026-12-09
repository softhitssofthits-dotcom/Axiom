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

        try
        {
            // Small reads need only stack scratch and the final string.
            // Keep the old 256-byte decode and cancellation boundaries.
            var result = new DecodedTextAccumulator(stackalloc char[256]);
            var decoder = _strictEncoding.GetDecoder();
            Span<byte> byteBuffer = stackalloc byte[256];
            Span<char> charBuffer = stackalloc char[256];
            var consumedBytes = 0L;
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
                        // UTF-16 Decoder.Convert can consume the high
                        // surrogate of the next scalar without emitting it.
                        // Only the bytes represented by the result belong to
                        // this bounded read.
                        _position = startPosition + (IsUtf16 ? 2L * result.Length : consumedBytes);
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
            _position = startPosition + (remainingCharacters == 0 && IsUtf16 ? 2L * result.Length : consumedBytes);
            _stream.Seek(_position, SeekOrigin.Begin);
            return result.ToString();
        }
        catch
        {
            RestoreReadPosition(startPosition);
            throw;
        }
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
        public DecodedTextAccumulator(Span<char> buffer) { initial = buffer; }
        private int _length;
        private StringBuilder? _builder;
        public readonly int Length => _length;

        public void Append(scoped ReadOnlySpan<char> chunk)
        {
            var required = RuntimeStringLimits.Check((long)_length + chunk.Length);
            if (_builder is null && required <= initial.Length)
            {
                chunk.CopyTo(initial[_length..]);
            }
            else
            {
                if (_builder is null)
                {
                    _builder = new StringBuilder(256);
                    _builder.Append(initial[.._length]);
                }
                _builder.Append(chunk);
            }
            _length = required;
        }

        public override readonly string ToString() =>
            _builder is null ? new string(initial[.._length]) : _builder.ToString();
    }

    private static int CountUnicodeScalars(ReadOnlySpan<char> buffer)
    {
        var count = 0;
        foreach (var rune in buffer.EnumerateRunes())
        {
            count++;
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
