// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：405d1ca
using System;
using System.Collections.Generic;
using System.Text;
using Verse;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 渲染引擎自检：把所有活着的 <see cref="WorldDrawLayer_Surface"/> 与队列带表打成日志。
    ///
    /// 为什么要它：E1–E5 那批事故的共同点是"看不见到底谁在画、画在哪个队列"。
    /// 这里给出一行一层的答案（带 / draw 数 / 材质数 / 是否可见），
    /// 再给一行带表（每带的队列区间与是否半透明）——出问题时先看这两行，再去看代码。
    ///
    /// 入口：开发者菜单「PFL 测试」→「渲染引擎：打印自检」。
    /// </summary>
    public static class RendererDiagnostics
    {
        private static readonly List<System.WeakReference<WorldDrawLayer_Surface>> Layers = new();

        /// <summary>装配完成时登记（同一实例只登记一次）。</summary>
        public static void Register(WorldDrawLayer_Surface layer)
        {
            if (layer == null)
            {
                return;
            }
            Prune();
            for (int i = 0; i < Layers.Count; i++)
            {
                if (Layers[i].TryGetTarget(out WorldDrawLayer_Surface? existing) && ReferenceEquals(existing, layer))
                {
                    return;
                }
            }
            Layers.Add(new System.WeakReference<WorldDrawLayer_Surface>(layer));
        }

        /// <summary>当前活着的层（快照，死引用已剔除）。</summary>
        public static List<WorldDrawLayer_Surface> Snapshot()
        {
            Prune();
            var result = new List<WorldDrawLayer_Surface>(Layers.Count);
            for (int i = 0; i < Layers.Count; i++)
            {
                if (Layers[i].TryGetTarget(out WorldDrawLayer_Surface? layer))
                {
                    result.Add(layer);
                }
            }
            return result;
        }

        /// <summary>把带表 + 每层 + 合计写进日志（一次调用一份快照）。</summary>
        public static void Dump()
        {
            const string Tag = "[PioneerFramework/Render]";
            Log.Message(Tag + " ===== 渲染自检 =====");

            var table = new StringBuilder(Tag + " 带表: ");
            for (int i = 0; i < RenderBands.Ordered.Count; i++)
            {
                RenderBand band = RenderBands.Ordered[i];
                if (i > 0)
                {
                    table.Append(" | ");
                }
                table.Append(RenderBands.BaseQueue(band)).Append("..").Append(RenderBands.CeilingQueue(band) - 1)
                     .Append(' ').Append(band)
                     .Append(RenderBands.IsTransparent(band) ? "(半透明)" : "(不透明)");
            }
            Log.Message(table.ToString());

            List<WorldDrawLayer_Surface> layers = Snapshot();
            if (layers.Count == 0)
            {
                Log.Message(Tag + " 当前没有任何已装配的绘制层（世界还没渲染过，或层还没 Regenerate）");
                return;
            }

            int[] drawsPerBand = new int[RenderBands.Count];
            int totalDraws = 0;
            int totalMaterials = 0;

            for (int i = 0; i < layers.Count; i++)
            {
                WorldDrawLayer_Surface layer = layers[i];
                int draws = layer.PartCount;
                int materials = layer.Materials.Count;
                totalDraws += draws;
                totalMaterials += materials;
                if ((int)layer.Band >= 0 && (int)layer.Band < drawsPerBand.Length)
                {
                    // 层声明的是默认带；层内逐件分带的情况（如巨构不透明/半透明混装）只在这里按默认带计数。
                    drawsPerBand[(int)layer.Band] += draws;
                }

                Log.Message(Tag + " 层 " + layer.GetType().Name
                            + ": 带=" + layer.Band
                            + " draw=" + draws
                            + " 材质=" + materials
                            + (layer.Visible ? string.Empty : " (不可见)")
                            + (RenderBands.IsBackground(layer.Band) ? " (背景带)" : string.Empty));
            }

            var summary = new StringBuilder(Tag + " 合计: 层=" + layers.Count + " draw=" + totalDraws + " 材质=" + totalMaterials + " 分带=");
            bool first = true;
            for (int b = 0; b < drawsPerBand.Length; b++)
            {
                if (drawsPerBand[b] == 0)
                {
                    continue;
                }
                if (!first)
                {
                    summary.Append(", ");
                }
                first = false;
                summary.Append((RenderBand)b).Append(':').Append(drawsPerBand[b]);
            }
            Log.Message(summary.ToString());
        }

        private static void Prune()
        {
            for (int i = Layers.Count - 1; i >= 0; i--)
            {
                if (!Layers[i].TryGetTarget(out _))
                {
                    Layers.RemoveAt(i);
                }
            }
        }
    }
}
