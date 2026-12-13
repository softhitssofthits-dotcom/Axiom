using Axiom.Core;
using Axiom.Semantics;
using Axiom.Syntax;

namespace Axiom.Bytecode;

/// <summary>
/// Промежуточная инструкция с двумя ссылочными операндами.
/// Вид операции задаёт смысл операндов; редкие составные нагрузки
/// выделяются отдельно. Фабрики сохраняют типизированный контракт.
/// </summary>
public sealed class LoweredInstruction
{
    private sealed record ByRefOperands(
        FunctionSymbol Function,
        IReadOnlyList<VariableSymbol> Variables,
        IReadOnlyList<int> ArgumentIndices,
        IReadOnlyList<LoweredByRefAddress?> Addresses);

    private sealed record ErrorHandlerOperands(
        VariableSymbol? CatchVariable,
        string? CatchLabel,
        string? FinallyLabel,
        string EndLabel);

    // Operand: символ, тип, список переменных либо составная нагрузка.
    // Auxiliary: литерал, имя, метка или приглашение INPUT (в зависимости от Kind).
    private readonly object? _operand;
    private readonly object? _auxiliary;
    private readonly int? _modifier;

    private LoweredInstruction(
        LoweredInstructionKind kind,
        TextLocation location,
        object? operand = null,
        object? auxiliary = null,
        int valueCount = 0,
        int flags = 0,
        int indexRangeMask = 0,
        int? modifier = null,
        bool preserve = false,
        bool handlerReceivesKeyText = false)
    {
        Kind = kind;
        Location = location;
        _operand = operand;
        _auxiliary = auxiliary;
        _modifier = modifier;
        ValueCount = valueCount;
        Flags = flags;
        IndexRangeMask = indexRangeMask;
        Preserve = preserve;
        HandlerReceivesKeyText = handlerReceivesKeyText;
    }

    public LoweredInstructionKind Kind { get; }

    public TextLocation Location { get; }

    public TypeFieldSymbol? Field => _operand as TypeFieldSymbol;

    public object? LiteralValue => Kind == LoweredInstructionKind.LoadLiteral ? _auxiliary : null;

    public TypeSymbol? ValueType => _operand as TypeSymbol;
    public BoundDataTable? DataTable => _auxiliary as BoundDataTable;
    public static LoweredInstruction DataOperation(LoweredInstructionKind kind, TextLocation location, BoundDataTable table, TypeSymbol? targetType = null)
        => new(kind, location, operand: targetType, auxiliary: table);

    public VariableSymbol? Variable => _operand is ErrorHandlerOperands handler
        ? handler.CatchVariable : _operand as VariableSymbol;

    public FunctionSymbol? Function => _operand is ByRefOperands call
        ? call.Function : _operand as FunctionSymbol;

    public SyntaxKind? OperatorKind => Kind is LoweredInstructionKind.UnaryOperation or LoweredInstructionKind.BinaryOperation
        ? (SyntaxKind?)_modifier : null;

    public PrintSeparatorKind? SeparatorKind => Kind is LoweredInstructionKind.PrintUsing or LoweredInstructionKind.PrintSeparator
        ? (PrintSeparatorKind?)_modifier : null;

    public BoundFileOpenMode? FileOpenMode => Kind == LoweredInstructionKind.OpenFile
        ? (BoundFileOpenMode?)_modifier : null;

    public IReadOnlyList<VariableSymbol> Variables => _operand is ByRefOperands call
        ? call.Variables : _operand as IReadOnlyList<VariableSymbol> ?? Array.Empty<VariableSymbol>();

    public IReadOnlyList<int> IntegerOperands => (_operand as ByRefOperands)?.ArgumentIndices ?? Array.Empty<int>();

    private bool HasLabel => Kind is LoweredInstructionKind.Label or LoweredInstructionKind.Jump
        or LoweredInstructionKind.JumpIfTrue or LoweredInstructionKind.JumpIfFalse
        or LoweredInstructionKind.JumpIfForDoneLocal;

    public string? Label => HasLabel ? _auxiliary as string : null;

    public string? CatchLabel => (_operand as ErrorHandlerOperands)?.CatchLabel;

    public string? FinallyLabel => (_operand as ErrorHandlerOperands)?.FinallyLabel;

    public string? EndLabel => (_operand as ErrorHandlerOperands)?.EndLabel;

    public string? DisplayName => HasLabel || Kind is LoweredInstructionKind.LoadLiteral or LoweredInstructionKind.Input
        ? null : _auxiliary as string;

    public string? PromptText => Kind == LoweredInstructionKind.Input ? _auxiliary as string : null;

    public int ValueCount { get; }

    public bool Preserve { get; }

    public bool HandlerReceivesKeyText { get; }

    public int Flags { get; }

    public int IndexRangeMask { get; }

    public IReadOnlyList<LoweredByRefAddress?> ByRefAddresses
        => (_operand as ByRefOperands)?.Addresses ?? Array.Empty<LoweredByRefAddress?>();

    public static LoweredInstruction LabelMarker(TextLocation location, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new LoweredInstruction(LoweredInstructionKind.Label, location, auxiliary: label);
    }

    public static LoweredInstruction LoadLiteral(TextLocation location, object? value, TypeSymbol valueType)
    {
        ArgumentNullException.ThrowIfNull(valueType);
        return new LoweredInstruction(LoweredInstructionKind.LoadLiteral, location, operand: valueType, auxiliary: value);
    }

    public static LoweredInstruction LoadFunction(TextLocation location, FunctionSymbol function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return new LoweredInstruction(LoweredInstructionKind.LoadFunction, location, operand: function);
    }

    public static LoweredInstruction LoadVariable(TextLocation location, VariableSymbol variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new LoweredInstruction(LoweredInstructionKind.LoadVariable, location, operand: variable);
    }

    public static LoweredInstruction StoreVariable(TextLocation location, VariableSymbol variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new LoweredInstruction(LoweredInstructionKind.StoreVariable, location, operand: variable);
    }

    public static LoweredInstruction FreshLocal(TextLocation location, VariableSymbol variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new LoweredInstruction(LoweredInstructionKind.FreshLocal, location, operand: variable);
    }

    public static LoweredInstruction ClearForEachItem(TextLocation location, VariableSymbol variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new LoweredInstruction(LoweredInstructionKind.ClearForEachItem, location, operand: variable);
    }

    public static LoweredInstruction BindArrayElement(
        TextLocation location,
        VariableSymbol targetVariable,
        VariableSymbol sourceArrayVariable,
        VariableSymbol structuralVersionVariable,
        IReadOnlyList<VariableSymbol> indices)
    {
        ArgumentNullException.ThrowIfNull(targetVariable);
        ArgumentNullException.ThrowIfNull(sourceArrayVariable);
        ArgumentNullException.ThrowIfNull(structuralVersionVariable);
        ArgumentNullException.ThrowIfNull(indices);
        if (indices.Count == 0)
        {
            throw new ArgumentException("At least one array index is required.", nameof(indices));
        }

        return new LoweredInstruction(
            LoweredInstructionKind.BindArrayElement,
            location,
            operand: new[] { targetVariable, sourceArrayVariable, structuralVersionVariable }.Concat(indices).ToArray(),
            valueCount: indices.Count);
    }

    public static LoweredInstruction GetArrayStructuralVersion(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.GetArrayStructuralVersion, location);
    }

    public static LoweredInstruction AppendStringVariable(TextLocation location, VariableSymbol variable, bool useDisplayString)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new LoweredInstruction(
            LoweredInstructionKind.AppendStringVariable,
            location,
            operand: variable,
            preserve: useDisplayString);
    }

    public static LoweredInstruction UnaryOperation(TextLocation location, SyntaxKind operatorKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.UnaryOperation, location, modifier: (int)operatorKind);
    }

    public static LoweredInstruction BinaryOperation(TextLocation location, SyntaxKind operatorKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.BinaryOperation, location, modifier: (int)operatorKind);
    }

    public static LoweredInstruction Convert(TextLocation location, TypeSymbol valueType)
    {
        ArgumentNullException.ThrowIfNull(valueType);
        return new LoweredInstruction(LoweredInstructionKind.Convert, location, operand: valueType);
    }

    public static LoweredInstruction CallFunction(TextLocation location, FunctionSymbol function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return new LoweredInstruction(LoweredInstructionKind.CallFunction, location, operand: function);
    }

    public static LoweredInstruction CallFunctionByRef(
        TextLocation location,
        FunctionSymbol function,
        int byValArgumentCount,
        IReadOnlyList<int> argumentIndices,
        IReadOnlyList<VariableSymbol> byRefVariables,
        IReadOnlyList<LoweredByRefAddress?>? byRefAddresses = null)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(argumentIndices);
        ArgumentNullException.ThrowIfNull(byRefVariables);
        return new LoweredInstruction(
            LoweredInstructionKind.CallFunctionByRef,
            location,
            operand: new ByRefOperands(function, byRefVariables, argumentIndices, byRefAddresses ?? Array.Empty<LoweredByRefAddress?>()),
            valueCount: byValArgumentCount);
    }

    public static LoweredInstruction CallValue(TextLocation location, int argumentCount, TypeSymbol returnType)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(argumentCount);
        ArgumentNullException.ThrowIfNull(returnType);
        return new LoweredInstruction(LoweredInstructionKind.CallValue, location, operand: returnType, valueCount: argumentCount);
    }

    public static LoweredInstruction CreateRecord(TextLocation location, UserDefinedTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new LoweredInstruction(LoweredInstructionKind.CreateRecord, location, operand: type, auxiliary: type.Name);
    }

    public static LoweredInstruction RedimArray(TextLocation location, string displayName, bool preserve, int dimensionCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimensionCount);
        return new LoweredInstruction(
            LoweredInstructionKind.RedimArray,
            location,
            auxiliary: displayName,
            valueCount: dimensionCount,
            preserve: preserve);
    }

    public static LoweredInstruction EraseArray(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.EraseArray, location, auxiliary: displayName);
    }

    public static LoweredInstruction LoadElement(TextLocation location, string displayName, int dimensionCount, int indexRangeMask = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimensionCount);
        return new LoweredInstruction(
            LoweredInstructionKind.LoadElement,
            location,
            auxiliary: displayName,
            valueCount: dimensionCount,
            indexRangeMask: indexRangeMask);
    }

    public static LoweredInstruction StoreElement(TextLocation location, string displayName, int dimensionCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimensionCount);
        return new LoweredInstruction(
            LoweredInstructionKind.StoreElement,
            location,
            auxiliary: displayName,
            valueCount: dimensionCount);
    }

    public static LoweredInstruction LoadField(TextLocation location, TypeFieldSymbol field)
        => new(LoweredInstructionKind.LoadField, location, operand: field, auxiliary: field.Name);

    public static LoweredInstruction StoreField(TextLocation location, TypeFieldSymbol field)
        => new(LoweredInstructionKind.StoreField, location, operand: field, auxiliary: field.Name);

    public static LoweredInstruction LoadField(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.LoadField, location, auxiliary: displayName);
    }

    public static LoweredInstruction StoreField(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.StoreField, location, auxiliary: displayName);
    }

    public static LoweredInstruction OpenFile(TextLocation location, BoundFileOpenMode mode, string displayName, bool hasEncoding = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.OpenFile, location, modifier: (int)mode, auxiliary: displayName, flags: hasEncoding ? 1 : 0);
    }

    public static LoweredInstruction CloseFile(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.CloseFile, location);
    }

    public static LoweredInstruction ValidateTypeInvariant(TextLocation location, string displayName, FunctionSymbol? constructor = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.ValidateTypeInvariant, location, auxiliary: displayName, operand: constructor);
    }

    public static LoweredInstruction ValidateForStep(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.ValidateForStep, location);
    }

    /// <summary>
    /// Прямая эмиссия проверки завершения локального цикла FOR: понижатель
    /// знает переменные счётчика, конца и шага и метку выхода, поэтому эмиттер
    /// разрешает слоты и цель без обратного распознавания шаблона.
    /// </summary>
    public static LoweredInstruction JumpIfForDoneLocal(
        TextLocation location,
        VariableSymbol counterVariable,
        VariableSymbol endVariable,
        VariableSymbol stepVariable,
        string endLabel)
    {
        ArgumentNullException.ThrowIfNull(counterVariable);
        ArgumentNullException.ThrowIfNull(endVariable);
        ArgumentNullException.ThrowIfNull(stepVariable);
        ArgumentException.ThrowIfNullOrWhiteSpace(endLabel);
        return new LoweredInstruction(
            LoweredInstructionKind.JumpIfForDoneLocal,
            location,
            operand: new VariableSymbol[] { counterVariable, endVariable, stepVariable },
            auxiliary: endLabel);
    }

    /// <summary>Прямая эмиссия инкремента счётчика локального цикла FOR.</summary>
    public static LoweredInstruction AdvanceForLoopLocal(
        TextLocation location,
        VariableSymbol counterVariable,
        VariableSymbol stepVariable)
    {
        ArgumentNullException.ThrowIfNull(counterVariable);
        ArgumentNullException.ThrowIfNull(stepVariable);
        return new LoweredInstruction(
            LoweredInstructionKind.AdvanceForLoopLocal,
            location,
            operand: new VariableSymbol[] { counterVariable, stepVariable });
    }

    public static LoweredInstruction StatementBoundary(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.StatementBoundary, location);
    }

    public static LoweredInstruction TimerControl(TextLocation location, BoundOnKeyActionKind action)
    {
        return new LoweredInstruction(action switch
        {
            BoundOnKeyActionKind.Register => LoweredInstructionKind.RegisterTimerHandler,
            BoundOnKeyActionKind.Unregister => LoweredInstructionKind.UnregisterTimerHandler,
            BoundOnKeyActionKind.Pause => LoweredInstructionKind.PauseTimerHandler,
            BoundOnKeyActionKind.Resume => LoweredInstructionKind.ResumeTimerHandler,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        }, location);
    }

    public static LoweredInstruction RegisterKeyHandler(TextLocation location, bool handlerReceivesKeyText)
    {
        return new LoweredInstruction(LoweredInstructionKind.RegisterKeyHandler, location, handlerReceivesKeyText: handlerReceivesKeyText);
    }

    public static LoweredInstruction UnregisterKeyHandler(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.UnregisterKeyHandler, location);
    }

    public static LoweredInstruction PauseKeyHandler(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.PauseKeyHandler, location);
    }

    public static LoweredInstruction ResumeKeyHandler(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.ResumeKeyHandler, location);
    }

    public static LoweredInstruction RegisterMouseHandler(TextLocation location, bool handlerReceivesEvent, BoundMouseEventKind eventKind)
    {
        return new LoweredInstruction(
            LoweredInstructionKind.RegisterMouseHandler,
            location,
            handlerReceivesKeyText: handlerReceivesEvent,
            flags: (int)eventKind);
    }

    public static LoweredInstruction UnregisterMouseHandler(TextLocation location, BoundMouseEventKind eventKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.UnregisterMouseHandler, location, flags: (int)eventKind);
    }

    public static LoweredInstruction PauseMouseHandler(TextLocation location, BoundMouseEventKind eventKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.PauseMouseHandler, location, flags: (int)eventKind);
    }

    public static LoweredInstruction ResumeMouseHandler(TextLocation location, BoundMouseEventKind eventKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.ResumeMouseHandler, location, flags: (int)eventKind);
    }

    public static LoweredInstruction PrintValue(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.PrintValue, location);
    }

    public static LoweredInstruction Screen(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Screen, location);
    }

    public static LoweredInstruction Screen(TextLocation location, int valueCount)
    {
        return new LoweredInstruction(LoweredInstructionKind.Screen, location, valueCount: valueCount);
    }

    public static LoweredInstruction PCopy(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.PCopy, location);
    }

    public static LoweredInstruction View(
        TextLocation location,
        bool useScreenCoordinates,
        bool hasCoordinates,
        bool hasFillColor,
        bool hasBorderColor)
    {
        var flags = 0;
        if (useScreenCoordinates)
        {
            flags |= 1;
        }

        if (hasCoordinates)
        {
            flags |= 2;
        }

        if (hasFillColor)
        {
            flags |= 4;
        }

        if (hasBorderColor)
        {
            flags |= 8;
        }

        var valueCount = hasCoordinates ? 4 + (hasFillColor ? 1 : 0) + (hasBorderColor ? 1 : 0) : 0;
        return new LoweredInstruction(LoweredInstructionKind.View, location, valueCount: valueCount, flags: flags);
    }

    public static LoweredInstruction ViewPrint(TextLocation location, bool hasRows)
    {
        return new LoweredInstruction(LoweredInstructionKind.ViewPrint, location, valueCount: hasRows ? 2 : 0);
    }

    public static LoweredInstruction Window(
        TextLocation location,
        bool useScreenCoordinates,
        bool hasCoordinates)
    {
        var flags = 0;
        if (useScreenCoordinates)
        {
            flags |= 1;
        }

        if (hasCoordinates)
        {
            flags |= 2;
        }

        return new LoweredInstruction(LoweredInstructionKind.Window, location, valueCount: hasCoordinates ? 4 : 0, flags: flags);
    }

    public static LoweredInstruction Cls(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Cls, location);
    }

    public static LoweredInstruction Color(TextLocation location, BoundColorBackgroundMode backgroundMode)
    {
        return new LoweredInstruction(
            LoweredInstructionKind.Color,
            location,
            valueCount: backgroundMode == BoundColorBackgroundMode.Color ? 2 : 1,
            flags: (int)backgroundMode);
    }

    public static LoweredInstruction Locate(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Locate, location);
    }

    public static LoweredInstruction Palette(TextLocation location, bool hasColor)
    {
        return new LoweredInstruction(LoweredInstructionKind.Palette, location, valueCount: hasColor ? 2 : 0);
    }

    public static LoweredInstruction Palette(TextLocation location, int valueCount)
    {
        return new LoweredInstruction(LoweredInstructionKind.Palette, location, valueCount: valueCount);
    }

    public static LoweredInstruction PSet(TextLocation location, bool reset, bool hasColor, bool isRelative)
    {
        var flags = 0;
        if (reset)
        {
            flags |= 1;
        }

        if (isRelative)
        {
            flags |= 2;
        }

        return new LoweredInstruction(LoweredInstructionKind.PSet, location, valueCount: hasColor ? 3 : 2, flags: flags);
    }

    public static LoweredInstruction Get(TextLocation location, bool isStartRelative, bool isEndRelative)
    {
        var flags = 0;
        if (isStartRelative)
        {
            flags |= 1;
        }

        if (isEndRelative)
        {
            flags |= 2;
        }

        return new LoweredInstruction(LoweredInstructionKind.Get, location, valueCount: 5, flags: flags);
    }

    public static LoweredInstruction Put(TextLocation location, BoundPutActionKind action, bool isRelative)
    {
        var flags = ((int)action) << 1;
        if (isRelative)
        {
            flags |= 1;
        }

        return new LoweredInstruction(LoweredInstructionKind.Put, location, valueCount: 3, flags: flags);
    }

    public static LoweredInstruction Line(
        TextLocation location,
        BoundLineBoxKind boxKind,
        bool hasColor,
        bool hasExplicitStartPoint,
        bool isStartRelative,
        bool isEndRelative)
    {
        var flags = (int)boxKind;
        if (hasExplicitStartPoint)
        {
            flags |= 4;
        }

        if (isStartRelative)
        {
            flags |= 8;
        }

        if (isEndRelative)
        {
            flags |= 16;
        }

        return new LoweredInstruction(
            LoweredInstructionKind.Line,
            location,
            valueCount: hasColor ? (hasExplicitStartPoint ? 5 : 3) : (hasExplicitStartPoint ? 4 : 2),
            flags: flags);
    }

    public static LoweredInstruction Circle(
        TextLocation location,
        bool isRelative,
        bool hasColor,
        bool hasStart,
        bool hasEnd,
        bool hasAspect)
    {
        var flags = 0;
        if (isRelative)
        {
            flags |= 1;
        }

        if (hasColor)
        {
            flags |= 16;
        }

        if (hasStart)
        {
            flags |= 2;
        }

        if (hasEnd)
        {
            flags |= 4;
        }

        if (hasAspect)
        {
            flags |= 8;
        }

        var valueCount = 3
            + (hasColor ? 1 : 0)
            + (hasStart ? 1 : 0)
            + (hasEnd ? 1 : 0)
            + (hasAspect ? 1 : 0);
        return new LoweredInstruction(LoweredInstructionKind.Circle, location, valueCount: valueCount, flags: flags);
    }

    public static LoweredInstruction Paint(TextLocation location, bool isRelative, bool hasFillColor, bool hasBorderColor, bool hasBackground)
    {
        var flags = 0;
        if (isRelative)
        {
            flags |= 1;
        }

        if (hasFillColor)
        {
            flags |= 2;
        }

        if (hasBorderColor)
        {
            flags |= 4;
        }

        if (hasBackground)
        {
            flags |= 8;
        }

        var valueCount = 2
            + (hasFillColor ? 1 : 0)
            + (hasBorderColor ? 1 : 0)
            + (hasBackground ? 1 : 0);
        return new LoweredInstruction(LoweredInstructionKind.Paint, location, valueCount: valueCount, flags: flags);
    }

    public static LoweredInstruction Canvas(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Canvas, location, valueCount: 2);
    }

    public static LoweredInstruction Smooth(TextLocation location, bool enabled)
    {
        return new LoweredInstruction(LoweredInstructionKind.Smooth, location, flags: enabled ? 1 : 0);
    }

    public static LoweredInstruction BeginFrame(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.BeginFrame, location);
    }

    public static LoweredInstruction Present(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Present, location);
    }

    public static LoweredInstruction Camera(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Camera, location, valueCount: 2);
    }

    public static LoweredInstruction Viewport(TextLocation location, bool hasCoordinates)
    {
        return new LoweredInstruction(LoweredInstructionKind.Viewport, location, valueCount: hasCoordinates ? 4 : 0);
    }

    public static LoweredInstruction ResetCamera(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.ResetCamera, location);
    }

    public static LoweredInstruction Cls(TextLocation location, bool hasColor)
    {
        return new LoweredInstruction(LoweredInstructionKind.Cls, location, valueCount: hasColor ? 1 : 0);
    }

    public static LoweredInstruction Draw(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Draw, location, valueCount: 1);
    }

    public static LoweredInstruction DrawRect(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawRect, location, valueCount: 5);
    }

    public static LoweredInstruction FillRect(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.FillRect, location, valueCount: 5);
    }

    public static LoweredInstruction DrawLine(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawLine, location, valueCount: 5);
    }

    public static LoweredInstruction DrawCircle(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawCircle, location, valueCount: 4);
    }

    public static LoweredInstruction FillCircle(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.FillCircle, location, valueCount: 4);
    }

    public static LoweredInstruction DrawText(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawText, location, valueCount: 4);
    }

    public static LoweredInstruction DrawImage(TextLocation location, bool hasScale)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawImage, location, valueCount: hasScale ? 1 : 0);
    }

    public static LoweredInstruction DrawSprite(TextLocation location, bool hasScale)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawSprite, location, valueCount: hasScale ? 1 : 0);
    }

    public static LoweredInstruction DrawTile(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawTile, location, valueCount: 4);
    }

    public static LoweredInstruction DrawTilemap(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawTilemap, location, valueCount: 3);
    }

    public static LoweredInstruction DrawTileLayer(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.DrawTileLayer, location, valueCount: 4);
    }

    public static LoweredInstruction SetMapTile(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.SetMapTile, location, valueCount: 7);
    }

    public static LoweredInstruction PrintUsing(TextLocation location, int valueCount, PrintSeparatorKind? separatorKind)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(valueCount);
        return new LoweredInstruction(LoweredInstructionKind.PrintUsing, location, modifier: (int?)separatorKind, valueCount: valueCount);
    }

    public static LoweredInstruction PrintSeparator(TextLocation location, PrintSeparatorKind separatorKind)
    {
        return new LoweredInstruction(LoweredInstructionKind.PrintSeparator, location, modifier: (int?)separatorKind);
    }

    public static LoweredInstruction PrintLine(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.PrintLine, location);
    }

    public static LoweredInstruction Input(TextLocation location, IReadOnlyList<VariableSymbol> variables, string? promptText)
    {
        ArgumentNullException.ThrowIfNull(variables);
        return new LoweredInstruction(
            LoweredInstructionKind.Input,
            location,
            operand: variables,
            auxiliary: promptText,
            valueCount: variables.Count);
    }

    public static LoweredInstruction ReseedRandom(TextLocation location, bool hasSeed)
    {
        return new LoweredInstruction(LoweredInstructionKind.ReseedRandom, location, valueCount: hasSeed ? 1 : 0);
    }

    public static LoweredInstruction Sleep(TextLocation location, bool hasDuration)
    {
        return new LoweredInstruction(LoweredInstructionKind.Sleep, location, valueCount: hasDuration ? 1 : 0);
    }

    public static LoweredInstruction FormatInterpolatedPart(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.FormatInterpolatedPart, location);
    }

    public static LoweredInstruction PushErrorHandler(
        TextLocation location,
        string? catchLabel,
        string? finallyLabel,
        string endLabel,
        VariableSymbol? catchVariable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endLabel);
        return new LoweredInstruction(
            LoweredInstructionKind.PushErrorHandler,
            location,
            operand: new ErrorHandlerOperands(catchVariable, catchLabel, finallyLabel, endLabel));
    }

    public static LoweredInstruction PopErrorHandler(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.PopErrorHandler, location);
    }

    public static LoweredInstruction RaiseError(TextLocation location, bool hasMessage)
    {
        return new LoweredInstruction(LoweredInstructionKind.RaiseError, location, valueCount: hasMessage ? 1 : 0);
    }

    public static LoweredInstruction RaiseSystemError(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.RaiseError, location, valueCount: 3);
    }

    public static LoweredInstruction RaiseExistingError(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.RaiseError, location, valueCount: 2);
    }

    public static LoweredInstruction EndFinally(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.EndFinally, location);
    }

    public static LoweredInstruction Jump(TextLocation location, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new LoweredInstruction(LoweredInstructionKind.Jump, location, auxiliary: label);
    }

    public static LoweredInstruction JumpIfTrue(TextLocation location, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new LoweredInstruction(LoweredInstructionKind.JumpIfTrue, location, auxiliary: label);
    }

    public static LoweredInstruction JumpIfFalse(TextLocation location, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new LoweredInstruction(LoweredInstructionKind.JumpIfFalse, location, auxiliary: label);
    }

    public static LoweredInstruction Pop(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Pop, location);
    }

    public static LoweredInstruction Return(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.Return, location);
    }

    public static LoweredInstruction SnapshotValue(TextLocation location)
    {
        return new LoweredInstruction(LoweredInstructionKind.SnapshotValue, location);
    }

    /// <summary>
    /// Создаёт новый массив времени выполнения по образцу значения того же типа.
    /// Образец задаёт тип элемента и длину фиксированной строки, границы берутся
    /// из стека. Повторное вычисление литерала должно давать независимый объект,
    /// иначе изменение прежнего результата затронуло бы новый.
    /// </summary>
    public static LoweredInstruction NewArray(TextLocation location, string displayName, int dimensionCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimensionCount);
        return new LoweredInstruction(
            LoweredInstructionKind.NewArray,
            location,
            auxiliary: displayName,
            valueCount: dimensionCount);
    }

    // Словарь создаётся пустым и готовым к заполнению: объявление задаёт типы
    // ключа и значения, а записи добавляются операциями словаря.
    public static LoweredInstruction CreateDictionary(TextLocation location, DictionaryTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new LoweredInstruction(
            LoweredInstructionKind.CreateDictionary,
            location,
            operand: type,
            auxiliary: type.Name);
    }

    public static LoweredInstruction LoadDictionaryValue(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.LoadDictionaryValue, location, auxiliary: displayName);
    }

    public static LoweredInstruction StoreDictionaryValue(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.StoreDictionaryValue, location, auxiliary: displayName);
    }

    public static LoweredInstruction DictionaryAdd(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.DictionaryAdd, location, auxiliary: displayName);
    }

    public static LoweredInstruction DictionaryExists(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.DictionaryExists, location, auxiliary: displayName);
    }

    public static LoweredInstruction DictionaryRemove(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.DictionaryRemove, location, auxiliary: displayName);
    }

    public static LoweredInstruction DictionaryKeys(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.DictionaryKeys, location, auxiliary: displayName);
    }

    public static LoweredInstruction DictionaryCount(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.DictionaryCount, location, auxiliary: displayName);
    }

    /// <summary>
    /// Поиск без исключения. На стеке: словарь, ключ, адресуемая переменная
    /// результата. Инструкция записывает найденное значение в переменную и
    /// оставляет на стеке BOOLEAN; при отсутствии ключа переменная получает
    /// значение по умолчанию своего типа.
    /// </summary>
    public static LoweredInstruction DictionaryTryGetValue(
        TextLocation location,
        string displayName,
        VariableSymbol destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(destination);
        return new LoweredInstruction(
            LoweredInstructionKind.DictionaryTryGetValue,
            location,
            auxiliary: displayName,
            operand: destination);
    }

    // Множество создаётся пустым и готовым к заполнению: объявление задаёт тип
    // элемента, а элементы добавляются операциями множества.
    public static LoweredInstruction CreateSet(TextLocation location, SetTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new LoweredInstruction(
            LoweredInstructionKind.CreateSet,
            location,
            operand: type,
            auxiliary: type.Name);
    }

    public static LoweredInstruction SetAdd(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetAdd, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetContains(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetContains, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetRemove(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetRemove, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetCount(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetCount, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetToArray(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetToArray, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetUnionWith(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetUnionWith, location, auxiliary: displayName);
    }

    public static LoweredInstruction SetIntersectWith(TextLocation location, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return new LoweredInstruction(LoweredInstructionKind.SetIntersectWith, location, auxiliary: displayName);
    }
}
