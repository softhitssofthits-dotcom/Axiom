namespace Axiom.Ide.Services.Input;

/// <summary>Optional read-only snapshot of committed console output.</summary>
public interface IConsoleOutputSnapshot
{
    string OutputText { get; }
}
