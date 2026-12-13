using Axiom.Bytecode;
using Axiom.Core;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private readonly Dictionary<long, TimerRegistration> _timerHandlers = [];

    private sealed record TimerRegistration(RuntimeFunctionValue Handler, double Deadline, bool Enabled);

    private void ExecuteTimerControl(BytecodeCallFrame frame, int instructionIndex, Opcode opcode)
    {
        var handler = opcode == Opcode.RegisterTimerHandler ? PopValue(frame, instructionIndex).AsFunction() : null;
        var interval = PopValue(frame, instructionIndex).AsLong();
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        if (interval <= 0 || interval > int.MaxValue)
        {
            ReportBuiltInArgumentError("ON TIMER", "milliseconds", $"должен быть в диапазоне 1..{int.MaxValue}.", location);
            throw new RuntimeFailureException();
        }

        switch (opcode)
        {
            case Opcode.RegisterTimerHandler:
                _timerHandlers[interval] = new TimerRegistration(handler!, _host.GetMonotonicSeconds() + interval / 1000d, true);
                break;
            case Opcode.UnregisterTimerHandler:
                _timerHandlers.Remove(interval);
                break;
            case Opcode.PauseTimerHandler:
                if (_timerHandlers.TryGetValue(interval, out var paused))
                    _timerHandlers[interval] = paused with { Enabled = false };
                break;
            case Opcode.ResumeTimerHandler:
                if (_timerHandlers.TryGetValue(interval, out var stopped) && !stopped.Enabled)
                    _timerHandlers[interval] = stopped with { Enabled = true, Deadline = _host.GetMonotonicSeconds() + interval / 1000d };
                break;
        }
    }

    // Pick the oldest due timer, with interval as a deterministic tie-breaker.
    // Reschedule before dispatch, so handlers can safely replace/remove themselves.
    // At most one timer callback per boundary; no backlog or concurrent handlers.
    private VmCallbackStep? TakeDueTimer(TextLocation location, Func<RuntimeValue, VmCallbackStep> continuation)
    {
        if (_timerHandlers.Count == 0) return null;
        var now = _host.GetMonotonicSeconds();
        long interval = 0;
        TimerRegistration? selected = null;
        foreach (var (key, candidate) in _timerHandlers)
        {
            if (!candidate.Enabled || candidate.Deadline > now) continue;
            if (selected is null || candidate.Deadline < selected.Deadline ||
                (candidate.Deadline == selected.Deadline && key < interval))
            {
                interval = key;
                selected = candidate;
            }
        }
        if (selected is null) return null;
        _timerHandlers[interval] = selected with { Deadline = now + interval / 1000d };
        return new VmCallbackInvoke(selected.Handler, Array.Empty<RuntimeValue>(), location, continuation, IsInputHandler: true);
    }
}
