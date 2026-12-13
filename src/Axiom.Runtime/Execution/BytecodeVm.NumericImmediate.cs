using Axiom.Semantics;
using Axiom.Runtime.Builtins;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    // Только успешные скалярные случаи; ошибки и неподходящие теги остаются
    // на исходном пути, который формирует диагностики и координаты.
    private static bool TryHandleNumericImmediate(BytecodeCallFrame frame, BuiltinFunctionId id, int count)
    {
        var stack = frame.EvaluationStack;
        if (count < 1 || stack.Count < count) return false;
        var top = stack.PeekVmValue();
        if (count == 1)
        {
            switch (id)
            {
                case BuiltinFunctionId.Val:
                    if (top.Kind == VmValueKind.Object && top.Object is { } text && text.Type == TypeSymbol.String)
                    {
                        stack.ReplaceTopWithDouble(BuiltinStringHelpers.ParseVal(GetStringUnchecked(text)));
                        return true;
                    }
                    return false;
                case BuiltinFunctionId.CDbl:
                    switch (top.Kind)
                    {
                        case VmValueKind.Integer: stack.ReplaceTopWithDouble(top.Integer); return true;
                        case VmValueKind.Long: stack.ReplaceTopWithDouble(top.Long); return true;
                        case VmValueKind.Double: return true;
                        case VmValueKind.Decimal: stack.ReplaceTopWithDouble((double)top.Decimal); return true;
                        default: return false;
                    }
                case BuiltinFunctionId.CDec:
                    switch (top.Kind)
                    {
                        case VmValueKind.Integer: stack.ReplaceTopWithDecimal(top.Integer); return true;
                        case VmValueKind.Long: stack.ReplaceTopWithDecimal(top.Long); return true;
                        case VmValueKind.Decimal: return true;
                        case VmValueKind.Double:
                            try { stack.ReplaceTopWithDecimal(checked((decimal)top.Double)); return true; }
                            catch (OverflowException) { return false; }
                        default: return false;
                    }
                case BuiltinFunctionId.Int:
                    decimal floor;
                    switch (top.Kind)
                    {
                        case VmValueKind.Integer: return true;
                        case VmValueKind.Long: floor = top.Long; break;
                        case VmValueKind.Decimal: floor = decimal.Floor(top.Decimal); break;
                        case VmValueKind.Double:
                            var d = Math.Floor(top.Double);
                            if (!double.IsFinite(d) || d < int.MinValue || d > int.MaxValue) return false;
                            stack.ReplaceTopWithInteger((int)d);
                            return true;
                        default: return false;
                    }
                    if (floor < int.MinValue || floor > int.MaxValue) return false;
                    stack.ReplaceTopWithInteger((int)floor);
                    return true;
                case BuiltinFunctionId.Sgn:
                    int sign;
                    switch (top.Kind)
                    {
                        case VmValueKind.Integer: sign = Math.Sign(top.Integer); break;
                        case VmValueKind.Long: sign = Math.Sign(top.Long); break;
                        case VmValueKind.Decimal: sign = Math.Sign(top.Decimal); break;
                        case VmValueKind.Double when !double.IsNaN(top.Double): sign = Math.Sign(top.Double); break;
                        default: return false;
                    }
                    stack.ReplaceTopWithInteger(sign);
                    return true;
                case BuiltinFunctionId.Floor:
                case BuiltinFunctionId.Ceil:
                case BuiltinFunctionId.Round:
                case BuiltinFunctionId.Fix:
                    if (top.Kind is VmValueKind.Integer or VmValueKind.Long) return true;
                    if (top.Kind == VmValueKind.Decimal)
                    {
                        var v = top.Decimal;
                        stack.ReplaceTopWithDecimal(id switch
                        {
                            BuiltinFunctionId.Floor => decimal.Floor(v),
                            BuiltinFunctionId.Ceil => decimal.Ceiling(v),
                            BuiltinFunctionId.Round => decimal.Round(v, 0, MidpointRounding.AwayFromZero),
                            _ => decimal.Truncate(v)
                        });
                        return true;
                    }
                    if (top.Kind == VmValueKind.Double && double.IsFinite(top.Double))
                    {
                        var v = top.Double;
                        stack.ReplaceTopWithDouble(id switch
                        {
                            BuiltinFunctionId.Floor => Math.Floor(v),
                            BuiltinFunctionId.Ceil => Math.Ceiling(v),
                            BuiltinFunctionId.Round => Math.Round(v, 0, MidpointRounding.AwayFromZero),
                            _ => Math.Truncate(v)
                        });
                        return true;
                    }
                    return false;
                default: return false;
            }
        }
        if (count == 2 && id == BuiltinFunctionId.SetSign)
        {
            bool negative;
            switch (top.Kind)
            {
                case VmValueKind.Integer: negative = top.Integer < 0; break;
                case VmValueKind.Long: negative = top.Long < 0; break;
                case VmValueKind.Double: negative = double.IsNegative(top.Double); break;
                case VmValueKind.Decimal: negative = decimal.IsNegative(top.Decimal); break;
                default: return false;
            }
            var value = stack.PeekVmValue(1);
            VmValue result;
            try
            {
                switch (value.Kind)
                {
                    case VmValueKind.Integer: result = VmValue.FromInteger(BuiltinNumericHelpers.ApplySign(value.Integer, negative)); break;
                    case VmValueKind.Long: result = VmValue.FromLong(BuiltinNumericHelpers.ApplySign(value.Long, negative)); break;
                    case VmValueKind.Decimal: result = VmValue.FromDecimal(BuiltinNumericHelpers.ApplySign(value.Decimal, negative)); break;
                    case VmValueKind.Double when double.IsFinite(value.Double):
                        result = VmValue.FromDouble(BuiltinNumericHelpers.ApplySign(value.Double, negative)); break;
                    default: return false;
                }
            }
            catch (OverflowException) { return false; }
            stack.DiscardTop(2);
            stack.PushVmValue(result);
            return true;
        }

        if (count == 2 && id is BuiltinFunctionId.Pow or BuiltinFunctionId.Atn2 or BuiltinFunctionId.Hypot)
        {
            if (!stack.TryGetDoubleOperands(out var a, out var b)
                || !double.IsFinite(a) || !double.IsFinite(b)) return false;
            var result = id switch
            {
                BuiltinFunctionId.Pow => Math.Pow(a, b),
                BuiltinFunctionId.Hypot => StableHypot.Compute(a, b),
                _ => Math.Atan2(a, b)
            };
            if (!double.IsFinite(result)) return false;
            stack.ReplaceDoubleOperands(result);
            return true;
        }
        if (count == 2 && id is BuiltinFunctionId.Min or BuiltinFunctionId.Max)
        {
            var left = stack.PeekVmValue(1);
            if (!TryComparePackedNumeric(left, top, out var compare)) return false;
            var selected = (id == BuiltinFunctionId.Min ? compare <= 0 : compare >= 0) ? left : top;
            stack.DiscardTop(2);
            stack.PushVmValue(selected);
            return true;
        }
        if (count == 3 && id == BuiltinFunctionId.Clamp)
        {
            var value = stack.PeekVmValue(2);
            var low = stack.PeekVmValue(1);
            if (!TryComparePackedNumeric(low, top, out var bounds) || bounds > 0
                || !TryComparePackedNumeric(value, low, out var lower)
                || !TryComparePackedNumeric(value, top, out var upper)) return false;
            var selected = lower < 0 ? low : upper > 0 ? top : value;
            stack.DiscardTop(3);
            stack.PushVmValue(selected);
            return true;
        }
        return false;
    }

    private static bool TryComparePackedNumeric(VmValue left, VmValue right, out int comparison)
    {
        comparison = 0;
        if (left.Kind != right.Kind) return false;
        switch (left.Kind)
        {
            case VmValueKind.Integer: comparison = left.Integer.CompareTo(right.Integer); return true;
            case VmValueKind.Long: comparison = left.Long.CompareTo(right.Long); return true;
            case VmValueKind.Decimal: comparison = decimal.Compare(left.Decimal, right.Decimal); return true;
            case VmValueKind.Double when double.IsFinite(left.Double) && double.IsFinite(right.Double):
                comparison = left.Double.CompareTo(right.Double); return true;
            default: return false;
        }
    }
}
