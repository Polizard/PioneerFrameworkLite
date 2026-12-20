using System;

namespace PioneerFramework
{
    public enum PFViewStellarResolution
    {
        Auto = 0,
        Full = 1,
        Extreme = 2
    }

    /// <summary>按光球在屏幕上的大小分配体积采样像素。合成、热场和深度测试始终使用主视图尺寸。</summary>
    public static class PFViewStellarResolutionCore
    {
        public static PFViewStellarResolution Sanitize(int stored)
            => stored is (int)PFViewStellarResolution.Full or (int)PFViewStellarResolution.Extreme
                ? (PFViewStellarResolution)stored : PFViewStellarResolution.Auto;

        // 用焦距除以相机距星心的恒星半径数，避免在日冕内部计算球体切线。
        // 缩远时留出 6% 的滞回区，微小镜头抖动不会触发反复重建。
        public static float Scale(PFViewStellarResolution mode, float radiusPixels, float previousScale = 1f)
        {
            if (mode == PFViewStellarResolution.Full || !float.IsFinite(radiusPixels))
                return 1f;
            bool Reached(float threshold, float scale)
                => radiusPixels >= threshold * (previousScale <= scale ? .94f : 1f);

            if (mode == PFViewStellarResolution.Extreme)
            {
                if (Reached(480f, .2f)) return .2f;
                if (Reached(280f, 1f / 3f)) return 1f / 3f;
                if (Reached(185f, .5f)) return .5f;
                return 1f;
            }
            if (Reached(800f, .25f)) return .25f;
            if (Reached(480f, 1f / 3f)) return 1f / 3f;
            if (Reached(280f, .5f)) return .5f;
            if (Reached(185f, 2f / 3f)) return 2f / 3f;
            return 1f;
        }
    }
}
