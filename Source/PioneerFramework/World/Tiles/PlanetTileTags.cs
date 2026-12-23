// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：5567693
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// P-3（2026-12-22，用户拍板"给 tile 打 tag，计算带 tag 的 avg"）：逐格字符串标签的纯规则。
    /// <list type="bullet">
    /// <item><b>默认 tag = 空串</b> <see cref="Default"/>：旧数据 / 旧调用方 / 未指定 = 默认 tag；
    /// <see cref="TileInit.Tag"/> 与 <see cref="TileCellState.Tag"/> 的初始值都是空串（旧构造零改动）。</item>
    /// <item><b>语义</b>：tag 是"度量分组"的归属标签，由调用方（实例/巨构/内容）声明；PFL 内核不认识任何具体 tag 值、
    /// 不限制 tag 集合（不写死内容名/巨构名）。<see cref="PlanetLayerState.AverageTileSize"/>（层字段 averageTileSize）
    /// 恒等于**默认 tag** 的 avg；其它 tag 的 avg 用 <see cref="PlanetTileGeometry.AverageTileSize(PlanetLayerState, string)"/> /
    /// <see cref="PlanetTileGeometry.AverageTileSizeByTag(PlanetLayerState)"/> 查询。</item>
    /// <item><b>合法性</b>：tag 必须非 null；长度 0..<see cref="MaxLength"/>（UTF-16 码元）；不允许任何控制字符
    /// （<see cref="char.IsControl(char)"/>）。空串合法 = 默认 tag。其它字符（含 ':'、'/'、'-'、空格、中文等）均允许；
    /// 比较一律 Ordinal（区分大小写、不做 Unicode 归一化）。</item>
    /// <item><b>邻接</b>：允许不同 tag 的格共享边相邻（几何/邻接/共享边/对称/开口球冠规则一律不放宽）；
    /// 但这类跨 tag 邻居对**不计入任何 tag 的 avg**。</item>
    /// </list>
    /// </summary>
    public static class PlanetTileTags
    {
        /// <summary>默认 tag（旧层/未指定）。</summary>
        public const string Default = "";

        /// <summary>tag 最大长度（UTF-16 码元）。</summary>
        public const int MaxLength = 128;

        /// <summary>是否默认 tag：空串或 null（null 在规则校验里非法，这里只用于"未指定"的宽容查询）。</summary>
        public static bool IsDefault(string? tag) => string.IsNullOrEmpty(tag);

        public static bool IsValid(string? tag)
        {
            string reason;
            return TryValidate(tag, out reason);
        }

        /// <summary>规则校验：失败给出原因（不抛）。</summary>
        public static bool TryValidate(string? tag, out string reason)
        {
            reason = string.Empty;
            if (tag == null)
            {
                reason = "tag 为 null（旧/未指定请用空串 PlanetTileTags.Default）";
                return false;
            }
            if (tag.Length > MaxLength)
            {
                reason = "tag 长度 " + tag.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 超过上限 " + MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return false;
            }
            for (int i = 0; i < tag.Length; i++)
            {
                char c = tag[i];
                if (char.IsControl(c))
                {
                    reason = "tag 第 " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 位是控制字符 U+" + ((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
                    return false;
                }
            }
            return true;
        }

        /// <summary>把"未指定(null)"归一成默认 tag；非法非空/超长 tag 不静默修正（返回原值，交由校验拒绝）。</summary>
        public static string OrDefault(string? tag) => tag ?? Default;

        public static string Describe(string? tag)
        {
            if (tag == null)
            {
                return "<null>";
            }
            return tag.Length == 0 ? "<default>" : "\"" + tag + "\"";
        }

        /// <summary>只读字典按 tag 的 Ordinal 顺序列出（哈希/日志/测试的确定顺序用）。</summary>
        public static List<string> SortedKeys(IReadOnlyDictionary<string, float> averages)
        {
            if (averages == null)
            {
                throw new ArgumentNullException(nameof(averages));
            }
            List<string> keys = new List<string>(averages.Keys);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }
    }
}
