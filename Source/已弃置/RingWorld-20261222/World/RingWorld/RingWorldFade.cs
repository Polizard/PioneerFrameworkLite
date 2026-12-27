namespace PioneerFramework.RingWorld
{
    /// <summary>
    /// **已废弃（2026-11-26 收尾）**：绝对世界单位阈值换成了数据驱动的比率。
    ///
    /// 现在环面虚化走这条链（照四分区）：
    ///   数据 `Megastructures.SurfaceFadeSpec`（nearRatio/farRatio，纯值 + 纯规则）
    ///   → 逻辑 `Megastructures.SurfaceFadeUniform`（比率 × 层半径 → 写材质 `_FadeRange`，装配时写一次）
    ///   → 着色器 `PF_RingLit`（按片元到 `_RingCameraPos` 的距离 smoothstep + 细粒度 hash 抖动；
    ///     远处 opacity=1，不进丢弃分支）。
    /// 当年 450/900 为什么错：环半径只有 320 世界单位（16000 km ÷ 50000 米/单位），
    /// far 比整个环还大 ⇒ 全环同时淡出。详见 文档\巨构_虚化_量级与判据.txt。
    /// 本类只是历史常量，别在新代码里引用。
    /// </summary>
    public static class RingWorldFade
    {
        public const float Near = 450f;
        public const float Far = 900f;
    }
}
