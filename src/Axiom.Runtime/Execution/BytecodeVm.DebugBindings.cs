using Axiom.Bytecode;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private sealed record DebugBinding(string Name, string TypeName, TypeSymbol? Type,
        string Kind, int Slot, BytecodeCallFrame? Owner);

    // All debugger readers share this resolver, including conditions. Scope
    // identity follows the instruction pointer restored by StepBack, not the
    // latest source line seen by the UI. No scope state enters VM snapshots.
    private List<DebugBinding> GetDebugBindings(int frameIndex, out bool lexical)
    {
        var frame = _callStack.ElementAt(frameIndex);
        var ip = frame.InstructionPointer - (frameIndex == 0 ? 0 : 1);
        var table = _module.DebugInfo?.Routines.FirstOrDefault(r => r.RoutineId == frame.Routine.Id)?.LexicalScopes;
        var scope = table?.FindScope(ip) ?? -2;
        lexical = scope >= -1;
        var result = new List<DebugBinding>();
        if (lexical)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            BytecodeCallFrame? entry = null;
            var entryResolved = false;
            while (scope >= 0)
            {
                var node = table!.Bindings[scope];
                scope = node.ParentIndex;
                if (!names.Add(node.Name)) continue;

                var slot = node.Slot;
                switch (node.Storage)
                {
                    case BytecodeDebugStorage.Local:
                        AddLocal(frame, slot, slot < frame.Routine.ParameterCount ? "parameter" : "local");
                        break;
                    case BytecodeDebugStorage.Capture:
                        var captured = frame.Routine.CapturedVariables[slot];
                        result.Add(new(node.Name, node.TypeName, captured.Type, "capture", slot, frame));
                        break;
                    case BytecodeDebugStorage.Global:
                        if (_prepared.TryGetGlobal(slot, out var global))
                            result.Add(new(node.Name, node.TypeName, global.Type, "global", slot, null));
                        else AddUnavailable();
                        break;
                    case BytecodeDebugStorage.EntryLocal:
                        if (!entryResolved)
                        {
                            entry = _callStack.FirstOrDefault(f => f.Routine.Id == _module.EntryPointRoutineId);
                            entryResolved = true;
                        }
                        if (entry is not null) AddLocal(entry, slot, "entryGlobal");
                        else AddUnavailable();
                        break;
                    default:
                        AddUnavailable();
                        break;
                }

                void AddLocal(BytecodeCallFrame owner, int index, string kind)
                {
                    if ((uint)index >= (uint)owner.LocalCount)
                    {
                        AddUnavailable();
                        return;
                    }
                    var type = owner.Routine.LocalVariables[index].Type;
                    result.Add(new(node.Name, node.TypeName, type, kind, index, owner));
                }

                void AddUnavailable() => result.Add(new(node.Name, node.TypeName, null, "unavailable", -1, null));
            }
            // Nearest declaration has already won; display in familiar slot order.
            result.Sort(static (a, b) =>
            {
                var kind = DebugKindOrder(a.Kind).CompareTo(DebugKindOrder(b.Kind));
                return kind != 0 ? kind : a.Slot.CompareTo(b.Slot);
            });
            return result;
        }

        // Old artifacts retain physical-slot inspection, explicitly marked as
        // such. They cannot provide lexical visibility or safe shadow selection.
        for (var index = 0; index < frame.Routine.LocalVariables.Count && index < frame.LocalCount; index++)
        {
            var variable = frame.Routine.LocalVariables[index];
            result.Add(new(variable.Name, variable.Type.Name, variable.Type,
                index < frame.Routine.ParameterCount ? "parameter" : "local", index, frame));
        }
        for (var index = 0; index < frame.Routine.CapturedVariables.Count && index < frame.Captures.Length; index++)
        {
            var variable = frame.Routine.CapturedVariables[index];
            result.Add(new(variable.Name, variable.Type.Name, variable.Type, "capture", index, frame));
        }
        foreach (var global in _module.Globals)
            result.Add(new(global.Name, global.Type.Name, global.Type, "global", global.Slot, null));
        return result;
    }

    private static int DebugKindOrder(string kind) => kind switch
    {
        "parameter" => 0, "local" => 1, "capture" => 2, "global" => 3, "entryGlobal" => 4, _ => 5
    };

    private RuntimeValue ReadDebugBinding(DebugBinding binding) => binding.Kind switch
    {
        "parameter" or "local" or "entryGlobal" => binding.Owner!.GetExistingLocalSlot(binding.Slot)?.Value
            ?? binding.Owner.PeekUnsharedLocalForSnapshot(binding.Slot).Materialize(),
        "capture" => binding.Owner!.Captures[binding.Slot].Value,
        "global" => _globalValuesBySlot[binding.Slot].Materialize(),
        _ => throw new InvalidOperationException($"Переменная '{binding.Name}' недоступна в этом кадре.")
    };
}
