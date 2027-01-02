using System;
using System.Collections.Generic;
using Verse;
using NVector3 = System.Numerics.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 装配设计器公开入口（其他窗口 / 子模组 / Debug 菜单统一从这里打开）。
    ///
    /// 约定：<see cref="Open"/> **只创建并返回窗口，不会自动加入 WindowStack**，调用方统一写
    /// <c>Find.WindowStack.Add(ShipDesignerLauncher.Open(design, onSaved));</c>；
    /// 需要一步打开时用 <see cref="Show"/>（Open + 入栈）。这样同一入口不会出现“入栈两次”。
    /// 回调 <c>onSaved</c> 收到的是 CraftDesignStore.SaveDraft 返回的已保存深拷贝（含新 revision / designId）。
    /// </summary>
    public static class ShipDesignerLauncher
    {
        /// <summary>样例船体 Def（1.7/Defs/ShipParts/ShipParts_Assembly.xml）：提供 12×4×10m 盒式船体的显式表面接口。</summary>
        public const string SampleHullDefName = "PF_ShipPart_Debug_HullFrame";

        /// <summary>
        /// 创建装配设计器窗口（不自动入栈）。窗口编辑传入设计的深拷贝工作副本；保存草稿才写回 Store，并回调 onSaved(savedDesign)。
        /// </summary>
        public static Window_ShipDesigner Open(CraftDesign design, Action<CraftDesign>? onSaved = null)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            return new Window_ShipDesigner(design, onSaved);
        }

        /// <summary>创建并加入 Find.WindowStack 的便捷入口（等价于 Find.WindowStack.Add(Open(design, onSaved))）。</summary>
        public static Window_ShipDesigner Show(CraftDesign design, Action<CraftDesign>? onSaved = null)
        {
            Window_ShipDesigner window = Open(design, onSaved);
            if (Find.WindowStack != null) Find.WindowStack.Add(window);
            return window;
        }

        /// <summary>
        /// 调试入口：在 CraftDesignStore 新建一份“调试装配样例”草稿（12×4×10m 样例船体 + 显式接口 + 不太规则的甲板预览格）
        /// 并返回设计器窗口（不自动入栈）。仅用于开发/验收 T04；不是玩法默认值，不影响任何既有设计生成逻辑。
        /// </summary>
        public static Window_ShipDesigner OpenDebugSample(string? name = null, Action<CraftDesign>? onSaved = null)
        {
            CraftDesignStore store = CraftDesignStore.Require();
            CraftDesign design = store.CreateDraft(CraftKind.Ship, string.IsNullOrWhiteSpace(name) ? "调试装配样例" : name!);
            ApplyDebugSampleHull(design);
            return Open(design, onSaved);
        }

        /// <summary>调试入口（一步打开）：OpenDebugSample + 加入 WindowStack。Debug 菜单按钮可直接调用此方法。</summary>
        public static Window_ShipDesigner ShowDebugSample(string? name = null, Action<CraftDesign>? onSaved = null)
        {
            Window_ShipDesigner window = OpenDebugSample(name, onSaved);
            if (Find.WindowStack != null) Find.WindowStack.Add(window);
            return window;
        }

        /// <summary>
        /// 给调试草稿套上样例船体：hull.defName = 样例船体 Def（其显式接口由 ShipGeometry.HullShape 合并），
        /// hull.bounds 与 XML 里的接口坐标一致（12×4×10m，x=±6, y=±2, z=±5）；甲板格只是预览轮廓（本地格坐标按格子中心理解）。
        /// 调用方需保证传入的是可修改的草稿对象（例如 OpenDebugSample 里 CreateDraft 的返回值）。
        /// </summary>
        public static CraftDesign ApplyDebugSampleHull(CraftDesign design)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            design.hull ??= new CraftHullSpec();
            design.hull.defName = SampleHullDefName;
            design.hull.bounds = new NVector3(12f, 4f, 10f);
            design.hull.surfaceMountable = true;
            if (design.hullCells == null) design.hullCells = new List<CraftHullCell>();
            if (design.hullCells.Count == 0)
            {
                // 不规则甲板预览：中段满宽，船首收窄。
                for (int x = -5; x <= 2; x++)
                    for (int z = -2; z <= 2; z++)
                        design.hullCells.Add(new CraftHullCell(x, z));
                for (int x = 3; x <= 4; x++)
                    for (int z = -1; z <= 1; z++)
                        design.hullCells.Add(new CraftHullCell(x, z));
            }
            return design;
        }
    }
}
