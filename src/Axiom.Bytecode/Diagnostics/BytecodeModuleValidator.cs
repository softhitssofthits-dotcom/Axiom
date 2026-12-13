using Axiom.Core;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private const string SupportedCompatibilityToken = "axiom-bytecode-v1";
    private const BytecodeModuleFlags KnownModuleFlags = BytecodeModuleFlags.HasDebugInfo | BytecodeModuleFlags.UsesBuiltinTable;
    private static readonly TextLocation UnknownLocation = new(new TextSpan(0, 0), 1, 1);
    private readonly List<BytecodeDiagnostic> _diagnostics = [];

    public BytecodeValidationResult Validate(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        _diagnostics.Clear();

        ValidateHeader(module);
        ValidateModuleFlags(module);
        ValidateConstantPool(module);
        foreach (var table in module.DataTables)
        {
            if (table is null || table.Any(index => (uint)index >= (uint)module.ConstantPool.Count ||
                module.ConstantPool[index].Kind is not (BytecodeConstantKind.Integer or BytecodeConstantKind.Long or BytecodeConstantKind.Double or BytecodeConstantKind.Decimal or BytecodeConstantKind.String or BytecodeConstantKind.Boolean)))
                Report("BC4127", "Некорректная таблица DATA.", module);
        }

        var routinesById = ValidateRoutineTable(module);
        var globalsBySlot = ValidateGlobalTable(module);
        var builtinsById = ValidateBuiltinTable(module);

        ValidateEntryPoint(module, routinesById);

        ValidateDebugInfo(module, routinesById, globalsBySlot);

        foreach (var routine in module.Routines)
        {
            ValidateRoutine(module, routine, routinesById, globalsBySlot, builtinsById);
        }

        return new BytecodeValidationResult(_diagnostics.ToArray());
    }

    private void Report(string code, string message, BytecodeModule module, int? routineId = null, int? instructionIndex = null)
    {
        var location = ResolveLocation(module, routineId, instructionIndex);
        _diagnostics.Add(new BytecodeDiagnostic(code, message, location));
    }

    private static TextLocation ResolveLocation(BytecodeModule module, int? routineId, int? instructionIndex)
    {
        if (routineId is not null)
        {
            var routine = module.Routines.FirstOrDefault(candidate => candidate.Id == routineId.Value);
            if (routine is not null)
            {
                if (instructionIndex is not null
                    && module.DebugInfo is not null
                    && module.DebugInfo.TryGetLocation(routine.Id, instructionIndex.Value, out var instructionLocation))
                {
                    return instructionLocation;
                }

                return routine.Location;
            }
        }

        return UnknownLocation;
    }
}
