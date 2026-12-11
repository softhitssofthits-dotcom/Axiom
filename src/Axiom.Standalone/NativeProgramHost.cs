using Axiom.Bytecode;
using Axiom.Cli;
using Axiom.Execution;
using Axiom.Ide.Services.Input;
using Axiom.Ide.Services.Threading;
using Axiom.Runtime;

namespace Axiom.Standalone;

/// <summary>One program per process, sharing the IDE's native graphics services without Electron or IPC.</summary>
internal static class NativeProgramHost
{
    internal static int Run(StandaloneProgramPackage package, string executable, IReadOnlyList<string> programArguments)
    {
        var module = package.Module;
        var logicalRoot = Path.GetDirectoryName(executable)!;
        var resources = package.ResourceDirectory is { } directory ? new ReadOnlyResourceOverlay(logicalRoot, directory) : null;
        using var dispatcher = new Win32HostDispatcher();
        var terminal = new ConsoleHost(Console.Out, Console.In);
        ProgramConsoleService? console = null;
        bool Cancelled() => terminal.IsCancellationRequested || console?.IsCancellationRequested == true;
        var terminalInput = new CancellableTerminalInput(terminal, Cancelled);
        console = new ProgramConsoleService(dispatcher, dispatcher, terminalInputProvider: terminalInput)
        {
            ResourceBaseDirectory = Path.GetDirectoryName(executable)
        };
        if (resources is not null) console.GraphicsHost.EmbeddedResourceResolver = resources.ResolveReadPath;
        console.GraphicsHost.UseNativeCanvasWindow = true;
        console.GraphicsHost.UseGpuCanvas = true;
        console.GraphicsHost.UseGpuScreen = true;
        console.GraphicsHost.GraphicsCancellationRequested = Cancelled;

        var failed = 0;
        void Cancel()
        {
            terminal.RequestCancellation();
            try
            {
                if (dispatcher.CheckAccess()) console.CancelPendingInput();
                else dispatcher.Post(console.CancelPendingInput);
            }
            catch (InvalidOperationException) { /* loop already stopping */ }
        }

        void Fail(string message)
        {
            Interlocked.Exchange(ref failed, 1);
            Console.Error.WriteLine("axiom: " + message);
            Cancel();
        }

        console.GraphicsHost.GraphicsError += Fail;
        dispatcher.UnhandledException += error => Fail(error.Message);
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            Cancel();
        };

        console.BeginSession();
        Console.CancelKeyPress += handler;
        try
        {
            var worker = Task.Run(() =>
            {
                var code = 2;
                try
                {
                    var result = new AxiomExecutionPipeline().RunBytecode(module, new ExecutionRequest("",
                        inputProvider: console, outputWriter: terminal, runtimeClock: terminal, runtimeRandom: terminal,
                        cancellationProvider: terminal, resourceBaseDirectory: console.ResourceBaseDirectory, embeddedResources: resources, programArguments: programArguments));
                    foreach (var diagnostic in result.Diagnostics)
                        Console.Error.WriteLine($"{diagnostic.Location.Document ?? executable}({diagnostic.Location.Line},{diagnostic.Location.Column}): ошибка {diagnostic.Code}: {diagnostic.Message}");
                    code = result.Status == ExecutionStatus.Success ? 0 : 1;
                }
                catch (OperationCanceledException) when (Cancelled()) { code = 1; }
                catch (Exception error) { Fail(error.Message); }
                finally
                {
                    // The dispatcher owns the windows and renderer. Complete the teardown
                    // before leaving the owner loop; no source or IDE process is involved.
                    dispatcher.Invoke(() =>
                    {
                        try { console.DeactivateScreen(); }
                        finally
                        {
                            console.EndSession();
                            dispatcher.RequestShutdown();
                        }
                    });
                }
                return Volatile.Read(ref failed) != 0 ? 2 : code;
            });
            dispatcher.Run();
            return worker.GetAwaiter().GetResult();
        }
        finally { Console.CancelKeyPress -= handler; }
    }

    private sealed class CancellableTerminalInput(IInputProvider terminal, Func<bool> cancelled) : IInputProvider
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
}
