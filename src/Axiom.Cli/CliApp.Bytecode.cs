using Axiom.Bytecode;
using Axiom.Execution;

namespace Axiom.Cli;

internal static partial class CliApp
{
    private static int CompileFile(string[] args, TextWriter stderr)
    {
        if (args.Length != 2 && (args.Length != 4 || args[2] != "-o"))
            return Usage(stderr);
        if (args[1].StartsWith('-') || (args.Length == 4 && args[3].StartsWith('-')))
            return Usage(stderr);

        try
        {
            var input = Path.GetFullPath(args[1]);
            var extension = Path.GetExtension(input);
            AxiomProject? project = null;
            if (extension.Equals(".axproj", StringComparison.OrdinalIgnoreCase))
            {
                project = AxiomProject.Load(input);
                project.RequireEntry();
            }
            else if (!extension.Equals(".axm", StringComparison.OrdinalIgnoreCase))
                return Usage(stderr);

            var output = args.Length == 4 ? Path.GetFullPath(args[3]) : Path.ChangeExtension(input, BytecodeProgramFile.Extension);
            if (!Path.GetExtension(output).Equals(BytecodeProgramFile.Extension, StringComparison.OrdinalIgnoreCase))
                return Usage(stderr);
            var entry = project?.EntryPath ?? input;
            var source = ReadSource(entry, stderr);
            if (source is null) return 2;

            IReadOnlyList<SourceDocument> dependencies;
            if (project is not null) dependencies = project.Dependencies(source, entry);
            else if (!TryLoadDependencies(source, entry, stderr, out dependencies)) return 2;

            var sink = new CollectingDiagnosticSink();
            var result = new AxiomExecutionPipeline().Compile(new CompilationRequest(source,
                diagnosticSink: sink, sourceName: entry, additionalDocuments: dependencies));
            PrintDiagnostics(sink.Diagnostics, stderr, entry);
            if (!result.Succeeded) return 1;
            BytecodeProgramFile.Save(output, result.CompiledProgram!.BytecodeModule!);
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException or System.Text.Json.JsonException)
        {
            stderr.WriteLine("axiom: ошибка сохранения байт-кода: " + error.Message);
            return 2;
        }
    }

    private static int RunBytecodeFile(string[] args, TextWriter stdout, TextWriter stderr, TextReader stdin)
    {
        if (args.Length != 2 && (args.Length != 4 || args[2] != "--resource-dir"))
            return Usage(stderr);
        if (!Path.GetExtension(args[1]).Equals(BytecodeProgramFile.Extension, StringComparison.OrdinalIgnoreCase))
            return Usage(stderr);
        var host = new ConsoleHost(stdout, stdin);
        var sink = new CollectingDiagnosticSink();
        ConsoleCancelEventHandler? cancel = null;
        try
        {
            var path = Path.GetFullPath(args[1]);
            var resourceDirectory = args.Length == 4 ? Path.GetFullPath(args[3]) : Path.GetDirectoryName(path)!;
            if (!Directory.Exists(resourceDirectory))
                throw new DirectoryNotFoundException("Каталог ресурсов не существует: " + resourceDirectory);
            var module = BytecodeProgramFile.Load(path);
            if (ReferenceEquals(stdin, Console.In))
            {
                cancel = (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    host.RequestCancellation();
                };
                Console.CancelKeyPress += cancel;
            }
            var result = new AxiomExecutionPipeline().RunBytecode(module, new ExecutionRequest("",
                inputProvider: host, outputWriter: host, diagnosticSink: sink, runtimeClock: host,
                runtimeRandom: host, cancellationProvider: host, resourceBaseDirectory: resourceDirectory));
            PrintDiagnostics(sink.Diagnostics, stderr, path);
            return result.Status == ExecutionStatus.Success ? 0 : 1;
        }
        catch (ConsoleGraphicsNotSupportedException error)
        {
            stderr.WriteLine("axiom: " + error.Message);
            return 1;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException)
        {
            stderr.WriteLine("axiom: ошибка загрузки байт-кода: " + error.Message);
            return 2;
        }
        finally
        {
            if (cancel is not null) Console.CancelKeyPress -= cancel;
        }
    }
}
