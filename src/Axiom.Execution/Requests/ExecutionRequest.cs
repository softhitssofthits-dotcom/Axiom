using Axiom.Runtime;

namespace Axiom.Execution;

public sealed class ExecutionRequest
{
    public ExecutionRequest(
        string sourceText,
        IInputProvider? inputProvider = null,
        IOutputWriter? outputWriter = null,
        IDiagnosticSink? diagnosticSink = null,
        IRuntimeClock? runtimeClock = null,
        IRuntimeRandom? runtimeRandom = null,
        IRuntimeCancellationProvider? cancellationProvider = null,
        string? bytecodeSnapshotPath = null,
        IEnumerable<int>? sourceBreakpointLines = null,
        bool stopBeforeFirstInstruction = false,
        string? resourceBaseDirectory = null,
        string? sourceName = null,
        IEnumerable<SourceDocument>? additionalDocuments = null,
        IEnumerable<BytecodeSourceBreakpoint>? sourceBreakpoints = null,
        ReadOnlyResourceOverlay? embeddedResources = null,
        IEnumerable<string>? programArguments = null)
    {
        ArgumentNullException.ThrowIfNull(sourceText);

        SourceText = sourceText;
        InputProvider = inputProvider ?? NullRuntimeHost.Instance;
        OutputWriter = outputWriter ?? NullRuntimeHost.Instance;
        DiagnosticSink = diagnosticSink ?? NullDiagnosticSink.Instance;
        RuntimeClock = runtimeClock ?? NullRuntimeHost.Instance;
        RuntimeRandom = runtimeRandom ?? NullRuntimeHost.Instance;
        CancellationProvider = cancellationProvider;

        BytecodeSnapshotPath = bytecodeSnapshotPath;
        SourceBreakpointLines = NormalizeSourceBreakpointLines(sourceBreakpointLines);
        StopBeforeFirstInstruction = stopBeforeFirstInstruction;
        ResourceBaseDirectory = resourceBaseDirectory is null ? null : Path.GetFullPath(resourceBaseDirectory);
        SourceName = string.IsNullOrWhiteSpace(sourceName) ? null : sourceName;
        AdditionalDocuments = additionalDocuments?.ToArray() ?? [];
        SourceBreakpoints = sourceBreakpoints?.ToArray() ?? [];
        EmbeddedResources = embeddedResources;
        ProgramArguments = Array.AsReadOnly((programArguments ?? (inputProvider as IRuntimeHost)?.ProgramArguments ?? Enumerable.Empty<string>()).ToArray());
    }

    public string SourceText { get; }

    public string? SourceName { get; }

    public IReadOnlyList<SourceDocument> AdditionalDocuments { get; }

    public string EntryModuleName => Path.GetFileNameWithoutExtension(SourceName ?? "main");

    public IInputProvider InputProvider { get; }

    public IOutputWriter OutputWriter { get; }

    public IDiagnosticSink DiagnosticSink { get; }

    public IRuntimeClock RuntimeClock { get; }

    public IRuntimeRandom RuntimeRandom { get; }

    public IRuntimeCancellationProvider? CancellationProvider { get; }

    public string? BytecodeSnapshotPath { get; }

    public IReadOnlyList<int> SourceBreakpointLines { get; }

    public IReadOnlyList<BytecodeSourceBreakpoint> SourceBreakpoints { get; }

    public bool StopBeforeFirstInstruction { get; }

    public string? ResourceBaseDirectory { get; }
    public ReadOnlyResourceOverlay? EmbeddedResources { get; }
    public IReadOnlyList<string> ProgramArguments { get; }

    private static IReadOnlyList<int> NormalizeSourceBreakpointLines(IEnumerable<int>? lines)
    {
        if (lines is null)
        {
            return [];
        }

        var result = new List<int>();
        var seen = new HashSet<int>();

        foreach (var line in lines)
        {
            if (line <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line, "Source breakpoint line must be greater than zero.");
            }

            if (seen.Add(line))
            {
                result.Add(line);
            }
        }

        return result;
    }
}
