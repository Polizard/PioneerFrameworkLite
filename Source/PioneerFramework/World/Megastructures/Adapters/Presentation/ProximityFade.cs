// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：0683fad
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 靠近虚化（通用件）：把"材质 + 包围盒 + 远近阈值"登记进来，每帧按相机距离把
    /// 材质的 `_Fade.x` 推到 0..1（0 = 完全消失，1 = 完全不透明）。
    ///
    /// 为什么要做成通用件：这套东西原来写在 RimMegaStructure 的世界层里（`FadeNear=25 / FadeFar=75`、
    /// 模型空间换算、按材质去重、变化小于 0.01 不写材质），任何艺术资源都会需要它，
    /// 不该每个 mod 再抄一遍。
    ///
    /// 约定：
    /// - `bounds` 是**模型空间**包围盒；如果载体在旋转，登记时给 `localRotation`，
    ///   更新时相机会先被换算到模型空间（这是当年"旋转的环带在错误距离虚化"的根因）；
    /// - 只写 `_Fade` 的 x 分量（我们的着色器约定：x = 不透明度阈值，其余分量留给别用）；
    /// - 距离取"包围盒最近点"，不是中心（长条形的环带用中心会算远）。
    ///
    /// 驱动方式：每个世界帧调用一次 <see cref="Update"/>（传世界相机位置）。
    /// </summary>
    public static class ProximityFade
    {
        /// <summary>默认阈值：贴到 25 以内完全消失，75 以外完全不透明。</summary>
        /// <summary>历史缺省值（2026-11 之前写死在世界层里的那两个数）。只在设置未就绪时兜底。</summary>
        public const float FallbackNear = 25f;
        public const float FallbackFar = 75f;

        /// <summary>
        /// **全局虚化距离**（用户 2026-11-28 定：统一在 mod 设置里调，巨构不许自己声明）。
        /// 读 `PioneerFrameworkLiteMod.Settings`；设置还没建立（headless/启动早期）时回退到历史缺省值。
        /// </summary>
        public static float DefaultNear
        {
            get
            {
                PioneerFrameworkLiteSettings s = PioneerFrameworkLiteMod.Settings;
                return s != null ? s.fadeNear : FallbackNear;
            }
        }

        public static float DefaultFar
        {
            get
            {
                PioneerFrameworkLiteSettings s = PioneerFrameworkLiteMod.Settings;
                return s != null ? s.fadeFar : FallbackFar;
            }
        }

        /// <summary>变化小于这个值时跳过写材质（每帧写几百个材质是纯浪费）。</summary>
        public const float Epsilon = 0.01f;

        private sealed class Entry
        {
            public Material Material = null!;
            public Bounds Bounds;
            public Func<Quaternion>? LocalRotation;
            public float Near;
            public float Far;
            public float Last = -1f;
            /// <summary>旋转回调抛过异常就置位，避免每帧刷同一条 WARN。</summary>
            public bool RotationWarned;
        }

        private static readonly List<Entry> entries = new List<Entry>();

        /// <summary>已登记的材质数（调试/日志用）。</summary>
        public static int Count => entries.Count;

        /// <summary>登记一个材质；同一材质重复登记会合并包围盒（与 v1 行为一致）。</summary>
        public static void Register(Material? material, Bounds bounds, float near = 0f,
                                    float far = 0f, Func<Quaternion>? localRotation = null)
        {
            if (material == null)
            {
                return;
            }
            // 0 = 跟随 mod 设置里的全局虚化距离（巨构不允许自己声明）
            if (near <= 0f)
            {
                near = DefaultNear;
            }
            if (far <= near)
            {
                far = DefaultFar > near ? DefaultFar : near * 3f;
            }
            for (int i = 0; i < entries.Count; i++)
            {
                Entry existing = entries[i];
                if (!ReferenceEquals(existing.Material, material))
                {
                    continue;
                }
                Bounds merged = existing.Bounds;
                merged.Encapsulate(bounds);
                existing.Bounds = merged;
                existing.Near = near;
                existing.Far = far;
                existing.LocalRotation = localRotation ?? existing.LocalRotation;
                return;
            }
            entries.Add(new Entry
            {
                Material = material,
                Bounds = bounds,
                Near = near,
                Far = far,
                LocalRotation = localRotation
            });
        }

        /// <summary>取消登记（材质销毁前调用；返回是否找到）。</summary>
        public static bool Unregister(Material? material)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i].Material, material))
                {
                    entries.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>清空（换地图/换世界时调用）。</summary>
        public static void Clear() => entries.Clear();

        /// <summary>
        /// 每世界帧调一次：按相机位置更新所有已登记材质的虚化。
        ///
        /// 两条防御（2026-11-26 实机红字之后补的，缺一个就会刷屏/无回调可调）：
        /// 1. `Current.Game == null` 时直接返回。读档/换世界/退到主菜单的空档期，
        ///    相机补丁照样会被调用，而这时任何"取游戏状态"的回调都会 NRE
        ///    （实机栈：`localRotation → RimMegaStructure.SentryObj.layer.Rotation → Find.TickManager`）。
        /// 2. 回调抛异常只丢掉**这一个** entry 并告警一次，不再让整轮更新中断、也不刷屏：
        ///    框架不该因为别人给的一个 lambda 长出红字。
        /// </summary>
        public static void Update(Vector3 cameraPosition)
        {
            if (Verse.Current.Game == null)
            {
                return;
            }
            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                if (entry.Material == null)
                {
                    continue;
                }
                Vector3 localCamera;
                try
                {
                    localCamera = entry.LocalRotation != null
                        ? Quaternion.Inverse(entry.LocalRotation()) * cameraPosition
                        : cameraPosition;
                }
                catch (Exception exception)
                {
                    if (!entry.RotationWarned)
                    {
                        entry.RotationWarned = true;
                        Verse.Log.Warning("[PFL Fade] 旋转回调抛异常，已跳过该材质（只报一次）："
                                          + exception.GetType().Name + ": " + exception.Message);
                    }
                    continue;
                }
                Vector3 nearest = entry.Bounds.ClosestPoint(localCamera);
                float distance = (nearest - localCamera).magnitude;
                float fade = Evaluate(distance, entry.Near, entry.Far);
                if (Mathf.Abs(fade - entry.Last) < Epsilon)
                {
                    continue;
                }
                entry.Last = fade;
                entry.Material.SetVector("_Fade", new Vector4(fade, 0f, 0f, 0f));
            }
        }

        /// <summary>查询某材质当前的虚化值（未登记返回 false）。拾取判定用"半透明就别点得中"。</summary>
        public static bool TryGetFade(Material? material, out float fade)
        {
            fade = 1f;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!ReferenceEquals(entries[i].Material, material))
                {
                    continue;
                }
                fade = entries[i].Last >= 0f ? entries[i].Last : 1f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 距离 → 不透明度（纯函数，可单测）：
        /// distance &lt;= near → 0（完全消失）；&gt;= far → 1（完全不透明）；中间用 smoothstep。
        /// </summary>
        public static float Evaluate(float distance, float near, float far)
        {
            if (!(far > near))
            {
                return distance >= far ? 1f : 0f;
            }
            float t = Mathf.Clamp01((distance - near) / (far - near));
            return t * t * (3f - 2f * t);
        }
    }
}
