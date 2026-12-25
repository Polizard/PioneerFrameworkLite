// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：364abce
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 求值上下文：把表达式里的 `ref` / `def` 解析成具体值。
    /// 由调用方（生成器/对账方）按需填，例如 "parent.radius"、"world.seed"、"node.index"。
    /// </summary>
    public sealed class TileEvalContext
    {
        private readonly Dictionary<string, double> numbers = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);

        public TileEvalContext Set(string key, double value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                numbers[key!] = value;
            }
            return this;
        }

        public TileEvalContext Set(string key, string value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                texts[key!] = value ?? "";
            }
            return this;
        }

        public bool TryGetNumber(string key, out double value)
        {
            value = 0;
            return !string.IsNullOrEmpty(key) && numbers.TryGetValue(key!, out value);
        }

        public bool TryGetText(string key, out string value)
        {
            value = "";
            return !string.IsNullOrEmpty(key) && texts.TryGetValue(key!, out value!);
        }
    }

    /// <summary>
    /// XML/JSON 里内蕴的"动态量"（2026-11-26 用户要求）。
    ///
    /// 支持的形态（JSON 例子）：
    ///   12                                  // 字面量数字
    ///   "Steel"                             // 字面量字符串
    ///   { "ref": "parent.radius" }          // 运行期数值引用
    ///   { "def": "Base_Player" }            // 名称引用（求值成字符串，由调用方解析成 Def）
    ///   { "op": "mul", "args": [ {"ref":"parent.radius"}, 3.2 ] }
    ///
    /// 为什么只做"最小四则 + 引用"：XML 需要的是"用上下文里的值算一个数"，
    /// 不是一门脚本语言。运算只有 add/mul/min/max，参数固定 2~8 个，便于校验与测试。
    /// </summary>
    public sealed class TileValue
    {
        /// <summary>字面量数字（给定时优先于其它）。</summary>
        public double? Number { get; set; }

        /// <summary>字面量字符串。</summary>
        public string? Text { get; set; }

        /// <summary>运行期数值引用键（例如 parent.radius）。</summary>
        public string? Ref { get; set; }

        /// <summary>名称引用（求值成字符串，调用方再解析成 Def）。</summary>
        public string? Def { get; set; }

        /// <summary>运算：add / mul / min / max。</summary>
        public string? Op { get; set; }

        /// <summary>运算参数（2~8 个）。</summary>
        public List<TileValue>? Args { get; set; }

        public static TileValue FromNumber(double value) => new TileValue { Number = value };

        public static TileValue FromText(string value) => new TileValue { Text = value ?? "" };

        public static TileValue FromRef(string key) => new TileValue { Ref = key };

        public static TileValue FromDef(string defName) => new TileValue { Def = defName };

        public static TileValue FromOp(string op, params TileValue[] args)
            => new TileValue { Op = op, Args = new List<TileValue>(args ?? Array.Empty<TileValue>()) };
    }

    /// <summary>求值器：纯函数，不依赖 Verse，可在 Pure.Tests 里覆盖全部路径。</summary>
    public static class TileValues
    {
        public const string MissingRef = "TileValueMissingRef";
        public const string NotNumber = "TileValueNotNumber";
        public const string BadOp = "TileValueBadOp";
        public const string BadArgs = "TileValueBadArgs";
        public const string NullValue = "TileValueNull";

        /// <summary>求值成数字。失败给稳定错误码（不抛异常）。</summary>
        public static bool TryEvaluateNumber(TileValue? value, TileEvalContext? context, out double result, out string error)
        {
            result = 0;
            error = "";
            if (value == null)
            {
                error = NullValue;
                return false;
            }
            if (value.Number.HasValue)
            {
                result = value.Number.Value;
                return double.IsFinite(result) ? true : Reject(NotNumber, out error);
            }
            if (!string.IsNullOrEmpty(value.Ref))
            {
                if (context != null && context.TryGetNumber(value.Ref!, out result))
                {
                    return true;
                }
                return Reject(MissingRef, out error);
            }
            if (value.Op != null)
            {
                return TryEvaluateOp(value, context, out result, out error);
            }
            // 文本/Def 不是数字
            return Reject(NotNumber, out error);
        }

        /// <summary>求值成文本（用于 Def 引用、世界对象名之类）。</summary>
        public static bool TryEvaluateText(TileValue? value, TileEvalContext? context, out string result, out string error)
        {
            result = "";
            error = "";
            if (value == null)
            {
                error = NullValue;
                return false;
            }
            if (value.Text != null)
            {
                result = value.Text;
                return true;
            }
            if (!string.IsNullOrEmpty(value.Def))
            {
                result = value.Def!;
                return true;
            }
            if (!string.IsNullOrEmpty(value.Ref))
            {
                if (context != null && context.TryGetText(value.Ref!, out result))
                {
                    return true;
                }
                return Reject(MissingRef, out error);
            }
            if (value.Op != null)
            {
                double number;
                string numberError;
                if (TryEvaluateNumber(value, context, out number, out numberError!))
                {
                    result = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                }
                error = numberError;
                return false;
            }
            if (value.Number.HasValue)
            {
                result = value.Number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            return Reject(NotNumber, out error);
        }

        private static bool TryEvaluateOp(TileValue value, TileEvalContext? context, out double result, out string error)
        {
            result = 0;
            error = "";
            List<TileValue>? args = value.Args;
            if (args == null || args.Count < 2 || args.Count > 8)
            {
                error = BadArgs;
                return false;
            }
            string op = value.Op ?? "";
            double accumulator;
            if (!TryEvaluateNumber(args[0], context, out accumulator, out error))
            {
                return false;
            }
            for (int i = 1; i < args.Count; i++)
            {
                double other;
                if (!TryEvaluateNumber(args[i], context, out other, out error))
                {
                    return false;
                }
                switch (op)
                {
                    case "add":
                        accumulator += other;
                        break;
                    case "mul":
                        accumulator *= other;
                        break;
                    case "min":
                        if (other < accumulator) accumulator = other;
                        break;
                    case "max":
                        if (other > accumulator) accumulator = other;
                        break;
                    default:
                        error = BadOp;
                        return false;
                }
                if (!double.IsFinite(accumulator))
                {
                    error = NotNumber;
                    return false;
                }
            }
            result = accumulator;
            return true;
        }

        private static bool Reject(string code, out string error)
        {
            error = code;
            return false;
        }
    }
}
