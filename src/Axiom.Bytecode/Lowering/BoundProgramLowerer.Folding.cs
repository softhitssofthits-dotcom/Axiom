using Axiom.Semantics;
using Axiom.Syntax;

namespace Axiom.Bytecode;

public sealed partial class BoundProgramLowerer
{
    private static bool IsUnconditionalControlTransfer(LoweredInstruction instruction)
    {
        return instruction.Kind is LoweredInstructionKind.Return
            or LoweredInstructionKind.Jump;
    }

}
