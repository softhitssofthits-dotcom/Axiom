using Axiom.Core;

namespace Axiom.Runtime;

internal sealed class BytecodeErrorHandlerFrame
{
    public BytecodeErrorHandlerFrame(
        int catchTarget,
        int finallyTarget,
        int endTarget,
        int catchTargetKind,
        int catchTargetSlot)
    {
        CatchTarget = catchTarget;
        FinallyTarget = finallyTarget;
        EndTarget = endTarget;
        CatchTargetKind = catchTargetKind;
        CatchTargetSlot = catchTargetSlot;
    }

    public int CatchTarget { get; }

    public int FinallyTarget { get; }

    public int EndTarget { get; }

    public int CatchTargetKind { get; }

    public int CatchTargetSlot { get; }

    public BytecodeErrorHandlerState State { get; set; }

    public Diagnostic? PendingFailureDiagnostic { get; set; }
    public string? PendingFailureMessage { get; set; }

    public RuntimeValue? PendingReturnValue { get; set; }

    public bool HasPendingReturn { get; set; }

    public BytecodeErrorHandlerFrame Clone()
    {
        return new BytecodeErrorHandlerFrame(CatchTarget, FinallyTarget, EndTarget, CatchTargetKind, CatchTargetSlot)
        {
            State = State,
            PendingFailureDiagnostic = PendingFailureDiagnostic,
            PendingFailureMessage = PendingFailureMessage,
            PendingReturnValue = PendingReturnValue,
            HasPendingReturn = HasPendingReturn
        };
    }
}

internal enum BytecodeErrorHandlerState
{
    Active,
    ExecutingCatch,
    ExecutingFinally
}
