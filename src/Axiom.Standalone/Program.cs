using System.Text;
using Axiom.Bytecode;
using Axiom.Cli;
using Axiom.Execution;

namespace Axiom.Standalone;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (Console.IsInputRedirected)
            Console.InputEncoding = new UTF8Encoding(false);
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Не определён путь EXE.");
            // Build-time only, on the unsealed self-contained runner.
            if (args is ["--prepare-template", var destination] &&
                Path.GetFileName(executable).Equals(StandaloneProgramFile.TemplateFileName, StringComparison.OrdinalIgnoreCase) &&
                !StandaloneProgramFile.IsSealed(executable))
            {
                StandaloneProgramFile.CreateTemplate(executable, destination);
                return 0;
            }
            if (args.Length != 0)
                throw new ArgumentException("Аргументы автономного EXE пока не поддерживаются.");
            var module = StandaloneProgramFile.Load(executable);
            var host = new ConsoleHost(Console.Out, Console.In);
            ConsoleCancelEventHandler cancel = (_, e) =>
            {
                e.Cancel = true;
                host.RequestCancellation();
            };
            Console.CancelKeyPress += cancel;
            try
            {
                var result = new AxiomExecutionPipeline().RunBytecode(module, new ExecutionRequest("",
                    inputProvider: host, outputWriter: host, runtimeClock: host, runtimeRandom: host,
                    cancellationProvider: host, resourceBaseDirectory: Path.GetDirectoryName(executable)));
                foreach (var diagnostic in result.Diagnostics)
                    Console.Error.WriteLine($"{diagnostic.Location.Document ?? executable}({diagnostic.Location.Line},{diagnostic.Location.Column}): ошибка {diagnostic.Code}: {diagnostic.Message}");
                return result.Status == ExecutionStatus.Success ? 0 : 1;
            }
            finally { Console.CancelKeyPress -= cancel; }
        }
        catch (ConsoleGraphicsNotSupportedException error)
        {
            Console.Error.WriteLine("axiom: " + error.Message);
            return 1;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException or BadImageFormatException)
        {
            Console.Error.WriteLine("axiom: ошибка автономной программы: " + error.Message);
            return 2;
        }
    }
}
