using Axiom.Semantics;

namespace Axiom.Runtime;

/// <summary>
/// Address of one array element captured by a FOR EACH BYREF iteration.
/// An unescaped address can be rebound for the next iteration; a captured
/// or passed-by-reference cell remains independent of all later iterations.
/// </summary>
internal sealed class BytecodeArrayElementVariableSlot : BytecodeVariableSlot
{
    private readonly ElementAddress _address;

    public BytecodeArrayElementVariableSlot(
        ArrayTypeSymbol arrayType,
        RuntimeArrayValue array,
        ReadOnlySpan<int> indices,
        long expectedStructuralVersion,
        bool reusable = false)
        : this(arrayType, new ElementAddress(array, indices.ToArray(), expectedStructuralVersion), reusable)
    {
    }

    private BytecodeArrayElementVariableSlot(ArrayTypeSymbol arrayType, ElementAddress address, bool reusable)
        : base(address.Read, address.Write, address.Array.FixedStringLength, isForEachItem: true)
    {
        ArgumentNullException.ThrowIfNull(arrayType);
        ArrayType = arrayType;
        _address = address;
        ReusableForEach = reusable;
    }

    public ArrayTypeSymbol ArrayType { get; private set; }
    public RuntimeArrayValue Array => _address.Array;
    public ReadOnlySpan<int> Indices => _address.Indices;
    public long ExpectedStructuralVersion => _address.ExpectedVersion;

    internal bool TryRebind(ArrayTypeSymbol arrayType, RuntimeArrayValue array, ReadOnlySpan<int> indices, long expectedVersion)
    {
        if (!ReusableForEach || indices.Length != _address.Indices.Length || array.FixedStringLength != FixedStringLength)
            return false;

        ArrayType = arrayType;
        _address.Array = array;
        indices.CopyTo(_address.Indices);
        _address.ExpectedVersion = expectedVersion;
        IsForEachItem = true;
        IsForEachItemPending = false;
        return true;
    }

    private sealed class ElementAddress(RuntimeArrayValue array, int[] indices, long expectedVersion)
    {
        public RuntimeArrayValue Array = array;
        public readonly int[] Indices = indices;
        public long ExpectedVersion = expectedVersion;

        public RuntimeValue Read()
        {
            EnsureCurrent();
            return Array.GetValue(Indices.AsSpan());
        }

        public void Write(RuntimeValue value)
        {
            EnsureCurrent();
            Array.SetValue(Indices.AsSpan(), value);
        }

        private void EnsureCurrent()
        {
            if (!Array.IsStructuralVersionCurrent(ExpectedVersion))
                throw new ExpiredArrayViewException();
        }
    }
}
