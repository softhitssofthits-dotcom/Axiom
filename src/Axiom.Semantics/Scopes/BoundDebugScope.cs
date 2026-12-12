namespace Axiom.Semantics;

// A persistent declaration chain. Each statement retains its exact binder
// environment without copying all visible variables or mutating runtime slots.
public sealed class BoundDebugScope
{
    public static BoundDebugScope Empty { get; } = new(null, null);

    private BoundDebugScope(VariableSymbol? variable, BoundDebugScope? parent)
    {
        Variable = variable;
        Parent = parent;
    }

    public VariableSymbol? Variable { get; }
    public BoundDebugScope? Parent { get; }
    public BoundDebugScope Declare(VariableSymbol variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new(variable, this);
    }
}
