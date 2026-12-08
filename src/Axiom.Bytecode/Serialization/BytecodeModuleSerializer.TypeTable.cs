using Axiom.Semantics;

namespace Axiom.Bytecode;

public static partial class BytecodeModuleSerializer
{
    private const int MaximumDescriptorNameLength = 1_048_576;
    private const int MaximumDescriptorDepth = 128;
    private const long MaximumDescriptorTotalNameLength = 64L * MaximumDescriptorNameLength;

    // Таблица не использует структурное Equals кортежей: имена элементов
    // не входят в совместимость языка, но обязаны сохраниться в снимке.
    private sealed class TypeTableWriter
    {
        private readonly Dictionary<TypeSymbol, int> _references = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, int> _keys = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<int> _depths = [];
        private readonly List<int> _nameLengths = [];
        private long _totalNameLength;
        public List<BytecodeTypeDescriptorArtifact> Descriptors { get; } = [];

        public int Register(TypeSymbol type)
        {
            if (_references.TryGetValue(type, out var existing)) return existing;

            var descriptor = type switch
            {
                UserDefinedTypeSymbol record => new BytecodeTypeDescriptorArtifact(
                    record is TupleTypeSymbol ? "Tuple" : "Record", Name: record.TypeIdentity),
                ArrayTypeSymbol array => new BytecodeTypeDescriptorArtifact(
                    "Array", ElementTypeId: Register(array.ElementType), Rank: array.Rank),
                DictionaryTypeSymbol dictionary => new BytecodeTypeDescriptorArtifact(
                    "Dictionary", KeyTypeId: Register(dictionary.KeyType), ValueTypeId: Register(dictionary.ValueType)),
                SetTypeSymbol set => new BytecodeTypeDescriptorArtifact("Set", ElementTypeId: Register(set.ElementType)),
                FunctionTypeSymbol function => new BytecodeTypeDescriptorArtifact(
                    "Function", ReturnTypeId: Register(function.ReturnType),
                    ParameterTypeIds: function.ParameterTypes.Select(Register).ToArray(),
                    ParameterPassingModes: function.ParameterPassingModes.Select(mode => mode.ToString()).ToArray()),
                _ => new BytecodeTypeDescriptorArtifact("Scalar", Name: type.Name)
            };
            var key = descriptor.Kind switch
            {
                "Scalar" or "Record" or "Tuple" => descriptor.Kind + ":" + descriptor.Name,
                "Array" => $"Array:{descriptor.ElementTypeId}:{descriptor.Rank}",
                "Dictionary" => $"Dictionary:{descriptor.KeyTypeId}:{descriptor.ValueTypeId}",
                "Set" => $"Set:{descriptor.ElementTypeId}",
                "Function" => $"Function:{descriptor.ReturnTypeId}:{string.Join(',', descriptor.ParameterTypeIds!)}:{string.Join(',', descriptor.ParameterPassingModes!)}",
                _ => throw new InvalidOperationException("Неизвестный вид дескриптора.")
            };
            if (!_keys.TryGetValue(key, out var id))
            {
                id = Descriptors.Count;
                // Проверяем те же пределы, что и при загрузке, до выпуска снимка.
                var depth = 1;
                long ChildLength(int? child)
                {
                    var childId = child!.Value;
                    depth = Math.Max(depth, _depths[childId] + 1);
                    return _nameLengths[childId];
                }

                long estimated = descriptor.Kind switch
                {
                    "Array" => ChildLength(descriptor.ElementTypeId) + descriptor.Rank!.Value + 1,
                    "Dictionary" => ChildLength(descriptor.KeyTypeId) + ChildLength(descriptor.ValueTypeId) + 16,
                    "Set" => ChildLength(descriptor.ElementTypeId) + 9,
                    "Function" => ChildLength(descriptor.ReturnTypeId) + 16
                        + descriptor.ParameterTypeIds!.Sum(parameter => ChildLength(parameter) + 8),
                    _ => type.Name.Length
                };
                if (depth > MaximumDescriptorDepth || estimated > MaximumDescriptorNameLength ||
                    type.Name.Length > MaximumDescriptorNameLength ||
                    _totalNameLength + Math.Max(estimated, type.Name.Length) > MaximumDescriptorTotalNameLength)
                    throw InvalidDescriptor(id);
                _depths.Add(depth);
                _nameLengths.Add(type.Name.Length);
                _totalNameLength += type.Name.Length;
                Descriptors.Add(descriptor);
                _keys.Add(key, id);
            }
            _references.Add(type, id);
            return id;
        }
    }

    private static void RequireSameType(TypeSymbol first, TypeSymbol second)
    {
        if (!ReferenceEquals(first, second))
            throw new InvalidOperationException("Несогласованные ссылки на тип одного символа в схеме 6.");
    }

    private static TypeSymbol[] RestoreTypeTable(
        IReadOnlyList<BytecodeTypeDescriptorArtifact> descriptors,
        IReadOnlyDictionary<string, UserDefinedTypeSymbol> records)
    {
        var result = new TypeSymbol[descriptors.Count];
        var depths = new int[result.Length];
        var noRecords = new Dictionary<string, UserDefinedTypeSymbol>();
        // Ограничиваем разворачивание имён из недоверенной компактной таблицы:
        // повторные ссылки на FUNCTION способны экспоненциально расширять имя.
        long totalNameLength = 0;
        for (var index = 0; index < result.Length; index++)
        {
            var d = descriptors[index] ?? throw InvalidDescriptor(index);
            var depth = 1;
            TypeSymbol Child(int? id)
            {
                if (id is not int child || child < 0 || child >= index)
                    throw InvalidDescriptor(index);
                depth = Math.Max(depth, depths[child] + 1);
                if (depth > MaximumDescriptorDepth) throw InvalidDescriptor(index);
                return result[child];
            }
            void CheckLength(long length)
            {
                if (length > MaximumDescriptorNameLength || totalNameLength + length > MaximumDescriptorTotalNameLength)
                    throw InvalidDescriptor(index);
            }
            var hasFunctionFields = d.ReturnTypeId is not null || d.ParameterTypeIds is not null || d.ParameterPassingModes is not null;
            var hasCollectionFields = d.ElementTypeId is not null || d.KeyTypeId is not null || d.ValueTypeId is not null || d.Rank is not null;
            TypeSymbol type;
            switch (d.Kind)
            {
                case "Scalar" when d.Name is not null && !hasFunctionFields && !hasCollectionFields:
                    type = ResolveScalarType(d.Name, noRecords);
                    break;
                case "Record" or "Tuple" when d.Name is not null && !hasFunctionFields && !hasCollectionFields:
                    if (!records.TryGetValue(d.Name, out var record) || (record is TupleTypeSymbol) != (d.Kind == "Tuple"))
                        throw InvalidDescriptor(index);
                    type = record;
                    break;
                case "Array" when d.Name is null && !hasFunctionFields && d.KeyTypeId is null && d.ValueTypeId is null && d.Rank is > 0:
                    var element = Child(d.ElementTypeId);
                    CheckLength((long)element.Name.Length + d.Rank.Value + 1);
                    type = ArrayTypeSymbol.Create(element, d.Rank.Value);
                    break;
                case "Dictionary" when d.Name is null && !hasFunctionFields && d.ElementTypeId is null && d.Rank is null:
                    var key = Child(d.KeyTypeId);
                    var value = Child(d.ValueTypeId);
                    CheckLength((long)key.Name.Length + value.Name.Length + 16);
                    type = DictionaryTypeSymbol.Create(key, value);
                    break;
                case "Set" when d.Name is null && !hasFunctionFields && d.KeyTypeId is null && d.ValueTypeId is null && d.Rank is null:
                    var member = Child(d.ElementTypeId);
                    CheckLength((long)member.Name.Length + 9);
                    type = SetTypeSymbol.Create(member);
                    break;
                case "Function" when d.Name is null && !hasCollectionFields &&
                    d.ParameterTypeIds is { } ids && d.ParameterPassingModes is { } modes && ids.Count == modes.Count:
                    var returnType = Child(d.ReturnTypeId);
                    var parameters = new TypeSymbol[ids.Count];
                    var passing = new ParameterPassingMode[ids.Count];
                    long length = returnType.Name.Length + 16L;
                    for (var p = 0; p < ids.Count; p++)
                    {
                        parameters[p] = Child(ids[p]);
                        passing[p] = modes[p] switch
                        {
                            "ByVal" => ParameterPassingMode.ByVal,
                            "ByRef" => ParameterPassingMode.ByRef,
                            _ => throw InvalidDescriptor(index)
                        };
                        length += parameters[p].Name.Length + 8L;
                        CheckLength(length);
                    }
                    CheckLength(length);
                    type = FunctionTypeSymbol.Create(parameters, returnType, passing);
                    break;
                default:
                    throw InvalidDescriptor(index);
            }
            if (ReferenceEquals(type, TypeSymbol.Error) && !(d.Kind == "Scalar" && d.Name == "<error>"))
                throw InvalidDescriptor(index);
            CheckLength(type.Name.Length);
            totalNameLength += type.Name.Length;
            result[index] = type;
            depths[index] = depth;
        }
        return result;
    }

    private static InvalidOperationException InvalidDescriptor(int index)
        => new($"Неверный дескриптор типа TypeTable[{index}].");
}
