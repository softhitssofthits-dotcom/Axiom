using System.Diagnostics;
using Axiom.Bytecode;
using Axiom.Core;
using Axiom.Parsing;
using Axiom.Runtime;
using Axiom.Semantics;
using Axiom.Syntax;

namespace Axiom.Execution;

public sealed class AxiomExecutionPipeline
{
    private readonly EditorSyntaxCache? _syntaxCache;

    public AxiomExecutionPipeline() { }
    public AxiomExecutionPipeline(EditorSyntaxCache syntaxCache) => _syntaxCache = syntaxCache ?? throw new ArgumentNullException(nameof(syntaxCache));
    public CompilationResult Compile(CompilationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var compilation = CompileCore(request.SourceText, request.ProgressReporter, request.BytecodeSnapshotPath,
            request.IncludeUsageWarnings, request.InitialGraphicsContext, request.SourceName, request.AdditionalDocuments, _syntaxCache);

        foreach (var diagnostic in compilation.Diagnostics)
        {
            request.DiagnosticSink.ReportDiagnostic(diagnostic);
        }

        foreach (var diagnostic in compilation.BackendDiagnostics)
        {
            request.DiagnosticSink.ReportDiagnostic(diagnostic);
        }

        return compilation;
    }

    public ExecutionResult Run(ExecutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var initialGraphicsContext = request.InputProvider is IGraphicsHost graphicsHost
            ? graphicsHost.IsCanvasActive ? InitialGraphicsContext.Canvas
                : graphicsHost.IsScreenActive ? InitialGraphicsContext.GraphicsScreen
                : graphicsHost.IsScreenOutputActive ? InitialGraphicsContext.TextScreen : InitialGraphicsContext.None
            : InitialGraphicsContext.None;
        var compilation = CompileCore(request.SourceText, progressReporter: null, request.BytecodeSnapshotPath,
            initialGraphicsContext: initialGraphicsContext, sourceName: request.SourceName,
            additionalDocuments: request.AdditionalDocuments);

        if (!compilation.FrontendSucceeded)
        {
            return CreateExecutionFailureResult(
                compilation.Status,
                compilation.Diagnostics,
                request.DiagnosticSink,
                compilation.FrontendPreparationDuration,
                compilation.LoweringDuration,
                compilation.BytecodeEmissionDuration);
        }

        if (!compilation.Succeeded)
        {
            return CreateExecutionResult(
                ExecutionStatus.BackendFailure,
                compilation.Diagnostics.Concat(compilation.BackendDiagnostics).ToArray(),
                [],
                request.DiagnosticSink,
                actualEngine: null,
                frontendPreparationDuration: compilation.FrontendPreparationDuration,
                loweringDuration: compilation.LoweringDuration,
                bytecodeEmissionDuration: compilation.BytecodeEmissionDuration);
        }

        var execution = RunCompiled(compilation.CompiledProgram!, request);
        return WithPreparationDurations(
            MergeFrontendDiagnostics(execution, compilation.Diagnostics),
            compilation.FrontendPreparationDuration,
            compilation.LoweringDuration,
            compilation.BytecodeEmissionDuration);
    }

    private static ExecutionResult MergeFrontendDiagnostics(
        ExecutionResult execution,
        IReadOnlyList<Diagnostic> frontendDiagnostics)
    {
        if (frontendDiagnostics.Count == 0)
        {
            return execution;
        }

        var merged = new List<Diagnostic>(frontendDiagnostics.Count + execution.Diagnostics.Count);
        merged.AddRange(frontendDiagnostics);
        merged.AddRange(execution.Diagnostics);

        return new ExecutionResult(
            execution.Status,
            merged,
            execution.Output,
            execution.ActualEngine,
            execution.FrontendPreparationDuration,
            execution.LoweringDuration,
            execution.BytecodeEmissionDuration,
            execution.RuntimeExecutionDuration,
            execution.UsedCompiledCache,
            execution.UsedLoweredCache,
            execution.UsedBytecodeCache,
            execution.StopState,
            execution.PendingOutput);
    }

    public ExecutionResult RunCompiled(CompiledProgram compiledProgram, ExecutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(compiledProgram);
        ArgumentNullException.ThrowIfNull(request);

        var coverageDiagnostic = GetBytecodeCoverageDiagnostic(compiledProgram);
        if (compiledProgram.BytecodeModule is not null
            && coverageDiagnostic is null)
        {
            return RunThroughBytecodeVm(compiledProgram.BytecodeModule, request);
        }

        return CreateExecutionResult(
            ExecutionStatus.BackendFailure,
            [coverageDiagnostic ?? CreateGenericBytecodeCoverageDiagnostic(compiledProgram.BoundProgram.Location)],
            [],
            request.DiagnosticSink,
            actualEngine: null);
    }

    /// <summary>Execute a deserialized module without parsing or binding source.</summary>
    public ExecutionResult RunBytecode(BytecodeModule module, ExecutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(request);
        var validation = new BytecodeModuleValidator().Validate(module);
        if (!validation.Succeeded)
            return CreateExecutionResult(ExecutionStatus.BackendFailure,
                validation.Diagnostics.Select(MapBackendDiagnostic), [], request.DiagnosticSink, actualEngine: null);
        return RunThroughBytecodeVm(module, request);
    }

    private static CompilationResult CompileCore(
        string sourceText,
        IProgress<int>? progressReporter,
        string? bytecodeSnapshotPath,
        bool includeUsageWarnings = false,
        InitialGraphicsContext initialGraphicsContext = InitialGraphicsContext.None,
        string? sourceName = null,
        IReadOnlyList<SourceDocument>? additionalDocuments = null,
        EditorSyntaxCache? syntaxCache = null)
    {
        var frontendStopwatch = Stopwatch.StartNew();

        progressReporter?.Report(5);
        ProgramSyntax syntax;
        DiagnosticBag syntaxDiagnostics;
        BoundProgram boundProgram;

        if (additionalDocuments is null or { Count: 0 })
        {
            syntax = syntaxCache is null ? Parser.Parse(sourceText, out syntaxDiagnostics, sourceName) : syntaxCache.Parse(sourceText, out syntaxDiagnostics, sourceName);
            if (syntaxDiagnostics.Count > 0)
            {
                return SyntaxFailure(syntaxDiagnostics);
            }

            progressReporter?.Report(55);
            boundProgram = Binder.Bind(syntax, out var semanticDiagnostics, initialGraphicsContext: initialGraphicsContext,
                entryModuleName: GetEntryModuleName(sourceName));
            return ContinueCompilation(sourceText, syntax, boundProgram, semanticDiagnostics);
        }

        var entryModuleName = GetEntryModuleName(sourceName) ?? "main";
        syntax = syntaxCache is null ? Parser.Parse(sourceText, out syntaxDiagnostics, sourceName) : syntaxCache.Parse(sourceText, out syntaxDiagnostics, sourceName);
        var allSyntaxDiagnostics = new DiagnosticBag();
        allSyntaxDiagnostics.AddRange(syntaxDiagnostics);
        var modules = new List<ModuleSyntax> { new(entryModuleName, syntax) };

        foreach (var document in additionalDocuments)
        {
            var documentSyntax = syntaxCache is null ? Parser.Parse(document.Text, out var documentDiagnostics, document.Name) : syntaxCache.Parse(document.Text, out documentDiagnostics, document.Name);
            allSyntaxDiagnostics.AddRange(documentDiagnostics);
            modules.Add(new ModuleSyntax(document.ModuleName, documentSyntax));
        }

        if (allSyntaxDiagnostics.Count > 0)
        {
            return SyntaxFailure(allSyntaxDiagnostics);
        }

        progressReporter?.Report(55);
        boundProgram = Binder.BindModules(
            modules,
            entryModuleName,
            out var moduleDiagnostics,
            initialGraphicsContext: initialGraphicsContext);
        return ContinueCompilation(sourceText, syntax, boundProgram, moduleDiagnostics);

        CompilationResult SyntaxFailure(DiagnosticBag diagnostics)
        {
            frontendStopwatch.Stop();
            progressReporter?.Report(100);
            return new CompilationResult(
                CompilationStatus.SyntaxFailure,
                diagnostics.ToArray(),
                compiledProgram: null,
                frontendPreparationDuration: frontendStopwatch.Elapsed);
        }

        CompilationResult ContinueCompilation(
            string text,
            ProgramSyntax parsedSyntax,
            BoundProgram program,
            DiagnosticBag semanticDiagnostics)
        {
            if (includeUsageWarnings && !semanticDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
                semanticDiagnostics.AddRange(VariableUsageAnalysis.Analyze(program));

            if (semanticDiagnostics.Any(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Warning))
            {
                // Предупреждения сохраняются в диагностике, но не блокируют выполнение.
                // Ошибки семантики завершают компиляцию до понижения.
                frontendStopwatch.Stop();
                progressReporter?.Report(100);
                return new CompilationResult(
                    CompilationStatus.SemanticFailure,
                    semanticDiagnostics.ToArray(),
                    compiledProgram: null,
                    frontendPreparationDuration: frontendStopwatch.Elapsed);
            }

            frontendStopwatch.Stop();
            var frontendPreparationDuration = frontendStopwatch.Elapsed;
            var sourceDocuments = new[] { new SourceDocument(sourceName ?? "main.axm", text) }
                .Concat(additionalDocuments ?? []);
            var compiledProgram = new CompiledProgram(text, parsedSyntax, program, sourceDocuments: sourceDocuments);

            var loweringStopwatch = Stopwatch.StartNew();
            progressReporter?.Report(70);
            var loweringResult = new BoundProgramLowerer().Lower(program);
            loweringStopwatch.Stop();
            var loweringDuration = loweringStopwatch.Elapsed;

            if (!loweringResult.Succeeded)
            {
                progressReporter?.Report(100);
                return new CompilationResult(
                    CompilationStatus.BackendFailure,
                    semanticDiagnostics.ToArray(),
                    compiledProgram,
                    loweringResult.Diagnostics.Select(MapBackendDiagnostic).ToArray(),
                    backendSucceeded: false,
                    bytecodeAvailable: false,
                    frontendPreparationDuration: frontendPreparationDuration,
                    loweringDuration: loweringDuration);
            }

            compiledProgram = new CompiledProgram(
                text,
                parsedSyntax,
                program,
                loweredProgram: loweringResult.Program);

            var bytecodeStopwatch = Stopwatch.StartNew();
            progressReporter?.Report(90);
            var bytecodeResult = new BytecodeCompiler().Compile(loweringResult.Program!);
            bytecodeStopwatch.Stop();
            var bytecodeEmissionDuration = bytecodeStopwatch.Elapsed;
            progressReporter?.Report(100);

            if (!bytecodeResult.Succeeded)
            {
                return new CompilationResult(
                    CompilationStatus.BackendFailure,
                    semanticDiagnostics.ToArray(),
                    compiledProgram,
                    bytecodeResult.Diagnostics.Select(MapBackendDiagnostic).ToArray(),
                    backendSucceeded: false,
                    bytecodeAvailable: false,
                    frontendPreparationDuration: frontendPreparationDuration,
                    loweringDuration: loweringDuration,
                    bytecodeEmissionDuration: bytecodeEmissionDuration);
            }

            if (bytecodeSnapshotPath is not null
                && !TryWriteBytecodeSnapshot(bytecodeSnapshotPath, bytecodeResult.Module!, out var snapshotDiagnostic))
            {
                return new CompilationResult(
                    CompilationStatus.BackendFailure,
                    semanticDiagnostics.ToArray(),
                    compiledProgram,
                    [snapshotDiagnostic],
                    backendSucceeded: false,
                    bytecodeAvailable: false,
                    frontendPreparationDuration: frontendPreparationDuration,
                    loweringDuration: loweringDuration,
                    bytecodeEmissionDuration: bytecodeEmissionDuration);
            }

            compiledProgram = new CompiledProgram(
                text,
                parsedSyntax,
                program,
                loweredProgram: loweringResult.Program,
                bytecodeModule: bytecodeResult.Module,
                sourceDocuments: sourceDocuments);

            return new CompilationResult(
                CompilationStatus.Success,
                semanticDiagnostics.ToArray(),
                compiledProgram,
                backendDiagnostics: [],
                backendSucceeded: true,
                bytecodeAvailable: true,
                frontendPreparationDuration: frontendPreparationDuration,
                loweringDuration: loweringDuration,
                bytecodeEmissionDuration: bytecodeEmissionDuration);
        }
    }

    /// <summary>
    /// Имя модуля для именованной точки входа. Для безымянного вызова API
    /// возвращается null: там модуль остаётся синтетическим.
    /// </summary>
    private static string? GetEntryModuleName(string? sourceName)
    {
        return string.IsNullOrWhiteSpace(sourceName)
            ? null
            : Path.GetFileNameWithoutExtension(sourceName);
    }

    private static bool TryWriteBytecodeSnapshot(
        string path,
        BytecodeModule module,
        out Diagnostic diagnostic)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            BytecodeModuleSerializer.SerializeToJson(stream, module);
            diagnostic = null!;
            return true;
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is ArgumentException
            || exception is NotSupportedException)
        {
            diagnostic = new Diagnostic(
                DiagnosticCodes.BytecodeJsonSnapshot,
                $"Не удалось записать JSON-снимок байткода '{path}': {exception.Message}",
                default);
            return false;
        }
    }

    private static ExecutionResult CreateExecutionFailureResult(
        CompilationStatus compilationStatus,
        IReadOnlyList<Diagnostic> diagnostics,
        IDiagnosticSink diagnosticSink,
        TimeSpan frontendPreparationDuration,
        TimeSpan loweringDuration,
        TimeSpan bytecodeEmissionDuration)
    {
        var executionStatus = compilationStatus switch
        {
            CompilationStatus.SyntaxFailure => ExecutionStatus.SyntaxFailure,
            CompilationStatus.SemanticFailure => ExecutionStatus.SemanticFailure,
            CompilationStatus.BackendFailure => ExecutionStatus.BackendFailure,
            CompilationStatus.Success => ExecutionStatus.Success,
            _ => throw new ArgumentOutOfRangeException(nameof(compilationStatus))
        };

        return CreateExecutionResult(
            executionStatus,
            diagnostics,
            [],
            diagnosticSink,
            actualEngine: null,
            frontendPreparationDuration: frontendPreparationDuration,
            loweringDuration: loweringDuration,
            bytecodeEmissionDuration: bytecodeEmissionDuration);
    }

    private static ExecutionResult WithPreparationDurations(
        ExecutionResult result,
        TimeSpan frontendPreparationDuration,
        TimeSpan loweringDuration,
        TimeSpan bytecodeEmissionDuration)
    {
        return new ExecutionResult(
            result.Status,
            result.Diagnostics,
            result.Output,
            result.ActualEngine,
            frontendPreparationDuration,
            loweringDuration,
            bytecodeEmissionDuration,
            result.RuntimeExecutionDuration,
            result.UsedCompiledCache,
            result.UsedLoweredCache,
            result.UsedBytecodeCache,
            result.StopState,
            result.PendingOutput);
    }

    private static ExecutionResult RunThroughBytecodeVm(BytecodeModule module, ExecutionRequest request)
    {
        var runtimeHost = new ExecutionRuntimeHostAdapter(request.InputProvider, request.OutputWriter, request.RuntimeClock, request.RuntimeRandom, request.CancellationProvider, request.ResourceBaseDirectory, request.EmbeddedResources, request.ProgramArguments);
        var executionStopwatch = Stopwatch.StartNew();
        var breakpoints = request.SourceBreakpointLines.Count == 0 && request.SourceBreakpoints.Count == 0
            ? null
            : new BytecodeBreakpointSet(request.SourceBreakpointLines.Select(line => new BytecodeSourceBreakpoint(line))
                .Concat(request.SourceBreakpoints));
        var firstInstructionAlreadyStopped = false;
        var stopBeforeFirstInstruction = request.StopBeforeFirstInstruction
            ? snapshot =>
            {
                if (firstInstructionAlreadyStopped)
                {
                    return false;
                }

                firstInstructionAlreadyStopped = true;
                return true;
            }
            : (Func<BytecodeVmExecutionSnapshot, bool>?)null;
        var runtimeResult = BytecodeVm.Execute(
            module,
            runtimeHost,
            shouldStopBeforeInstruction: stopBeforeFirstInstruction,
            breakpoints: breakpoints);
        executionStopwatch.Stop();
        var status = runtimeResult.Cancelled
            ? ExecutionStatus.Cancelled
            : runtimeResult.Succeeded ? ExecutionStatus.Success : ExecutionStatus.RuntimeFailure;

        return CreateExecutionResult(
            status,
            runtimeResult.Diagnostics,
            runtimeHost.Output,
            request.DiagnosticSink,
            ExecutionEngineKind.BytecodeVm,
            runtimeExecutionDuration: executionStopwatch.Elapsed,
            stopState: runtimeResult.StopState,
            pendingOutput: runtimeResult.PendingOutput);
    }

    private static Diagnostic MapBackendDiagnostic(BytecodeDiagnostic diagnostic)
    {
        return new Diagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Location);
    }

    private static Diagnostic? GetBytecodeCoverageDiagnostic(CompiledProgram compiledProgram)
    {
        ArgumentNullException.ThrowIfNull(compiledProgram);

        if (compiledProgram.BytecodeModule is null)
        {
            return CreateGenericBytecodeCoverageDiagnostic(compiledProgram.BoundProgram.Location);
        }

        if (!CanExecuteOnBytecodeVm(compiledProgram.BytecodeModule))
        {
            return CreateGenericBytecodeCoverageDiagnostic(compiledProgram.BoundProgram.Location);
        }

        return HasUnsupportedVmSemantics(compiledProgram.BoundProgram)
            ? CreateGenericBytecodeCoverageDiagnostic(compiledProgram.BoundProgram.Location)
            : null;
    }

    private static bool CanExecuteOnBytecodeVm(BytecodeModule module)
    {
        foreach (var builtin in module.Builtins)
        {
            if (!BytecodeVm.SupportsBuiltin(builtin.CanonicalId, builtin.ParameterCount))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasUnsupportedVmSemantics(BoundProgram program)
    {
        foreach (var statement in program.GlobalStatements)
        {
            if (HasUnsupportedVmSemantics(statement, insideNestedBlock: false))
            {
                return true;
            }
        }

        foreach (var routine in program.Routines)
        {
            foreach (var statement in routine.Statements)
            {
                if (HasUnsupportedVmSemantics(statement, insideNestedBlock: false))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasUnsupportedVmSemantics(BoundStatement statement, bool insideNestedBlock)
    {
        switch (statement)
        {
            case BoundVariableDeclarationsStatement declarations:
                return declarations.Declarations.Any(declaration => HasUnsupportedVmSemantics(declaration, insideNestedBlock));

            case BoundVariableDeclarationStatement declaration:
                return false;
            case BoundForStatement forStatement:
                return forStatement.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            case BoundTryStatement tryStatement:
                return tryStatement.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true))
                    || tryStatement.CatchStatements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true))
                    || tryStatement.FinallyStatements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            case BoundIfStatement ifStatement:
                return ifStatement.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true))
                    || ifStatement.ElseStatements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            case BoundSelectCaseStatement selectCaseStatement:
                return selectCaseStatement.Clauses.Any(clause => clause.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true)))
                    || selectCaseStatement.ElseStatements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            case BoundWhileStatement whileStatement:
                return whileStatement.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            case BoundDoLoopStatement doLoopStatement:
                return doLoopStatement.Statements.Any(statement => HasUnsupportedVmSemantics(statement, insideNestedBlock: true));

            default:
                return false;
        }
    }

    private static Diagnostic CreateGenericBytecodeCoverageDiagnostic(TextLocation location)
    {
        return new Diagnostic(
            DiagnosticCodes.BytecodeCoverage,
            "Компилятор не создал исполняемый байт-код для текущей программы.",
            location);
    }

    private static ExecutionResult CreateExecutionResult(
        ExecutionStatus status,
        IEnumerable<Diagnostic> diagnostics,
        IReadOnlyList<string> output,
        IDiagnosticSink diagnosticSink,
        ExecutionEngineKind? actualEngine,
        TimeSpan frontendPreparationDuration = default,
        TimeSpan loweringDuration = default,
        TimeSpan bytecodeEmissionDuration = default,
        TimeSpan runtimeExecutionDuration = default,
        bool usedCompiledCache = false,
        bool usedLoweredCache = false,
        bool usedBytecodeCache = false,
        BytecodeVmStopState? stopState = null,
        string pendingOutput = "")
    {
        var diagnosticList = diagnostics.ToArray();

        foreach (var diagnostic in diagnosticList)
        {
            diagnosticSink.ReportDiagnostic(diagnostic);
        }

        return new ExecutionResult(
            status,
            diagnosticList,
            output.ToArray(),
            actualEngine,
            frontendPreparationDuration,
            loweringDuration,
            bytecodeEmissionDuration,
            runtimeExecutionDuration,
            usedCompiledCache,
            usedLoweredCache,
            usedBytecodeCache,
            stopState,
            pendingOutput);
    }
}

