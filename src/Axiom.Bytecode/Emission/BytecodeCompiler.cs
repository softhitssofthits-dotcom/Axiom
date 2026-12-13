using Axiom.Core;
using Axiom.Semantics;
using Axiom.Syntax;

namespace Axiom.Bytecode;

public sealed partial class BytecodeCompiler
{
    private readonly List<BytecodeDiagnostic> _diagnostics = [];
    private readonly Dictionary<ConstantKey, int> _constantIndices = [];
    private readonly List<BytecodeConstant> _constants = [];
    private readonly Dictionary<BoundDataTable, int> _dataTableIndices = [];
    private readonly List<int[]> _dataTables = [];
    private readonly Dictionary<VariableSymbol, int> _globalSlots = [];
    private readonly List<BytecodeGlobal> _globals = [];
    private readonly HashSet<VariableSymbol> _liftedEntryGlobals = [];
    private readonly Dictionary<BuiltinBindingKey, int> _builtinIndices = [];
    private readonly List<BuiltinBinding> _builtins = [];
    private readonly Dictionary<FunctionSymbol, int> _routineIds = [];
    private readonly Dictionary<int, IReadOnlyList<VariableSymbol>> _transitiveCaptures = [];
    private readonly List<SourceInstructionMap> _instructionMap = [];
    private readonly List<BytecodeRoutineDebugInfo> _routineDebugInfo = [];
    private readonly Dictionary<int, TypeSymbol> _routineResultTypesById = [];

    public BytecodeCompilerResult Compile(LoweredProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);

        Reset();
        foreach (var table in program.DataTables)
        {
            _dataTableIndices.Add(table, _dataTables.Count);
            _dataTables.Add(table.Items.Select(item =>
            {
                if (!TryGetConstantKind(item.Type, out var kind)) throw new InvalidOperationException("Unsupported DATA literal.");
                return RegisterConstant(kind, item.Value);
            }).ToArray());
        }

        var loweredRoutines = program.AllRoutines.ToArray();
        CollectLiftedEntryGlobals(program, _liftedEntryGlobals);
        RegisterRoutineIds(loweredRoutines);
        ComputeTransitiveCaptures(loweredRoutines);

        var routines = new List<BytecodeRoutine>(loweredRoutines.Length);
        foreach (var loweredRoutine in loweredRoutines)
        {
            var compiledRoutine = CompileRoutine(loweredRoutine);
            if (compiledRoutine is not null)
            {
                routines.Add(compiledRoutine);
            }
        }

        if (_diagnostics.Count > 0)
        {
            return new BytecodeCompilerResult(null, _diagnostics.ToArray());
        }

        var headerFlags = BytecodeModuleFlags.HasDebugInfo;
        if (_builtins.Count > 0)
        {
            headerFlags |= BytecodeModuleFlags.UsesBuiltinTable;
        }

        var module = new BytecodeModule(
            new BytecodeHeader(
                BytecodeFormatVersion.V1,
                "Axiom language vNext",
                headerFlags,
                "axiom-bytecode-v1"),
            new ConstantPool(_constants.ToArray()),
            routines,
            _globals.ToArray(),
            _builtins.ToArray(),
            new BytecodeDebugInfo(_instructionMap.ToArray(), _routineDebugInfo.ToArray()),
            entryPointRoutineId: program.EntryPoint.Id,
            dataTables: _dataTables.ToArray());

        var validationResult = new BytecodeModuleValidator().Validate(module);
        if (!validationResult.Succeeded)
        {
            return new BytecodeCompilerResult(null, validationResult.Diagnostics);
        }

        return new BytecodeCompilerResult(module, Array.Empty<BytecodeDiagnostic>());
    }

    private void Reset()
    {
        _diagnostics.Clear();
        _constantIndices.Clear();
        _constants.Clear();
        _dataTables.Clear();
        _dataTableIndices.Clear();
        _globalSlots.Clear();
        _globals.Clear();
        _liftedEntryGlobals.Clear();
        _entryDebugSlots.Clear();
        _builtinIndices.Clear();
        _builtins.Clear();
        _routineIds.Clear();
        _routineResultTypesById.Clear();
        _transitiveCaptures.Clear();
        _instructionMap.Clear();
        _routineDebugInfo.Clear();
    }

    private void RegisterRoutineIds(IEnumerable<LoweredRoutine> routines)
    {
        foreach (var routine in routines)
        {
            RegisterConstant(BytecodeConstantKind.RoutineName, routine.Name);
            // Тип результата каждой процедуры известен до эмиссии: он нужен
            // расчёту максимальной высоты стека для целей Call/CallByRef,
            // скомпилированных раньше самой цели.
            _routineResultTypesById[routine.Id] = routine.ResultType;

            if (routine.Symbol is null)
            {
                continue;
            }

            _routineIds[routine.Symbol] = routine.Id;
        }
    }

    private BytecodeRoutine? CompileRoutine(LoweredRoutine routine)
    {
        var parameterSlots = CreateParameterSlotMap(routine);
        var localSlots = CreateLocalSlotMap(routine, parameterSlots, _liftedEntryGlobals);
        var captureSlots = CreateCaptureSlotMap(routine, parameterSlots, localSlots);
        var labelTargets = ResolveLabelTargets(routine, parameterSlots, localSlots, captureSlots);
        var instructions = new List<BytecodeInstruction>(routine.Instructions.Count);
        var loweredScopes = MapLoweredScopes(routine);
        var emittedScopes = new List<BoundDebugScope?>();
        if (routine.IsEntryPoint)
            foreach (var (variable, slot) in localSlots)
                if (variable.IsGlobal) _entryDebugSlots.Add(variable, slot);

        for (var loweredIndex = 0; loweredIndex < routine.Instructions.Count; loweredIndex++)
        {
            var scope = loweredScopes?[loweredIndex];
            var instruction = routine.Instructions[loweredIndex];
            if (instruction.Kind == LoweredInstructionKind.Label)
            {
                continue;
            }

            BytecodeInstruction? bytecodeInstruction;
            TextLocation sourceLocation;
            if (TryEmitCollapsedInstruction(
                    routine,
                    loweredIndex,
                    parameterSlots,
                    localSlots,
                    captureSlots,
                    labelTargets,
                    out bytecodeInstruction,
                    out sourceLocation))
            {
                loweredIndex += GetCollapsedInstructionWidth(
                    routine.Instructions,
                    loweredIndex,
                    parameterSlots,
                    localSlots,
                    captureSlots) - 1;
            }
            else
            {
                bytecodeInstruction = EmitInstruction(
                    routine,
                    instruction,
                    parameterSlots,
                    localSlots,
                    captureSlots,
                    labelTargets);
                sourceLocation = instruction.Location;
            }

            if (bytecodeInstruction is null)
            {
                continue;
            }

            var instructionIndex = instructions.Count;
            instructions.Add(bytecodeInstruction);
            if (loweredScopes is not null) emittedScopes.Add(scope);
            _instructionMap.Add(new SourceInstructionMap(routine.Id, instructionIndex, sourceLocation));
        }

        if (_diagnostics.Count > 0)
        {
            return null;
        }

        var localVariables = CreateRoutineLocalVariables(parameterSlots, localSlots);

        _routineDebugInfo.Add(new BytecodeRoutineDebugInfo(
            routine.Id,
            parameterSlots.ToDictionary(static pair => pair.Value, static pair => pair.Key.Name),
            localVariables.Select((variable, index) => new KeyValuePair<int, string>(index, variable.Name))
                .ToDictionary(static pair => pair.Key, static pair => pair.Value),
            [new BytecodeBlockDebugRange("body", 0, instructions.Count)],
            BuildDebugScopeTable(emittedScopes, parameterSlots, localSlots, captureSlots)));

        return new BytecodeRoutine(
            routine.Id,
            routine.Name,
            routine.Location,
            routine.ResultType,
            parameterCount: parameterSlots.Count,
            localSlotCount: parameterSlots.Count + localSlots.Count,
            instructions.ToArray(),
            BytecodeStackDepth.ComputeMaxEvaluationStackDepth(
                instructions,
                _routineResultTypesById,
                _builtins.ToDictionary(static binding => binding.Id)),
            routine.IsEntryPoint,
            routine.Symbol,
            parameterSlots.OrderBy(static pair => pair.Value).Select(static pair => (VariableSymbol)pair.Key).ToArray(),
            localVariables,
            captureSlots.OrderBy(static pair => pair.Value).Select(static pair => pair.Key).ToArray());
    }

    private readonly record struct ConstantKey(BytecodeConstantKind Kind, object? Value);

    private readonly record struct BuiltinBindingKey(BuiltinFunctionId Id, string Signature)
    {
        public static BuiltinBindingKey Create(FunctionSymbol function, BuiltinFunctionId id)
        {
            return new BuiltinBindingKey(
                id,
                string.Join(
                    "->",
                    string.Join(",", function.Parameters.Select(static parameter => parameter.Type.Name)),
                    function.ReturnType.Name));
        }
    }
}