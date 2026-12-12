using Axiom.Semantics;

namespace Axiom.Bytecode;

// Postorder: nested ranges are written before their containing statement.
public sealed record LoweredDebugScopeRange(int Start, int End, BoundDebugScope Scope);
