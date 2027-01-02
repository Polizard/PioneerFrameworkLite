// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：1b52274
namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 靠近虚化的**判据数据**（数据分区：纯值 + 纯规则，不引用引擎）。
    ///
    /// 为什么阈值用**比率**而不是世界单位：这是 2026-11-26 环面被整片 discard 的根因。
    /// 当时按"相机 altitude 450→900"直接写死世界单位，而环半径只有 320 世界单位
    /// （16000 km ÷ 50000 米/单位），far 比整个环还大 ⇒ 全环同时淡出。
    /// 比率是尺度无关的：层半径变、环变大变小，观感一致。
    ///
    /// 单位换算（调用方负责）：`世界单位 = 比率 × 层半径（世界单位）`。
    /// 判据语义：相机到**片元**的距离 &lt; near → 完全消失；&gt; far → 完全不透明。
    /// </summary>
    public readonly record struct SurfaceFadeSpec(bool Enabled, float NearRatio, float FarRatio)
    {
        /// <summary>
        /// 环面默认：贴近环面 0.15 层半径内开始淡出，0.35 层半径外完全不透明。
        ///
        /// 取这个量级的原因：正常在世界地图看环时，相机到最近片元的距离远大于 0.35×半径
        /// （环半径 320 → far 112），所以**常见视角下这一支根本不执行**，像素与不虚化时一致；
        /// 只有镜头真的压到环面上才会淡出。调松/调紧只改这两个数，不动代码。
        ///
        /// 可写：游戏内 `PFL / 环虚化·切换档位` 会改它并立即生效（插桩，方便现场挑档）。
        /// 挑定后把选中的两个数写回这里当默认值。
        /// </summary>
        public static SurfaceFadeSpec RingDefault { get; set; } = new SurfaceFadeSpec(true, 0.15f, 0.35f);

        /// <summary>不虚化（显式关掉时用这个，避免各处再判 null）。</summary>
        public static readonly SurfaceFadeSpec Disabled = new SurfaceFadeSpec(false, 0f, 0f);

        /// <summary>
        /// 半径（世界单位）→ 世界单位区间。返回 false = 不虚化（禁用 / 参数无效 / 半径无效）。
        /// 纯函数，可单测。
        /// </summary>
        public bool TryGetRange(float layerRadiusWorldUnits, out float near, out float far)
        {
            near = 0f;
            far = 0f;
            if (!Enabled || !IsValid() || !(layerRadiusWorldUnits > 0f) || float.IsNaN(layerRadiusWorldUnits))
            {
                return false;
            }
            near = NearRatio * layerRadiusWorldUnits;
            far = FarRatio * layerRadiusWorldUnits;
            return far > near && near > 0f;
        }

        /// <summary>比率自洽吗：0 &lt; near &lt; far。</summary>
        public bool IsValid()
            => NearRatio > 0f && FarRatio > NearRatio && !float.IsNaN(NearRatio) && !float.IsNaN(FarRatio);

        /// <summary>
        /// 距离 → 不透明度（纯函数，可单测）：&lt;= near → 0；&gt;= far → 1；中间 smoothstep。
        /// 与着色器里的 smoothstep 同一公式，方便在 C# 侧断言"常见视角下等于 1"。
        /// </summary>
        public static float Opacity(float distance, float near, float far)
        {
            if (!(far > near))
            {
                return distance >= far ? 1f : 0f;
            }
            float t = (distance - near) / (far - near);
            if (t <= 0f)
            {
                return 0f;
            }
            if (t >= 1f)
            {
                return 1f;
            }
            return t * t * (3f - 2f * t);
        }

        public override string ToString()
            => Enabled
                ? "近=" + NearRatio.ToString("0.###") + "R 远=" + FarRatio.ToString("0.###") + "R"
                : "关闭";
    }
}
