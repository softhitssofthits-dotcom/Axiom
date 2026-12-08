using Axiom.Bytecode;
using Axiom.Core;

namespace Axiom.Runtime;

internal sealed record BytecodeVmStateSnapshot(
    BytecodeVmExecutionSnapshot ExecutionSnapshot,
    IReadOnlyDictionary<int, VmValue> Globals,
    IReadOnlyList<BytecodeCallFrameSnapshot> CallFramesBottomToTop,
    IReadOnlyList<Diagnostic> Diagnostics,
    Diagnostic? LastRuntimeFailureDiagnostic,
    string? LastRuntimeErrorMessage,
    string PendingOutput,
    bool HasPendingOutput,
    int? OutputCheckpoint,
    BytecodeVmStateSnapshot? PreviousStateSnapshot);

internal sealed record BytecodeCallFrameSnapshot(
    BytecodeRoutine Routine,
    IReadOnlyList<BytecodeLocalSnapshot> Locals,
    IReadOnlyList<BytecodeVariableSlot> Captures,
    TextLocation CallSiteLocation,
    IReadOnlyList<VmValue> EvaluationStackBottomToTop,
    IReadOnlyList<BytecodeErrorHandlerFrame> ErrorHandlers,
    int InstructionPointer);

internal readonly record struct BytecodeLocalSnapshot(VmValue Value, BytecodeVariableSlot? SharedSlot, int? FixedStringLength);
