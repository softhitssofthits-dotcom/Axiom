using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateRoutineStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        if (routine.Instructions.Count == 0)
        {
            return;
        }

        var incomingStacks = new Dictionary<int, TypeSymbol?[]> { [0] = [] };
        var pending = new Queue<int>();
        pending.Enqueue(0);

        while (pending.Count > 0)
        {
            var instructionIndex = pending.Dequeue();
            var stack = incomingStacks[instructionIndex];
            var instruction = routine.Instructions[instructionIndex];

            if (instruction.Opcode == Opcode.Return)
            {
                ValidateReturnStackType(module, routine, instructionIndex, stack);
                continue;
            }

            if (!TryApplyStackTypeEffect(
                    module,
                    routine,
                    instructionIndex,
                    instruction,
                    stack,
                    routinesById,
                    globalsBySlot,
                    builtinsById,
                    out var nextStack))
            {
                continue;
            }

            foreach (var successor in GetSuccessorInstructionIndices(routine, instructionIndex, instruction))
            {
                EnqueueTypeStackSuccessor(routine, successor, nextStack, incomingStacks, pending);
            }
        }
    }

    private bool TryApplyStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        TypeSymbol?[] stack,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById,
        out TypeSymbol?[] nextStack)
    {
        nextStack = stack;

        if (!BytecodeStackEffect.TryGet(instruction, routinesById, builtinsById, out var popCount, out var pushCount)
            || stack.Length < popCount)
        {
            return false;
        }

        var workingStack = new List<TypeSymbol?>(stack);

        TypeSymbol? Pop()
        {
            return PopStackType(workingStack);
        }

        void Push(TypeSymbol? type)
        {
            workingStack.Add(type);
        }

        switch (instruction.Opcode)
        {
            case Opcode.PeekData:
                Push(BytecodeDataTypes.Resolve((BytecodeDataType)instruction.GetOperand(1)));
                break;
            case Opcode.AdvanceData:
            case Opcode.RestoreData:
                break;
            case Opcode.PushConst:
                Push(GetConstantType(module.ConstantPool[instruction.GetOperand(0)]));
                break;

            case Opcode.PushIntegerZero:
            case Opcode.PushIntegerOne:
                Push(TypeSymbol.Integer);
                break;

            case Opcode.LoadFunction:
                Push(routinesById.TryGetValue(instruction.GetOperand(0), out var functionRoutine) && functionRoutine.Symbol is not null
                    ? FunctionTypeSymbol.FromFunction(functionRoutine.Symbol)
                    : null);
                break;

            case Opcode.LoadBuiltinFunction:
                Push(builtinsById.TryGetValue(instruction.GetOperand(0), out var functionBinding) && functionBinding.Function is not null
                    ? FunctionTypeSymbol.FromFunction(functionBinding.Function)
                    : null);
                break;

            case Opcode.LoadGlobal:
                Push(globalsBySlot.TryGetValue(instruction.GetOperand(0), out var global) ? global.Type : null);
                break;

            case Opcode.LoadLocal:
                Push(GetRoutineLocalType(routine, instruction.GetOperand(0)));
                break;

            case Opcode.LoadArgument:
                Push(GetRoutineParameterType(routine, instruction.GetOperand(0)));
                break;

            case Opcode.LoadCapture:
                Push(GetRoutineCaptureType(routine, instruction.GetOperand(0)));
                break;

            case Opcode.JumpIfForDoneLocal:
                ApplyJumpIfForDoneLocalStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreGlobal:
                ApplyStoreGlobalStackTypeEffect(module, routine, instructionIndex, instruction, workingStack, globalsBySlot);
                break;

            case Opcode.StoreLocal:
                ApplyStoreLocalStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreArgument:
                ApplyStoreArgumentStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreCapture:
                ApplyStoreCaptureStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Pop:
            case Opcode.PrintValue:
                _ = Pop();
                break;

            case Opcode.SnapshotValue:
                ApplySnapshotValueStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Screen:
                ApplyScreenStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Canvas:
                ApplyCanvasStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Camera:
                ApplyCameraStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Viewport:
                ApplyViewportStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.ResetCamera:
                break;

            case Opcode.PCopy:
                ApplyPCopyStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.View:
                ApplyViewStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.ViewPrint:
                ApplyViewPrintStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Window:
                ApplyWindowStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Sleep:
                ApplySleepStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.ReseedRandom:
                ApplyReseedRandomStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Cls:
                ApplyClsStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Color:
                ApplyColorStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Locate:
                ApplyLocateStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Palette:
                ApplyPaletteStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.PSet:
                ApplyPSetStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Get:
                ApplyGetStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Put:
                ApplyPutStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Line:
                ApplyLineStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Circle:
                ApplyCircleStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Paint:
                ApplyPaintStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Draw:
                ApplyDrawStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawRect:
            case Opcode.FillRect:
                ApplyDrawRectStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawLine:
                ApplyDrawLineStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawCircle:
            case Opcode.FillCircle:
                ApplyDrawCircleStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawText:
                ApplyDrawTextStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawImage:
                ApplyDrawImageStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawSprite:
                ApplyDrawSpriteStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawTile:
                ApplyDrawTileStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawTilemap:
                ApplyDrawTilemapStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DrawTileLayer:
                ApplyDrawTileLayerStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.SetMapTile:
                ApplySetMapTileStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Negate:
            case Opcode.Not:
                ApplyUnaryOperationStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Convert:
                ApplyConvertStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.AddLongInteger:
                ApplyAddLongIntegerStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.ValidateForStep:
                ApplyValidateForStepStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.ValidateTypeInvariant:
                ApplyValidateTypeInvariantStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.AdvanceForLoopLocal:
                ApplyAdvanceForLoopLocalStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Concat:
                ApplyConcatStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Add:
            case Opcode.Subtract:
            case Opcode.Multiply:
            case Opcode.Power:
            case Opcode.Divide:
            case Opcode.IntegralDivide:
            case Opcode.Modulo:
            case Opcode.And:
            case Opcode.Or:
            case Opcode.Xor:
            case Opcode.Eqv:
            case Opcode.Imp:
            case Opcode.ShiftLeft:
            case Opcode.ShiftRight:
            case Opcode.CompareEqual:
            case Opcode.CompareNotEqual:
            case Opcode.CompareLess:
            case Opcode.CompareLessOrEqual:
            case Opcode.CompareGreater:
            case Opcode.CompareGreaterOrEqual:
                ApplyBinaryOperationStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.CloseFile:
                ApplyCloseFileStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.FormatInterpolatedPart:
                ApplyFormatInterpolatedPartStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.EraseArray:
                ApplyEraseArrayStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.OpenFile:
                ApplyOpenFileStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.RegisterTimerHandler:
                var timerHandlerType = PopStackType(workingStack);
                if (timerHandlerType is FunctionTypeSymbol timerFunction)
                {
                    if (timerFunction.ReturnType != TypeSymbol.Void || timerFunction.ParameterTypes.Count != 0)
                        Report("BC4122", "ON TIMER требует SUB без параметров.", module, routine.Id, instructionIndex);
                }
                else if (timerHandlerType is not null)
                    ReportIncompatibleOperationStackType(module, routine, instructionIndex, instruction.Opcode, timerHandlerType, "обработчик таймера");
                ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, PopStackType(workingStack), TypeSymbol.Long, "интервал таймера");
                break;
            case Opcode.UnregisterTimerHandler:
            case Opcode.PauseTimerHandler:
            case Opcode.ResumeTimerHandler:
                ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, PopStackType(workingStack), TypeSymbol.Long, "интервал таймера");
                break;
            case Opcode.RegisterKeyHandler:
                ApplyRegisterKeyHandlerStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.UnregisterKeyHandler:
            case Opcode.PauseKeyHandler:
            case Opcode.ResumeKeyHandler:
                ApplyKeyHandlerControlStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.RegisterMouseHandler:
                ApplyRegisterMouseHandlerStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.UnregisterMouseHandler:
            case Opcode.PauseMouseHandler:
            case Opcode.ResumeMouseHandler:
                ApplyMouseHandlerControlStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.RedimArray:
                ApplyRedimArrayStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.NewArray:
                ApplyNewArrayStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.GetArrayStructuralVersion:
                ApplyGetArrayStructuralVersionStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.LoadElement:
                ApplyLoadElementStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreElement:
                ApplyStoreElementStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.CreateRecord:
                ApplyCreateRecordStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.CreateDictionary:
                ApplyCreateDictionaryStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.LoadDictionaryValue:
                ApplyLoadDictionaryValueStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreDictionaryValue:
                ApplyStoreDictionaryValueStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DictionaryAdd:
                ApplyDictionaryAddStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DictionaryExists:
            case Opcode.DictionaryRemove:
                ApplyDictionaryKeyLookupStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DictionaryKeys:
                ApplyDictionaryKeysStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DictionaryCount:
                ApplyDictionaryCountStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.DictionaryTryGetValue:
                ApplyDictionaryTryGetValueStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.CreateSet:
                ApplyCreateSetStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.SetAdd:
            case Opcode.SetContains:
            case Opcode.SetRemove:
                ApplySetElementOperationStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.SetCount:
                ApplySetCountStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.SetToArray:
                ApplySetToArrayStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.SetUnionWith:
            case Opcode.SetIntersectWith:
                ApplySetSetOperationStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.LoadFieldOrdinal:
            case Opcode.LoadField:
                ApplyLoadFieldStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.StoreFieldOrdinal:
            case Opcode.StoreField:
                ApplyStoreFieldStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.PrintUsing:
                ApplyPrintUsingStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.JumpIfTrue:
            case Opcode.JumpIfFalse:
                ApplyConditionalJumpStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.JumpIfEqual:
            case Opcode.JumpIfNotEqual:
                ApplyEqualityBranchStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.JumpIfLess:
            case Opcode.JumpIfLessOrEqual:
            case Opcode.JumpIfGreater:
            case Opcode.JumpIfGreaterOrEqual:
                ApplyRelationalBranchStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.Call:
            case Opcode.CallByRef:
                ApplyRoutineCallStackTypeEffect(module, routine, instructionIndex, instruction, workingStack, routinesById);
                break;

            case Opcode.CallValue:
                ApplyFunctionValueCallStackTypeEffect(module, routine, instructionIndex, instruction, workingStack);
                break;

            case Opcode.CallBuiltin:
                ApplyBuiltinCallStackTypeEffect(module, routine, instructionIndex, instruction, workingStack, builtinsById);
                break;

            default:
                for (var index = 0; index < popCount; index++)
                {
                    _ = Pop();
                }

                for (var index = 0; index < pushCount; index++)
                {
                    Push(null);
                }
                break;
        }

        nextStack = workingStack.ToArray();
        return true;
    }

    private void EnqueueTypeStackSuccessor(
        BytecodeRoutine routine,
        int successor,
        TypeSymbol?[] stack,
        Dictionary<int, TypeSymbol?[]> incomingStacks,
        Queue<int> pending)
    {
        if (successor < 0 || successor >= routine.Instructions.Count)
        {
            return;
        }

        if (incomingStacks.TryGetValue(successor, out var existingStack))
        {
            incomingStacks[successor] = MergeStackTypes(existingStack, stack);
            return;
        }

        incomingStacks[successor] = stack.ToArray();
        pending.Enqueue(successor);
    }

    private static TypeSymbol?[] MergeStackTypes(TypeSymbol?[] left, TypeSymbol?[] right)
    {
        if (left.Length != right.Length)
        {
            return left;
        }

        var merged = new TypeSymbol?[left.Length];
        for (var index = 0; index < left.Length; index++)
        {
            merged[index] = left[index] is not null && left[index] == right[index]
                ? left[index]
                : null;
        }

        return merged;
    }

    private static TypeSymbol? GetRoutineLocalType(BytecodeRoutine routine, int slot)
    {
        return slot >= 0 && slot < routine.LocalVariables.Count
            ? routine.LocalVariables[slot].Type
            : null;
    }

    private static TypeSymbol? GetRoutineParameterType(BytecodeRoutine routine, int slot)
    {
        return slot >= 0 && slot < routine.ParameterVariables.Count
            ? routine.ParameterVariables[slot].Type
            : null;
    }

    private static TypeSymbol? GetRoutineCaptureType(BytecodeRoutine routine, int slot)
    {
        return slot >= 0 && slot < routine.CapturedVariables.Count
            ? routine.CapturedVariables[slot].Type
            : null;
    }

    private static TypeSymbol? GetConstantType(BytecodeConstant constant)
    {
        return constant.Kind switch
        {
            BytecodeConstantKind.Integer => TypeSymbol.Integer,
            BytecodeConstantKind.Long => TypeSymbol.Long,
            BytecodeConstantKind.Double => TypeSymbol.Double,
            BytecodeConstantKind.Decimal => TypeSymbol.Decimal,
            BytecodeConstantKind.String => TypeSymbol.String,
            BytecodeConstantKind.Boolean => TypeSymbol.Boolean,
            _ => null
        };
    }

    private static TypeSymbol? GetScalarType(int typeCode)
    {
        return (BytecodeScalarTypeCode)typeCode switch
        {
            BytecodeScalarTypeCode.Integer => TypeSymbol.Integer,
            BytecodeScalarTypeCode.Long => TypeSymbol.Long,
            BytecodeScalarTypeCode.Double => TypeSymbol.Double,
            BytecodeScalarTypeCode.Decimal => TypeSymbol.Decimal,
            BytecodeScalarTypeCode.String => TypeSymbol.String,
            BytecodeScalarTypeCode.Date => TypeSymbol.Date,
            BytecodeScalarTypeCode.Time => TypeSymbol.Time,
            BytecodeScalarTypeCode.DateTime => TypeSymbol.DateTime,
            BytecodeScalarTypeCode.UtcDateTime => TypeSymbol.UtcDateTime,
            _ => null
        };
    }

    private static TypeSymbol? PopStackType(List<TypeSymbol?> stack)
    {
        var value = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return value;
    }
}
