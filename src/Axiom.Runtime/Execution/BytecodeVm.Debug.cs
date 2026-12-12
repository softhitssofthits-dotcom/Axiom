using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Axiom.Bytecode;
using Axiom.Core;
using Axiom.Runtime.Builtins;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    internal BytecodeVmForEachItem? GetCurrentForEachItem(int activeRoutineId)
    {
        var activeFrameFound = false;
        foreach (var frame in _callStack)
        {
            if (!activeFrameFound)
            {
                if (frame.Routine.Id != activeRoutineId)
                {
                    continue;
                }

                activeFrameFound = true;
            }

            BytecodeVmForEachItem? current = null;
            var localVariables = frame.Routine.LocalVariables;
            for (var localIndex = 0; localIndex < localVariables.Count && localIndex < frame.LocalCount; localIndex++)
            {
                var slot = frame.GetExistingLocalSlot(localIndex);
                if (slot is not { IsForEachItem: true }
                    || !IsForEachItemInstructionScopeActive(frame, localIndex))
                {
                    continue;
                }

                string value;
                try
                {
                    value = slot.Value.ToDisplayString();
                }
                catch (Exception exception) when (exception is ExpiredArrayViewException or InvalidOperationException)
                {
                    value = "‹недоступно›";
                }

                var variable = localVariables[localIndex];
                current = new BytecodeVmForEachItem(variable.Name, variable.Type.Name, value);
            }

            if (current is not null)
            {
                return current;
            }
        }

        return null;
    }

    private bool IsForEachItemInstructionScopeActive(BytecodeCallFrame frame, int localSlot)
    {
        var ranges = GetForEachItemRanges(frame);
        var instructionPointer = frame.InstructionPointer;
        foreach (var (start, end, slot) in ranges)
        {
            if (slot == localSlot && instructionPointer >= start && instructionPointer <= end)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Диапазоны [StartIp, EndIp, Slot] циклов FOR EACH потока процедуры:
    /// пара FreshLocal/BindArrayElement и парная ClearForEachItem. Строится
    /// один раз на процедуру и кэшируется, поэтому пауза отладчика больше не
    /// сканирует инструкции квадратично.
    /// </summary>
    private IReadOnlyList<(int Start, int End, int Slot)> GetForEachItemRanges(BytecodeCallFrame frame)
    {
        var routineId = frame.Routine.Id;
        if (_forEachItemRangesByRoutineId is null)
        {
            _forEachItemRangesByRoutineId = new Dictionary<int, IReadOnlyList<(int, int, int)>>();
        }

        if (_forEachItemRangesByRoutineId.TryGetValue(routineId, out var cached))
        {
            return cached;
        }

        var result = BuildForEachItemRanges(frame.DecodedInstructions);
        _forEachItemRangesByRoutineId[routineId] = result;
        return result;
    }
    // Reverse scan: each start matches the nearest following clear for its
    // slot, exactly as in the old forward search. Restore ascending start order.
    internal static List<(int Start, int End, int Slot)> BuildForEachItemRanges(VmInstruction[] instructions)
    {
        var ranges = new List<(int Start, int End, int Slot)>();
        Dictionary<int, int>? nextClear = null;
        for (var index = instructions.Length - 1; index >= 0; index--)
        {
            var instruction = instructions[index];
            if (instruction.Opcode == Opcode.ClearForEachItem)
            {
                (nextClear ??= new Dictionary<int, int>())[instruction.GetOperand(0)] = index;
            }
            else if (instruction.Opcode is Opcode.FreshLocal or Opcode.BindArrayElement)
            {
                var slot = instruction.GetOperand(0);
                if (nextClear is not null && nextClear.TryGetValue(slot, out var end))
                    ranges.Add((index, end, slot));
            }
        }
        ranges.Reverse();
        return ranges;
    }

    private BytecodeVmExecutionSnapshot CreateExecutionSnapshot(
        BytecodeCallFrame frame,
        int instructionIndex,
        VmInstruction instruction)
    {
        return new BytecodeVmExecutionSnapshot(
            frame.Routine.Id,
            frame.Routine.Name,
            instructionIndex,
            instruction.Opcode,
            ResolveLocation(frame.Routine.Id, instructionIndex),
            _callStack.Count);
    }

    private bool ShouldStopBefore(BytecodeVmExecutionSnapshot snapshot)
    {
        _pendingBreakpointConditionError = null;
        if (ShouldSkipStopOnceAt(snapshot))
        {
            return false;
        }

        if (ShouldStopForBreakpoint(snapshot))
        {
            _debugStepBoundary = null;
            RefreshFastInstructionPathFlag();
            return true;
        }

        if (ShouldStopForDebugStep(snapshot))
        {
            _debugStepBoundary = null;
            RefreshFastInstructionPathFlag();
            return true;
        }

        return _shouldStopBeforeInstruction?.Invoke(snapshot) == true;
    }

    private bool ShouldSkipStopOnceAt(BytecodeVmExecutionSnapshot snapshot)
    {
        if (_skipStopOnceAt is null)
        {
            return false;
        }

        var skip =
            _skipStopOnceAt.RoutineId == snapshot.RoutineId
            && _skipStopOnceAt.InstructionIndex == snapshot.InstructionIndex;

        _skipStopOnceAt = null;
        RefreshFastInstructionPathFlag();
        return skip;
    }

    private bool ShouldStopForBreakpoint(BytecodeVmExecutionSnapshot snapshot)
    {
        if (_breakpoints is null)
        {
            return false;
        }

        if (_suppressLineBreakpointsUntilDifferentLine == SourceLine.From(snapshot.SourceLocation))
        {
            return _breakpoints.ShouldStopBeforePositionBreakpoint(snapshot);
        }

        _suppressLineBreakpointsUntilDifferentLine = null;
        RefreshFastInstructionPathFlag();
        if (_breakpoints.ShouldStopBefore(snapshot))
            return true;

        foreach (var condition in _breakpoints.GetLineConditions(snapshot))
        {
            // A false condition is evaluated once per contiguous source line.
            // Never stop after an intermediate instruction changes its value.
            _suppressLineBreakpointsUntilDifferentLine = SourceLine.From(snapshot.SourceLocation);
            RefreshFastInstructionPathFlag();
            if (EvaluateBreakpointCondition(condition, out var error))
                return true;
            if (error is not null)
            {
                _pendingBreakpointConditionError = new(condition, error);
                return true;
            }
        }
        return false;
    }

    private bool ShouldStopForDebugStep(BytecodeVmExecutionSnapshot snapshot)
    {
        if (_debugStepBoundary is not { } boundary)
        {
            return false;
        }

        return boundary.Mode switch
        {
            DebugStepMode.Into => SourceLine.From(snapshot.SourceLocation) != boundary.StartLine,
            DebugStepMode.Over => snapshot.CallDepth <= boundary.StartCallDepth
                && SourceLine.From(snapshot.SourceLocation) != boundary.StartLine,
            DebugStepMode.Out => snapshot.CallDepth < boundary.StartCallDepth,
            _ => false
        };
    }


    // Only the debugger rents this scratch map. Never keep graph entries between
    // captures/restores, and discard exceptional large capacities.
    private Dictionary<object, object>? _snapshotMemo;
    private const int MaximumCachedSnapshotMemoCapacity = 1024;

    private readonly struct SnapshotMemoLease : IDisposable
    {
        private readonly BytecodeVm _owner;
        public Dictionary<object, object> Values { get; }

        public SnapshotMemoLease(BytecodeVm owner)
        {
            _owner = owner;
            Values = owner._snapshotMemo ?? new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
            owner._snapshotMemo = null;
        }

        public void Dispose()
        {
            if (Values.EnsureCapacity(0) > MaximumCachedSnapshotMemoCapacity)
                return;
            Values.Clear();
            _owner._snapshotMemo ??= Values;
        }
    }

    private BytecodeVmStateSnapshot? TryCreateReversibleStateSnapshot(BytecodeVmExecutionSnapshot executionSnapshot)
    {
        if ((_openFiles is not null && _openFiles.Count > 0) || HasActiveCallbackContinuation())
        {
            return null;
        }

        using var memo = new SnapshotMemoLease(this);
        var sharedValues = memo.Values;

        if (!TryCreateGlobalSnapshots(sharedValues, out var globals))
        {
            return null;
        }

        var frameCount = _callStack.Count;
        var frames = frameCount == 0 ? Array.Empty<BytecodeCallFrameSnapshot>() : new BytecodeCallFrameSnapshot[frameCount];
        if (frameCount == 1)
        {
            // The common case needs no reversed-stack buffer or iterator.
            var frameSnapshot = TryCreateCallFrameSnapshot(_callStack.Peek(), sharedValues);
            if (frameSnapshot is null) return null;
            frames[0] = frameSnapshot;
        }
        else if (frameCount > 1)
        {
            // Keep the original bottom-to-top graph traversal order.
            var topToBottom = _callStack.ToArray();
            for (var index = 0; index < frameCount; index++)
            {
                var frameSnapshot = TryCreateCallFrameSnapshot(topToBottom[frameCount - 1 - index], sharedValues);
                if (frameSnapshot is null) return null;
                frames[index] = frameSnapshot;
            }
        }

        return new BytecodeVmStateSnapshot(
            executionSnapshot,
            globals,
            frames,
            _diagnostics.ToArray(),
            _lastRuntimeFailureDiagnostic,
            _lastRuntimeErrorMessage,
            _pendingOutput.ToString(),
            _hasPendingOutput,
            GetOutputCheckpoint(),
            _previousReversibleStateSnapshot);
    }

    private bool ShouldCaptureReversibleStateHistory()
    {
        return _breakpoints is not null
            || _shouldStopBeforeInstruction is not null
            || _debugStepBoundary is not null;
    }

    private bool NeedsExecutionSnapshot()
    {
        return _instructionObserver is not null
            || _breakpoints is not null
            || _shouldStopBeforeInstruction is not null
            || _debugStepBoundary is not null
            || _skipStopOnceAt is not null
            || _suppressLineBreakpointsUntilDifferentLine is not null;
    }

    private void RestoreStateSnapshot(BytecodeVmStateSnapshot snapshot)
    {
        using var memo = new SnapshotMemoLease(this);
        var sharedValues = memo.Values;

        Array.Clear(_globalValuesBySlot);
        foreach (var (slot, value) in snapshot.Globals)
        {
            var clonedValue = ClonePackedSnapshot(value, GetGlobalFixedStringLength(slot), sharedValues);
            if ((uint)slot < (uint)_globalValuesBySlot.Length)
            {
                _globalValuesBySlot[slot] = clonedValue;
            }
        }

        _callStack.Clear();

        foreach (var frameSnapshot in snapshot.CallFramesBottomToTop)
        {
            var (locals, localFixedStringLengths, localSlots) = CreateLocalStateFromSnapshots(frameSnapshot.Locals, sharedValues);
            var frame = new BytecodeCallFrame(
                frameSnapshot.Routine,
                locals,
                localFixedStringLengths,
                [],
                frameSnapshot.CallSiteLocation,
                frameSnapshot.Routine.MaxEvaluationStackDepth,
                _prepared.GetDecodedInstructions(frameSnapshot.Routine.Id, _fuseDecodedInstructions))
            {
                InstructionPointer = frameSnapshot.InstructionPointer
            };

            for (var index = 0; index < localSlots.Length; index++)
            {
                if (localSlots[index] is { } sharedSlot) frame.ReplaceLocalSlot(index, sharedSlot);
            }

            var captures = RestoreCapturedSlots(frameSnapshot, sharedValues);
            frame.SetCapturedSlots(captures);

            foreach (var savedHandler in frameSnapshot.ErrorHandlers)
            {
                var handler = savedHandler.Clone();
                if (handler.PendingReturnValue is { } returnValue)
                {
                    handler.PendingReturnValue = CloneSnapshotValue(returnValue, fixedStringLength: null, sharedValues);
                }

                frame.PushErrorHandler(handler);
            }

            foreach (var value in frameSnapshot.EvaluationStackBottomToTop)
            {
                frame.EvaluationStack.PushVmValue(ClonePackedSnapshot(value, fixedStringLength: null, sharedValues));
            }

            _callStack.Push(frame);
        }

        _pendingOutput.Clear();
        foreach (var diagnostic in _diagnostics.ToArray())
        {
            _diagnostics.Remove(diagnostic);
        }
        _diagnostics.AddRange(snapshot.Diagnostics);
        _lastRuntimeFailureDiagnostic = snapshot.LastRuntimeFailureDiagnostic;
        _lastRuntimeErrorMessage = snapshot.LastRuntimeErrorMessage;
        _pendingOutput.Append(snapshot.PendingOutput);
        _hasPendingOutput = snapshot.HasPendingOutput;
        RestoreOutputCheckpoint(snapshot.OutputCheckpoint);
        _previousReversibleStateSnapshot = snapshot.PreviousStateSnapshot;
        _skipStopOnceAt = null;
        _suppressLineBreakpointsUntilDifferentLine = null;
        _debugStepBoundary = null;
        RefreshFastInstructionPathFlag();
    }

    private static BytecodeVariableSlot[] RestoreCapturedSlots(
        BytecodeCallFrameSnapshot frameSnapshot,
        Dictionary<object, object> sharedValues)
    {
        var captures = new BytecodeVariableSlot[frameSnapshot.Captures.Count];

        for (var index = 0; index < captures.Length; index++)
        {
            // A symbol identifies a declaration, not a particular invocation's
            // storage cell. Restore the captured slot identity carried by the
            // snapshot instead of rebinding by VariableSymbol.
            captures[index] = CloneSnapshotSlot(frameSnapshot.Captures[index], sharedValues);
        }

        return captures;
    }

    private static (VmValue[] Values, int?[] FixedStringLengths, BytecodeVariableSlot?[] Slots) CreateLocalStateFromSnapshots(
        IReadOnlyList<BytecodeLocalSnapshot> snapshots,
        Dictionary<object, object> sharedValues)
    {
        var values = new VmValue[snapshots.Count];
        var fixedStringLengths = new int?[snapshots.Count];
        var slots = new BytecodeVariableSlot?[snapshots.Count];

        for (var index = 0; index < snapshots.Count; index++)
        {
            var saved = snapshots[index];
            if (saved.SharedSlot is { } shared)
            {
                slots[index] = CloneSnapshotSlot(shared, sharedValues);
                values[index] = VmValue.FromObject(RuntimeValue.Void);
            }
            else
            {
                values[index] = ClonePackedSnapshot(saved.Value, saved.FixedStringLength, sharedValues);
            }
            fixedStringLengths[index] = saved.FixedStringLength;
        }

        return (values, fixedStringLengths, slots);
    }

    private static BytecodeVariableSlot CloneSnapshotSlot(
        BytecodeVariableSlot snapshotSlot,
        Dictionary<object, object> sharedValues)
    {
        if (!RuntimeSnapshotFactory.TryCreateSlotSnapshot(snapshotSlot, sharedValues, out var restoredSlot))
        {
            throw new InvalidOperationException("Снимок содержит слот, который нельзя восстановить.");
        }

        return restoredSlot;
    }

    private static RuntimeValue CloneSnapshotValue(
        RuntimeValue value,
        int? fixedStringLength,
        Dictionary<object, object> sharedValues)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(sharedValues);

        if (!RuntimeSnapshotFactory.TryCreateValueSnapshot(value, fixedStringLength, sharedValues, out var snapshot))
        {
            throw new InvalidOperationException("Снимок содержит значение, которое нельзя восстановить.");
        }

        return snapshot;
    }

    private static VmValue ClonePackedSnapshot(
        VmValue value, int? fixedStringLength, Dictionary<object, object> sharedValues)
    {
        if (!RuntimeSnapshotFactory.TryCreatePackedSnapshot(value, fixedStringLength, sharedValues, out var snapshot))
            throw new InvalidOperationException("Снимок содержит значение, которое нельзя восстановить.");
        return snapshot;
    }

    private bool TryCreateGlobalSnapshots(
        Dictionary<object, object> sharedValues,
        out IReadOnlyDictionary<int, VmValue> globals)
    {
        var snapshots = new Dictionary<int, VmValue>(_module.Globals.Count);

        foreach (var global in _module.Globals)
        {
            var slot = global.Slot;
            var slotValue = _globalValuesBySlot[slot];
            if (!RuntimeSnapshotFactory.TryCreatePackedSnapshot(slotValue, GetGlobalFixedStringLength(slot), sharedValues, out var valueSnapshot))
            {
                globals = snapshots;
                return false;
            }

            snapshots[slot] = valueSnapshot;
        }

        globals = snapshots;
        return true;
    }

    private static BytecodeCallFrameSnapshot? TryCreateCallFrameSnapshot(
        BytecodeCallFrame frame,
        Dictionary<object, object> sharedValues)
    {
        // Слитая раскладка: снимок локальных слотов покрывает и параметры,
        // занимающие первые позиции того же массива.
        if (!TryCreateLocalSnapshots(frame, sharedValues, out var localSnapshots)
            || !TryCreateSlotSnapshots(frame.Captures, sharedValues, out var captureSnapshots)
            || !TryCreateEvaluationStackSnapshot(frame.EvaluationStack, sharedValues, out var evaluationStackSnapshot))
        {
            return null;
        }

        var sourceHandlers = frame.ErrorHandlers;
        var handlers = sourceHandlers.Count == 0 ? Array.Empty<BytecodeErrorHandlerFrame>() : new BytecodeErrorHandlerFrame[sourceHandlers.Count];
        for (var index = 0; index < handlers.Length; index++)
        {
            var handler = sourceHandlers[index].Clone();
            if (handler.PendingReturnValue is { } returnValue)
            {
                if (!TryCreateValueSnapshot(returnValue, fixedStringLength: null, sharedValues, out var returnSnapshot))
                {
                    return null;
                }

                handler.PendingReturnValue = returnSnapshot;
            }

            handlers[index] = handler;
        }

        return new BytecodeCallFrameSnapshot(
            frame.Routine,
            localSnapshots,
            captureSnapshots,
            frame.CallSiteLocation,
            evaluationStackSnapshot,
            handlers,
            frame.InstructionPointer);
    }

    private static bool TryCreateSlotSnapshots(
        IReadOnlyList<BytecodeVariableSlot> slots,
        Dictionary<object, object> sharedValues,
        out IReadOnlyList<BytecodeVariableSlot> snapshots)
    {
        var result = slots.Count == 0 ? Array.Empty<BytecodeVariableSlot>() : new BytecodeVariableSlot[slots.Count];

        for (var index = 0; index < slots.Count; index++)
        {
            if (!TryCreateSlotForSnapshot(slots[index], sharedValues, out var snapshotSlot))
            {
                snapshots = result;
                return false;
            }

            result[index] = snapshotSlot;
        }

        snapshots = result;
        return true;
    }

    private static bool TryCreateLocalSnapshots(
        BytecodeCallFrame frame,
        Dictionary<object, object> sharedValues,
        out IReadOnlyList<BytecodeLocalSnapshot> snapshots)
    {
        var result = frame.LocalCount == 0 ? Array.Empty<BytecodeLocalSnapshot>() : new BytecodeLocalSnapshot[frame.LocalCount];
        for (var index = 0; index < frame.LocalCount; index++)
        {
            var existingSlot = frame.GetExistingLocalSlot(index);
            var fixedStringLength = frame.GetLocalFixedStringLength(index);
            if (existingSlot is not null)
            {
                if (!TryCreateSlotForSnapshot(existingSlot, sharedValues, out var sharedSnapshot))
                {
                    snapshots = result;
                    return false;
                }
                result[index] = new BytecodeLocalSnapshot(default, sharedSnapshot, sharedSnapshot.FixedStringLength);
            }
            else
            {
                var value = frame.PeekUnsharedLocalForSnapshot(index);
                if (!RuntimeSnapshotFactory.TryCreatePackedSnapshot(value, fixedStringLength, sharedValues, out var valueSnapshot))
                {
                    snapshots = result;
                    return false;
                }
                result[index] = new BytecodeLocalSnapshot(valueSnapshot, null, fixedStringLength);
            }
        }
        snapshots = result;
        return true;
    }

    private static bool TryCreateSlotForSnapshot(
        BytecodeVariableSlot sourceSlot,
        Dictionary<object, object> sharedValues,
        out BytecodeVariableSlot snapshotSlot) =>
        RuntimeSnapshotFactory.TryCreateSlotSnapshot(sourceSlot, sharedValues, out snapshotSlot);

    private static bool TryCreateEvaluationStackSnapshot(
        BytecodeEvaluationStack evaluationStack,
        Dictionary<object, object> sharedValues,
        out IReadOnlyList<VmValue> snapshots)
    {
        var count = evaluationStack.Count;
        var result = count == 0 ? Array.Empty<VmValue>() : new VmValue[count];
        for (var index = 0; index < count; index++)
        {
            if (!RuntimeSnapshotFactory.TryCreatePackedSnapshot(
                    evaluationStack.PeekVmValue(count - 1 - index), null, sharedValues, out result[index]))
            {
                snapshots = result;
                return false;
            }
        }
        snapshots = result;
        return true;
    }

    private static bool TryCreateValueSnapshot(
        RuntimeValue value,
        int? fixedStringLength,
        Dictionary<object, object> sharedValues,
        out RuntimeValue snapshot) =>
        RuntimeSnapshotFactory.TryCreateValueSnapshot(value, fixedStringLength, sharedValues, out snapshot);

    private void InvalidateReverseExecutionHistory()
    {
        _previousReversibleStateSnapshot = null;
        _lastReversibleSnapshotLine = null;
        _snapshotMemo = null;
    }

    private void InvalidateReverseExecutionHistoryIfOutputIsNotReversible()
    {
        if (_host is not IReversibleOutputWriter)
        {
            InvalidateReverseExecutionHistory();
        }
    }

    private int? GetOutputCheckpoint()
    {
        return _host is IReversibleOutputWriter reversibleOutputWriter
            ? reversibleOutputWriter.OutputCheckpoint
            : null;
    }

    private void RestoreOutputCheckpoint(int? checkpoint)
    {
        if (checkpoint is null)
        {
            return;
        }

        if (_host is IReversibleOutputWriter reversibleOutputWriter)
        {
            reversibleOutputWriter.RestoreOutputCheckpoint(checkpoint.Value);
        }
    }

    /// <summary>
    /// Значение переменной в текущем остановленном состоянии. Нужно проверкам
    /// обратного шага: состав коллекции читается сразу после отката, до
    /// повторного выполнения строки, а не по выводу следующего запуска.
    /// </summary>
    internal RuntimeValue? PeekVariableValue(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (_callStack.Count == 0)
        {
            return null;
        }

        foreach (var frame in _callStack)
        {
            foreach (var (variable, slot) in frame.VisibleVariables)
            {
                if (string.Equals(variable.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return slot.Value;
                }
            }
        }

        var global = _module.Globals.FirstOrDefault(
            candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

        if (global is not null
            && (uint)global.Slot < (uint)_globalValuesBySlot.Length)
        {
            var slotValue = _globalValuesBySlot[global.Slot];
            if (slotValue.Kind != VmValueKind.Empty)
            {
                return slotValue.Materialize();
            }
        }

        return null;
    }
}
