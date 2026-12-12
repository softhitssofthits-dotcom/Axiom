namespace Axiom.Runtime;

public sealed partial class RuntimeTextFile
{
    private const int BinaryBlockSize = 64 * 1024;

    public int ReadBinaryByte()
    {
        EnsureMode(RuntimeTextFileMode.Binary);
        _checkCancellation?.Invoke();
        var value = _stream.ReadByte();
        _position = _stream.Position;
        return value;
    }

    public byte[] ReadBinaryBytes(int count)
    {
        EnsureMode(RuntimeTextFileMode.Binary);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var length = (int)Math.Min(count, Math.Max(0, _length - _position));
        if (length > RuntimeArrayValue.MaxElementCount)
            throw new InvalidOperationException($"Число байтов превышает предел массива {RuntimeArrayValue.MaxElementCount}.");
        if (length == 0) return [];

        var bytes = new byte[length];
        var read = 0;
        try
        {
            while (read < length)
            {
                _checkCancellation?.Invoke();
                var n = _stream.Read(bytes.AsSpan(read, Math.Min(BinaryBlockSize, length - read)));
                if (n == 0) break;
                read += n;
            }
        }
        finally
        {
            _position = _stream.Position;
        }
        if (read != length) Array.Resize(ref bytes, read);
        return bytes;
    }

    public void WriteBinaryByte(byte value)
    {
        EnsureMode(RuntimeTextFileMode.Binary);
        _checkCancellation?.Invoke();
        try
        {
            _stream.WriteByte(value);
        }
        finally
        {
            UpdateBinaryWritePosition();
        }
    }

    public void WriteBinaryBytes(ReadOnlySpan<byte> bytes)
    {
        EnsureMode(RuntimeTextFileMode.Binary);
        try
        {
            for (var offset = 0; offset < bytes.Length;)
            {
                _checkCancellation?.Invoke();
                var count = Math.Min(BinaryBlockSize, bytes.Length - offset);
                _stream.Write(bytes.Slice(offset, count));
                offset += count;
            }
        }
        finally
        {
            UpdateBinaryWritePosition();
        }
    }

    private void UpdateBinaryWritePosition()
    {
        _position = _stream.Position;
        _length = Math.Max(_length, _position);
    }
}
