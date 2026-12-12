namespace Axiom.Runtime;

public sealed record BytecodeVmForEachItem(string Name, string Type, string Value);
public sealed record BytecodeDebugConditionError(string Expression, string Message);

public sealed class BytecodeVmStopState
{
    private BytecodeVm? _vm;
    private bool _resumed;

    internal BytecodeVmStopState(
        BytecodeVmExecutionSnapshot snapshot,
        BytecodeVm? vm = null,
        BytecodeVmStateSnapshot? previousStateSnapshot = null,
        BytecodeDebugConditionError? breakpointConditionError = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Snapshot = snapshot;
        BreakpointConditionError = breakpointConditionError;
        _vm = vm;
        PreviousStateSnapshot = previousStateSnapshot;
        CurrentForEachItem = vm?.GetCurrentForEachItem(snapshot.RoutineId);
    }

    public BytecodeVmExecutionSnapshot Snapshot { get; }
    public BytecodeDebugConditionError? BreakpointConditionError { get; }

    public BytecodeVmForEachItem? CurrentForEachItem { get; }

    public bool CanResume => _vm is not null && !_resumed;

    public bool CanStepBack => _vm is not null && !_resumed && _vm.CanStepBackFrom(this);

    public IReadOnlyList<BytecodeDebugFrame> InspectCallFrames()
    {
        if (!CanResume)
            throw new InvalidOperationException("The debug stop is no longer active.");

        return _vm!.InspectCallFrames(Snapshot);
    }

    public BytecodeDebugChildren InspectChildren(int frameIndex, string kind, int slot,
        IReadOnlyList<int> path, int offset = 0)
    {
        if (!CanResume)
            throw new InvalidOperationException("The debug stop is no longer active.");
        return _vm!.InspectChildren(frameIndex, kind, slot, path, offset);
    }

    public BytecodeDebugWatch EvaluateWatch(string expression, int frameIndex = 0)
    {
        if (!CanResume)
            throw new InvalidOperationException("The debug stop is no longer active.");
        return _vm!.EvaluateDebugWatch(frameIndex, expression);
    }

    public BytecodeDebugVariables InspectVariables(int frameIndex = 0)
    {
        if (!CanResume)
            throw new InvalidOperationException("The debug stop is no longer active.");

        return _vm!.InspectVariables(frameIndex);
    }

    internal BytecodeVmStateSnapshot? PreviousStateSnapshot { get; private set; }

    // A stop is a single-use continuation. Its public location metadata
    // remains available, but a consumed handle must not root the VM or
    // a discarded history chain. StepBack needs the chain until it returns.
    private void ReleaseContinuation()
    {
        _vm = null;
        PreviousStateSnapshot = null;
    }

    public RuntimeResult StepBack()
    {
        if (!CanStepBack)
        {
            throw new InvalidOperationException("Stopped bytecode VM run cannot step back.");
        }

        _resumed = true;
        try
        {
            return _vm!.StepBackFrom(this);
        }
        finally
        {
            ReleaseContinuation();
        }
    }

    public RuntimeResult Resume()
    {
        if (!CanResume)
        {
            throw new InvalidOperationException("Stopped bytecode VM run cannot be resumed.");
        }

        _resumed = true;
        try
        {
            return _vm!.ResumeFrom(this);
        }
        finally
        {
            ReleaseContinuation();
        }
    }

    public RuntimeResult StepOver()
    {
        if (!CanResume)
        {
            throw new InvalidOperationException("Stopped bytecode VM run cannot be resumed.");
        }

        _resumed = true;
        try
        {
            return _vm!.StepOverFrom(this);
        }
        finally
        {
            ReleaseContinuation();
        }
    }

    public RuntimeResult StepInto()
    {
        if (!CanResume)
        {
            throw new InvalidOperationException("Stopped bytecode VM run cannot be resumed.");
        }

        _resumed = true;
        try
        {
            return _vm!.StepIntoFrom(this);
        }
        finally
        {
            ReleaseContinuation();
        }
    }

    public RuntimeResult StepOut()
    {
        if (!CanResume)
        {
            throw new InvalidOperationException("Stopped bytecode VM run cannot be resumed.");
        }

        _resumed = true;
        try
        {
            return _vm!.StepOutFrom(this);
        }
        finally
        {
            ReleaseContinuation();
        }
    }
}
