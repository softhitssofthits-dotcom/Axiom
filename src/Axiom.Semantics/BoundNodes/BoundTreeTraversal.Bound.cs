namespace Axiom.Semantics;

public static partial class BoundTreeTraversal
{
    // Диспетчеризация по Kind не перебирает все типы на каждом узле.
    // Проверка конкретного типа защищает от несовместимого Kind.
    private static bool PushBoundNodeChildren(BoundNode value, Stack<object> pending)
    {
        switch (value.Kind)
        {
            case BoundNodeKind.ArrayAccessExpression when value is BoundArrayAccessExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Indices);
                PushReference(pending, node.Index);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.ArrayLiteralExpression when value is BoundArrayLiteralExpression node:
                PushReference(pending, node.ArrayType);
                PushReference(pending, node.Items);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.ArrayRangeExpression when value is BoundArrayRangeExpression node:
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.AssignmentStatement when value is BoundAssignmentStatement node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Expression);
                return true;
            case BoundNodeKind.BeginFrameStatement when value is BoundBeginFrameStatement:
                return true;
            case BoundNodeKind.BinaryExpression when value is BoundBinaryExpression node:
                PushReference(pending, node.Left);
                PushReference(pending, node.Right);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.CallExpression when value is BoundCallExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Arguments);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.CameraStatement when value is BoundCameraStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                return true;
            case BoundNodeKind.CanvasStatement when value is BoundCanvasStatement node:
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightExpression);
                return true;
            case BoundNodeKind.CircleStatement when value is BoundCircleStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.ColorExpression);
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.EndExpression);
                PushReference(pending, node.AspectExpression);
                return true;
            case BoundNodeKind.CloseStatement when value is BoundCloseStatement node:
                PushReference(pending, node.FileVariable);
                return true;
            case BoundNodeKind.ClsStatement when value is BoundClsStatement node:
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.ColorStatement when value is BoundColorStatement node:
                PushReference(pending, node.ForegroundExpression);
                PushReference(pending, node.BackgroundExpression);
                return true;
            case BoundNodeKind.ContinueDoStatement when value is BoundContinueDoStatement:
                return true;
            case BoundNodeKind.ContinueForStatement when value is BoundContinueForStatement:
                return true;
            case BoundNodeKind.ContinueWhileStatement when value is BoundContinueWhileStatement:
                return true;
            case BoundNodeKind.ConversionExpression when value is BoundConversionExpression node:
                PushReference(pending, node.Expression);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DictionaryAccessExpression when value is BoundDictionaryAccessExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Key);
                PushReference(pending, node.DictionaryType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DictionaryCountExpression when value is BoundDictionaryCountExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.DictionaryType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DictionaryMethodCallExpression when value is BoundDictionaryMethodCallExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Key);
                PushReference(pending, node.Value);
                PushReference(pending, node.DictionaryType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DictionaryTryGetValueExpression when value is BoundDictionaryTryGetValueExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Key);
                PushReference(pending, node.Destination);
                PushReference(pending, node.DictionaryType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DoLoopStatement when value is BoundDoLoopStatement node:
                PushReference(pending, node.Condition);
                PushReference(pending, node.Statements);
                return true;
            case BoundNodeKind.DrawCircleStatement when value is BoundDrawCircleStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.DrawImageStatement when value is BoundDrawImageStatement node:
                PushReference(pending, node.ImageExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightExpression);
                return true;
            case BoundNodeKind.DrawLineStatement when value is BoundDrawLineStatement node:
                PushReference(pending, node.X1Expression);
                PushReference(pending, node.Y1Expression);
                PushReference(pending, node.X2Expression);
                PushReference(pending, node.Y2Expression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.DrawRectStatement when value is BoundDrawRectStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.DrawSpriteStatement when value is BoundDrawSpriteStatement node:
                PushReference(pending, node.SpriteExpression);
                PushReference(pending, node.FrameExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightExpression);
                return true;
            case BoundNodeKind.DrawStatement when value is BoundDrawStatement node:
                PushReference(pending, node.CommandExpression);
                return true;
            case BoundNodeKind.DrawTextStatement when value is BoundDrawTextStatement node:
                PushReference(pending, node.TextExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.DrawTileLayerStatement when value is BoundDrawTileLayerStatement node:
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.LayerIndexExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                return true;
            case BoundNodeKind.DrawTileStatement when value is BoundDrawTileStatement node:
                PushReference(pending, node.TilesetExpression);
                PushReference(pending, node.TileIndexExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                return true;
            case BoundNodeKind.DrawTilemapStatement when value is BoundDrawTilemapStatement node:
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                return true;
            case BoundNodeKind.EraseStatement when value is BoundEraseStatement node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Variable);
                return true;
            case BoundNodeKind.ErrorExpression when value is BoundErrorExpression node:
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.ErrorStatement when value is BoundErrorStatement node:
                PushReference(pending, node.Expression);
                PushReference(pending, node.MessageExpression);
                return true;
            case BoundNodeKind.ExitDoStatement when value is BoundExitDoStatement:
                return true;
            case BoundNodeKind.ExitForStatement when value is BoundExitForStatement:
                return true;
            case BoundNodeKind.ExpressionStatement when value is BoundExpressionStatement node:
                PushReference(pending, node.Expression);
                return true;
            case BoundNodeKind.FieldAccessExpression when value is BoundFieldAccessExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Field);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.FillCircleStatement when value is BoundFillCircleStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.FillRectStatement when value is BoundFillRectStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.ForEachStatement when value is BoundForEachStatement node:
                PushReference(pending, node.Variable);
                PushReference(pending, node.Source);
                PushReference(pending, node.SourceArrayType);
                PushReference(pending, node.Statements);
                return true;
            case BoundNodeKind.ForStatement when value is BoundForStatement node:
                PushReference(pending, node.Variable);
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.EndExpression);
                PushReference(pending, node.StepExpression);
                PushReference(pending, node.Statements);
                return true;
            case BoundNodeKind.FunctionExpression when value is BoundFunctionExpression node:
                PushReference(pending, node.Function);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.GetStatement when value is BoundGetStatement node:
                PushReference(pending, node.X1Expression);
                PushReference(pending, node.Y1Expression);
                PushReference(pending, node.X2Expression);
                PushReference(pending, node.Y2Expression);
                PushReference(pending, node.BufferExpression);
                return true;
            case BoundNodeKind.IfStatement when value is BoundIfStatement node:
                PushReference(pending, node.Condition);
                PushReference(pending, node.Statements);
                PushReference(pending, node.ElseStatements);
                return true;
            case BoundNodeKind.InExpression when value is BoundInExpression node:
                PushReference(pending, node.Value);
                PushReference(pending, node.Items);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.DataStatement or BoundNodeKind.ReadStatement or BoundNodeKind.RestoreStatement when value is BoundDataStatement node:
                PushReference(pending, node.Targets);
                return true;
            case BoundNodeKind.InputStatement when value is BoundInputStatement node:
                PushReference(pending, node.Variables);
                return true;
            case BoundNodeKind.InterpolatedStringExpression when value is BoundInterpolatedStringExpression node:
                PushReference(pending, node.Parts);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.LineStatement when value is BoundLineStatement node:
                PushReference(pending, node.X1Expression);
                PushReference(pending, node.Y1Expression);
                PushReference(pending, node.X2Expression);
                PushReference(pending, node.Y2Expression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.LiteralExpression when value is BoundLiteralExpression node:
                PushReference(pending, node.Value);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.LocateStatement when value is BoundLocateStatement node:
                PushReference(pending, node.RowExpression);
                PushReference(pending, node.ColumnExpression);
                return true;
            case BoundNodeKind.OnTimerStatement when value is BoundOnTimerStatement node:
                PushReference(pending, node.IntervalExpression);
                PushReference(pending, node.HandlerExpression);
                return true;
            case BoundNodeKind.OnKeyStatement when value is BoundOnKeyStatement node:
                PushReference(pending, node.KeyExpression);
                PushReference(pending, node.HandlerExpression);
                return true;
            case BoundNodeKind.OnMouseStatement when value is BoundOnMouseStatement node:
                PushReference(pending, node.ButtonExpression);
                PushReference(pending, node.HandlerExpression);
                return true;
            case BoundNodeKind.OpenStatement when value is BoundOpenStatement node:
                PushReference(pending, node.PathExpression);
                PushReference(pending, node.FileVariable);
                PushReference(pending, node.EncodingExpression);
                return true;
            case BoundNodeKind.PCopyStatement when value is BoundPCopyStatement node:
                PushReference(pending, node.SourcePageExpression);
                PushReference(pending, node.DestinationPageExpression);
                return true;
            case BoundNodeKind.PSetStatement when value is BoundPSetStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.ColorExpression);
                return true;
            case BoundNodeKind.PaintStatement when value is BoundPaintStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.FillColorExpression);
                PushReference(pending, node.BorderColorExpression);
                PushReference(pending, node.BackgroundExpression);
                return true;
            case BoundNodeKind.PaletteStatement when value is BoundPaletteStatement node:
                PushReference(pending, node.IndexExpression);
                PushReference(pending, node.ColorExpression);
                PushReference(pending, node.ValuesExpression);
                return true;
            case BoundNodeKind.PresentStatement when value is BoundPresentStatement:
                return true;
            case BoundNodeKind.PrintStatement when value is BoundPrintStatement node:
                PushReference(pending, node.Items);
                return true;
            case BoundNodeKind.PrintUsingStatement when value is BoundPrintUsingStatement node:
                PushReference(pending, node.FormatExpression);
                PushReference(pending, node.Items);
                return true;
            case BoundNodeKind.Program when value is BoundProgram node:
                PushReference(pending, node.GlobalStatements);
                PushReference(pending, node.Routines);
                PushReference(pending, node.Modules);
                PushReference(pending, node.EditorSymbols);
                return true;
            case BoundNodeKind.PutStatement when value is BoundPutStatement node:
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.BufferExpression);
                return true;
            case BoundNodeKind.RandomizeStatement when value is BoundRandomizeStatement node:
                PushReference(pending, node.SeedExpression);
                return true;
            case BoundNodeKind.RecordLiteralExpression when value is BoundRecordLiteralExpression node:
                PushReference(pending, node.RecordType);
                PushReference(pending, node.Initializers);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.RedimStatement when value is BoundRedimStatement node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Variable);
                PushReference(pending, node.ArrayBounds);
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                return true;
            case BoundNodeKind.ResetCameraStatement when value is BoundResetCameraStatement:
                return true;
            case BoundNodeKind.ReturnStatement when value is BoundReturnStatement node:
                PushReference(pending, node.Expression);
                return true;
            case BoundNodeKind.Routine when value is BoundRoutine node:
                PushReference(pending, node.Symbol);
                PushReference(pending, node.Statements);
                return true;
            case BoundNodeKind.ScreenStatement when value is BoundScreenStatement node:
                PushReference(pending, node.ModeExpression);
                PushReference(pending, node.ColorSwitchExpression);
                PushReference(pending, node.ActivePageExpression);
                PushReference(pending, node.VisualPageExpression);
                return true;
            case BoundNodeKind.SelectCaseStatement when value is BoundSelectCaseStatement node:
                PushReference(pending, node.TestExpression);
                PushReference(pending, node.Clauses);
                PushReference(pending, node.ElseStatements);
                return true;
            case BoundNodeKind.SetCountExpression when value is BoundSetCountExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.SetType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.SetMapTileStatement when value is BoundSetMapTileStatement node:
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.LayerIndexExpression);
                PushReference(pending, node.ColumnExpression);
                PushReference(pending, node.RowExpression);
                PushReference(pending, node.TilesetIndexExpression);
                PushReference(pending, node.TileIndexExpression);
                PushReference(pending, node.FlagsExpression);
                return true;
            case BoundNodeKind.SetMethodCallExpression when value is BoundSetMethodCallExpression node:
                PushReference(pending, node.Target);
                PushReference(pending, node.Value);
                PushReference(pending, node.SetType);
                PushReference(pending, node.ResultType);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.SleepStatement when value is BoundSleepStatement node:
                PushReference(pending, node.DurationExpression);
                return true;
            case BoundNodeKind.SmoothStatement when value is BoundSmoothStatement:
                return true;
            case BoundNodeKind.TryStatement when value is BoundTryStatement node:
                PushReference(pending, node.Statements);
                PushReference(pending, node.CatchVariable);
                PushReference(pending, node.CatchStatements);
                PushReference(pending, node.FinallyStatements);
                return true;
            case BoundNodeKind.TypeConstructorExpression when value is BoundTypeConstructorExpression node:
                PushReference(pending, node.RecordType);
                PushReference(pending, node.Constructor);
                PushReference(pending, node.Arguments);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.UnaryExpression when value is BoundUnaryExpression node:
                PushReference(pending, node.Operand);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.VariableDeclarationStatement when value is BoundVariableDeclarationStatement node:
                PushReference(pending, node.Variable);
                PushReference(pending, node.Initializer);
                PushReference(pending, node.ArrayBounds);
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                return true;
            case BoundNodeKind.VariableDeclarationsStatement when value is BoundVariableDeclarationsStatement node:
                PushReference(pending, node.Declarations);
                return true;
            case BoundNodeKind.VariableExpression when value is BoundVariableExpression node:
                PushReference(pending, node.Variable);
                PushReference(pending, node.Type);
                return true;
            case BoundNodeKind.ViewPrintStatement when value is BoundViewPrintStatement node:
                PushReference(pending, node.TopExpression);
                PushReference(pending, node.BottomExpression);
                return true;
            case BoundNodeKind.ViewStatement when value is BoundViewStatement node:
                PushReference(pending, node.LeftExpression);
                PushReference(pending, node.TopExpression);
                PushReference(pending, node.RightExpression);
                PushReference(pending, node.BottomExpression);
                PushReference(pending, node.FillColorExpression);
                PushReference(pending, node.BorderColorExpression);
                return true;
            case BoundNodeKind.ViewportStatement when value is BoundViewportStatement node:
                PushReference(pending, node.LeftExpression);
                PushReference(pending, node.TopExpression);
                PushReference(pending, node.RightExpression);
                PushReference(pending, node.BottomExpression);
                return true;
            case BoundNodeKind.WhileStatement when value is BoundWhileStatement node:
                PushReference(pending, node.Condition);
                PushReference(pending, node.Statements);
                return true;
            case BoundNodeKind.WindowStatement when value is BoundWindowStatement node:
                PushReference(pending, node.LeftExpression);
                PushReference(pending, node.TopExpression);
                PushReference(pending, node.RightExpression);
                PushReference(pending, node.BottomExpression);
                return true;
            default:
                return false;
        }
    }

    private static bool PushBoundContainerChildren(object value, Stack<object> pending)
    {
        switch (value)
        {
            case BoundArrayBound node:
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                return true;
            case BoundCaseComparisonSelector node:
                PushReference(pending, node.Expression);
                return true;
            case BoundCaseRangeSelector node:
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                return true;
            case BoundCaseValueSelector node:
                PushReference(pending, node.Expression);
                return true;
            case BoundInRangeItem node:
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.UpperBound);
                return true;
            case BoundInValueItem node:
                PushReference(pending, node.Value);
                return true;
            case BoundInterpolatedStringPart node:
                PushReference(pending, node.Expression);
                return true;
            case BoundPrintItem node:
                PushReference(pending, node.Expression);
                return true;
            case BoundRecordLiteralFieldInitializer node:
                PushReference(pending, node.Field);
                PushReference(pending, node.Expression);
                return true;
            case BoundScope node:
                PushReference(pending, node.EnclosingScope);
                PushReference(pending, node.VariableParent);
                PushReference(pending, node.FunctionParent);
                return true;
            case BoundSelectCaseClause node:
                PushReference(pending, node.Selectors);
                PushReference(pending, node.Statements);
                return true;
            default:
                return false;
        }
    }
}
