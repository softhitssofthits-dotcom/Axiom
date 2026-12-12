using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class RuntimeArrayValue
{
    internal static RuntimeArrayValue CreateCompactByteIntegerArray(ReadOnlySpan<byte> bytes, Action checkCancellation)
    {
        var count = bytes.Length;
        var array = new RuntimeArrayValue(TypeSymbol.Integer, fixedStringLength: null, rank: 1);
        array._lowerBounds = [1];
        array._upperBounds = [count];
        array._storageLowerBounds = array._lowerBounds;
        array._storageUpperBounds = array._upperBounds;
        array._fixedStorageIndices = CreateEmptyFixedStorageIndices(rank: 1);
        array._visibleStorageDimensions = CreateIdentityStorageDimensions(rank: 1);
        array._isView = false;

        var elements = array.CreateElementStorage(count);
        for (var index = 0; index < count; index++)
        {
            if ((index & 4095) == 0) checkCancellation();
            elements.WriteInteger(index, bytes[index]);
        }
        array._elements = elements;
        array._capacity = elements.Length;
        array._storageLifetime = new StorageLifetime();
        array.RefreshShapeMetadata();
        return array;
    }
}
