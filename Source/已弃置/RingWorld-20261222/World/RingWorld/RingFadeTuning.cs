using LudeonTK;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.RingWorld
{
    /// <summary>
    /// 环虚化的**现场调档插桩**（2026-11-26）：比率是数据，改一个数字就能换观感，
    /// 所以不必为"取多大"再来一轮改代码 → 编译 → 重启。进游戏切档，看哪个合适，
    /// 再把选中的两个数写回 <see cref="Megastructures.SurfaceFadeSpec.RingDefault"/> 当默认值。
    ///
    /// 切档后**立即写材质**（`_FadeRange` 是普通 uniform，不用重建网格）。
    /// </summary>
    public static class RingFadeTuning
    {
        /// <summary>可选档位：标签 → 数据（比率 × 层半径）。第一档是关掉。</summary>
        private static readonly (string Label, Megastructures.SurfaceFadeSpec Spec)[] Presets =
        {
            ("关", Megastructures.SurfaceFadeSpec.Disabled),
            ("贴面 0.15/0.35R", new Megastructures.SurfaceFadeSpec(true, 0.15f, 0.35f)),
            ("近 0.3/0.6R", new Megastructures.SurfaceFadeSpec(true, 0.3f, 0.6f)),
            ("中 0.5/1.0R", new Megastructures.SurfaceFadeSpec(true, 0.5f, 1.0f)),
            ("强 0.8/1.6R", new Megastructures.SurfaceFadeSpec(true, 0.8f, 1.6f)),
        };

        private static int index;

        /// <summary>下一次点调试动作时切到哪一档（从当前默认值的标签猜；猜不到就从头）。</summary>
        private static int StartIndex()
        {
            Megastructures.SurfaceFadeSpec current = Megastructures.SurfaceFadeSpec.RingDefault;
            for (int i = 0; i < Presets.Length; i++)
            {
                if (Presets[i].Spec.Equals(current))
                {
                    return i;
                }
            }
            return 0;
        }

        [DebugAction("PFL", "环虚化·切换档位", allowedGameStates = AllowedGameStates.Playing)]
        private static void DebugCycleRingFade()
        {
            if (!Prefs.DevMode)
            {
                return;
            }
            if (index == 0 && !Megastructures.SurfaceFadeSpec.Disabled.Equals(Megastructures.SurfaceFadeSpec.RingDefault))
            {
                index = StartIndex();
            }
            index = (index + 1) % Presets.Length;
            (string label, Megastructures.SurfaceFadeSpec spec) = Presets[index];
            Megastructures.SurfaceFadeSpec.RingDefault = spec;
            int written = Reapply(out float radius, out float near, out float far);
            if (written == 0)
            {
                Log.Warning("[PFL RingWorld] 环虚化切档：" + label + "（还没有环材质可写，等环层重建）");
                return;
            }
            Log.Message("[PFL RingWorld] 环虚化切档：" + label
                        + " 层半径=" + radius.ToString("F1") + " 世界单位"
                        + " → 近界=" + near.ToString("F1") + " 远界=" + far.ToString("F1")
                        + " 材质=" + written);
        }

        /// <summary>把当前规格写给当前选中环层的材质；返回写入材质数。</summary>
        private static int Reapply(out float radius, out float near, out float far)
        {
            radius = 0f;
            near = 0f;
            far = 0f;
            if (Find.WorldGrid?.Surface is not RingSurfaceLayer layer)
            {
                return 0;
            }
            radius = layer.Radius;
            Megastructures.SurfaceFadeSpec spec = Megastructures.SurfaceFadeSpec.RingDefault;
            spec.TryGetRange(radius, out near, out far);
            return RingWorldMaterials.ApplyFadeRange(radius);
        }
    }
}
