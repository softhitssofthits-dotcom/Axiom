using Axiom.Syntax;

namespace Axiom.Semantics;

public static partial class BoundTreeTraversal
{
    private static bool PushSyntaxChildren(SyntaxNode value, Stack<object> pending)
    {
        // У токена Kind обозначает лексему, а не класс синтаксического узла.
        if (value is SyntaxToken token)
        {
            PushReference(pending, token.Value);
            return true;
        }

        switch (value.Kind)
        {
            case SyntaxKind.ArrayAccessExpression when value is ArrayAccessExpressionSyntax node:
                PushReference(pending, node.Target);
                PushReference(pending, node.OpenBracketToken);
                PushReference(pending, node.Indices);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseBracketToken);
                return true;
            case SyntaxKind.ArrayBounds when value is ArrayBoundsSyntax node:
                PushReference(pending, node.OpenDelimiterToken);
                PushReference(pending, node.Dimensions);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.EndExpression);
                PushReference(pending, node.CloseDelimiterToken);
                return true;
            case SyntaxKind.ArrayDimension when value is ArrayDimensionSyntax node:
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.EndExpression);
                return true;
            case SyntaxKind.ArrayLiteralExpression when value is ArrayLiteralExpressionSyntax node:
                PushReference(pending, node.OpenBracketToken);
                PushReference(pending, node.Items);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseBracketToken);
                return true;
            case SyntaxKind.ArrayType when value is ArrayTypeSyntax node:
                PushReference(pending, node.ElementType);
                PushReference(pending, node.OpenDelimiterToken);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseDelimiterToken);
                return true;
            case SyntaxKind.AssignmentStatement when value is AssignmentStatementSyntax node:
                PushReference(pending, node.Target);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.BeginFrameStatement when value is BeginFrameStatementSyntax node:
                PushReference(pending, node.BeginFrameKeyword);
                return true;
            case SyntaxKind.BinaryExpression when value is BinaryExpressionSyntax node:
                PushReference(pending, node.Left);
                PushReference(pending, node.OperatorToken);
                PushReference(pending, node.Right);
                return true;
            case SyntaxKind.LambdaExpression when value is LambdaExpressionSyntax node:
                PushReference(pending, node.FunctionKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Parameters);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.AsKeyword);
                PushReference(pending, node.ReturnType);
                PushReference(pending, node.ArrowToken);
                PushReference(pending, node.Body);
                return true;
            case SyntaxKind.CallExpression when value is CallExpressionSyntax node:
                PushReference(pending, node.Target);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Arguments);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.CameraStatement when value is CameraStatementSyntax node:
                PushReference(pending, node.CameraKeyword);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.YExpression);
                return true;
            case SyntaxKind.CanvasStatement when value is CanvasStatementSyntax node:
                PushReference(pending, node.CanvasKeyword);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.HeightExpression);
                return true;
            case SyntaxKind.CaseComparisonSelector when value is CaseComparisonSelectorSyntax node:
                PushReference(pending, node.IsKeyword);
                PushReference(pending, node.OperatorToken);
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.CaseElseClause when value is CaseElseClauseSyntax node:
                PushReference(pending, node.CaseKeyword);
                PushReference(pending, node.ElseKeyword);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.CaseRangeSelector when value is CaseRangeSelectorSyntax node:
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.EndExpression);
                return true;
            case SyntaxKind.CaseValueSelector when value is CaseValueSelectorSyntax node:
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.CatchClause when value is CatchClauseSyntax node:
                PushReference(pending, node.CatchKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.CircleStatement when value is CircleStatementSyntax node:
                PushReference(pending, node.CircleKeyword);
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.CenterPoint);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.ColorCommaToken);
                PushReference(pending, node.ColorExpression);
                PushReference(pending, node.StartCommaToken);
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.EndCommaToken);
                PushReference(pending, node.EndExpression);
                PushReference(pending, node.AspectCommaToken);
                PushReference(pending, node.AspectExpression);
                return true;
            case SyntaxKind.CloseStatement when value is CloseStatementSyntax node:
                PushReference(pending, node.CloseKeyword);
                PushReference(pending, node.FileIdentifier);
                return true;
            case SyntaxKind.ClsStatement when value is ClsStatementSyntax node:
                PushReference(pending, node.ClsKeyword);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.ColorStatement when value is ColorStatementSyntax node:
                PushReference(pending, node.ColorKeyword);
                PushReference(pending, node.ForegroundExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.BackgroundExpression);
                PushReference(pending, node.TransparentKeyword);
                return true;
            case SyntaxKind.ConstStatement when value is ConstStatementSyntax node:
                PushReference(pending, node.ConstKeyword);
                PushReference(pending, node.Declaration);
                return true;
            case SyntaxKind.ConstantDeclaration when value is ConstantDeclarationSyntax node:
                PushReference(pending, node.Identifier);
                PushReference(pending, node.TypeClause);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.Initializer);
                PushReference(pending, node.ArrayBounds);
                return true;
            case SyntaxKind.ContinueDoStatement when value is ContinueDoStatementSyntax node:
                PushReference(pending, node.ContinueKeyword);
                PushReference(pending, node.DoKeyword);
                return true;
            case SyntaxKind.ContinueForStatement when value is ContinueForStatementSyntax node:
                PushReference(pending, node.ContinueKeyword);
                PushReference(pending, node.ForKeyword);
                return true;
            case SyntaxKind.ContinueWhileStatement when value is ContinueWhileStatementSyntax node:
                PushReference(pending, node.ContinueKeyword);
                PushReference(pending, node.WhileKeyword);
                return true;
            case SyntaxKind.DictionaryType when value is DictionaryTypeSyntax node:
                PushReference(pending, node.DictionaryKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.KeyType);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ValueType);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.DimStatement when value is DimStatementSyntax node:
                PushReference(pending, node.DimKeyword);
                PushReference(pending, node.Declarations);
                PushReference(pending, node.CommaTokens);
                return true;
            case SyntaxKind.DoLoopConditionClause when value is DoLoopConditionClauseSyntax node:
                PushReference(pending, node.Keyword);
                PushReference(pending, node.Condition);
                return true;
            case SyntaxKind.DoLoopStatement when value is DoLoopStatementSyntax node:
                PushReference(pending, node.DoKeyword);
                PushReference(pending, node.LeadingCondition);
                PushReference(pending, node.Statements);
                PushReference(pending, node.LoopKeyword);
                PushReference(pending, node.TrailingCondition);
                return true;
            case SyntaxKind.DrawCircleStatement when value is DrawCircleStatementSyntax node:
                PushReference(pending, node.DrawCircleKeyword);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.RadiusCommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.DrawImageStatement when value is DrawImageStatementSyntax node:
                PushReference(pending, node.DrawImageKeyword);
                PushReference(pending, node.ImageExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthCommaToken);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightCommaToken);
                PushReference(pending, node.HeightExpression);
                return true;
            case SyntaxKind.DrawLineStatement when value is DrawLineStatementSyntax node:
                PushReference(pending, node.DrawLineKeyword);
                PushReference(pending, node.X1Expression);
                PushReference(pending, node.X1CommaToken);
                PushReference(pending, node.Y1Expression);
                PushReference(pending, node.Y1CommaToken);
                PushReference(pending, node.X2Expression);
                PushReference(pending, node.X2CommaToken);
                PushReference(pending, node.Y2Expression);
                PushReference(pending, node.Y2CommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.DrawRectStatement when value is DrawRectStatementSyntax node:
                PushReference(pending, node.DrawRectKeyword);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.WidthCommaToken);
                PushReference(pending, node.HeightExpression);
                PushReference(pending, node.HeightCommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.DrawSpriteStatement when value is DrawSpriteStatementSyntax node:
                PushReference(pending, node.DrawSpriteKeyword);
                PushReference(pending, node.SpriteExpression);
                PushReference(pending, node.FrameCommaToken);
                PushReference(pending, node.FrameExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.WidthCommaToken);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.HeightCommaToken);
                PushReference(pending, node.HeightExpression);
                return true;
            case SyntaxKind.DrawStatement when value is DrawStatementSyntax node:
                PushReference(pending, node.DrawKeyword);
                PushReference(pending, node.CommandExpression);
                return true;
            case SyntaxKind.DrawTextStatement when value is DrawTextStatementSyntax node:
                PushReference(pending, node.DrawTextKeyword);
                PushReference(pending, node.TextExpression);
                PushReference(pending, node.TextCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.DrawTileLayerStatement when value is DrawTileLayerStatementSyntax node:
                PushReference(pending, node.DrawTileLayerKeyword);
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.LayerIndexCommaToken);
                PushReference(pending, node.LayerIndexExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.YExpression);
                return true;
            case SyntaxKind.DrawTileStatement when value is DrawTileStatementSyntax node:
                PushReference(pending, node.DrawTileKeyword);
                PushReference(pending, node.TilesetExpression);
                PushReference(pending, node.TileIndexCommaToken);
                PushReference(pending, node.TileIndexExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.YExpression);
                return true;
            case SyntaxKind.DrawTilemapStatement when value is DrawTilemapStatementSyntax node:
                PushReference(pending, node.DrawTilemapKeyword);
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.YExpression);
                return true;
            case SyntaxKind.ElseClause when value is ElseClauseSyntax node:
                PushReference(pending, node.ElseKeyword);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.ElseIfClause when value is ElseIfClauseSyntax node:
                PushReference(pending, node.ElseIfKeyword);
                PushReference(pending, node.Condition);
                PushReference(pending, node.ThenKeyword);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.EraseStatement when value is EraseStatementSyntax node:
                PushReference(pending, node.EraseKeyword);
                PushReference(pending, node.Target);
                PushReference(pending, node.Identifier);
                return true;
            case SyntaxKind.ErrorExpression when value is ErrorExpressionSyntax node:
                PushReference(pending, node.Token);
                return true;
            case SyntaxKind.ErrorStatement when value is ErrorStatementSyntax node:
                PushReference(pending, node.ErrorKeyword);
                PushReference(pending, node.CodeExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.MessageExpression);
                return true;
            case SyntaxKind.ExitDoStatement when value is ExitDoStatementSyntax node:
                PushReference(pending, node.ExitKeyword);
                PushReference(pending, node.DoKeyword);
                return true;
            case SyntaxKind.ExitForStatement when value is ExitForStatementSyntax node:
                PushReference(pending, node.ExitKeyword);
                PushReference(pending, node.ForKeyword);
                return true;
            case SyntaxKind.ExpressionStatement when value is ExpressionStatementSyntax node:
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.FieldAccessExpression when value is FieldAccessExpressionSyntax node:
                PushReference(pending, node.Target);
                PushReference(pending, node.DotToken);
                PushReference(pending, node.Identifier);
                return true;
            case SyntaxKind.FillCircleStatement when value is FillCircleStatementSyntax node:
                PushReference(pending, node.FillCircleKeyword);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.RadiusExpression);
                PushReference(pending, node.RadiusCommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.FillRectStatement when value is FillRectStatementSyntax node:
                PushReference(pending, node.FillRectKeyword);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.XCommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.YCommaToken);
                PushReference(pending, node.WidthExpression);
                PushReference(pending, node.WidthCommaToken);
                PushReference(pending, node.HeightExpression);
                PushReference(pending, node.HeightCommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.FinallyClause when value is FinallyClauseSyntax node:
                PushReference(pending, node.FinallyKeyword);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.FixedLengthStringType when value is FixedLengthStringTypeSyntax node:
                PushReference(pending, node.StringKeyword);
                PushReference(pending, node.StarToken);
                PushReference(pending, node.LengthExpression);
                return true;
            case SyntaxKind.ForEachStatement when value is ForEachStatementSyntax node:
                PushReference(pending, node.ForKeyword);
                PushReference(pending, node.EachKeyword);
                PushReference(pending, node.ByRefKeyword);
                PushReference(pending, node.ByValKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.TypeClause);
                PushReference(pending, node.InKeyword);
                PushReference(pending, node.SourceExpression);
                PushReference(pending, node.Statements);
                PushReference(pending, node.NextKeyword);
                PushReference(pending, node.NextCounterIdentifier);
                return true;
            case SyntaxKind.ForStatement when value is ForStatementSyntax node:
                PushReference(pending, node.ForKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.StartExpression);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.EndExpression);
                PushReference(pending, node.StepClause);
                PushReference(pending, node.Statements);
                PushReference(pending, node.NextKeyword);
                PushReference(pending, node.NextCounterIdentifier);
                return true;
            case SyntaxKind.FunctionDeclaration when value is FunctionDeclarationSyntax node:
                PushReference(pending, node.VisibilityKeyword);
                PushReference(pending, node.FunctionKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Parameters);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.ReturnType);
                PushReference(pending, node.Statements);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndFunctionKeyword);
                return true;
            case SyntaxKind.FunctionType when value is FunctionTypeSyntax node:
                PushReference(pending, node.FunctionKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.ParameterPassingKeywords);
                PushReference(pending, node.ParameterTypes);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.AsKeyword);
                PushReference(pending, node.ReturnType);
                return true;
            case SyntaxKind.GetStatement when value is GetStatementSyntax node:
                PushReference(pending, node.GetKeyword);
                PushReference(pending, node.StartStepKeyword);
                PushReference(pending, node.StartPoint);
                PushReference(pending, node.MinusToken);
                PushReference(pending, node.EndStepKeyword);
                PushReference(pending, node.EndPoint);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.BufferExpression);
                return true;
            case SyntaxKind.GlobalStatement when value is GlobalStatementSyntax node:
                PushReference(pending, node.Statement);
                return true;
            case SyntaxKind.GraphicsPoint when value is GraphicsPointSyntax node:
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.XExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.YExpression);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.IfStatement when value is IfStatementSyntax node:
                PushReference(pending, node.IfKeyword);
                PushReference(pending, node.Condition);
                PushReference(pending, node.ThenKeyword);
                PushReference(pending, node.Statements);
                PushReference(pending, node.ElseIfClauses);
                PushReference(pending, node.ElseClause);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndIfKeyword);
                return true;
            case SyntaxKind.ImportStatement when value is ImportStatementSyntax node:
                PushReference(pending, node.ImportKeyword);
                PushReference(pending, node.NameToken);
                return true;
            case SyntaxKind.DataStatement or SyntaxKind.ReadStatement or SyntaxKind.RestoreStatement when value is DataReadRestoreSyntax node:
                PushReference(pending, node.Keyword);
                PushReference(pending, node.Items);
                PushReference(pending, node.Commas);
                return true;
            case SyntaxKind.InputStatement when value is InputStatementSyntax node:
                PushReference(pending, node.InputKeyword);
                PushReference(pending, node.PromptToken);
                PushReference(pending, node.PromptSeparatorToken);
                PushReference(pending, node.Identifiers);
                PushReference(pending, node.CommaTokens);
                return true;
            case SyntaxKind.InterpolatedStringExpressionPart when value is InterpolatedStringExpressionPartSyntax node:
                PushReference(pending, node.OpenBraceToken);
                PushReference(pending, node.Expression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.AlignmentToken);
                PushReference(pending, node.ColonToken);
                PushReference(pending, node.FormatSpecifierToken);
                PushReference(pending, node.CloseBraceToken);
                return true;
            case SyntaxKind.InterpolatedStringExpression when value is InterpolatedStringExpressionSyntax node:
                PushReference(pending, node.StartToken);
                PushReference(pending, node.Parts);
                PushReference(pending, node.EndToken);
                return true;
            case SyntaxKind.InterpolatedStringTextPart when value is InterpolatedStringTextPartSyntax node:
                PushReference(pending, node.TextToken);
                return true;
            case SyntaxKind.LineStatement when value is LineStatementSyntax node:
                PushReference(pending, node.LineKeyword);
                PushReference(pending, node.StartStepKeyword);
                PushReference(pending, node.StartPoint);
                PushReference(pending, node.MinusToken);
                PushReference(pending, node.EndStepKeyword);
                PushReference(pending, node.EndPoint);
                PushReference(pending, node.ColorCommaToken);
                PushReference(pending, node.ColorExpression);
                PushReference(pending, node.BoxCommaToken);
                PushReference(pending, node.BoxToken);
                return true;
            case SyntaxKind.LiteralExpression when value is LiteralExpressionSyntax node:
                PushReference(pending, node.LiteralToken);
                return true;
            case SyntaxKind.LocalFunctionDeclarationStatement when value is LocalFunctionDeclarationStatementSyntax node:
                PushReference(pending, node.Declaration);
                return true;
            case SyntaxKind.LocalSubDeclarationStatement when value is LocalSubDeclarationStatementSyntax node:
                PushReference(pending, node.Declaration);
                return true;
            case SyntaxKind.LocateStatement when value is LocateStatementSyntax node:
                PushReference(pending, node.LocateKeyword);
                PushReference(pending, node.RowExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ColumnExpression);
                return true;
            case SyntaxKind.ModuleStatement when value is ModuleStatementSyntax node:
                PushReference(pending, node.VisibilityKeyword);
                PushReference(pending, node.Statement);
                return true;
            case SyntaxKind.NameExpression when value is NameExpressionSyntax node:
                PushReference(pending, node.IdentifierToken);
                return true;
            case SyntaxKind.NamedArgumentExpression when value is NamedArgumentExpressionSyntax node:
                PushReference(pending, node.IdentifierToken);
                PushReference(pending, node.ColonEqualsToken);
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.NamedType when value is NamedTypeSyntax node:
                PushReference(pending, node.TypeToken);
                return true;
            case SyntaxKind.OnTimerStatement when value is OnTimerStatementSyntax node:
                PushReference(pending, node.OnKeyword);
                PushReference(pending, node.TimerIdentifier);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.IntervalExpression);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ActionToken);
                return true;
            case SyntaxKind.OnKeyStatement when value is OnKeyStatementSyntax node:
                PushReference(pending, node.OnKeyword);
                PushReference(pending, node.KeyKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.KeyExpression);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ActionToken);
                return true;
            case SyntaxKind.OnMouseStatement when value is OnMouseStatementSyntax node:
                PushReference(pending, node.OnKeyword);
                PushReference(pending, node.MouseKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.ButtonExpression);
                PushReference(pending, node.TargetCommaToken);
                PushReference(pending, node.EventExpression);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ActionToken);
                return true;
            case SyntaxKind.OpenStatement when value is OpenStatementSyntax node:
                PushReference(pending, node.OpenKeyword);
                PushReference(pending, node.PathExpression);
                PushReference(pending, node.ForKeyword);
                PushReference(pending, node.ModeKeyword);
                PushReference(pending, node.AsKeyword);
                PushReference(pending, node.FileIdentifier);
                PushReference(pending, node.UsingKeyword);
                PushReference(pending, node.EncodingExpression);
                return true;
            case SyntaxKind.PCopyStatement when value is PCopyStatementSyntax node:
                PushReference(pending, node.PCopyKeyword);
                PushReference(pending, node.SourcePageExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.DestinationPageExpression);
                return true;
            case SyntaxKind.PSetStatement when value is PSetStatementSyntax node:
                PushReference(pending, node.Keyword);
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.Point);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.PaintStatement when value is PaintStatementSyntax node:
                PushReference(pending, node.PaintKeyword);
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.Point);
                PushReference(pending, node.FillCommaToken);
                PushReference(pending, node.FillColorExpression);
                PushReference(pending, node.BorderCommaToken);
                PushReference(pending, node.BorderColorExpression);
                PushReference(pending, node.BackgroundCommaToken);
                PushReference(pending, node.BackgroundExpression);
                return true;
            case SyntaxKind.PaletteStatement when value is PaletteStatementSyntax node:
                PushReference(pending, node.PaletteKeyword);
                PushReference(pending, node.UsingKeyword);
                PushReference(pending, node.ValuesExpression);
                PushReference(pending, node.IndexExpression);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.ColorExpression);
                return true;
            case SyntaxKind.Parameter when value is ParameterSyntax node:
                PushReference(pending, node.PassingKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.TypeClause);
                PushReference(pending, node.ArrayBounds);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.DefaultValue);
                return true;
            case SyntaxKind.ParenthesizedExpression when value is ParenthesizedExpressionSyntax node:
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Expression);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.PresentStatement when value is PresentStatementSyntax node:
                PushReference(pending, node.PresentKeyword);
                return true;
            case SyntaxKind.PrintItem when value is PrintItemSyntax node:
                PushReference(pending, node.Expression);
                PushReference(pending, node.SeparatorToken);
                return true;
            case SyntaxKind.PrintStatement when value is PrintStatementSyntax node:
                PushReference(pending, node.PrintKeyword);
                PushReference(pending, node.Items);
                return true;
            case SyntaxKind.PrintUsingStatement when value is PrintUsingStatementSyntax node:
                PushReference(pending, node.PrintKeyword);
                PushReference(pending, node.UsingKeyword);
                PushReference(pending, node.FormatExpression);
                PushReference(pending, node.FormatSeparatorToken);
                PushReference(pending, node.Items);
                return true;
            case SyntaxKind.Program when value is ProgramSyntax node:
                PushReference(pending, node.Members);
                PushReference(pending, node.EndOfFileToken);
                return true;
            case SyntaxKind.PutStatement when value is PutStatementSyntax node:
                PushReference(pending, node.PutKeyword);
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.Point);
                PushReference(pending, node.CommaToken);
                PushReference(pending, node.BufferExpression);
                PushReference(pending, node.ActionCommaToken);
                PushReference(pending, node.ActionToken);
                return true;
            case SyntaxKind.RandomizeStatement when value is RandomizeStatementSyntax node:
                PushReference(pending, node.RandomizeKeyword);
                PushReference(pending, node.SeedExpression);
                return true;
            case SyntaxKind.RangeExpression when value is RangeExpressionSyntax node:
                PushReference(pending, node.LowerBound);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.UpperBound);
                return true;
            case SyntaxKind.RedimStatement when value is RedimStatementSyntax node:
                PushReference(pending, node.RedimKeyword);
                PushReference(pending, node.PreserveKeyword);
                PushReference(pending, node.Target);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.ArrayBounds);
                return true;
            case SyntaxKind.ResetCameraStatement when value is ResetCameraStatementSyntax node:
                PushReference(pending, node.ResetCameraKeyword);
                return true;
            case SyntaxKind.ReturnStatement when value is ReturnStatementSyntax node:
                PushReference(pending, node.ReturnKeyword);
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.ScreenStatement when value is ScreenStatementSyntax node:
                PushReference(pending, node.ScreenKeyword);
                PushReference(pending, node.ModeExpression);
                PushReference(pending, node.ColorSwitchCommaToken);
                PushReference(pending, node.ColorSwitchExpression);
                PushReference(pending, node.ActivePageCommaToken);
                PushReference(pending, node.ActivePageExpression);
                PushReference(pending, node.VisualPageCommaToken);
                PushReference(pending, node.VisualPageExpression);
                return true;
            case SyntaxKind.SelectCaseClause when value is SelectCaseClauseSyntax node:
                PushReference(pending, node.CaseKeyword);
                PushReference(pending, node.Selectors);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.Statements);
                return true;
            case SyntaxKind.SelectCaseStatement when value is SelectCaseStatementSyntax node:
                PushReference(pending, node.SelectKeyword);
                PushReference(pending, node.CaseKeyword);
                PushReference(pending, node.TestExpression);
                PushReference(pending, node.Clauses);
                PushReference(pending, node.CaseElseClause);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndSelectKeyword);
                return true;
            case SyntaxKind.SetConstructorExpression when value is SetConstructorExpressionSyntax node:
                PushReference(pending, node.OpenBracketToken);
                PushReference(pending, node.Items);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseBracketToken);
                return true;
            case SyntaxKind.SetMapTileStatement when value is SetMapTileStatementSyntax node:
                PushReference(pending, node.SetMapTileKeyword);
                PushReference(pending, node.TilemapExpression);
                PushReference(pending, node.LayerIndexCommaToken);
                PushReference(pending, node.LayerIndexExpression);
                PushReference(pending, node.ColumnCommaToken);
                PushReference(pending, node.ColumnExpression);
                PushReference(pending, node.RowCommaToken);
                PushReference(pending, node.RowExpression);
                PushReference(pending, node.TilesetIndexCommaToken);
                PushReference(pending, node.TilesetIndexExpression);
                PushReference(pending, node.TileIndexCommaToken);
                PushReference(pending, node.TileIndexExpression);
                PushReference(pending, node.FlagsCommaToken);
                PushReference(pending, node.FlagsExpression);
                return true;
            case SyntaxKind.SetType when value is SetTypeSyntax node:
                PushReference(pending, node.SetKeyword);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.ElementType);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.SleepStatement when value is SleepStatementSyntax node:
                PushReference(pending, node.SleepKeyword);
                PushReference(pending, node.DurationExpression);
                return true;
            case SyntaxKind.SmoothStatement when value is SmoothStatementSyntax node:
                PushReference(pending, node.SmoothKeyword);
                PushReference(pending, node.ModeKeyword);
                return true;
            case SyntaxKind.StepClause when value is StepClauseSyntax node:
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.Expression);
                return true;
            case SyntaxKind.StepDirectionArgumentExpression when value is StepDirectionArgumentExpressionSyntax node:
                PushReference(pending, node.StepKeyword);
                PushReference(pending, node.Value);
                return true;
            case SyntaxKind.SubDeclaration when value is SubDeclarationSyntax node:
                PushReference(pending, node.VisibilityKeyword);
                PushReference(pending, node.SubKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Parameters);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.CloseParenToken);
                PushReference(pending, node.Statements);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndSubKeyword);
                return true;
            case SyntaxKind.TryStatement when value is TryStatementSyntax node:
                PushReference(pending, node.TryKeyword);
                PushReference(pending, node.Statements);
                PushReference(pending, node.CatchClause);
                PushReference(pending, node.FinallyClause);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndTryKeyword);
                return true;
            case SyntaxKind.TupleExpression when value is TupleExpressionSyntax node:
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Elements);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.TupleType when value is TupleTypeSyntax node:
                PushReference(pending, node.OpenParenToken);
                PushReference(pending, node.Names);
                PushReference(pending, node.ElementTypes);
                PushReference(pending, node.CloseParenToken);
                return true;
            case SyntaxKind.TupleUnpackingStatement when value is TupleUnpackingStatementSyntax node:
                PushReference(pending, node.DimKeyword);
                PushReference(pending, node.Targets);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.Source);
                return true;
            case SyntaxKind.TypeClause when value is TypeClauseSyntax node:
                PushReference(pending, node.AsKeyword);
                PushReference(pending, node.Type);
                return true;
            case SyntaxKind.TypeDeclaration when value is TypeDeclarationSyntax node:
                PushReference(pending, node.VisibilityKeyword);
                PushReference(pending, node.TypeKeyword);
                PushReference(pending, node.Identifier);
                PushReference(pending, node.Fields);
                PushReference(pending, node.Methods);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndTypeKeyword);
                return true;
            case SyntaxKind.TypeField when value is TypeFieldSyntax node:
                PushReference(pending, node.Declarators);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.TypeClause);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.Initializer);
                return true;
            case SyntaxKind.UnaryExpression when value is UnaryExpressionSyntax node:
                PushReference(pending, node.OperatorToken);
                PushReference(pending, node.Operand);
                return true;
            case SyntaxKind.VariableDeclaration when value is VariableDeclarationSyntax node:
                PushReference(pending, node.Declarators);
                PushReference(pending, node.CommaTokens);
                PushReference(pending, node.TypeClause);
                PushReference(pending, node.EqualsToken);
                PushReference(pending, node.Initializer);
                return true;
            case SyntaxKind.VariableDeclarator when value is VariableDeclaratorSyntax node:
                PushReference(pending, node.Identifier);
                PushReference(pending, node.ArrayBounds);
                return true;
            case SyntaxKind.ViewPrintStatement when value is ViewPrintStatementSyntax node:
                PushReference(pending, node.ViewKeyword);
                PushReference(pending, node.PrintKeyword);
                PushReference(pending, node.TopExpression);
                PushReference(pending, node.ToKeyword);
                PushReference(pending, node.BottomExpression);
                return true;
            case SyntaxKind.ViewStatement when value is ViewStatementSyntax node:
                PushReference(pending, node.ViewKeyword);
                PushReference(pending, node.ScreenKeyword);
                PushReference(pending, node.TopLeftPoint);
                PushReference(pending, node.MinusToken);
                PushReference(pending, node.BottomRightPoint);
                PushReference(pending, node.FillCommaToken);
                PushReference(pending, node.FillColorExpression);
                PushReference(pending, node.BorderCommaToken);
                PushReference(pending, node.BorderColorExpression);
                return true;
            case SyntaxKind.ViewportStatement when value is ViewportStatementSyntax node:
                PushReference(pending, node.ViewportKeyword);
                PushReference(pending, node.TopLeftPoint);
                PushReference(pending, node.MinusToken);
                PushReference(pending, node.BottomRightPoint);
                return true;
            case SyntaxKind.WhileStatement when value is WhileStatementSyntax node:
                PushReference(pending, node.WhileKeyword);
                PushReference(pending, node.Condition);
                PushReference(pending, node.Statements);
                PushReference(pending, node.EndKeyword);
                PushReference(pending, node.EndWhileKeyword);
                return true;
            case SyntaxKind.WindowStatement when value is WindowStatementSyntax node:
                PushReference(pending, node.WindowKeyword);
                PushReference(pending, node.ScreenKeyword);
                PushReference(pending, node.TopLeftPoint);
                PushReference(pending, node.MinusToken);
                PushReference(pending, node.BottomRightPoint);
                return true;
            default:
                return false;
        }
    }
}
