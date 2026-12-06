namespace Axiom.Ide.Services.Input;

// The input state machine requires a serialized owner and a reentrant wait.
// A platform adapter owns the actual dispatch loop.
public interface IInputWaitScheduler
{
    bool CheckAccess();
    T Invoke<T>(Func<T> action);
    IInputWaitFrame CreateFrame();
}

public interface IInputWaitFrame
{
    void Wait();
    void Complete();
}
