using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ApplyCanvasStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var heightType = PopStackType(workingStack);
        var widthType = PopStackType(workingStack);
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, widthType, "ширина CANVAS");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, heightType, "высота CANVAS");
    }

    private void ApplyCameraStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X CAMERA");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y CAMERA");
    }

    private void ApplyViewportStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueCount = instruction.GetOperand(0);
        if (valueCount != 0 && valueCount != 4)
        {
            Report(
                "BC4124",
                $"Инструкция Viewport в процедуре '{routine.Name}' ожидает 0 или 4 значений, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (valueCount == 4)
        {
            var bottomType = PopStackType(workingStack);
            var rightType = PopStackType(workingStack);
            var topType = PopStackType(workingStack);
            var leftType = PopStackType(workingStack);
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, leftType, "левая граница VIEWPORT");
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, topType, "верхняя граница VIEWPORT");
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, rightType, "правая граница VIEWPORT");
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, bottomType, "нижняя граница VIEWPORT");
        }

    }

    private void ApplyDrawRectStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var colorType = PopStackType(workingStack);
        var heightType = PopStackType(workingStack);
        var widthType = PopStackType(workingStack);
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, widthType, "ширина");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, heightType, "высота");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет");
    }

    private void ApplyDrawLineStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var colorType = PopStackType(workingStack);
        var y2Type = PopStackType(workingStack);
        var x2Type = PopStackType(workingStack);
        var y1Type = PopStackType(workingStack);
        var x1Type = PopStackType(workingStack);
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, x1Type, "координата X1");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, y1Type, "координата Y1");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, x2Type, "координата X2");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, y2Type, "координата Y2");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет");
    }

    private void ApplyDrawCircleStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var colorType = PopStackType(workingStack);
        var radiusType = PopStackType(workingStack);
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, radiusType, "радиус");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет");
    }

    private void ApplyDrawTextStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var colorType = PopStackType(workingStack);
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var textType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, textType, TypeSymbol.String, "текст");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет");
    }

    private void ApplyDrawImageStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var hasScale = instruction.GetOperand(0) != 0;
        if (hasScale)
        {
            var heightType = PopStackType(workingStack);
            var widthType = PopStackType(workingStack);
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, widthType, "ширина DRAWIMAGE");
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, heightType, "высота DRAWIMAGE");
        }

        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var imageType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, imageType, TypeSymbol.Image, "изображение DRAWIMAGE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X DRAWIMAGE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y DRAWIMAGE");
    }

    private void ApplyDrawSpriteStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var hasScale = instruction.GetOperand(0) != 0;
        if (hasScale)
        {
            var heightType = PopStackType(workingStack);
            var widthType = PopStackType(workingStack);
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, widthType, "ширина DRAWSPRITE");
            ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, heightType, "высота DRAWSPRITE");
        }

        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var frameType = PopStackType(workingStack);
        var spriteType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, spriteType, TypeSymbol.Sprite, "спрайт DRAWSPRITE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, frameType, "номер кадра DRAWSPRITE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X DRAWSPRITE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y DRAWSPRITE");
    }

    private void ApplyDrawTileStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var tileIndexType = PopStackType(workingStack);
        var tilesetType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, tilesetType, TypeSymbol.Tileset, "тайлсет DRAWTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, tileIndexType, "номер тайла DRAWTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X DRAWTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y DRAWTILE");
    }

    private void ApplyDrawTilemapStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var tilemapType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, tilemapType, TypeSymbol.Tilemap, "тайловая карта DRAWTILEMAP");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X DRAWTILEMAP");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y DRAWTILEMAP");
    }

    private void ApplyDrawTileLayerStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        var layerIndexType = PopStackType(workingStack);
        var tilemapType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, tilemapType, TypeSymbol.Tilemap, "тайловая карта DRAWTILELAYER");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, layerIndexType, "номер слоя DRAWTILELAYER");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, xType, "координата X DRAWTILELAYER");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, yType, "координата Y DRAWTILELAYER");
    }

    private void ApplySetMapTileStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flagsType = PopStackType(workingStack);
        var tileIndexType = PopStackType(workingStack);
        var tilesetIndexType = PopStackType(workingStack);
        var rowType = PopStackType(workingStack);
        var columnType = PopStackType(workingStack);
        var layerIndexType = PopStackType(workingStack);
        var tilemapType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, tilemapType, TypeSymbol.Tilemap, "тайловая карта SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, layerIndexType, "номер слоя SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, columnType, "столбец SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, rowType, "строка SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, tilesetIndexType, "номер тайлсета SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, tileIndexType, "номер тайла SETMAPTILE");
        ValidateExpectedIntegralStackType(module, routine, instructionIndex, instruction.Opcode, flagsType, "флаги SETMAPTILE");
    }

    private void ApplyScreenStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueCountType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, valueCountType, TypeSymbol.Integer, "число аргументов SCREEN");
        var visualPageType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, visualPageType, TypeSymbol.Integer, "видимая страница SCREEN");
        var activePageType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, activePageType, TypeSymbol.Integer, "активная страница SCREEN");
        var modeType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, modeType, TypeSymbol.Integer, "режим SCREEN");
    }

    private void ApplyPCopyStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var destinationPageType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, destinationPageType, TypeSymbol.Integer, "страница назначения PCOPY");
        var sourcePageType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, sourcePageType, TypeSymbol.Integer, "исходная страница PCOPY");
    }

    private void ApplyViewStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        var hasCoordinates = (flags & 2) != 0;
        var hasFillColor = (flags & 4) != 0;
        var hasBorderColor = (flags & 8) != 0;
        var expectedValueCount = hasCoordinates
            ? 4 + (hasFillColor ? 1 : 0) + (hasBorderColor ? 1 : 0)
            : 0;
        if (valueCount != expectedValueCount)
        {
            Report(
                "BC4124",
                $"Инструкция View в процедуре '{routine.Name}' ожидает {expectedValueCount} значений, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (hasBorderColor)
        {
            var borderType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, borderType, TypeSymbol.Integer, "цвет рамки VIEW");
        }

        if (hasFillColor)
        {
            var fillType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, fillType, TypeSymbol.Integer, "цвет заливки VIEW");
        }

        if (hasCoordinates)
        {
            var bottomType = PopStackType(workingStack);
            var rightType = PopStackType(workingStack);
            var topType = PopStackType(workingStack);
            var leftType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, leftType, TypeSymbol.Long, "левая координата VIEW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, topType, TypeSymbol.Long, "верхняя координата VIEW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, rightType, TypeSymbol.Long, "правая координата VIEW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, bottomType, TypeSymbol.Long, "нижняя координата VIEW");
        }
    }

    private void ApplyViewPrintStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueCount = instruction.GetOperand(0);
        if (valueCount != 0 && valueCount != 2)
        {
            Report(
                "BC4126",
                $"Инструкция ViewPrint в процедуре '{routine.Name}' ожидает 0 или 2 значения, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (valueCount == 2)
        {
            var bottomType = PopStackType(workingStack);
            var topType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, topType, TypeSymbol.Integer, "верхняя строка VIEW PRINT");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, bottomType, TypeSymbol.Integer, "нижняя строка VIEW PRINT");
        }
    }

    private void ApplyWindowStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        var hasCoordinates = (flags & 2) != 0;
        var expectedValueCount = hasCoordinates ? 4 : 0;
        if (valueCount != expectedValueCount)
        {
            Report(
                "BC4125",
                $"Инструкция Window в процедуре '{routine.Name}' ожидает {expectedValueCount} значений, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (hasCoordinates)
        {
            var bottomType = PopStackType(workingStack);
            var rightType = PopStackType(workingStack);
            var topType = PopStackType(workingStack);
            var leftType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, leftType, TypeSymbol.Double, "левая координата WINDOW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, topType, TypeSymbol.Double, "верхняя координата WINDOW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, rightType, TypeSymbol.Double, "правая координата WINDOW");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, bottomType, TypeSymbol.Double, "нижняя координата WINDOW");
        }
    }

    private void ApplyClsStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        if (instruction.GetOperand(0) == 1)
        {
            var colorType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет CLS");
        }
    }

    private void ApplyColorStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        if (instruction.GetOperand(1) == 2)
        {
            var backgroundType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, backgroundType, TypeSymbol.Integer, "цвет фона");
        }

        var foregroundType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, foregroundType, TypeSymbol.Integer, "цвет текста");
    }

    private void ApplyLocateStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var columnType = PopStackType(workingStack);
        var rowType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, rowType, TypeSymbol.Integer, "строка LOCATE");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, columnType, TypeSymbol.Integer, "столбец LOCATE");
    }

    private void ApplyPaletteStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueCount = instruction.GetOperand(0);
        if (valueCount == 2)
        {
            var colorType = PopStackType(workingStack);
            var indexType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, indexType, TypeSymbol.Integer, "индекс палитры");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет палитры");
        }
        else if (valueCount == 1)
        {
            var valuesType = PopStackType(workingStack);
            ValidateArrayStackType(module, routine, instructionIndex, instruction.Opcode, valuesType, "массив PALETTE USING");
        }
    }

    private void ApplyPSetStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        if (instruction.GetOperand(1) == 3)
        {
            var colorType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет пикселя");
        }

        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, xType, TypeSymbol.Long, "координата X");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, yType, TypeSymbol.Long, "координата Y");
    }

    private void ApplyGetStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        if (valueCount != 5)
        {
            Report(
                "BC4126",
                $"Инструкция Get в процедуре '{routine.Name}' ожидает 5 значений, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if ((flags & ~3) != 0)
        {
            Report(
                "BC4127",
                $"Инструкция Get в процедуре '{routine.Name}' содержит неизвестные флаги {flags}.",
                module,
                routine.Id,
                instructionIndex);
        }

        var bufferType = PopStackType(workingStack);
        var y2Type = PopStackType(workingStack);
        var x2Type = PopStackType(workingStack);
        var y1Type = PopStackType(workingStack);
        var x1Type = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, x1Type, TypeSymbol.Long, "координата X1");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, y1Type, TypeSymbol.Long, "координата Y1");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, x2Type, TypeSymbol.Long, "координата X2");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, y2Type, TypeSymbol.Long, "координата Y2");
        ValidateRankTwoNumericArrayStackType(module, routine, instructionIndex, instruction.Opcode, bufferType, "буфер GET");
    }

    private void ApplyPutStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        if (valueCount != 3)
        {
            Report(
                "BC4128",
                $"Инструкция Put в процедуре '{routine.Name}' ожидает 3 значения, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
        }

        var action = flags >> 1;
        if ((flags & 1) != flags && action is < 0 or > 4)
        {
            Report(
                "BC4129",
                $"Инструкция Put в процедуре '{routine.Name}' содержит неизвестные флаги {flags}.",
                module,
                routine.Id,
                instructionIndex);
        }

        var bufferType = PopStackType(workingStack);
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, xType, TypeSymbol.Long, "координата X");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, yType, TypeSymbol.Long, "координата Y");
        ValidateRankTwoNumericArrayStackType(module, routine, instructionIndex, instruction.Opcode, bufferType, "буфер PUT");
    }

    private void ApplyLineStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var count = instruction.GetOperand(1);
        var hasExplicitStartPoint = (flags & 4) != 0;
        var hasColor = hasExplicitStartPoint ? count == 5 : count == 3;

        if (hasColor)
        {
            var colorType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет линии");
        }

        var y2Type = PopStackType(workingStack);
        var x2Type = PopStackType(workingStack);
        if (hasExplicitStartPoint)
        {
            var y1Type = PopStackType(workingStack);
            var x1Type = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, x1Type, TypeSymbol.Long, "координата X1");
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, y1Type, TypeSymbol.Long, "координата Y1");
        }

        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, x2Type, TypeSymbol.Long, "координата X2");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, y2Type, TypeSymbol.Long, "координата Y2");
    }

    private void ApplyCircleStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        var expectedValueCount = 3
            + ((flags & 16) != 0 ? 1 : 0)
            + ((flags & 2) != 0 ? 1 : 0)
            + ((flags & 4) != 0 ? 1 : 0)
            + ((flags & 8) != 0 ? 1 : 0);
        if (valueCount != expectedValueCount)
        {
            Report(
                "BC4122",
                $"Инструкция 'Circle' в процедуре '{routine.Name}' содержит несовместимые флаги {flags} и число значений {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if ((flags & 8) != 0)
        {
            var aspectType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, aspectType, TypeSymbol.Double, "aspect");
        }

        if ((flags & 4) != 0)
        {
            var endType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, endType, TypeSymbol.Double, "конечный угол");
        }

        if ((flags & 2) != 0)
        {
            var startType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, startType, TypeSymbol.Double, "начальный угол");
        }

        if ((flags & 16) != 0)
        {
            var colorType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, colorType, TypeSymbol.Integer, "цвет окружности");
        }

        var radiusType = PopStackType(workingStack);
        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, xType, TypeSymbol.Long, "координата X");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, yType, TypeSymbol.Long, "координата Y");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, radiusType, TypeSymbol.Double, "радиус");
    }

    private void ApplyPaintStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var flags = instruction.GetOperand(0);
        var valueCount = instruction.GetOperand(1);
        var hasFillColor = (flags & 2) != 0;
        var hasBorderColor = (flags & 4) != 0;
        var hasBackground = (flags & 8) != 0;
        var expectedValueCount = 2
            + (hasFillColor ? 1 : 0)
            + (hasBorderColor ? 1 : 0)
            + (hasBackground ? 1 : 0);
        if (valueCount != expectedValueCount)
        {
            Report(
                "BC4123",
                $"Инструкция {instruction.Opcode} ожидает {expectedValueCount} значений на стеке, но содержит {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (hasBackground)
        {
            var backgroundType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, backgroundType, TypeSymbol.String, "фоновый шаблон");
        }

        if (hasBorderColor)
        {
            var borderType = PopStackType(workingStack);
            ValidateNumericStackType(module, routine, instructionIndex, instruction.Opcode, borderType, "цвет границы");
        }

        if (hasFillColor)
        {
            var fillType = PopStackType(workingStack);
            ValidatePaintFillStackType(module, routine, instructionIndex, instruction.Opcode, fillType);
            if (hasBackground && fillType is not null && fillType != TypeSymbol.String)
            {
                Report(
                    "BC4128",
                    $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' использует аргумент 'фон' без строковой формы аргумента 'краска'.",
                    module,
                    routine.Id,
                    instructionIndex);
            }
        }
        else if (hasBackground)
        {
            Report(
                "BC4129",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' использует аргумент 'фон' без аргумента 'краска'.",
                module,
                routine.Id,
                instructionIndex);
        }

        var yType = PopStackType(workingStack);
        var xType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, xType, TypeSymbol.Long, "координата X");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, yType, TypeSymbol.Long, "координата Y");
    }

    private void ApplyDrawStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var commandType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, commandType, TypeSymbol.String, "команды DRAW");
    }
}
