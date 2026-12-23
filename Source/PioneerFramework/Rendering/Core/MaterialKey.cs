// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 材质键：**同样的键 ⇒ 同一份材质实例**（带的队列、变体、颜色/参数都算进键）。
    ///
    /// 教训（E3）：调试件用 <c>MaterialPool.MatFrom</c> 拿到共享材质，把行星表面材质改花。
    /// 所以键里必须**包含一切会写进材质的东西**：带次（队列）、着色器标识、变体名、
    /// 颜色、以及调用方自己的参数哈希。键不同就各建一份，绝不共享。
    ///
    /// 纯数据（不引用引擎），颜色用打包的 RGBA32 表示，由适配层解包成引擎颜色。
    /// </summary>
    public readonly struct MaterialKey : IEquatable<MaterialKey>
    {
        /// <summary>队列带（决定材质队列，以及"同类同材质"的分组）。</summary>
        public readonly RenderBand Band;

        /// <summary>着色器标识（建议用原版的着色器名，例如 <c>Map/Transparent</c>）。</summary>
        public readonly string ShaderId;

        /// <summary>变体名（同一着色器的不同形态，例如 <c>solid</c> / <c>glow</c>）。</summary>
        public readonly string Variant;

        /// <summary>打包的 RGBA32 颜色（0 = 不设颜色）。</summary>
        public readonly uint Tint;

        /// <summary>调用方自定义参数哈希（粗糙度、自发光、闪烁相位……）。</summary>
        public readonly uint Params;

        public MaterialKey(RenderBand band, string shaderId, string variant, uint tint = 0, uint parameterHash = 0)
        {
            Band = band;
            ShaderId = shaderId ?? throw new ArgumentNullException(nameof(shaderId));
            Variant = variant ?? string.Empty;
            Tint = tint;
            Params = parameterHash;
        }

        /// <summary>打包一个 RGBA 颜色：与顺序无关（r 最低字节），方便当哈希用。</summary>
        public static uint PackTint(byte r, byte g, byte b, byte a)
            => (uint)r | ((uint)g << 8) | ((uint)b << 16) | ((uint)a << 24);

        /// <summary>解包成引擎颜色用的四个分量（0..1）。</summary>
        public static void UnpackTint(uint packed, out float r, out float g, out float b, out float a)
        {
            r = (packed & 0xFF) / 255f;
            g = ((packed >> 8) & 0xFF) / 255f;
            b = ((packed >> 16) & 0xFF) / 255f;
            a = ((packed >> 24) & 0xFF) / 255f;
        }

        public bool Equals(MaterialKey other)
            => Band == other.Band
               && Tint == other.Tint
               && Params == other.Params
               && string.Equals(ShaderId, other.ShaderId, StringComparison.Ordinal)
               && string.Equals(Variant, other.Variant, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is MaterialKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add((int)Band);
            hash.Add(ShaderId, StringComparer.Ordinal);
            hash.Add(Variant, StringComparer.Ordinal);
            hash.Add(Tint);
            hash.Add(Params);
            return hash.ToHashCode();
        }

        public static bool operator ==(MaterialKey left, MaterialKey right) => left.Equals(right);

        public static bool operator !=(MaterialKey left, MaterialKey right) => !left.Equals(right);

        public override string ToString()
            => $"{Band}:{ShaderId}/{Variant}#{Tint:X8}/{Params:X8}";
    }
}
