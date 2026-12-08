using Axiom.Bytecode;
using Axiom.Core;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    // Словарь создаётся пустым: объявление задаёт типы ключа и значения,
    // а записи добавляются операциями словаря.
    private void ExecuteCreateDictionary(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var typeName = ReadDebugName(instruction.GetOperand(0));
        var dictionaryType = ResolveDictionaryType(typeName, frame.Routine.Id, instructionIndex);
        frame.EvaluationStack.PushUnchecked(
            RuntimeValue.FromDictionary(dictionaryType, new RuntimeDictionaryValue(dictionaryType)));
    }

    private void ExecuteLoadDictionaryValue(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        if (!dictionary.TryGetValue(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType), out var value))
        {
            ReportRuntimeDiagnostic(
                DiagnosticCodes.MissingDictionaryKey,
                $"Словарь '{displayName}' не содержит ключ {DescribeDictionaryKey(keyValue.Materialize())}.",
                location);
            throw new RuntimeFailureException();
        }

        frame.EvaluationStack.Push(value);
    }

    private void ExecuteStoreDictionaryValue(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var value = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        dictionary.Set(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType), value);
    }

    private void ExecuteDictionaryAdd(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var value = PopValue(frame, instructionIndex);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        if (!dictionary.TryAdd(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType), value))
        {
            ReportRuntimeDiagnostic(
                DiagnosticCodes.DuplicateDictionaryKey,
                $"Словарь '{displayName}' уже содержит ключ {DescribeDictionaryKey(keyValue.Materialize())}. Для замены значения используйте присваивание {displayName}[ключ] = значение.",
                location);
            throw new RuntimeFailureException();
        }
    }

    private void ExecuteDictionaryExists(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        frame.EvaluationStack.PushUnchecked(RuntimeValue.FromBoolean(dictionary.ContainsKey(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType))));
    }

    private void ExecuteDictionaryRemove(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        frame.EvaluationStack.PushUnchecked(RuntimeValue.FromBoolean(dictionary.Remove(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType))));
    }

    private void ExecuteDictionaryKeys(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        frame.EvaluationStack.PushUnchecked(dictionary.CreateKeysArray());
    }

    private void ExecuteDictionaryCount(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);

        frame.EvaluationStack.PushUnchecked(RuntimeValue.FromInteger(dictionary.Count));
    }

    // TryGetValue записывает найденное значение в переменную результата и
    // оставляет на стеке BOOLEAN. При отсутствии ключа переменная получает
    // значение по умолчанию своего типа; отсутствующая запись не добавляется.
    // Вид источника повторяет BYREF: локальная, параметр, глобальная, захват.
    private void ExecuteDictionaryTryGetValue(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var sourceKind = instruction.GetOperand(1);
        var sourceSlot = instruction.GetOperand(2);
        var keyValue = PopPackedOperand(frame, instructionIndex);
        var dictionaryValue = PopValue(frame, instructionIndex);
        var displayName = ReadDebugName(instruction.GetOperand(0));
        var dictionary = GetDictionaryValue(dictionaryValue, displayName, location);
        var destination = CreateVariableSlot(frame, sourceKind, sourceSlot);

        if (dictionary.TryGetValue(RuntimeCollectionKey.Create(keyValue, dictionary.Type.KeyType), out var value))
        {
            destination.Store(value);
            frame.EvaluationStack.PushUnchecked(RuntimeValue.FromBoolean(true));
            return;
        }

        destination.Store(RuntimeValue.Default(dictionary.Type.ValueType));
        frame.EvaluationStack.PushUnchecked(RuntimeValue.FromBoolean(false));
    }

    private RuntimeDictionaryValue GetDictionaryValue(RuntimeValue value, string displayName, TextLocation location)
    {
        if (value.Type is not DictionaryTypeSymbol)
        {
            return ReportInvalidRuntimeState<RuntimeDictionaryValue>(
                $"Значение '{displayName}' не является словарём, а имеет тип {value.Type.Name}.",
                location);
        }

        return value.AsDictionary();
    }

    /// <summary>
    /// Текст ключа для сообщения об ошибке. Строки показываются в кавычках,
    /// чтобы пустой ключ и ключ из пробелов читались однозначно.
    /// </summary>
    private static string DescribeDictionaryKey(RuntimeValue keyValue)
    {
        ArgumentNullException.ThrowIfNull(keyValue);

        return keyValue.Type == TypeSymbol.String
            ? $"\"{keyValue.AsString()}\""
            : keyValue.ToDisplayString();
    }

    private DictionaryTypeSymbol ResolveDictionaryType(string typeName, int routineId, int instructionIndex)
    {
        if (_prepared.DictionaryTypesByName.TryGetValue(typeName, out var cachedType))
        {
            return cachedType;
        }

        return ReportInvalidRuntimeState<DictionaryTypeSymbol>(
            $"Не удалось разрешить тип словаря '{typeName}' для инструкции CreateDictionary.",
            ResolveLocation(routineId, instructionIndex));
    }
}
