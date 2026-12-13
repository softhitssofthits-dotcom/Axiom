using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    private BoundStatement BindPrintStatement(PrintStatementSyntax statement)
    {
        var items = new List<BoundPrintItem>(statement.Items.Count);

        foreach (var item in statement.Items)
        {
            var value = BindExpression(item.Expression);
            if (value.Type is TupleTypeSymbol)
                ReportTuple("Выводите отдельные компоненты кортежа, а не кортеж целиком.", GetLocation(item.Expression));
            items.Add(new BoundPrintItem(value, MapPrintSeparator(item.SeparatorToken)));
        }

        return new BoundPrintStatement(GetLocation(statement), items);
    }

    private BoundStatement BindPrintUsingStatement(PrintUsingStatementSyntax statement)
    {
        var formatExpression = BindExpression(statement.FormatExpression, TypeSymbol.String);
        var items = new List<BoundPrintItem>(statement.Items.Count);

        foreach (var item in statement.Items)
        {
            var value = BindExpression(item.Expression);
            if (value.Type is TupleTypeSymbol)
                ReportTuple("Выводите отдельные компоненты кортежа, а не кортеж целиком.", GetLocation(item.Expression));
            items.Add(new BoundPrintItem(value, MapPrintSeparator(item.SeparatorToken)));
        }

        return new BoundPrintUsingStatement(GetLocation(statement), formatExpression, items);
    }

    private BoundStatement BindInputStatement(InputStatementSyntax statement)
    {
        var variables = new List<VariableSymbol>(statement.Identifiers.Count);

        foreach (var identifier in statement.Identifiers)
        {
            var variable = LookupVariable(identifier.Text, identifier.Location);

            if (variable.IsReadOnly)
            {
                ReportAssignToConst(variable.Name, identifier.Location);
            }

            variables.Add(variable);
        }

        var promptText = statement.PromptToken?.Value as string;
        return new BoundInputStatement(GetLocation(statement), variables, promptText,
            statement.PromptSeparatorToken?.Kind != SyntaxKind.CommaToken);
    }

    private BoundStatement BindSleepStatement(SleepStatementSyntax statement)
    {
        return new BoundSleepStatement(
            GetLocation(statement),
            statement.DurationExpression is null ? null : BindExpression(statement.DurationExpression, TypeSymbol.Long));
    }

    private BoundStatement BindRandomizeStatement(RandomizeStatementSyntax statement)
    {
        return new BoundRandomizeStatement(
            GetLocation(statement),
            statement.SeedExpression is null ? null : BindExpression(statement.SeedExpression, TypeSymbol.Long));
    }

    private BoundStatement BindScreenStatement(ScreenStatementSyntax statement)
    {
        if (statement.ColorSwitchExpression is not null)
        {
            ReportUnsupportedScreenColorSwitch(GetLocation(statement.ColorSwitchExpression));
        }

        return new BoundScreenStatement(
            GetLocation(statement),
            BindExpression(statement.ModeExpression, TypeSymbol.Integer),
            statement.ColorSwitchExpression is null ? null : BindExpression(statement.ColorSwitchExpression, TypeSymbol.Integer),
            statement.ActivePageExpression is null ? null : BindExpression(statement.ActivePageExpression, TypeSymbol.Integer),
            statement.VisualPageExpression is null ? null : BindExpression(statement.VisualPageExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindCanvasStatement(CanvasStatementSyntax statement)
    {
        return new BoundCanvasStatement(
            GetLocation(statement),
            BindExpression(statement.WidthExpression, TypeSymbol.Long),
            BindExpression(statement.HeightExpression, TypeSymbol.Long));
    }

    private BoundStatement BindCameraStatement(CameraStatementSyntax statement)
    {
        return new BoundCameraStatement(
            GetLocation(statement),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long));
    }

    private BoundStatement BindViewportStatement(ViewportStatementSyntax statement)
    {
        if (statement.IsReset)
        {
            return new BoundViewportStatement(GetLocation(statement), null, null, null, null);
        }

        return new BoundViewportStatement(
            GetLocation(statement),
            BindExpression(statement.TopLeftPoint!.XExpression, TypeSymbol.Long),
            BindExpression(statement.TopLeftPoint.YExpression, TypeSymbol.Long),
            BindExpression(statement.BottomRightPoint!.XExpression, TypeSymbol.Long),
            BindExpression(statement.BottomRightPoint.YExpression, TypeSymbol.Long));
    }

    private BoundStatement BindResetCameraStatement(ResetCameraStatementSyntax statement)
    {
        return new BoundResetCameraStatement(GetLocation(statement));
    }

    private BoundStatement BindClsStatement(ClsStatementSyntax statement)
    {
        return new BoundClsStatement(
            GetLocation(statement),
            statement.ColorExpression is null ? null : BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindPCopyStatement(PCopyStatementSyntax statement)
    {
        return new BoundPCopyStatement(
            GetLocation(statement),
            BindExpression(statement.SourcePageExpression, TypeSymbol.Integer),
            BindExpression(statement.DestinationPageExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindViewStatement(ViewStatementSyntax statement)
    {
        if (statement.IsReset)
        {
            return new BoundViewStatement(
                GetLocation(statement),
                useScreenCoordinates: false,
                leftExpression: null,
                topExpression: null,
                rightExpression: null,
                bottomExpression: null,
                fillColorExpression: null,
                borderColorExpression: null);
        }

        return new BoundViewStatement(
            GetLocation(statement),
            statement.ScreenKeyword is not null,
            BindExpression(statement.TopLeftPoint!.XExpression, TypeSymbol.Long),
            BindExpression(statement.TopLeftPoint.YExpression, TypeSymbol.Long),
            BindExpression(statement.BottomRightPoint!.XExpression, TypeSymbol.Long),
            BindExpression(statement.BottomRightPoint.YExpression, TypeSymbol.Long),
            statement.FillColorExpression is null ? null : BindExpression(statement.FillColorExpression, TypeSymbol.Integer),
            statement.BorderColorExpression is null ? null : BindExpression(statement.BorderColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindViewPrintStatement(ViewPrintStatementSyntax statement)
    {
        if (statement.IsReset)
        {
            return new BoundViewPrintStatement(GetLocation(statement), null, null);
        }

        return new BoundViewPrintStatement(
            GetLocation(statement),
            BindExpression(statement.TopExpression!, TypeSymbol.Integer),
            BindExpression(statement.BottomExpression!, TypeSymbol.Integer));
    }

    private BoundStatement BindWindowStatement(WindowStatementSyntax statement)
    {
        if (statement.IsReset)
        {
            return new BoundWindowStatement(
                GetLocation(statement),
                useScreenCoordinates: false,
                leftExpression: null,
                topExpression: null,
                rightExpression: null,
                bottomExpression: null);
        }

        return new BoundWindowStatement(
            GetLocation(statement),
            statement.ScreenKeyword is not null,
            BindExpression(statement.TopLeftPoint!.XExpression, TypeSymbol.Double),
            BindExpression(statement.TopLeftPoint.YExpression, TypeSymbol.Double),
            BindExpression(statement.BottomRightPoint!.XExpression, TypeSymbol.Double),
            BindExpression(statement.BottomRightPoint.YExpression, TypeSymbol.Double));
    }

    private BoundStatement BindColorStatement(ColorStatementSyntax statement)
    {
        var backgroundMode = statement switch
        {
            { TransparentKeyword: not null } => BoundColorBackgroundMode.Transparent,
            { BackgroundExpression: not null } => BoundColorBackgroundMode.Color,
            _ => BoundColorBackgroundMode.Unchanged
        };

        return new BoundColorStatement(
            GetLocation(statement),
            BindExpression(statement.ForegroundExpression, TypeSymbol.Integer),
            backgroundMode,
            backgroundMode == BoundColorBackgroundMode.Color
                ? BindExpression(statement.BackgroundExpression!, TypeSymbol.Integer)
                : null);
    }

    private BoundStatement BindLocateStatement(LocateStatementSyntax statement)
    {
        return new BoundLocateStatement(
            GetLocation(statement),
            BindExpression(statement.RowExpression, TypeSymbol.Integer),
            BindExpression(statement.ColumnExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindPaletteStatement(PaletteStatementSyntax statement)
    {
        if (statement.IsReset)
        {
            return new BoundPaletteStatement(GetLocation(statement), null, null, null);
        }

        if (statement.IsUsing)
        {
            return new BoundPaletteStatement(
                GetLocation(statement),
                null,
                null,
                BindPaletteUsingExpression(statement.ValuesExpression!));
        }

        return new BoundPaletteStatement(
            GetLocation(statement),
            BindExpression(statement.IndexExpression!, TypeSymbol.Integer),
            BindExpression(statement.ColorExpression!, TypeSymbol.Integer),
            null);
    }

    private BoundExpression BindPaletteUsingExpression(ExpressionSyntax expression)
    {
        var boundExpression = BindExpression(expression);
        if (boundExpression.Type == TypeSymbol.Error)
        {
            return boundExpression;
        }

        if (boundExpression.Type is not ArrayTypeSymbol arrayType)
        {
            ReportExpectedArrayType(boundExpression.Type, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (arrayType.Rank != 1)
        {
            ReportOneDimensionalArrayRequired("PALETTE USING", arrayType.Rank, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (!IsNumeric(arrayType.ElementType))
        {
            ReportNumericArrayElementRequired("PALETTE USING", arrayType.ElementType, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        return boundExpression;
    }

    private BoundStatement BindPSetStatement(PSetStatementSyntax statement)
    {
        return new BoundPSetStatement(
            GetLocation(statement),
            BindExpression(statement.Point.XExpression, TypeSymbol.Long),
            BindExpression(statement.Point.YExpression, TypeSymbol.Long),
            statement.ColorExpression is null ? null : BindExpression(statement.ColorExpression, TypeSymbol.Integer),
            statement.Reset,
            statement.IsRelative);
    }

    private BoundStatement BindGetStatement(GetStatementSyntax statement)
    {
        return new BoundGetStatement(
            GetLocation(statement),
            BindExpression(statement.StartPoint.XExpression, TypeSymbol.Long),
            BindExpression(statement.StartPoint.YExpression, TypeSymbol.Long),
            BindExpression(statement.EndPoint.XExpression, TypeSymbol.Long),
            BindExpression(statement.EndPoint.YExpression, TypeSymbol.Long),
            BindGraphicsBufferExpression(statement.BufferExpression, "GET"),
            statement.IsStartRelative,
            statement.IsEndRelative);
    }

    private BoundStatement BindPutStatement(PutStatementSyntax statement)
    {
        return new BoundPutStatement(
            GetLocation(statement),
            BindExpression(statement.Point.XExpression, TypeSymbol.Long),
            BindExpression(statement.Point.YExpression, TypeSymbol.Long),
            BindGraphicsBufferExpression(statement.BufferExpression, "PUT"),
            BindPutAction(statement.ActionToken),
            statement.IsRelative);
    }

    private BoundStatement BindLineStatement(LineStatementSyntax statement)
    {
        return new BoundLineStatement(
            GetLocation(statement),
            statement.StartPoint is null ? null : BindExpression(statement.StartPoint.XExpression, TypeSymbol.Long),
            statement.StartPoint is null ? null : BindExpression(statement.StartPoint.YExpression, TypeSymbol.Long),
            BindExpression(statement.EndPoint.XExpression, TypeSymbol.Long),
            BindExpression(statement.EndPoint.YExpression, TypeSymbol.Long),
            statement.ColorExpression is null ? null : BindExpression(statement.ColorExpression, TypeSymbol.Integer),
            statement.BoxKind switch
            {
                LineBoxKind.Border => BoundLineBoxKind.Border,
                LineBoxKind.Filled => BoundLineBoxKind.Filled,
                _ => BoundLineBoxKind.None
            },
            statement.StartPoint is not null,
            statement.IsStartRelative,
            statement.IsEndRelative);
    }

    private BoundStatement BindCircleStatement(CircleStatementSyntax statement)
    {
        return new BoundCircleStatement(
            GetLocation(statement),
            BindExpression(statement.CenterPoint.XExpression, TypeSymbol.Long),
            BindExpression(statement.CenterPoint.YExpression, TypeSymbol.Long),
            BindExpression(statement.RadiusExpression, TypeSymbol.Double),
            statement.ColorExpression is null ? null : BindExpression(statement.ColorExpression, TypeSymbol.Integer),
            statement.StartExpression is null ? null : BindExpression(statement.StartExpression, TypeSymbol.Double),
            statement.EndExpression is null ? null : BindExpression(statement.EndExpression, TypeSymbol.Double),
            statement.AspectExpression is null ? null : BindExpression(statement.AspectExpression, TypeSymbol.Double),
            statement.IsRelative);
    }

    private BoundStatement BindPaintStatement(PaintStatementSyntax statement)
    {
        var fillExpression = statement.FillColorExpression is null ? null : BindPaintFillExpression(statement.FillColorExpression);
        var borderExpression = statement.BorderColorExpression is null ? null : BindPaintBorderExpression(statement.BorderColorExpression);
        var backgroundExpression = statement.BackgroundExpression is null ? null : BindPaintBackgroundExpression(statement.BackgroundExpression);

        if (backgroundExpression is not null && fillExpression is null)
        {
            ReportInvalidPaintBackgroundWithoutPattern(GetLocation(statement.BackgroundExpression!));
            backgroundExpression = new BoundErrorExpression(GetLocation(statement.BackgroundExpression!));
        }
        else if (backgroundExpression is not null
                 && fillExpression is not null
                 && fillExpression.Type != TypeSymbol.String
                 && fillExpression.Type != TypeSymbol.Error)
        {
            ReportInvalidPaintBackgroundWithoutPattern(GetLocation(statement.BackgroundExpression!));
            backgroundExpression = new BoundErrorExpression(GetLocation(statement.BackgroundExpression!));
        }

        return new BoundPaintStatement(
            GetLocation(statement),
            BindExpression(statement.Point.XExpression, TypeSymbol.Long),
            BindExpression(statement.Point.YExpression, TypeSymbol.Long),
            fillExpression,
            borderExpression,
            backgroundExpression,
            statement.IsRelative);
    }

    private BoundStatement BindDrawStatement(DrawStatementSyntax statement)
    {
        return new BoundDrawStatement(
            GetLocation(statement),
            BindExpression(statement.CommandExpression, TypeSymbol.String));
    }

    private BoundStatement BindDrawLineStatement(DrawLineStatementSyntax statement)
    {
        return new BoundDrawLineStatement(
            GetLocation(statement),
            BindExpression(statement.X1Expression, TypeSymbol.Long),
            BindExpression(statement.Y1Expression, TypeSymbol.Long),
            BindExpression(statement.X2Expression, TypeSymbol.Long),
            BindExpression(statement.Y2Expression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindDrawCircleStatement(DrawCircleStatementSyntax statement)
    {
        return new BoundDrawCircleStatement(
            GetLocation(statement),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            BindExpression(statement.RadiusExpression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindFillCircleStatement(FillCircleStatementSyntax statement)
    {
        return new BoundFillCircleStatement(
            GetLocation(statement),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            BindExpression(statement.RadiusExpression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindDrawTextStatement(DrawTextStatementSyntax statement)
    {
        return new BoundDrawTextStatement(
            GetLocation(statement),
            BindExpression(statement.TextExpression, TypeSymbol.String),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindDrawImageStatement(DrawImageStatementSyntax statement)
    {
        return new BoundDrawImageStatement(
            GetLocation(statement),
            BindExpression(statement.ImageExpression, TypeSymbol.Image),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            statement.WidthExpression is null ? null : BindExpression(statement.WidthExpression, TypeSymbol.Long),
            statement.HeightExpression is null ? null : BindExpression(statement.HeightExpression, TypeSymbol.Long));
    }

    private BoundStatement BindDrawRectStatement(DrawRectStatementSyntax statement)
    {
        return new BoundDrawRectStatement(
            GetLocation(statement),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            BindExpression(statement.WidthExpression, TypeSymbol.Long),
            BindExpression(statement.HeightExpression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindFillRectStatement(FillRectStatementSyntax statement)
    {
        return new BoundFillRectStatement(
            GetLocation(statement),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            BindExpression(statement.WidthExpression, TypeSymbol.Long),
            BindExpression(statement.HeightExpression, TypeSymbol.Long),
            BindExpression(statement.ColorExpression, TypeSymbol.Integer));
    }

    private BoundStatement BindDrawSpriteStatement(DrawSpriteStatementSyntax statement)
    {
        return new BoundDrawSpriteStatement(
            GetLocation(statement),
            BindExpression(statement.SpriteExpression, TypeSymbol.Sprite),
            BindExpression(statement.FrameExpression, TypeSymbol.Long),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long),
            statement.WidthExpression is null ? null : BindExpression(statement.WidthExpression, TypeSymbol.Long),
            statement.HeightExpression is null ? null : BindExpression(statement.HeightExpression, TypeSymbol.Long));
    }

    private BoundStatement BindDrawTileStatement(DrawTileStatementSyntax statement)
    {
        return new BoundDrawTileStatement(
            GetLocation(statement),
            BindExpression(statement.TilesetExpression, TypeSymbol.Tileset),
            BindExpression(statement.TileIndexExpression, TypeSymbol.Long),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long));
    }

    private BoundStatement BindDrawTilemapStatement(DrawTilemapStatementSyntax statement)
    {
        return new BoundDrawTilemapStatement(
            GetLocation(statement),
            BindExpression(statement.TilemapExpression, TypeSymbol.Tilemap),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long));
    }

    private BoundStatement BindDrawTileLayerStatement(DrawTileLayerStatementSyntax statement)
    {
        return new BoundDrawTileLayerStatement(
            GetLocation(statement),
            BindExpression(statement.TilemapExpression, TypeSymbol.Tilemap),
            BindExpression(statement.LayerIndexExpression, TypeSymbol.Long),
            BindExpression(statement.XExpression, TypeSymbol.Long),
            BindExpression(statement.YExpression, TypeSymbol.Long));
    }

    private BoundStatement BindSetMapTileStatement(SetMapTileStatementSyntax statement)
    {
        return new BoundSetMapTileStatement(
            GetLocation(statement),
            BindExpression(statement.TilemapExpression, TypeSymbol.Tilemap),
            BindExpression(statement.LayerIndexExpression, TypeSymbol.Long),
            BindExpression(statement.ColumnExpression, TypeSymbol.Long),
            BindExpression(statement.RowExpression, TypeSymbol.Long),
            BindExpression(statement.TilesetIndexExpression, TypeSymbol.Long),
            BindExpression(statement.TileIndexExpression, TypeSymbol.Long),
            statement.FlagsExpression is null ? null : BindExpression(statement.FlagsExpression, TypeSymbol.Long));
    }

    private BoundExpression BindPaintFillExpression(ExpressionSyntax expression)
    {
        var boundExpression = BindExpression(expression);
        if (boundExpression.Type == TypeSymbol.Error
            || boundExpression.Type == TypeSymbol.String
            || IsNumeric(boundExpression.Type))
        {
            return boundExpression;
        }

        ReportInvalidPaintFillType(boundExpression.Type, GetLocation(expression));
        return new BoundErrorExpression(GetLocation(expression));
    }

    private BoundExpression BindPaintBorderExpression(ExpressionSyntax expression)
    {
        var boundExpression = BindExpression(expression);
        if (boundExpression.Type == TypeSymbol.Error || IsNumeric(boundExpression.Type))
        {
            return boundExpression;
        }

        ReportInvalidPaintBorderType(boundExpression.Type, GetLocation(expression));
        return new BoundErrorExpression(GetLocation(expression));
    }

    private BoundExpression BindPaintBackgroundExpression(ExpressionSyntax expression)
    {
        var boundExpression = BindExpression(expression);
        if (boundExpression.Type == TypeSymbol.Error || boundExpression.Type == TypeSymbol.String)
        {
            return boundExpression;
        }

        ReportInvalidPaintBackgroundType(boundExpression.Type, GetLocation(expression));
        return new BoundErrorExpression(GetLocation(expression));
    }

    private BoundExpression BindGraphicsBufferExpression(ExpressionSyntax expression, string operatorName)
    {
        var boundExpression = BindExpression(expression);
        if (boundExpression.Type == TypeSymbol.Error)
        {
            return boundExpression;
        }

        if (boundExpression.Type is not ArrayTypeSymbol arrayType)
        {
            ReportExpectedArrayType(boundExpression.Type, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (arrayType.Rank != 2)
        {
            ReportExpectedArrayRank(operatorName, expectedRank: 2, arrayType.Rank, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (!IsNumeric(arrayType.ElementType))
        {
            ReportNumericArrayElementRequired(operatorName, arrayType.ElementType, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        return boundExpression;
    }

    private static BoundPutActionKind BindPutAction(SyntaxToken? actionToken)
    {
        return actionToken?.Kind switch
        {
            SyntaxKind.PSetKeyword => BoundPutActionKind.PSet,
            SyntaxKind.PresetKeyword => BoundPutActionKind.Preset,
            SyntaxKind.AndKeyword => BoundPutActionKind.And,
            SyntaxKind.OrKeyword => BoundPutActionKind.Or,
            SyntaxKind.XorKeyword or null => BoundPutActionKind.Xor,
            _ => BoundPutActionKind.Xor
        };
    }

    private BoundStatement BindOnTimerStatement(OnTimerStatementSyntax statement)
    {
        var location = GetLocation(statement);
        var interval = BindExpression(statement.IntervalExpression, TypeSymbol.Long);
        if (statement.DisablesHandler)
            return new BoundOnTimerStatement(location, interval, null, BoundOnKeyActionKind.Unregister);
        if (statement.PausesHandler)
            return new BoundOnTimerStatement(location, interval, null, BoundOnKeyActionKind.Pause);
        if (statement.ResumesHandler)
            return new BoundOnTimerStatement(location, interval, null, BoundOnKeyActionKind.Resume);
        if (_scope.TryLookupFunction(statement.ActionToken.Text, out var function) && function is not null)
        {
            if (function.IsSub && function.Parameters.Count == 0)
                return new BoundOnTimerStatement(location, interval,
                    new BoundFunctionExpression(statement.ActionToken.Location, function), BoundOnKeyActionKind.Register);
            _diagnostics.Report(DiagnosticCodes.TypeMismatch,
                $"В ON TIMER нужно указать имя процедуры SUB без параметров, а не '{statement.ActionToken.Text}'.",
                statement.ActionToken.Location);
        }
        else
            ReportUnknownCallable(statement.ActionToken.Text, statement.ActionToken.Location);
        return new BoundOnTimerStatement(location, interval, null, BoundOnKeyActionKind.Unregister);
    }

    private BoundStatement BindOnKeyStatement(OnKeyStatementSyntax statement)
    {
        var keyExpression = BindExpression(statement.KeyExpression, TypeSymbol.String);

        if (statement.DisablesHandler)
        {
            return new BoundOnKeyStatement(GetLocation(statement), keyExpression, handlerExpression: null, BoundOnKeyActionKind.Unregister);
        }

        if (statement.PausesHandler)
        {
            return new BoundOnKeyStatement(GetLocation(statement), keyExpression, handlerExpression: null, BoundOnKeyActionKind.Pause);
        }

        if (statement.ResumesHandler)
        {
            return new BoundOnKeyStatement(GetLocation(statement), keyExpression, handlerExpression: null, BoundOnKeyActionKind.Resume);
        }

        if (_scope.TryLookupFunction(statement.ActionToken.Text, out var function) && function is not null)
        {
            var handlerReceivesKeyText = FunctionAcceptsOnKeyEvent(function);
            if (!function.IsSub || !handlerReceivesKeyText.HasValue)
            {
                ReportInvalidOnKeyHandler(statement.ActionToken.Text, statement.ActionToken.Location);
                return new BoundOnKeyStatement(GetLocation(statement), keyExpression, handlerExpression: null, BoundOnKeyActionKind.Unregister);
            }

            return new BoundOnKeyStatement(
                GetLocation(statement),
                keyExpression,
                new BoundFunctionExpression(statement.ActionToken.Location, function),
                BoundOnKeyActionKind.Register,
                handlerReceivesKeyText.Value);
        }

        ReportUnknownCallable(statement.ActionToken.Text, statement.ActionToken.Location);
        return new BoundOnKeyStatement(GetLocation(statement), keyExpression, handlerExpression: null, BoundOnKeyActionKind.Unregister);
    }

    private static bool? FunctionAcceptsOnKeyEvent(FunctionSymbol function)
    {
        if (function.Parameters.Count == 0)
        {
            return false;
        }

        if (function.Parameters.Count == 1
            && function.Parameters[0].Type == TypeSymbol.String
            && !function.Parameters[0].IsByRef)
        {
            return true;
        }

        return null;
    }

    private BoundStatement BindOnMouseStatement(OnMouseStatementSyntax statement)
    {
        var (buttonExpression, eventKind) = BindOnMouseTarget(statement);

        if (statement.DisablesHandler)
        {
            return new BoundOnMouseStatement(GetLocation(statement), buttonExpression, eventKind, handlerExpression: null, BoundOnMouseActionKind.Unregister);
        }

        if (statement.PausesHandler)
        {
            return new BoundOnMouseStatement(GetLocation(statement), buttonExpression, eventKind, handlerExpression: null, BoundOnMouseActionKind.Pause);
        }

        if (statement.ResumesHandler)
        {
            return new BoundOnMouseStatement(GetLocation(statement), buttonExpression, eventKind, handlerExpression: null, BoundOnMouseActionKind.Resume);
        }

        if (_scope.TryLookupFunction(statement.ActionToken.Text, out var function) && function is not null)
        {
            var handlerReceivesEvent = FunctionAcceptsOnMouseEvent(function);
            if (!function.IsSub || !handlerReceivesEvent.HasValue)
            {
                ReportInvalidOnMouseHandler(statement.ActionToken.Text, statement.ActionToken.Location);
                return new BoundOnMouseStatement(GetLocation(statement), buttonExpression, eventKind, handlerExpression: null, BoundOnMouseActionKind.Unregister);
            }

            return new BoundOnMouseStatement(
                GetLocation(statement),
                buttonExpression,
                eventKind,
                new BoundFunctionExpression(statement.ActionToken.Location, function),
                BoundOnMouseActionKind.Register,
                handlerReceivesEvent.Value);
        }

        ReportUnknownCallable(statement.ActionToken.Text, statement.ActionToken.Location);
        return new BoundOnMouseStatement(GetLocation(statement), buttonExpression, eventKind, handlerExpression: null, BoundOnMouseActionKind.Unregister);
    }

    private (BoundExpression ButtonExpression, BoundMouseEventKind EventKind) BindOnMouseTarget(OnMouseStatementSyntax statement)
    {
        if (statement.EventExpression is null && TryGetStringLiteral(statement.ButtonExpression, out var singleEventName))
        {
            if (TryParseMouseEvent(singleEventName, out var singleEventKind)
                && singleEventKind is BoundMouseEventKind.Move or BoundMouseEventKind.Wheel)
            {
                return (new BoundLiteralExpression(GetLocation(statement.ButtonExpression), 0, TypeSymbol.Integer), singleEventKind);
            }

            ReportInvalidOnMouseEvent(GetLocation(statement.ButtonExpression));
            return (new BoundLiteralExpression(GetLocation(statement.ButtonExpression), 0, TypeSymbol.Integer), BoundMouseEventKind.Press);
        }

        var buttonExpression = BindExpression(statement.ButtonExpression, TypeSymbol.Integer);
        var eventKind = BoundMouseEventKind.Press;

        if (statement.EventExpression is not null)
        {
            if (!TryGetStringLiteral(statement.EventExpression, out var eventName)
                || !TryParseMouseEvent(eventName, out eventKind)
                || eventKind is BoundMouseEventKind.Move or BoundMouseEventKind.Wheel)
            {
                ReportInvalidOnMouseEvent(GetLocation(statement.EventExpression));
                eventKind = BoundMouseEventKind.Press;
            }
        }

        return (buttonExpression, eventKind);
    }

    private static bool TryGetStringLiteral(ExpressionSyntax expression, out string value)
    {
        if (expression is LiteralExpressionSyntax { LiteralToken.Value: string literalValue })
        {
            value = literalValue;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseMouseEvent(string text, out BoundMouseEventKind eventKind)
    {
        var normalized = text.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        eventKind = normalized switch
        {
            "DOWN" or "PRESS" or "PRESSED" => BoundMouseEventKind.Press,
            "UP" or "RELEASE" or "RELEASED" => BoundMouseEventKind.Release,
            "MOVE" or "MOVED" or "MOUSEMOVE" => BoundMouseEventKind.Move,
            "WHEEL" or "MOUSEWHEEL" or "SCROLL" or "SCROLLED" => BoundMouseEventKind.Wheel,
            _ => BoundMouseEventKind.Press
        };

        return normalized is "DOWN" or "PRESS" or "PRESSED" or "UP" or "RELEASE" or "RELEASED" or "MOVE" or "MOVED" or "MOUSEMOVE" or "WHEEL" or "MOUSEWHEEL" or "SCROLL" or "SCROLLED";
    }

    private static bool? FunctionAcceptsOnMouseEvent(FunctionSymbol function)
    {
        if (function.Parameters.Count == 0)
        {
            return false;
        }

        if (function.Parameters.Count == 3
            && function.Parameters[0].Type == TypeSymbol.Integer
            && function.Parameters[1].Type == TypeSymbol.Long
            && function.Parameters[2].Type == TypeSymbol.Long
            && function.Parameters.All(static parameter => !parameter.IsByRef))
        {
            return true;
        }

        return null;
    }

    private BoundStatement BindOpenStatement(OpenStatementSyntax statement)
    {
        var pathExpression = BindExpression(statement.PathExpression, TypeSymbol.String);
        var fileVariable = LookupVariable(statement.FileIdentifier.Text, statement.FileIdentifier.Location);

        if (fileVariable.IsArray)
        {
            ReportTypeMismatch(TypeSymbol.Error, TypeSymbol.File, statement.FileIdentifier.Location);
        }
        else if (fileVariable.Type != TypeSymbol.File && fileVariable.Type != TypeSymbol.Error)
        {
            ReportTypeMismatch(fileVariable.Type, TypeSymbol.File, statement.FileIdentifier.Location);
        }

        var mode = statement.ModeKeyword.Kind switch
        {
            SyntaxKind.InputKeyword => BoundFileOpenMode.Input,
            SyntaxKind.OutputKeyword => BoundFileOpenMode.Output,
            SyntaxKind.AppendKeyword => BoundFileOpenMode.Append,
            SyntaxKind.BinaryKeyword => BoundFileOpenMode.Binary,
            _ => BoundFileOpenMode.Input
        };

        var encodingExpression = statement.EncodingExpression is null
            ? null
            : BindExpression(statement.EncodingExpression, TypeSymbol.String);
        if (mode == BoundFileOpenMode.Binary && statement.EncodingExpression is not null)
        {
            _diagnostics.Report(DiagnosticCodes.TypeMismatch, "OPEN FOR BINARY не допускает указания кодировки USING.", GetLocation(statement.EncodingExpression));
        }

        return new BoundOpenStatement(GetLocation(statement), pathExpression, fileVariable, mode, encodingExpression);
    }

    private BoundStatement BindCloseStatement(CloseStatementSyntax statement)
    {
        var fileVariable = LookupVariable(statement.FileIdentifier.Text, statement.FileIdentifier.Location);

        if (fileVariable.IsArray)
        {
            ReportTypeMismatch(TypeSymbol.Error, TypeSymbol.File, statement.FileIdentifier.Location);
        }
        else if (fileVariable.Type != TypeSymbol.File && fileVariable.Type != TypeSymbol.Error)
        {
            ReportTypeMismatch(fileVariable.Type, TypeSymbol.File, statement.FileIdentifier.Location);
        }

        return new BoundCloseStatement(GetLocation(statement), fileVariable);
    }

    private static PrintSeparatorKind? MapPrintSeparator(SyntaxToken? token)
    {
        return token?.Kind switch
        {
            null => null,
            SyntaxKind.SemicolonToken => PrintSeparatorKind.Semicolon,
            SyntaxKind.CommaToken => PrintSeparatorKind.Comma,
            _ => throw new ArgumentOutOfRangeException(nameof(token), token.Kind, "Unsupported print separator token.")
        };
    }
}
