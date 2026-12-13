namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateRoutine(
        BytecodeModule module,
        BytecodeRoutine routine,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        var diagnosticCountBeforeRoutine = _diagnostics.Count;

        ValidateRoutineMetadata(module, routine);

        if (_diagnostics.Count > diagnosticCountBeforeRoutine)
        {
            return;
        }

        for (var instructionIndex = 0; instructionIndex < routine.Instructions.Count; instructionIndex++)
        {
            var instruction = routine.Instructions[instructionIndex];

            switch (instruction.Opcode)
            {
                case Opcode.PushConst:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidatePushConstant(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.PushIntegerZero:
                case Opcode.PushIntegerOne:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.LoadFunction:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateRoutineReference(module, routine, instructionIndex, instruction, routinesById);
                    break;

                case Opcode.LoadBuiltinFunction:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateBuiltinReference(module, routine, instructionIndex, instruction, builtinsById);
                    break;

                case Opcode.LoadGlobal:
                case Opcode.StoreGlobal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateGlobalSlot(module, routine, instructionIndex, instruction, globalsBySlot);
                    break;

                case Opcode.AppendStringGlobal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateGlobalSlot(module, routine, instructionIndex, instruction, globalsBySlot);
                    break;

                case Opcode.LoadLocal:
                case Opcode.StoreLocal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.FreshLocal:
                case Opcode.ClearForEachItem:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.BindArrayElement:
                    ValidateBindArrayElementInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.GetArrayStructuralVersion:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.AppendStringLocal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.LoadArgument:
                case Opcode.StoreArgument:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateArgumentSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.AppendStringArgument:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateArgumentSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.LoadCapture:
                case Opcode.StoreCapture:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateCaptureSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.AppendStringCapture:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateCaptureSlot(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.Jump:
                case Opcode.JumpIfEqual:
                case Opcode.JumpIfNotEqual:
                case Opcode.JumpIfLess:
                case Opcode.JumpIfLessOrEqual:
                case Opcode.JumpIfGreater:
                case Opcode.JumpIfGreaterOrEqual:
                case Opcode.JumpIfTrue:
                case Opcode.JumpIfFalse:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateJumpTarget(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.JumpIfForDoneLocal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 4);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 0);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 1);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 2);
                    ValidateJumpTarget(module, routine, instructionIndex, instruction, operandIndex: 3);
                    break;

                case Opcode.Call:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateRoutineCall(module, routine, instructionIndex, instruction, routinesById);
                    break;

                case Opcode.CallByRef:
                    ValidateRoutineCall(module, routine, instructionIndex, instruction, routinesById);
                    break;

                case Opcode.CallValue:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateFunctionValueCall(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.CallBuiltin:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateBuiltinCall(module, routine, instructionIndex, instruction, builtinsById);
                    break;

                case Opcode.Convert:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateConversionInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.AddLongInteger:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.CreateRecord:
                case Opcode.ValidateTypeInvariant:
                    if (instruction.OperandCount != 1 && instruction.OperandCount != 2)
                    {
                        Report(
                            "BC4012",
                            $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ожидает 1 или 2 операнда, но получила {instruction.OperandCount}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }

                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя TYPE");
                    break;

                case Opcode.RedimArray:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 3);
                    ValidateRedimArrayInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.NewArray:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя массива");
                    ValidatePositiveCountOperand(module, routine, instructionIndex, instruction, operandIndex: 1, code: "BC4109", label: "число измерений");
                    break;

                case Opcode.LoadElement:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 3);
                    ValidateElementInstruction(module, routine, instructionIndex, instruction);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя массива");
                    break;

                case Opcode.StoreElement:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateElementInstruction(module, routine, instructionIndex, instruction);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя массива");
                    break;

                case Opcode.LoadFieldOrdinal:
                case Opcode.StoreFieldOrdinal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя поля");
                    break;

                case Opcode.LoadField:
                case Opcode.StoreField:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя поля");
                    break;

                case Opcode.CreateDictionary:
                case Opcode.LoadDictionaryValue:
                case Opcode.StoreDictionaryValue:
                case Opcode.DictionaryAdd:
                case Opcode.DictionaryExists:
                case Opcode.DictionaryRemove:
                case Opcode.DictionaryKeys:
                case Opcode.DictionaryCount:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя словаря");
                    break;

                case Opcode.DictionaryTryGetValue:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 3);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя словаря");
                    ValidateVariableSourceOperand(module, routine, instructionIndex, instruction, operandIndex: 1, role: "переменная результата");
                    break;

                case Opcode.CreateSet:
                case Opcode.SetAdd:
                case Opcode.SetContains:
                case Opcode.SetRemove:
                case Opcode.SetCount:
                case Opcode.SetToArray:
                case Opcode.SetUnionWith:
                case Opcode.SetIntersectWith:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 0, "имя множества");
                    break;

                case Opcode.PrintSeparator:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidatePrintSeparatorInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.PrintUsing:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidatePrintUsingInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.Input:
                    ValidateInputInstruction(module, routine, instructionIndex, instruction, globalsBySlot);
                    break;

                case Opcode.Sleep:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateSleepInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.ReseedRandom:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    if (instruction.OperandCount == 1 && instruction.GetOperand(0) is not 0 and not 1)
                    {
                        Report("BC4133", $"Инструкция ReseedRandom в процедуре '{routine.Name}' содержит неизвестный флаг наличия зерна {instruction.GetOperand(0)}.", module, routine.Id, instructionIndex);
                    }
                    break;

                case Opcode.Color:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    break;

                case Opcode.View:
                case Opcode.Window:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    break;

                case Opcode.ViewPrint:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    break;

                case Opcode.Palette:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidatePaletteInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.PCopy:
                case Opcode.Canvas:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.Smooth:
                    var smoothOperandCountValid = instruction.OperandCount == 1;
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    if (smoothOperandCountValid && instruction.GetOperand(0) is not 0 and not 1)
                    {
                        Report("BC4125", $"Инструкция Smooth в процедуре '{routine.Name}' ожидает значение 0 или 1.", module, routine.Id, instructionIndex);
                    }
                    break;

                case Opcode.BeginFrame:
                case Opcode.Present:
                case Opcode.Camera:
                case Opcode.ResetCamera:
                case Opcode.DrawLine:
                case Opcode.DrawCircle:
                case Opcode.DrawRect:
                case Opcode.FillCircle:
                case Opcode.FillRect:
                case Opcode.DrawText:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.Viewport:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    break;

                case Opcode.Cls:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    if (instruction.GetOperand(0) is not 0 and not 1)
                    {
                        Report(
                            "BC4132",
                            $"Инструкция Cls в процедуре '{routine.Name}' ожидает флаг цвета 0 или 1, получено {instruction.GetOperand(0)}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }

                    break;

                case Opcode.PSet:
                case Opcode.Get:
                case Opcode.Put:
                case Opcode.Line:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    break;

                case Opcode.Circle:
                case Opcode.Paint:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    break;
                case Opcode.Draw:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    if (instruction.GetOperand(0) != 1)
                    {
                        Report(
                            "BC4121",
                            $"Инструкция Draw в процедуре '{routine.Name}' должна потреблять ровно одно значение, получено {instruction.GetOperand(0)}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }
                    break;

                case Opcode.DrawImage:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    if (instruction.GetOperand(0) is not 0 and not 1)
                    {
                        Report(
                            "BC4130",
                            $"Инструкция DrawImage в процедуре '{routine.Name}' ожидает флаг масштабирования 0 или 1, получено {instruction.GetOperand(0)}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }
                    break;

                case Opcode.DrawSprite:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    if (instruction.GetOperand(0) is not 0 and not 1)
                    {
                        Report(
                            "BC4131",
                            $"Инструкция DrawSprite в процедуре '{routine.Name}' ожидает флаг масштабирования 0 или 1, получено {instruction.GetOperand(0)}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }
                    break;

                case Opcode.DrawTile:
                case Opcode.DrawTilemap:
                case Opcode.DrawTileLayer:
                case Opcode.SetMapTile:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.PeekData:
                case Opcode.AdvanceData:
                case Opcode.RestoreData:
                    var operandCount = instruction.Opcode == Opcode.PeekData ? 2 : 1;
                    ValidateOperandCount(module, routine, instructionIndex, instruction, operandCount);
                    if (instruction.OperandCount == operandCount && ((uint)instruction.GetOperand(0) >= (uint)module.DataTables.Count ||
                        (operandCount == 2 && !Enum.IsDefined((BytecodeDataType)instruction.GetOperand(1)))))
                        Report("BC4128", "Некорректный операнд DATA.", module, routine.Id, instructionIndex);
                    break;
                case Opcode.RegisterTimerHandler:
                case Opcode.UnregisterTimerHandler:
                case Opcode.PauseTimerHandler:
                case Opcode.ResumeTimerHandler:
                case Opcode.StatementBoundary:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.RegisterKeyHandler:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 1);
                    ValidateRegisterKeyHandlerInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.RegisterMouseHandler:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateRegisterMouseHandlerInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.UnregisterKeyHandler:
                case Opcode.PauseKeyHandler:
                case Opcode.ResumeKeyHandler:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.UnregisterMouseHandler:
                case Opcode.PauseMouseHandler:
                case Opcode.ResumeMouseHandler:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    ValidateMouseEventKind(module, routine, instructionIndex, instruction, operandIndex: 0);
                    break;

                case Opcode.PushErrorHandler:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 5))
                    {
                        break;
                    }

                    ValidateOptionalJumpTarget(module, routine, instructionIndex, instruction, operandIndex: 0);
                    ValidateOptionalJumpTarget(module, routine, instructionIndex, instruction, operandIndex: 1);
                    ValidateJumpTarget(module, routine, instructionIndex, instruction, operandIndex: 2);
                    ValidateErrorHandlerTarget(module, routine, instructionIndex, instruction, globalsBySlot);
                    break;

                case Opcode.RaiseError:
                    if (!ValidateOperandCount(module, routine, instructionIndex, instruction, 1))
                    {
                        break;
                    }

                    if (instruction.GetOperand(0) is not (0 or 1 or 2 or 3))
                    {
                        Report(
                            "BC4120",
                            $"Инструкция RaiseError в процедуре '{routine.Name}' содержит некорректный флаг сообщения {instruction.GetOperand(0)}.",
                            module,
                            routine.Id,
                            instructionIndex);
                    }
                    break;

                case Opcode.OpenFile:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, instruction.OperandCount == 3 ? 3 : 2);
                    ValidateOpenFileInstruction(module, routine, instructionIndex, instruction);
                    break;

                case Opcode.PopErrorHandler:
                case Opcode.EndFinally:
                case Opcode.Pop:
                case Opcode.Negate:
                case Opcode.Concat:
                case Opcode.Add:
                case Opcode.Subtract:
                case Opcode.Multiply:
                case Opcode.Power:
                case Opcode.Divide:
                case Opcode.IntegralDivide:
                case Opcode.Modulo:
                case Opcode.Not:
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
                case Opcode.ValidateForStep:
                case Opcode.Return:
                case Opcode.EraseArray:
                case Opcode.PrintValue:
                case Opcode.PrintLine:
                case Opcode.Locate:
                case Opcode.CloseFile:
                case Opcode.FormatInterpolatedPart:
                case Opcode.SnapshotValue:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.Screen:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 0);
                    break;

                case Opcode.AdvanceForLoopLocal:
                    ValidateOperandCount(module, routine, instructionIndex, instruction, 2);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 0);
                    ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 1);
                    break;

                default:
                    Report(
                        "BC4011",
                        $"Инструкция '{instruction.Opcode}' ещё не описана валидатором модуля.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
            }
        }

        if (_diagnostics.Count == diagnosticCountBeforeRoutine)
        {
            var diagnosticCountBeforeStack = _diagnostics.Count;
            ValidateRoutineStack(module, routine, routinesById, builtinsById);

            if (_diagnostics.Count == diagnosticCountBeforeStack)
            {
                ValidateRoutineStackTypes(module, routine, routinesById, globalsBySlot, builtinsById);
            }
        }
    }

    private bool ValidateOperandCount(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int expectedCount)
    {
        if (instruction.OperandCount != expectedCount)
        {
            Report(
                "BC4012",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ожидает {expectedCount} операнд(а), но получила {instruction.OperandCount}.",
                module,
                routine.Id,
                instructionIndex);
            return false;
        }

        return true;
    }

    private void ValidateOptionalJumpTarget(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex)
    {
        if (instruction.GetOperand(operandIndex) < 0)
        {
            return;
        }

        ValidateJumpTarget(module, routine, instructionIndex, instruction, operandIndex);
    }

    private void ValidateErrorHandlerTarget(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        var targetKind = instruction.GetOperand(3);
        var slot = instruction.GetOperand(4);
        if (targetKind == -1 && slot == -1)
        {
            return;
        }

        switch (targetKind)
        {
            case 0:
                ValidateGlobalSlot(module, routine, instructionIndex, instruction, globalsBySlot, operandIndex: 4);
                break;

            case 1:
                ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 4);
                break;

            case 2:
                ValidateArgumentSlot(module, routine, instructionIndex, instruction, operandIndex: 4);
                break;

            case 3:
                ValidateCaptureSlot(module, routine, instructionIndex, instruction, operandIndex: 4);
                break;

            default:
                Report(
                    "BC4121",
                    $"Инструкция PushErrorHandler в процедуре '{routine.Name}' содержит некорректный вид цели CATCH {targetKind}.",
                    module,
                    routine.Id,
                    instructionIndex);
                break;
        }
    }

    private void ValidateJumpTarget(BytecodeModule module, BytecodeRoutine routine, int instructionIndex, BytecodeInstruction instruction, int operandIndex = 0)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var target = instruction.GetOperand(operandIndex);
        if (target < 0)
        {
            Report(
                "BC4082",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отрицательную цель перехода {target}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (target >= routine.Instructions.Count)
        {
            Report(
                "BC4017",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующую цель перехода {target}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }
}
