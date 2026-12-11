using Axiom.Bytecode;
using Axiom.Cli;
using Axiom.Execution;
using Axiom.Runtime;

namespace Axiom.Standalone;

internal static class ConsoleProgramHost
{
    internal static int Run(StandaloneProgramPackage package, string executable, IReadOnlyList<string> programArguments)
    {
        // Check again when running: a module may have been replaced after packaging.
        StandaloneConsoleCompatibility.Validate(package.Module);
        var logicalRoot = Path.GetDirectoryName(executable)!;
        var resources = package.ResourceDirectory is { } directory ? new ReadOnlyResourceOverlay(logicalRoot, directory) : null;
        var terminal = new ConsoleHost(Console.Out, Console.In);
        var input = new CancellableTerminalInput(terminal, () => terminal.IsCancellationRequested);
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            terminal.RequestCancellation();
        };
        Console.CancelKeyPress += handler;
        try
        {
            var result = new AxiomExecutionPipeline().RunBytecode(package.Module, new ExecutionRequest("",
                inputProvider: input, outputWriter: terminal, runtimeClock: terminal, runtimeRandom: terminal,
                cancellationProvider: terminal, resourceBaseDirectory: logicalRoot,
                embeddedResources: resources, programArguments: programArguments));
            foreach (var diagnostic in result.Diagnostics)
                Console.Error.WriteLine($"{diagnostic.Location.Document ?? executable}({diagnostic.Location.Line},{diagnostic.Location.Column}): ошибка {diagnostic.Code}: {diagnostic.Message}");
            return result.Status == ExecutionStatus.Success ? 0 : 1;
        }
        catch (OperationCanceledException) when (terminal.IsCancellationRequested) { return 1; }
        finally { Console.CancelKeyPress -= handler; }
    }
}
