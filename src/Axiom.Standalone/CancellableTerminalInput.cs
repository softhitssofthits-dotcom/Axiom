using Axiom.Runtime;

namespace Axiom.Standalone;

internal sealed class CancellableTerminalInput(IInputProvider terminal, Func<bool> cancelled) : IInputProvider
{
    public string ReadInput(InputRequest request)
    {
        if (cancelled()) return string.Empty;
        // Console.ReadLine can be blocking even when a native CANVAS is closed.
        // A standalone process has no next run; a cancelled read may remain on
        // a background thread until process exit, never blocking graphics shutdown.
        var read = Task.Run(() => terminal.ReadInput(request));
        while (!read.IsCompleted && !cancelled()) Thread.Sleep(20);
        return cancelled() ? string.Empty : read.GetAwaiter().GetResult();
    }
}
