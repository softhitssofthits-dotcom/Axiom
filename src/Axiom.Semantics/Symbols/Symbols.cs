using Axiom.Syntax;
using System.Runtime.CompilerServices;

namespace Axiom.Semantics;

public abstract class Symbol
{
    protected Symbol(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Symbol name must be provided.", nameof(name));
        }

        Name = name;
    }

    public string Name { get; }

    public string? ContainingModule { get; internal set; }

    public override string ToString() => Name;
}

public class TypeSymbol : Symbol
{
    protected TypeSymbol(string name)
        : base(name)
    {
    }

    public static TypeSymbol Integer { get; } = new("INTEGER");

    public static TypeSymbol Long { get; } = new("LONG");

    public static TypeSymbol Double { get; } = new("DOUBLE");

    public static TypeSymbol Decimal { get; } = new("DECIMAL");

    public static TypeSymbol String { get; } = new("STRING");

    public static TypeSymbol Boolean { get; } = new("BOOLEAN");

    public static TypeSymbol Image { get; } = new("IMAGE");

    public static TypeSymbol Sprite { get; } = new("SPRITE");

    public static TypeSymbol Tilemap { get; } = new("TILEMAP");

    public static TypeSymbol Tileset { get; } = new("TILESET");

    public static TypeSymbol File { get; } = new("FILE");

    public static TypeSymbol Date { get; } = new("DATE");

    public static TypeSymbol Time { get; } = new("TIME");

    public static TypeSymbol DateTime { get; } = new("DATETIME");

    /// <summary>
    /// Однозначная позиция на шкале UTC. Отличается от DATETIME тем, что
    /// означает момент, а не календарную запись: пояс и смещение не хранятся.
    /// </summary>
    public static TypeSymbol UtcDateTime { get; } = new("UTCDATETIME");

    public static RuntimeErrorTypeSymbol RuntimeError { get; } = new();

    public static TypeSymbol Void { get; } = new("VOID");

    public static TypeSymbol Error { get; } = new("<error>");

    public static TypeSymbol FromTypeClause(TypeClauseSyntax typeClause)
    {
        ArgumentNullException.ThrowIfNull(typeClause);
        return FromTypeSyntax(typeClause.Type);
    }

    public static TypeSymbol FromTypeSyntax(TypeSyntax typeSyntax)
    {
        ArgumentNullException.ThrowIfNull(typeSyntax);

        return typeSyntax switch
        {
            NamedTypeSyntax namedType => FromNamedTypeToken(namedType.TypeToken),
            FixedLengthStringTypeSyntax => String,
            FunctionTypeSyntax functionType => FunctionTypeSymbol.Create(
                functionType.ParameterTypes.Select(FromTypeSyntax).ToArray(),
                FromTypeSyntax(functionType.ReturnType),
                functionType.ParameterPassingKeywords.Select(ParameterPassingModes.FromKeyword).ToArray()),
            ArrayTypeSyntax arrayType => ArrayTypeSymbol.Create(FromTypeSyntax(arrayType.ElementType), arrayType.Rank),
            DictionaryTypeSyntax dictionaryType => DictionaryTypeSymbol.Create(
                FromTypeSyntax(dictionaryType.KeyType),
                FromTypeSyntax(dictionaryType.ValueType)),
            SetTypeSyntax setType => SetTypeSymbol.Create(FromTypeSyntax(setType.ElementType)),
            _ => Error
        };
    }

    private static TypeSymbol FromNamedTypeToken(SyntaxToken token)
    {
        var fromKind = FromSyntaxKind(token.Kind);
        if (fromKind != Error)
        {
            return fromKind;
        }

        if (token.Kind == SyntaxKind.IdentifierToken)
        {
            return token.Text.ToUpperInvariant() switch
            {
                "DATE" => Date,
                "TIME" => Time,
                "DATETIME" => DateTime,
                "UTCDATETIME" => UtcDateTime,
                _ => Error
            };
        }

        return Error;
    }

    public static TypeSymbol FromSyntaxKind(SyntaxKind kind)
    {
        return kind switch
        {
            SyntaxKind.IntegerKeyword => Integer,
            SyntaxKind.LongKeyword => Long,
            SyntaxKind.DoubleKeyword => Double,
            SyntaxKind.DecimalKeyword => Decimal,
            SyntaxKind.StringKeyword => String,
            SyntaxKind.BooleanKeyword => Boolean,
            SyntaxKind.ImageKeyword => Image,
            SyntaxKind.SpriteKeyword => Sprite,
            SyntaxKind.TilemapKeyword => Tilemap,
            SyntaxKind.TilesetKeyword => Tileset,
            SyntaxKind.FileKeyword => File,
            SyntaxKind.DateKeyword => Date,
            SyntaxKind.TimeKeyword => Time,
            SyntaxKind.DateTimeKeyword => DateTime,
            SyntaxKind.UtcDateTimeKeyword => UtcDateTime,
            _ => Error
        };
    }

    public static bool operator ==(TypeSymbol? left, TypeSymbol? right) => Equals(left, right);

    public static bool operator !=(TypeSymbol? left, TypeSymbol? right) => !Equals(left, right);

    public override bool Equals(object? obj)
    {
        return ReferenceEquals(this, obj);
    }

    public override int GetHashCode()
    {
        return RuntimeHelpers.GetHashCode(this);
    }
}

public sealed class RuntimeErrorTypeSymbol : TypeSymbol
{
    private readonly Dictionary<string, TypeFieldSymbol> _fieldsByName = new(StringComparer.OrdinalIgnoreCase);

    internal RuntimeErrorTypeSymbol()
        : base("ERROR")
    {
        Fields =
        [
            new TypeFieldSymbol("Code", TypeSymbol.String),
            new TypeFieldSymbol("Message", TypeSymbol.String),
            new TypeFieldSymbol("Line", TypeSymbol.Integer),
            new TypeFieldSymbol("Column", TypeSymbol.Integer)
        ];

        for (var index = 0; index < Fields.Count; index++)
        {
            var field = Fields[index];
            field.Ordinal = index;
            _fieldsByName[field.Name] = field;
        }
    }

    public IReadOnlyList<TypeFieldSymbol> Fields { get; }

    public bool TryGetField(string name, out TypeFieldSymbol? field)
    {
        return _fieldsByName.TryGetValue(name, out field);
    }
}

public sealed class ArrayTypeSymbol : TypeSymbol
{
    private ArrayTypeSymbol(TypeSymbol elementType, int rank)
        : base(CreateName(elementType, rank))
    {
        ElementType = elementType;
        Rank = rank;
    }

    public TypeSymbol ElementType { get; }

    public int Rank { get; }

    public static TypeSymbol Create(TypeSymbol elementType, int rank = 1)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        if (rank < 1 || elementType == TypeSymbol.Error || elementType is ArrayTypeSymbol)
        {
            return TypeSymbol.Error;
        }

        return new ArrayTypeSymbol(elementType, rank);
    }

    public override bool Equals(object? obj)
    {
        return obj is ArrayTypeSymbol other
            && ElementType == other.ElementType
            && Rank == other.Rank;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(typeof(ArrayTypeSymbol), ElementType, Rank);
    }

    private static string CreateName(TypeSymbol elementType, int rank)
    {
        return $"{elementType.Name}[{new string(',', rank - 1)}]";
    }
}

public sealed class DictionaryTypeSymbol : TypeSymbol
{
    private DictionaryTypeSymbol(TypeSymbol keyType, TypeSymbol valueType)
        : base(CreateName(keyType, valueType))
    {
        KeyType = keyType;
        ValueType = valueType;
    }

    /// <summary>
    /// Тип ключа: STRING, INTEGER или LONG. Числовые ключи разных типов не
    /// смешиваются в одном словаре, поэтому тип входит в идентичность словаря.
    /// </summary>
    public TypeSymbol KeyType { get; }

    public TypeSymbol ValueType { get; }

    public static TypeSymbol Create(TypeSymbol keyType, TypeSymbol valueType)
    {
        ArgumentNullException.ThrowIfNull(keyType);
        ArgumentNullException.ThrowIfNull(valueType);

        if (!IsSupportedKeyType(keyType)
            || valueType == TypeSymbol.Error
            || valueType == TypeSymbol.Void
            || valueType is DictionaryTypeSymbol
            || valueType is SetTypeSymbol
            || valueType is FunctionTypeSymbol
            || IsResourceType(valueType))
        {
            return TypeSymbol.Error;
        }

        return new DictionaryTypeSymbol(keyType, valueType);
    }

    public static bool IsSupportedKeyType(TypeSymbol keyType)
    {
        return CollectionKeyTypeSupport.IsSupportedKeyType(keyType);
    }

    /// <summary>
    /// Графические и файловые ресурсы в первом выпуске словаря не хранятся:
    /// их копирование и владение не описаны договором коллекции.
    /// </summary>
    public static bool IsResourceType(TypeSymbol type)
    {
        return CollectionKeyTypeSupport.IsResourceType(type);
    }

    public override bool Equals(object? obj)
    {
        return obj is DictionaryTypeSymbol other
            && KeyType == other.KeyType
            && ValueType == other.ValueType;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(typeof(DictionaryTypeSymbol), KeyType, ValueType);
    }

    private static string CreateName(TypeSymbol keyType, TypeSymbol valueType)
    {
        return $"DICTIONARY({keyType.Name}, {valueType.Name})";
    }
}

public sealed class TypeFieldSymbol : Symbol
{
    public TypeFieldSymbol(
        string name,
        TypeSymbol type,
        int? fixedStringLength = null,
        int? fixedArrayLowerBound = null,
        int? fixedArrayUpperBound = null,
        bool hasDefaultValue = false,
        object? defaultValue = null)
        : this(
            name,
            type,
            fixedStringLength,
            fixedArrayLowerBound is null ? null : [fixedArrayLowerBound.Value],
            fixedArrayUpperBound is null ? null : [fixedArrayUpperBound.Value],
            hasDefaultValue,
            defaultValue)
    {
    }

    public TypeFieldSymbol(
        string name,
        TypeSymbol type,
        int? fixedStringLength,
        IReadOnlyList<int>? fixedArrayLowerBounds,
        IReadOnlyList<int>? fixedArrayUpperBounds,
        bool hasDefaultValue = false,
        object? defaultValue = null)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(type);

        if ((fixedArrayLowerBounds is null) != (fixedArrayUpperBounds is null))
        {
            throw new ArgumentException("Fixed array bounds must be provided together.");
        }

        if (fixedArrayLowerBounds is not null && type is not ArrayTypeSymbol)
        {
            throw new ArgumentException("Fixed array bounds are only valid for array-typed fields.", nameof(type));
        }

        if (fixedArrayLowerBounds is not null
            && type is ArrayTypeSymbol fixedArrayType
            && (fixedArrayLowerBounds.Count != fixedArrayUpperBounds!.Count
                || fixedArrayLowerBounds.Count != fixedArrayType.Rank))
        {
            throw new ArgumentException("Fixed array bounds count must match the array rank.", nameof(fixedArrayLowerBounds));
        }

        if (fixedStringLength is not null && !SupportsFixedString(type))
        {
            throw new ArgumentException("Fixed string length is only valid for STRING values or arrays of STRING.", nameof(type));
        }

        Type = type;
        FixedStringLength = fixedStringLength;
        FixedArrayLowerBounds = fixedArrayLowerBounds?.ToArray();
        FixedArrayUpperBounds = fixedArrayUpperBounds?.ToArray();
        HasDefaultValue = hasDefaultValue;
        DefaultValue = defaultValue;
    }

    public TypeSymbol Type { get; }

    public int? FixedStringLength { get; }

    public bool IsFixedString => FixedStringLength is not null;

    public bool IsArray => Type is ArrayTypeSymbol;

    public bool IsFixedArray => FixedArrayLowerBounds is not null;

    public bool IsDynamicArray => IsArray && !IsFixedArray;

    public IReadOnlyList<int>? FixedArrayLowerBounds { get; }

    public IReadOnlyList<int>? FixedArrayUpperBounds { get; }

    public bool HasDefaultValue { get; }

    public object? DefaultValue { get; }

    public int? FixedArrayLowerBound => FixedArrayLowerBounds is { Count: 1 }
        ? FixedArrayLowerBounds[0]
        : null;

    public int? FixedArrayUpperBound => FixedArrayUpperBounds is { Count: 1 }
        ? FixedArrayUpperBounds[0]
        : null;

    public int Ordinal { get; internal set; }

    private static bool SupportsFixedString(TypeSymbol type)
    {
        return type == TypeSymbol.String
            || type is ArrayTypeSymbol { ElementType: var elementType } && elementType == TypeSymbol.String;
    }
}

public class UserDefinedTypeSymbol : TypeSymbol
{
    private readonly Dictionary<string, TypeFieldSymbol> _fieldsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<FunctionSymbol>> _methodsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, List<FunctionSymbol>> _constructorsByArity = new();
    private IReadOnlyList<TypeFieldSymbol> _fields = Array.Empty<TypeFieldSymbol>();
    private IReadOnlyList<FunctionSymbol> _methods = Array.Empty<FunctionSymbol>();
    private IReadOnlyList<FunctionSymbol> _constructors = Array.Empty<FunctionSymbol>();
    private FunctionSymbol? _invariant;

    public UserDefinedTypeSymbol(string name)
        : base(name)
    {
    }

    public UserDefinedTypeSymbol(string name, string? containingModule)
        : base(name)
    {
        ContainingModule = containingModule;
    }

    /// <summary>
    /// Устойчивая идентичность типа: короткое имя для программы без модулей и
    /// имя с модулем для типа, объявленного в файле-модуле.
    /// </summary>
    public string TypeIdentity => TypeIdentityFormat.Format(Name, ContainingModule);

    public IReadOnlyList<TypeFieldSymbol> Fields => _fields;

    public IReadOnlyList<FunctionSymbol> Methods => _methods;

    public IReadOnlyList<FunctionSymbol> Constructors => _constructors;

    public FunctionSymbol? Invariant => _invariant;

    public bool IsCompleted { get; private set; }

    public bool MethodsCompleted { get; private set; }

    public void Complete(IReadOnlyList<TypeFieldSymbol> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (IsCompleted)
        {
            throw new InvalidOperationException($"User-defined type '{Name}' is already completed.");
        }

        _fields = fields;

        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            field.Ordinal = index;
            _fieldsByName[field.Name] = field;
        }

        IsCompleted = true;
    }

    public void CompleteMethods(
        IReadOnlyList<FunctionSymbol> methods,
        IReadOnlyList<FunctionSymbol>? constructors = null,
        FunctionSymbol? invariant = null)
    {
        ArgumentNullException.ThrowIfNull(methods);

        if (MethodsCompleted)
        {
            throw new InvalidOperationException($"User-defined type '{Name}' already has completed methods.");
        }

        _methods = methods;
        _constructors = constructors ?? Array.Empty<FunctionSymbol>();
        _invariant = invariant;

        foreach (var method in methods)
        {
            if (!_methodsByName.TryGetValue(method.ShortName, out var overloads))
            {
                overloads = [];
                _methodsByName.Add(method.ShortName, overloads);
            }

            overloads.Add(method);
        }

        foreach (var constructor in _constructors)
        foreach (var arity in Enumerable.Range(constructor.MinimumArgumentCount - 1,
            constructor.Parameters.Count - constructor.MinimumArgumentCount + 1))
        {
            if (!_constructorsByArity.TryGetValue(arity, out var constructorsForArity))
            {
                constructorsForArity = [];
                _constructorsByArity.Add(arity, constructorsForArity);
            }

            constructorsForArity.Add(constructor);
        }

        MethodsCompleted = true;
    }

    public virtual bool TryGetField(string name, out TypeFieldSymbol? field)
    {
        return _fieldsByName.TryGetValue(name, out field);
    }

    public bool TryGetMethods(string name, out IReadOnlyList<FunctionSymbol>? methods)
    {
        if (_methodsByName.TryGetValue(name, out var overloads))
        {
            methods = overloads;
            return true;
        }

        methods = null;
        return false;
    }

    public IReadOnlyList<FunctionSymbol> GetMethods(string name, int visibleArgumentCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!_methodsByName.TryGetValue(name, out var overloads))
        {
            return Array.Empty<FunctionSymbol>();
        }

        return overloads
            .Where(method => method.AcceptsArgumentCount(visibleArgumentCount + 1))
            .ToArray();
    }

    public IReadOnlyList<int> GetMethodArities(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!_methodsByName.TryGetValue(name, out var overloads))
        {
            return Array.Empty<int>();
        }

        return overloads
            .SelectMany(method => Enumerable.Range(method.MinimumArgumentCount - 1,
                method.Parameters.Count - method.MinimumArgumentCount + 1))
            .Distinct()
            .OrderBy(static value => value)
            .ToArray();
    }

    public IReadOnlyList<FunctionSymbol> GetConstructors(int visibleArgumentCount)
    {
        return _constructorsByArity.TryGetValue(visibleArgumentCount, out var constructors)
            ? constructors
            : Array.Empty<FunctionSymbol>();
    }

    public IReadOnlyList<int> GetConstructorArities()
    {
        return _constructorsByArity.Keys
            .OrderBy(static value => value)
            .ToArray();
    }

    public bool TryGetInvariant(out FunctionSymbol? invariant)
    {
        invariant = _invariant;
        return invariant is not null;
    }

}

public sealed class FunctionTypeSymbol : TypeSymbol
{
    private FunctionTypeSymbol(
        IReadOnlyList<TypeSymbol> parameterTypes,
        TypeSymbol returnType,
        IReadOnlyList<ParameterPassingMode> parameterPassingModes)
        : base(CreateName(parameterTypes, returnType, parameterPassingModes))
    {
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
        ParameterPassingModes = parameterPassingModes;
    }

    public IReadOnlyList<TypeSymbol> ParameterTypes { get; }

    public TypeSymbol ReturnType { get; }

    public IReadOnlyList<ParameterPassingMode> ParameterPassingModes { get; }

    public static FunctionTypeSymbol Create(
        IReadOnlyList<TypeSymbol> parameterTypes,
        TypeSymbol returnType,
        IReadOnlyList<ParameterPassingMode>? parameterPassingModes = null)
    {
        ArgumentNullException.ThrowIfNull(parameterTypes);
        ArgumentNullException.ThrowIfNull(returnType);
        parameterPassingModes ??= Enumerable.Repeat(ParameterPassingMode.ByVal, parameterTypes.Count).ToArray();

        if (parameterPassingModes.Count != parameterTypes.Count)
        {
            throw new ArgumentException("Parameter passing mode count must match parameter type count.", nameof(parameterPassingModes));
        }

        return new FunctionTypeSymbol(parameterTypes, returnType, parameterPassingModes);
    }

    public static FunctionTypeSymbol FromFunction(FunctionSymbol function)
    {
        ArgumentNullException.ThrowIfNull(function);
        // Для списка, создаваемого связывателем, сохраняем отдельные снимки
        // типа и режима; другие реализации IReadOnlyList идут общим путём.
        if (function.Parameters is List<ParameterSymbol> { Count: 1 } parameters
            && parameters.GetType() == typeof(List<ParameterSymbol>))
        {
            var parameterType = parameters[0].Type;
            var returnType = function.ReturnType;
            var passingMode = parameters[0].PassingMode;
            return Create(new TypeSymbol[] { parameterType }, returnType, new ParameterPassingMode[] { passingMode });
        }

        // Arrays and exact lists have cheap indexed access. Preserve two
        // independent projections, not a cached signature of a mutable list.
        var source = function.Parameters;
        if (source is ParameterSymbol[] || source.GetType() == typeof(List<ParameterSymbol>))
        {
            var count = source.Count;
            if (count == 0)
                return Create(Array.Empty<TypeSymbol>(), function.ReturnType, Array.Empty<ParameterPassingMode>());

            var types = new TypeSymbol[count];
            var modes = new ParameterPassingMode[count];
            if (source is ParameterSymbol[] array)
            {
                for (var i = 0; i < count; i++) types[i] = array[i].Type;
                for (var i = 0; i < count; i++) modes[i] = array[i].PassingMode;
            }
            else
            {
                var list = (List<ParameterSymbol>)source;
                for (var i = 0; i < count; i++) types[i] = list[i].Type;
                for (var i = 0; i < count; i++) modes[i] = list[i].PassingMode;
            }
            return Create(types, function.ReturnType, modes);
        }

        return Create(
            source.Select(static parameter => parameter.Type).ToArray(),
            function.ReturnType,
            source.Select(static parameter => parameter.PassingMode).ToArray());
    }

    public override bool Equals(object? obj)
    {
        if (obj is not FunctionTypeSymbol other)
        {
            return false;
        }

        if (ReturnType != other.ReturnType || ParameterTypes.Count != other.ParameterTypes.Count)
        {
            return false;
        }

        for (var index = 0; index < ParameterTypes.Count; index++)
        {
            if (ParameterTypes[index] != other.ParameterTypes[index]
                || ParameterPassingModes[index] != other.ParameterPassingModes[index])
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ReturnType);

        foreach (var parameterType in ParameterTypes)
        {
            hash.Add(parameterType);
        }

        foreach (var parameterPassingMode in ParameterPassingModes)
        {
            hash.Add(parameterPassingMode);
        }

        return hash.ToHashCode();
    }

    private static string CreateName(
        IReadOnlyList<TypeSymbol> parameterTypes,
        TypeSymbol returnType,
        IReadOnlyList<ParameterPassingMode> parameterPassingModes)
    {
        if (parameterTypes is TypeSymbol[] { Length: 0 }
            && parameterPassingModes is ParameterPassingMode[] { Length: 0 })
            return $"FUNCTION() AS {returnType.Name}";

        // FromFunction передаёт массивы; для одной позиции обходимся без
        // делегата и итератора Select, сохраняя отдельный объект сигнатуры.
        if (parameterTypes is TypeSymbol[] { Length: 1 } types
            && parameterPassingModes is ParameterPassingMode[] { Length: 1 } modes)
        {
            var prefix = modes[0] == ParameterPassingMode.ByRef ? "BYREF " : "";
            return $"FUNCTION({prefix}{types[0].Name}) AS {returnType.Name}";
        }

        if (parameterTypes is TypeSymbol[] typeArray
            && parameterPassingModes is ParameterPassingMode[] modeArray)
            return CreateArrayName(typeArray, returnType.Name, modeArray);

        var parameterList = string.Join(
            ", ",
            parameterTypes.Select((parameterType, index) => parameterPassingModes[index] == ParameterPassingMode.ByRef
                ? $"BYREF {parameterType.Name}"
                : parameterType.Name));
        return $"FUNCTION({parameterList}) AS {returnType.Name}";
    }

    private static string CreateArrayName(TypeSymbol[] types, string returnName, ParameterPassingMode[] modes)
    {
        const string start = "FUNCTION(";
        const string suffix = ") AS ";
        const string separator = ", ";
        const string byRef = "BYREF ";
        int length = checked(start.Length + suffix.Length + returnName.Length + (types.Length - 1) * separator.Length);
        for (var i = 0; i < types.Length; i++)
            length = checked(length + types[i].Name.Length + (modes[i] == ParameterPassingMode.ByRef ? byRef.Length : 0));

        return string.Create(length, (types, returnName, modes), static (destination, state) =>
        {
            start.AsSpan().CopyTo(destination);
            var position = start.Length;
            for (var i = 0; i < state.types.Length; i++)
            {
                if (i != 0)
                {
                    separator.AsSpan().CopyTo(destination[position..]);
                    position += separator.Length;
                }
                if (state.modes[i] == ParameterPassingMode.ByRef)
                {
                    byRef.AsSpan().CopyTo(destination[position..]);
                    position += byRef.Length;
                }
                var name = state.types[i].Name;
                name.AsSpan().CopyTo(destination[position..]);
                position += name.Length;
            }
            suffix.AsSpan().CopyTo(destination[position..]);
            state.returnName.AsSpan().CopyTo(destination[(position + suffix.Length)..]);
        });
    }
}

public enum ParameterPassingMode
{
    ByVal,
    ByRef
}

public static class ParameterPassingModeExtensions
{
    public static bool IsByRef(this ParameterPassingMode mode) => mode == ParameterPassingMode.ByRef;
}

public static class ParameterPassingModes
{
    public static Axiom.Semantics.ParameterPassingMode FromKeyword(SyntaxToken? keyword)
    {
        return keyword?.Kind == SyntaxKind.ByRefKeyword
            ? Axiom.Semantics.ParameterPassingMode.ByRef
            : Axiom.Semantics.ParameterPassingMode.ByVal;
    }
}

public class VariableSymbol : Symbol
{
    public VariableSymbol(string name, TypeSymbol type, bool isReadOnly, bool isGlobal, int? fixedStringLength = null)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (fixedStringLength is not null && !SupportsFixedString(type))
        {
            throw new ArgumentException("Fixed string length is only valid for STRING values or arrays of STRING.", nameof(type));
        }

        Type = type;
        IsReadOnly = isReadOnly;
        IsGlobal = isGlobal;
        FixedStringLength = fixedStringLength;
    }

    public TypeSymbol Type { get; }

    public bool IsReadOnly { get; }

    public bool IsGlobal { get; }

    public int? FixedStringLength { get; }

    public bool IsFixedString => FixedStringLength is not null;

    public bool IsArray => Type is ArrayTypeSymbol;

    private static bool SupportsFixedString(TypeSymbol type)
    {
        return type == TypeSymbol.String
            || type is ArrayTypeSymbol { ElementType: var elementType } && elementType == TypeSymbol.String;
    }
}

public sealed class ParameterSymbol : VariableSymbol
{
    public ParameterSymbol(string name, TypeSymbol type, int ordinal, Axiom.Semantics.ParameterPassingMode passingMode = Axiom.Semantics.ParameterPassingMode.ByVal, object? defaultValue = null)
        : base(name, type, isReadOnly: false, isGlobal: false)
    {
        if (ordinal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "Parameter ordinal must be non-negative.");
        }

        Ordinal = ordinal;
        PassingMode = passingMode;
        DefaultValue = defaultValue;
    }

    public object? DefaultValue { get; }
    public bool HasDefaultValue => DefaultValue is not null;

    public int Ordinal { get; }

    public Axiom.Semantics.ParameterPassingMode PassingMode { get; }

    public bool IsByRef => PassingMode == Axiom.Semantics.ParameterPassingMode.ByRef;

    public string DisplaySignature => (IsByRef ? "BYREF " : "") + Name + " AS " + Type.Name
        + (HasDefaultValue ? " = " + FormatDefaultValue(DefaultValue!) : "");

    private static string FormatDefaultValue(object value) => value switch
    {
        string text => Quote(text),
        bool boolean => boolean ? "TRUE" : "FALSE",
        DateOnly date => Quote(Axiom.Core.CanonicalTemporalText.Format(date)),
        TimeOnly time => Quote(Axiom.Core.CanonicalTemporalText.Format(time)),
        DateTime dateTime when dateTime.Kind == DateTimeKind.Utc => Quote(Axiom.Core.CanonicalTemporalText.Format(dateTime, instant: true)),
        DateTime dateTime => Quote(Axiom.Core.CanonicalTemporalText.Format(dateTime, instant: false)),
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    private static string Quote(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
}

public sealed class FunctionSymbol : Symbol
{
    public FunctionSymbol(
        string name,
        string? shortName,
        IReadOnlyList<ParameterSymbol> parameters,
        TypeSymbol returnType,
        FunctionSymbol? containingRoutine = null,
        bool isBuiltIn = false,
        BuiltinFunctionId? builtInId = null,
        bool hasImplicitSelfReceiver = false)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(returnType);

        if (isBuiltIn && builtInId is null)
        {
            throw new ArgumentException("Built-in functions must provide a canonical built-in id.", nameof(builtInId));
        }

        if (!isBuiltIn && builtInId is not null)
        {
            throw new ArgumentException("Only built-in functions can provide a built-in id.", nameof(builtInId));
        }

        ShortName = string.IsNullOrWhiteSpace(shortName) ? name : shortName;
        Parameters = parameters;
        var requiredCount = parameters.Count;
        while (requiredCount > 0 && parameters[requiredCount - 1].HasDefaultValue)
            requiredCount--;
        MinimumArgumentCount = requiredCount;
        ReturnType = returnType;
        ContainingRoutine = containingRoutine;
        IsBuiltIn = isBuiltIn;
        BuiltinId = builtInId;
        HasImplicitSelfReceiver = hasImplicitSelfReceiver;
    }

    public FunctionSymbol(
        string name,
        IReadOnlyList<ParameterSymbol> parameters,
        TypeSymbol returnType,
        FunctionSymbol? containingRoutine = null,
        bool isBuiltIn = false,
        BuiltinFunctionId? builtInId = null,
        bool hasImplicitSelfReceiver = false)
        : this(name, shortName: name, parameters, returnType, containingRoutine, isBuiltIn, builtInId, hasImplicitSelfReceiver)
    {
    }

    public IReadOnlyList<ParameterSymbol> Parameters { get; }

    /// <summary>
    /// Признак неявного получателя метода TYPE: первый параметр SELF создан
    /// связыванием, а не написан пользователем. Только он скрывается в
    /// пользовательской сигнатуре; параметр с именем THIS или SELF, объявленный
    /// вручную, остаётся видимым.
    /// </summary>
    public bool HasImplicitSelfReceiver { get; }

    /// <summary>
    /// Параметры без неявного получателя — та форма, которую видит пользователь.
    /// </summary>
    public IReadOnlyList<ParameterSymbol> VisibleParameters => HasImplicitSelfReceiver && Parameters.Count > 0
        ? Parameters.Skip(1).ToArray()
        : Parameters;

    public int MinimumArgumentCount { get; }
    public bool AcceptsArgumentCount(int count) => count >= MinimumArgumentCount && count <= Parameters.Count;

    public string ShortName { get; }
    public TypeSymbol ReturnType { get; }

    public FunctionSymbol? ContainingRoutine { get; }

    public bool IsBuiltIn { get; }

    public BuiltinFunctionId? BuiltinId { get; }

    public bool IsSub => ReturnType == TypeSymbol.Void;

    public bool IsLocal => ContainingRoutine is not null;
}
