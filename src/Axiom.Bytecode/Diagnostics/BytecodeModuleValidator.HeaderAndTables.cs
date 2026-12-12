using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateHeader(BytecodeModule module)
    {
        if (string.IsNullOrWhiteSpace(module.Header.LanguageVersion))
        {
            Report(
                "BC4100",
                "Заголовок модуля содержит пустую версию языка.",
                module);
        }

        if (module.Header.FormatVersion != BytecodeFormatVersion.V1)
        {
            Report(
                "BC4068",
                $"Заголовок модуля содержит неподдерживаемую версию формата '{module.Header.FormatVersion}'.",
                module);
        }

        if (!string.Equals(module.Header.CompatibilityToken, SupportedCompatibilityToken, StringComparison.Ordinal))
        {
            Report(
                "BC4069",
                $"Заголовок модуля содержит несовместимый токен '{module.Header.CompatibilityToken}'.",
                module);
        }
    }

    private void ValidateModuleFlags(BytecodeModule module)
    {
        var unknownFlags = module.Header.Flags & ~KnownModuleFlags;
        if (unknownFlags != BytecodeModuleFlags.None)
        {
            Report(
                "BC4070",
                $"Заголовок модуля содержит неизвестные флаги формата {(int)unknownFlags}.",
                module);
        }

        var hasDebugInfoFlag = module.Header.Flags.HasFlag(BytecodeModuleFlags.HasDebugInfo);
        var hasDebugInfo = module.DebugInfo is not null;
        if (hasDebugInfoFlag != hasDebugInfo)
        {
            Report(
                "BC4071",
                $"Флаг HasDebugInfo равен {hasDebugInfoFlag}, но наличие отладочных данных равно {hasDebugInfo}.",
                module);
        }

        var usesBuiltinTableFlag = module.Header.Flags.HasFlag(BytecodeModuleFlags.UsesBuiltinTable);
        var hasBuiltinTable = module.Builtins.Count > 0;
        if (usesBuiltinTableFlag != hasBuiltinTable)
        {
            Report(
                "BC4072",
                $"Флаг UsesBuiltinTable равен {usesBuiltinTableFlag}, но наличие таблицы built-in равно {hasBuiltinTable}.",
                module);
        }
    }

    private void ValidateEntryPoint(BytecodeModule module, IReadOnlyDictionary<int, BytecodeRoutine> routinesById)
    {
        if (module.EntryPointRoutineId < 0)
        {
            Report(
                "BC4093",
                $"Точка входа содержит отрицательный routine-id {module.EntryPointRoutineId}.",
                module);
            return;
        }

        if (!routinesById.TryGetValue(module.EntryPointRoutineId, out var entryPoint))
        {
            Report(
                "BC4001",
                $"Точка входа с routine-id {module.EntryPointRoutineId} отсутствует в таблице процедур.",
                module,
                routineId: module.EntryPointRoutineId);
            return;
        }

        var markedEntryPoints = module.Routines.Where(static routine => routine.IsEntryPoint).ToArray();
        if (markedEntryPoints.Length == 0)
        {
            Report(
                "BC4073",
                "Таблица процедур не содержит процедуры, помеченной как точка входа.",
                module,
                entryPoint.Id);
        }
        else
        {
            if (markedEntryPoints.Length > 1)
            {
                Report(
                    "BC4074",
                    $"Таблица процедур содержит несколько точек входа: {markedEntryPoints.Length}.",
                    module,
                    entryPoint.Id);
            }

            if (!markedEntryPoints.Contains(entryPoint))
            {
                Report(
                    "BC4075",
                    $"Выбранная точка входа '{entryPoint.Name}' не помечена как точка входа.",
                    module,
                    entryPoint.Id);
            }
        }

        if (entryPoint.ParameterCount != 0)
        {
            Report(
                "BC4076",
                $"Точка входа '{entryPoint.Name}' объявляет {entryPoint.ParameterCount} параметр(а/ов), но VM запускает модуль без аргументов.",
                module,
                entryPoint.Id);
        }

        if (entryPoint.ResultType != TypeSymbol.Void)
        {
            Report(
                "BC4077",
                $"Точка входа '{entryPoint.Name}' имеет тип результата '{entryPoint.ResultType}', но корневая процедура модуля должна быть процедурой без результата.",
                module,
                entryPoint.Id);
        }
    }

    private void ValidateConstantPool(BytecodeModule module)
    {
        for (var index = 0; index < module.ConstantPool.Count; index++)
        {
            var constant = module.ConstantPool[index];
            if (constant is null)
            {
                Report(
                    "BC4101",
                    $"Пул констант содержит пустую запись с индексом {index}.",
                    module);
                continue;
            }

            if (!Enum.IsDefined(typeof(BytecodeConstantKind), constant.Kind))
            {
                Report(
                    "BC4102",
                    $"Пул констант содержит неизвестный вид константы '{constant.Kind}' с индексом {index}.",
                    module);
                continue;
            }

            if (!IsConstantValueShapeValid(constant))
            {
                var actualType = constant.Value?.GetType().Name ?? "<null>";
                Report(
                    "BC4103",
                    $"Пул констант содержит значение типа '{actualType}', несовместимое с видом константы '{constant.Kind}', с индексом {index}.",
                    module);
            }
        }
    }

    private static bool IsConstantValueShapeValid(BytecodeConstant constant)
    {
        return constant.Kind switch
        {
            BytecodeConstantKind.Integer => constant.Value is int,
            BytecodeConstantKind.Long => constant.Value is long,
            BytecodeConstantKind.Double => constant.Value is double,
            BytecodeConstantKind.Decimal => constant.Value is decimal,
            BytecodeConstantKind.String => constant.Value is string,
            BytecodeConstantKind.Boolean => constant.Value is bool,
            BytecodeConstantKind.RoutineName => constant.Value is string,
            BytecodeConstantKind.BuiltinName => constant.Value is string,
            BytecodeConstantKind.Null => constant.Value is null,
            _ => false
        };
    }

    private Dictionary<int, BytecodeRoutine> ValidateRoutineTable(BytecodeModule module)
    {
        var routinesById = new Dictionary<int, BytecodeRoutine>();

        foreach (var routine in module.Routines)
        {
            if (!routinesById.TryAdd(routine.Id, routine))
            {
                Report(
                    "BC4002",
                    $"Повторяющийся routine-id {routine.Id} в таблице процедур.",
                    module,
                    routine.Id);
            }
        }

        return routinesById;
    }

    private Dictionary<int, BytecodeGlobal> ValidateGlobalTable(BytecodeModule module)
    {
        var globalsBySlot = new Dictionary<int, BytecodeGlobal>();

        foreach (var global in module.Globals)
        {
            ValidateGlobalMetadata(module, global);

            if (!globalsBySlot.TryAdd(global.Slot, global))
            {
                Report(
                    "BC4003",
                    $"Повторяющийся слот глобальной переменной {global.Slot}.",
                    module);
            }
        }

        return globalsBySlot;
    }

    private void ValidateGlobalMetadata(BytecodeModule module, BytecodeGlobal global)
    {
        if (global.Slot < 0)
        {
            Report(
                "BC4097",
                $"Глобальная переменная '{global.Name}' содержит отрицательный слот {global.Slot}.",
                module);
            return;
        }

        if (!Enum.IsDefined(typeof(GlobalInitializationStrategy), global.InitializationStrategy))
        {
            Report(
                "BC4078",
                $"Глобальная переменная '{global.Name}' содержит неизвестную стратегию инициализации {global.InitializationStrategy}.",
                module);
        }

        if (global.Type == TypeSymbol.Void)
        {
            Report(
                "BC4079",
                $"Глобальная переменная '{global.Name}' имеет недопустимый тип VOID.",
                module);
        }

        if (global.FixedStringLength is { } fixedStringLength
            && (global.Type != TypeSymbol.String || fixedStringLength <= 0))
        {
            Report(
                "BC4080",
                $"Глобальная переменная '{global.Name}' содержит некорректную fixed-string длину {fixedStringLength}.",
                module);
        }
    }

    private Dictionary<int, BuiltinBinding> ValidateBuiltinTable(BytecodeModule module)
    {
        var builtinsById = new Dictionary<int, BuiltinBinding>();

        foreach (var builtin in module.Builtins)
        {
            ValidateBuiltinMetadata(module, builtin);

            if (!builtinsById.TryAdd(builtin.Id, builtin))
            {
                Report(
                    "BC4004",
                    $"Повторяющийся built-in id {builtin.Id} в таблице built-in.",
                    module);
            }
        }

        return builtinsById;
    }

    private void ValidateBuiltinMetadata(BytecodeModule module, BuiltinBinding builtin)
    {
        var hasInvalidShape = false;

        if (builtin.Id < 0)
        {
            Report(
                "BC4098",
                $"Таблица built-in содержит запись '{builtin.Name}' с отрицательным id {builtin.Id}.",
                module);
            hasInvalidShape = true;
        }

        if (builtin.ParameterCount < 0)
        {
            Report(
                "BC4099",
                $"Запись built-in '{builtin.Name}' содержит отрицательное число параметров {builtin.ParameterCount}.",
                module);
            hasInvalidShape = true;
        }

        if (hasInvalidShape)
        {
            return;
        }

        if (!Enum.IsDefined(typeof(BuiltinFunctionId), builtin.CanonicalId))
        {
            Report(
                "BC4062",
                $"Таблица built-in содержит неизвестный канонический идентификатор {builtin.CanonicalId}.",
                module);
        }

        if (builtin.Function is null)
        {
            return;
        }

        var function = builtin.Function;
        if (!function.IsBuiltIn)
        {
            Report(
                "BC4063",
                $"Запись built-in '{builtin.Name}' ссылается на пользовательский символ функции '{function.Name}'.",
                module);
            return;
        }

        if (function.BuiltinId != builtin.CanonicalId)
        {
            Report(
                "BC4064",
                $"Запись built-in '{builtin.Name}' имеет идентификатор {builtin.CanonicalId}, но символ функции '{function.Name}' указывает на {function.BuiltinId?.ToString() ?? "<none>"}.",
                module);
        }

        if (!string.Equals(function.Name, builtin.Name, StringComparison.OrdinalIgnoreCase))
        {
            Report(
                "BC4065",
                $"Запись built-in '{builtin.Name}' ссылается на символ функции с другим именем '{function.Name}'.",
                module);
        }

        if (function.Parameters.Count != builtin.ParameterCount)
        {
            Report(
                "BC4066",
                $"Запись built-in '{builtin.Name}' объявляет {builtin.ParameterCount} параметр(а/ов), но символ функции содержит {function.Parameters.Count}.",
                module);
        }

        var functionReturnsValue = function.ReturnType != TypeSymbol.Void;
        if (functionReturnsValue != builtin.ReturnsValue)
        {
            Report(
                "BC4067",
                $"Запись built-in '{builtin.Name}' имеет признак возвращаемого значения {builtin.ReturnsValue}, но символ функции требует {functionReturnsValue}.",
                module);
        }
    }

    private void ValidateDebugInfo(BytecodeModule module, IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        if (module.DebugInfo is null)
        {
            return;
        }

        foreach (var map in module.DebugInfo.InstructionMap)
        {
            if (map.RoutineId < 0)
            {
                Report(
                    "BC4088",
                    $"Отладочная карта содержит отрицательный идентификатор процедуры {map.RoutineId}.",
                    module,
                    map.RoutineId);
                continue;
            }

            if (!routinesById.TryGetValue(map.RoutineId, out var routine))
            {
                Report(
                    "BC4005",
                    $"Отладочная карта ссылается на неизвестную процедуру {map.RoutineId}.",
                    module,
                    map.RoutineId);
                continue;
            }

            if (map.InstructionIndex < 0)
            {
                Report(
                    "BC4089",
                    $"Отладочная карта процедуры '{routine.Name}' содержит отрицательный индекс инструкции {map.InstructionIndex}.",
                    module,
                    routine.Id);
                continue;
            }

            if (map.InstructionIndex >= routine.Instructions.Count)
            {
                Report(
                    "BC4006",
                    $"Отладочная карта ссылается на несуществующую инструкцию {map.InstructionIndex} процедуры '{routine.Name}'.",
                    module,
                    routine.Id);
            }
        }

        foreach (var routineDebug in module.DebugInfo.Routines)
        {
            if (routineDebug.RoutineId < 0)
            {
                Report(
                    "BC4090",
                    $"Отладочная информация имён содержит отрицательный идентификатор процедуры {routineDebug.RoutineId}.",
                    module,
                    routineDebug.RoutineId);
                continue;
            }

            if (!routinesById.TryGetValue(routineDebug.RoutineId, out var routine))
            {
                Report(
                    "BC4007",
                    $"Отладочная информация имён ссылается на неизвестную процедуру {routineDebug.RoutineId}.",
                    module,
                    routineDebug.RoutineId);
                continue;
            }

            if (routineDebug.LexicalScopes is { } scopes)
                ValidateLexicalScopes(module, routine, scopes, routinesById, globalsBySlot);

            foreach (var parameterSlot in routineDebug.ParameterNames.Keys)
            {
                if (parameterSlot < 0 || parameterSlot >= routine.ParameterCount)
                {
                    Report(
                        "BC4008",
                        $"Отладочная информация параметров процедуры '{routine.Name}' содержит невалидный слот {parameterSlot}.",
                        module,
                        routine.Id);
                }
            }

            foreach (var localSlot in routineDebug.LocalNames.Keys)
            {
                if (localSlot < 0 || localSlot >= routine.LocalSlotCount)
                {
                    Report(
                        "BC4009",
                        $"Отладочная информация локальных переменных процедуры '{routine.Name}' содержит невалидный слот {localSlot}.",
                        module,
                        routine.Id);
                }
            }

            foreach (var blockRange in routineDebug.BlockRanges)
            {
                if (blockRange.StartInstructionIndex < 0)
                {
                    Report(
                        "BC4091",
                        $"Отладочный диапазон блока '{blockRange.Name}' процедуры '{routine.Name}' содержит отрицательное начало {blockRange.StartInstructionIndex}.",
                        module,
                        routine.Id);
                    continue;
                }

                if (blockRange.EndInstructionIndexExclusive < blockRange.StartInstructionIndex)
                {
                    Report(
                        "BC4092",
                        $"Отладочный диапазон блока '{blockRange.Name}' процедуры '{routine.Name}' завершается раньше начала: {blockRange.StartInstructionIndex}..{blockRange.EndInstructionIndexExclusive}.",
                        module,
                        routine.Id);
                    continue;
                }

                if (blockRange.EndInstructionIndexExclusive > routine.Instructions.Count)
                {
                    Report(
                        "BC4010",
                        $"Отладочный диапазон блока '{blockRange.Name}' процедуры '{routine.Name}' выходит за пределы инструкции.",
                        module,
                        routine.Id);
                }
            }
        }
    }

    private void ValidateRoutineMetadata(BytecodeModule module, BytecodeRoutine routine)
    {
        var hasInvalidShape = false;

        if (routine.Id < 0)
        {
            Report(
                "BC4094",
                $"Процедура '{routine.Name}' содержит отрицательный routine-id {routine.Id}.",
                module,
                routine.Id);
            hasInvalidShape = true;
        }

        if (routine.ParameterCount < 0)
        {
            Report(
                "BC4095",
                $"Процедура '{routine.Name}' содержит отрицательное число параметров {routine.ParameterCount}.",
                module,
                routine.Id);
            hasInvalidShape = true;
        }

        if (routine.LocalSlotCount < 0)
        {
            Report(
                "BC4096",
                $"Процедура '{routine.Name}' содержит отрицательное число локальных слотов {routine.LocalSlotCount}.",
                module,
                routine.Id);
            hasInvalidShape = true;
        }

        if (hasInvalidShape)
        {
            return;
        }

        if (routine.ParameterVariables.Count != routine.ParameterCount)
        {
            Report(
                "BC4056",
                $"Процедура '{routine.Name}' объявляет {routine.ParameterCount} параметр(а/ов), но таблица параметров содержит {routine.ParameterVariables.Count} записей.",
                module,
                routine.Id);
        }

        if (routine.LocalVariables.Count != routine.LocalSlotCount)
        {
            Report(
                "BC4057",
                $"Процедура '{routine.Name}' объявляет {routine.LocalSlotCount} локальный слот(а/ов), но таблица локальных переменных содержит {routine.LocalVariables.Count} записей.",
                module,
                routine.Id);
        }

        var seenVariables = new HashSet<VariableSymbol>();

        for (var index = 0; index < routine.ParameterVariables.Count; index++)
        {
            var variable = routine.ParameterVariables[index];
            if (variable is not ParameterSymbol parameter || parameter.Ordinal != index)
            {
                Report(
                    "BC4058",
                    $"Процедура '{routine.Name}' содержит некорректную запись параметра в слоте {index}.",
                    module,
                    routine.Id);
                continue;
            }

            ValidateUniqueRoutineVariable(module, routine, seenVariables, variable, "параметров", index);
        }

        for (var index = 0; index < routine.LocalVariables.Count; index++)
        {
            var variable = routine.LocalVariables[index];
            // Слитая раскладка слотов (localsplus): первые N записей таблицы
            // локальных слотов — параметры в порядке объявлений (уже проверены
            // выше), остальные — локальные переменные без признака глобальной.
            if (index < routine.ParameterVariables.Count)
            {
                if (variable is not ParameterSymbol parameter || parameter.Ordinal != index)
                {
                    Report(
                        "BC4059",
                        $"Процедура '{routine.Name}' содержит некорректную запись параметра в локальном слоте {index}.",
                        module,
                        routine.Id);
                }

                continue;
            }

            if (variable is null || variable.IsGlobal || variable is ParameterSymbol)
            {
                Report(
                    "BC4059",
                    $"Процедура '{routine.Name}' содержит некорректную запись локальной переменной в слоте {index}.",
                    module,
                    routine.Id);
                continue;
            }

            ValidateUniqueRoutineVariable(module, routine, seenVariables, variable, "локальных переменных", index);
        }

        for (var index = 0; index < routine.CapturedVariables.Count; index++)
        {
            var variable = routine.CapturedVariables[index];
            if (variable is null || variable.IsGlobal)
            {
                Report(
                    "BC4060",
                    $"Процедура '{routine.Name}' содержит некорректную запись захваченной переменной в слоте {index}.",
                    module,
                    routine.Id);
                continue;
            }

            ValidateUniqueRoutineVariable(module, routine, seenVariables, variable, "захваченных переменных", index);
        }
    }

    private void ValidateUniqueRoutineVariable(
        BytecodeModule module,
        BytecodeRoutine routine,
        ISet<VariableSymbol> seenVariables,
        VariableSymbol variable,
        string tableName,
        int slot)
    {
        if (!seenVariables.Add(variable))
        {
            Report(
                "BC4061",
                $"Процедура '{routine.Name}' содержит повторяющуюся переменную '{variable.Name}' в таблице {tableName}, слот {slot}.",
                module,
                routine.Id);
        }
    }
}
