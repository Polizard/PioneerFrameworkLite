using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 可复用布局快照（阶段二 §2 设计图 / §1 预制舱段共用）：只存布局、材料与结构分级，
    /// 不复制乘员、库存、实际燃料、损伤或施工进度。设计图执行建造时仍检查当前存档解锁/材料/设施。
    /// 纯数据；运行时由 BlueprintService 读/写地图与建筑，由 CraftDeploymentService 生成真实布局。
    /// </summary>
    public sealed class CraftLayoutSnapshot
    {
        /// <summary>布局局部尺寸（格）；0 = 由一个/多个显式 object 外包自动推导。</summary>
        public int width;
        public int height;

        /// <summary>来源设计（可空）；仅用于追溯，不是运行时依赖。</summary>
        public string sourceDesignId = "";
        public string sourceName = "";
        public int sourceRevision;
        public CraftKind sourceKind = CraftKind.Ship;

        /// <summary>船体几何/接口（用于外部 Part 与对接/性能；部署前无 Map）。</summary>
        public CraftHullSpec hull = new();

        /// <summary>甲板/地形/屋顶格（稀疏；未列出的格不生成）。terrainDefName 为空 = 仅屋顶/无地形改动。</summary>
        public List<CraftLayoutCell> cells = new();

        /// <summary>建筑/家具/设备（不含乘员、库存、燃料、损伤与施工进度）。</summary>
        public List<CraftLayoutBuilding> buildings = new();

        /// <summary>外部 Part 安装（与设计器同构；含父件、变换、折叠态、结构分级 stageId/blockId）。</summary>
        public List<PartPlacement> parts = new();

        /// <summary>预留的子模组配置（JSON；基础玩法不解释，恢复时原样保留）。</summary>
        public string moduleConfig = "";
        public List<string> notes = new();

        public int EffectiveWidth
        {
            get
            {
                int max = width - 1;
                foreach (CraftLayoutCell c in cells) if (c != null) max = Math.Max(max, c.x);
                foreach (CraftLayoutBuilding b in buildings) if (b != null) max = Math.Max(max, b.x + Math.Max(1, b.width) - 1);
                foreach (PartPlacement p in parts) if (p != null) max = Math.Max(max, (int)MathF.Ceiling(p.localPosition.X));
                return Math.Max(1, max + 1);
            }
        }

        public int EffectiveHeight
        {
            get
            {
                int max = height - 1;
                foreach (CraftLayoutCell c in cells) if (c != null) max = Math.Max(max, c.z);
                foreach (CraftLayoutBuilding b in buildings) if (b != null) max = Math.Max(max, b.z + Math.Max(1, b.height) - 1);
                foreach (PartPlacement p in parts) if (p != null) max = Math.Max(max, (int)MathF.Ceiling(p.localPosition.Z));
                return Math.Max(1, max + 1);
            }
        }
    }

    /// <summary>布局中的一格地形/屋顶。不保存损伤、污渍等运行时状态。</summary>
    public sealed class CraftLayoutCell
    {
        public int x;
        public int z;
        public string terrainDefName = "";
        public string roofDefName = "";
        public CraftLayoutCell() { }
        public CraftLayoutCell(int x, int z, string terrainDefName, string roofDefName = "")
        {
            this.x = x; this.z = z; this.terrainDefName = terrainDefName ?? ""; this.roofDefName = roofDefName ?? "";
        }
    }

    /// <summary>
    /// 布局中的一座建筑/家具/设备。仅保留可复用配置：Def、材料、旋转、品质与子模组配置；
    /// 不保存血量/损伤、施工进度、库存、乘员或实际燃料。运行部署时由设施/子模组重新校验放置条件。
    /// </summary>
    public sealed class CraftLayoutBuilding
    {
        public int x;
        public int z;
        public int width = 1;
        public int height = 1;
        public string defName = "";
        public string stuffDefName = "";
        /// <summary>朝向 0..3（Rot4.AsInt；默认 0 = 北）。</summary>
        public int rotation;
        public int quality = -1;
        /// <summary>子模组定义的建筑配置（JSON；基础玩法原样保留，不解释）。</summary>
        public string config = "";
        /// <summary>来源标识（缺模组恢复时保留；不参与运行时寻址）。</summary>
        public string sourceMod = "";
        public CraftLayoutBuilding() { }
    }

    /// <summary>布局快照的纯规则：外包尺寸/结构分级导出/依赖 Def 收集。测试与运行时共用。</summary>
    public static class CraftLayoutRules
    {
        /// <summary>按 part.stageId 生成“结构分级 → 成员实例”映射（仅已安装/未取消件）。</summary>
        public static List<CraftStructureStage> StagesOf(IEnumerable<PartPlacement>? parts, IEnumerable<string>? stageLabels = null)
        {
            var stages = new SortedDictionary<int, CraftStructureStage>();
            if (parts != null)
            {
                foreach (PartPlacement p in parts)
                {
                    if (p == null || p.cancelled) continue;
                    int stage = Math.Max(0, p.stageId);
                    if (!stages.TryGetValue(stage, out CraftStructureStage? item))
                    {
                        item = new CraftStructureStage { stageId = stage };
                        stages[stage] = item;
                    }
                    if (!string.IsNullOrEmpty(p.instanceId)) item.partIds.Add(p.instanceId);
                }
            }
            var result = new List<CraftStructureStage>(stages.Values);
            if (stageLabels != null)
            {
                int i = 0;
                foreach (string label in stageLabels)
                {
                    if (i >= result.Count) break;
                    result[i].label = label ?? "";
                    i++;
                }
            }
            return result;
        }

        /// <summary>布局里出现的全部 DefName（建筑/地形/屋顶/外部 Part），用于导入依赖与缺件检查。</summary>
        public static List<string> CollectDefNames(CraftLayoutSnapshot? layout)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>();
            void Add(string? name)
            {
                if (string.IsNullOrEmpty(name)) return;
                if (seen.Add(name)) list.Add(name);
            }
            if (layout == null) return list;
            Add(layout.hull?.defName);
            foreach (CraftLayoutCell c in layout.cells) { if (c == null) continue; Add(c.terrainDefName); Add(c.roofDefName); }
            foreach (CraftLayoutBuilding b in layout.buildings)
            {
                if (b == null) continue;
                Add(b.defName);
                Add(b.stuffDefName);
            }
            foreach (PartPlacement p in layout.parts) { if (p == null) continue; Add(p.defName); }
            return list;
        }
    }

    /// <summary>结构分级条目（阶段二 §3）：随设计/蓝图保存；分离边界由 Part 的 stageId/blockId 表达。</summary>
    public sealed class CraftStructureStage
    {
        public int stageId;
        public string label = "";
        /// <summary>该级包含的 Part 实例（分离边界随设计保存）。</summary>
        public List<string> partIds = new();
    }
}