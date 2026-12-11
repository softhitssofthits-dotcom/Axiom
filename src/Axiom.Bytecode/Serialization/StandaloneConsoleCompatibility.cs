using Axiom.Semantics;

namespace Axiom.Bytecode;

/// <summary>Conservative capability check for the optional console-only runner.
/// All routines are checked, including unused routines and first-class builtin references.</summary>
public static class StandaloneConsoleCompatibility
{
    public static void Validate(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        foreach (var routine in module.Routines)
        foreach (var instruction in routine.Instructions)
        {
            if (instruction.Opcode is
                Opcode.RegisterKeyHandler or Opcode.UnregisterKeyHandler or Opcode.PauseKeyHandler or Opcode.ResumeKeyHandler or
                Opcode.RegisterMouseHandler or Opcode.UnregisterMouseHandler or Opcode.PauseMouseHandler or Opcode.ResumeMouseHandler or
                Opcode.Screen or Opcode.Canvas or Opcode.BeginFrame or Opcode.Present or Opcode.Camera or Opcode.Viewport or
                Opcode.ResetCamera or Opcode.View or Opcode.ViewPrint or Opcode.Window or Opcode.Cls or Opcode.Color or Opcode.Locate or
                Opcode.Palette or Opcode.PCopy or Opcode.PSet or Opcode.Get or Opcode.Put or Opcode.Line or Opcode.Circle or Opcode.Paint or
                Opcode.Draw or Opcode.DrawCircle or Opcode.DrawRect or Opcode.DrawLine or Opcode.FillRect or Opcode.FillCircle or
                Opcode.DrawImage or Opcode.DrawSprite or Opcode.DrawTile or Opcode.DrawTilemap or Opcode.DrawTileLayer or
                Opcode.SetMapTile or Opcode.DrawText or Opcode.Smooth ||
                (instruction.Opcode == Opcode.Sleep && (instruction.OperandCount != 1 || instruction.GetOperand(0) == 0)))
                throw new InvalidDataException($"Облегчённый консольный runner: {instruction.Opcode} требует полный графический host.");
        }
        foreach (var builtin in module.Builtins)
            if (BuiltinFunctions.RequiresNativeHost(builtin.CanonicalId))
                throw new InvalidDataException($"Облегчённый консольный runner: {builtin.CanonicalId} требует полный графический host.");
    }
}
