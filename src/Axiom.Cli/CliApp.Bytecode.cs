using Axiom.Bytecode;
using Axiom.Execution;

namespace Axiom.Cli;

internal static partial class CliApp
{
    private static int CompileFile(string[] args, TextWriter stderr)
    {
        if (!TryParseExportArguments(args, out var outputOption, out var runnerOption, out var embed, out var resourceProject, out var metadata, out var applicationMode) || resourceProject is not null)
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

            var output = outputOption is not null ? Path.GetFullPath(outputOption) : Path.ChangeExtension(input, BytecodeProgramFile.Extension);
            var executable = Path.GetExtension(output).Equals(StandaloneProgramFile.Extension, StringComparison.OrdinalIgnoreCase);
            if ((!executable && !Path.GetExtension(output).Equals(BytecodeProgramFile.Extension, StringComparison.OrdinalIgnoreCase)) ||
                (!executable && (runnerOption is not null || embed || metadata is not null || applicationMode is not null)) || (embed && project is null)) return Usage(stderr);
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
            if (executable)
                StandaloneProgramFile.Save(output, ResolveRunner(runnerOption), result.CompiledProgram!.BytecodeModule!, embed ? project!.GetStandaloneResources() : null, metadata, applicationMode);
            else
                BytecodeProgramFile.Save(output, result.CompiledProgram!.BytecodeModule!);
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException or BadImageFormatException or System.Text.Json.JsonException)
        {
            stderr.WriteLine("axiom: ошибка компиляции в файл: " + error.Message);
            return 2;
        }
    }

    private static bool TryParseExportArguments(string[] args, out string? output, out string? runner,
        out bool embed, out string? resourceProject, out StandaloneWindowsMetadata? metadata, out StandaloneApplicationMode? applicationMode)
    {
        output = null;
        runner = null;
        embed = false;
        resourceProject = null;
        metadata = null;
        applicationMode = null;
        string? name = null, company = null, version = null, icon = null;
        if (args.Length < 2 || args[1].StartsWith('-'))
            return false;
        for (var i = 2; i < args.Length;)
        {
            var option = args[i++];
            if (option == "--embed-resources" && !embed)
            {
                embed = true;
                continue;
            }
            if (i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith('-'))
                return false;
            var value = args[i++];
            switch (option)
            {
                case "-o" when output is null: output = value; break;
                case "--runner" when runner is null: runner = value; break;
                case "--resources-from" when resourceProject is null: resourceProject = value; break;
                case "--app-name" when name is null: name = value; break;
                case "--company" when company is null: company = value; break;
                case "--app-version" when version is null: version = value; break;
                case "--icon" when icon is null: icon = value; break;
                case "--app-mode" when applicationMode is null:
                    applicationMode = value.ToLowerInvariant() switch
                    {
                        "auto" => StandaloneApplicationMode.Automatic,
                        "console" => StandaloneApplicationMode.Console,
                        "gui" => StandaloneApplicationMode.Graphical,
                        _ => null
                    };
                    if (applicationMode is null) return false;
                    break;
                default: return false;
            }
        }
        if (name is not null || company is not null || version is not null || icon is not null)
            metadata = new StandaloneWindowsMetadata(name, company, version, icon);
        return true;
    }

    private static string ResolveRunner(string? runner)
    {
        var path = runner is null ? Path.Combine(AppContext.BaseDirectory, StandaloneProgramFile.TemplateFileName) : Path.GetFullPath(runner);
        if (!File.Exists(path))
            throw new FileNotFoundException("Не найден совместимый автономный runner. Соберите его через scripts/build-standalone.ps1.", path);
        return path;
    }

    private static int PackageBytecodeFile(string[] args, TextWriter stderr)
    {
        if (!TryParseExportArguments(args, out var outputOption, out var runnerOption, out var embed, out var resourceProject, out var metadata, out var applicationMode) || embed ||
            !Path.GetExtension(args[1]).Equals(BytecodeProgramFile.Extension, StringComparison.OrdinalIgnoreCase))
            return Usage(stderr);
        try
        {
            var input = Path.GetFullPath(args[1]);
            var output = outputOption is null ? Path.ChangeExtension(input, StandaloneProgramFile.Extension) : Path.GetFullPath(outputOption);
            if (!Path.GetExtension(output).Equals(StandaloneProgramFile.Extension, StringComparison.OrdinalIgnoreCase))
                return Usage(stderr);
            var module = BytecodeProgramFile.Load(input);
            StandaloneProgramFile.Save(output, ResolveRunner(runnerOption), module, resourceProject is null ? null : AxiomProject.Load(resourceProject).GetStandaloneResources(), metadata, applicationMode);
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException or BadImageFormatException)
        {
            stderr.WriteLine("axiom: ошибка упаковки EXE: " + error.Message);
            return 2;
        }
    }

    private static int RunBytecodeFile(string[] args, TextWriter stdout, TextWriter stderr, TextReader stdin, IReadOnlyList<string> programArguments)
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
                runtimeRandom: host, cancellationProvider: host, resourceBaseDirectory: resourceDirectory, programArguments: programArguments));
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
