using System;

namespace PioneerFramework
{
    /// <summary>
    /// 表的**契约**（2026-11-27 定案）：把"表是什么、怎么取、什么算合法"写成可执行的不变量。
    ///
    /// 1) 对象：**1 m 格 × 1 m 格**（不是 4 m 单元）
    /// 2) key：(旋转桶, 位移 t / Δ)，t = A 格中心 − B 格中心
    /// 3) 域规则：**域边长 ≥ 4 × 盒边长**
    ///    推导：置位率 ≈ (2·盒 / 域)³。域 = 2·盒 ⇒ 100%（表全 1）；域 = 4·盒 ⇒ 12.5%（可用）。
    ///    1 m 盒 + Δ=0.25 → 域 4 m（nx=16）→ 12.5%；4 m 单元 + 域 8 m（nx=32）→ 100%（这就是当初的错误）
    /// 4) 置位率必须落在 [5%, 50%]（低于 5% 说明域太大浪费，高于 50% 说明没有判别力）
    /// 5) 对照物是 **15 轴 OBB SAT**（不是轴对齐的 |t|≤1，那个只在无相对旋转时成立）
    /// 6) FN 必须为 0；FP 只影响 SAT 次数，不影响正确性
    /// </summary>
    public static class VoxelTableContract
    {
        public const double MinDomainRatio = 4.0;
        public const double MinOnesRatio = 0.05;
        public const double MaxOnesRatio = 0.50;

        /// <summary>校验几何参数：域边长必须 ≥ 2×盒边长。</summary>
        public static bool ValidateGeometry(int nx, int nz, int deltaMM, double boxMeters, out string error)
        {
            error = null;
            if (nx <= 0 || nz <= 0 || deltaMM <= 0 || boxMeters <= 0) { error = "bad params"; return false; }
            double domain = nx * deltaMM / 1000.0;
            if (domain < MinDomainRatio * boxMeters)
            {
                error = $"domain {domain:F2} m < {MinDomainRatio}×box {boxMeters:F2} m（域等于接触域 ⇒ 表退化为全 1）";
                return false;
            }
            return true;
        }

        /// <summary>置位率。</summary>
        public static double OnesRatio(bool[] bits)
        {
            if (bits == null || bits.Length == 0) return 0.0;
            int c = 0;
            for (int i = 0; i < bits.Length; i++) if (bits[i]) c++;
            return (double)c / bits.Length;
        }

        /// <summary>置位率是否在合法区间。</summary>
        public static bool OnesRatioInRange(double ratio) => ratio >= MinOnesRatio && ratio <= MaxOnesRatio;
    }
}
