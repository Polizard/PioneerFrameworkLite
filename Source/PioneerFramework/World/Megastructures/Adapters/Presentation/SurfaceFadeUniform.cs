// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：1b52274
using System.Collections.Generic;
using UnityEngine;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 把 <see cref="SurfaceFadeSpec"/>（数据）变成材质的 `_FadeRange` uniform（呈现逻辑）。
    ///
    /// 分工（四分区）：
    /// - 数据：阈值用**比率**（`SurfaceFadeSpec`），不含引擎、可单测；
    /// - 逻辑（本类）：比率 × 层半径 → 世界单位区间 → 写进材质；只在装配/重建时写一次，
    ///   不是每帧（层半径不变，区间不变）；
    /// - 着色器：只消费 `_FadeRange` + 已有的 `_RingCameraPos`，按片元距离做 smoothstep；
    ///   区间为 0 时（未接虚化）**完全不进丢弃分支**，像素与虚化前一致。
    ///
    /// 为什么不做成 ProximityFade 那种"每帧按包围盒算一个值写所有材质"：
    /// 那种做法对**地面巨构**（模型局部单位、包围盒量级 25/75）成立；
    /// 环面是半径几百世界单位的巨型曲面，包围盒最近点会给出"整片一起淡入淡出"的假象。
    /// 巨型曲面必须按**片元自身**的距离算，所以阈值只能是一次性常量，不能每帧重算。
    /// </summary>
    public static class SurfaceFadeUniform
    {
        /// <summary>材质上的区间通道：x = 近界（世界单位），y = 远界，0/0 = 不虚化。</summary>
        public const string RangeUniform = "_FadeRange";

        private static readonly int rangeId = Shader.PropertyToID(RangeUniform);

        /// <summary>
        /// 声明了 `_FadeRange` 通道的材质（各域在**创建材质时**登记一次）。
        /// 这样做是为了"区间写一次、覆盖全部材质"：换档/重建时不必满世界找材质。
        /// </summary>
        private static readonly List<Material> tracked = new List<Material>();

        /// <summary>已登记的材质数（调试/日志用）。</summary>
        public static int TrackedCount => tracked.Count;

        /// <summary>登记一个拥有 `_FadeRange` 通道的材质（重复登记自动忽略）。</summary>
        public static void Track(Material? material)
        {
            if (material == null)
            {
                return;
            }
            for (int i = 0; i < tracked.Count; i++)
            {
                if (ReferenceEquals(tracked[i], material))
                {
                    return;
                }
            }
            tracked.Add(material);
        }

        /// <summary>
        /// 把所有已登记材质写成"规格 × 层半径"。装配时调一次即可；
        /// 之后层半径不变 ⇒ 区间不变 ⇒ 不需要每帧写（这是与 ProximityFade 的关键区别）。
        /// </summary>
        public static int ApplyAll(SurfaceFadeSpec spec, float layerRadiusWorldUnits)
            => ApplyRange(tracked, spec, layerRadiusWorldUnits);

        /// <summary>写一个材质；规格无效/半径非法时写 0/0（= 关掉），不抛异常。</summary>
        public static void Apply(Material? material, SurfaceFadeSpec spec, float layerRadiusWorldUnits)
        {
            if (material == null)
            {
                return;
            }
            if (!spec.TryGetRange(layerRadiusWorldUnits, out float near, out float far))
            {
                near = 0f;
                far = 0f;
            }
            material.SetVector(rangeId, new Vector4(near, far, 0f, 0f));
        }

        /// <summary>整批写（同一层的所有材质共用一个层半径）；返回写入的材质数。</summary>
        public static int ApplyRange(IEnumerable<Material?>? materials, SurfaceFadeSpec spec,
                                     float layerRadiusWorldUnits)
        {
            if (materials == null)
            {
                return 0;
            }
            int written = 0;
            foreach (Material? material in materials)
            {
                if (material == null)
                {
                    continue;
                }
                Apply(material, spec, layerRadiusWorldUnits);
                written++;
            }
            return written;
        }
    }
}
