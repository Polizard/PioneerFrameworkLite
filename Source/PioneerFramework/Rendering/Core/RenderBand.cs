// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;
using System.Collections.Generic;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 队列带：绘制层只声明"我属于哪个带"，**具体 renderQueue 数值只在本文件出现一次**。
    ///
    /// 背景（反编译取证，2026-11-27）：1.7 的排序键是
    /// <c>Waylith.Rendering.DrawSortKey.Make(renderQueue, renderQueue &gt; 2500, hostOrder, pipelineSortId, queueOrder)</c>：
    /// - 高 64 位：半透明标志（bit63）+ 队列（13 位，<c>&amp; 0x1FFF</c>，即 0..8191）+ 宿主序；
    /// - 同一队列内：不透明按 pipeline 再按 queueOrder，半透明按 queueOrder 再按 pipeline。
    /// 所以"给每一类几何一个**独立的队列**"是唯一稳定的排序手段（E4 的根因：多层同队列）。
    /// </summary>
    public enum RenderBand
    {
        /// <summary>1000 太空背景。只有声明为背景带的层才允许进世界背景 pass。</summary>
        SpaceBackground = 0,

        /// <summary>2000 天体本体（行星/恒星本体）。</summary>
        CelestialBody = 1,

        /// <summary>
        /// 2400 巨构的**不透明**本体（环、壳架、电梯、哨卫、站环）。
        /// 排在表面地形之前：不透明件按近→远画、写深度，地形随后被深度测试拒绝，结果与"最后画"等价。
        /// </summary>
        StructureOpaque = 2,

        /// <summary>2500 表面地形。<b>2500 本身算不透明</b>（引擎判据是 <c>&gt; 2500</c>）。</summary>
        SurfaceTerrain = 3,

        /// <summary>
        /// 3546 表面覆盖层：壳面、大气等半透明多层。
        /// **必须大于原版地形的 3500**（见 <see cref="VanillaWorldQueues"/>）：原版地形写深度、
        /// 且同队列只能按提交序定先后，落 3500 会让整圈壳被行星整片盖掉（实机症状：壳"在所有方向都在行星后面"）。
        /// </summary>
        SurfaceOverlay = 4,

        /// <summary>3620 巨构的**半透明**件（玻璃罩、辉光外壳）。远→近排序，压在表面覆盖层之后。</summary>
        StructureGlow = 5,

        /// <summary>3750 幽灵/规划虚影（建造预览、拆除预览）。排在原版云 3700 之后。</summary>
        Ghost = 6,

        /// <summary>3900 高亮/拾取反馈。永远最后画。</summary>
        Highlight = 7,
    }

    /// <summary>
    /// **原版世界层的队列图**（唯一取证来源，2026-11-27）。
    ///
    /// 为什么它是数据而不是注释：我们的每个带都必须落在这些数**之间**的空档里。
    /// 撞上一个数 = 同队列 = 引擎退回"提交序 + pipeline"定先后 ⇒ 谁先谁后与距离无关，
    /// 表现为固定的错误遮挡（E4 的"同队列抢先后"，实机就是壳被行星盖掉）。
    /// <see cref="RenderBands.Validate"/> 会逐个带检查，撞上直接报错、单测失败。
    ///
    /// 取证：
    /// - 材质队列：<c>RimWorld.Planet.WorldMaterials</c> 静态构造（<c>MatLoader.LoadMat(path, queue)</c>）；
    /// - 着色器默认：<c>Waylith.Rendering.ShaderProgramDefinition.depthTest/depthWrite</c> 缺省 **true**
    ///   （所以原版地形写深度，壳只能靠"排在它之后"取胜，不能靠深度）。
    /// </summary>
    public static class VanillaWorldQueues
    {
        public const int Stars = 1000;
        public const int Sun = 1001;

        /// <summary>世界切面/顶点色（<c>WorldOverlayCutout</c> 与 <c>WorldVertexColor</c> 同队列）。</summary>
        public const int OverlayCutout = 2000;
        public const int VertexColor = 2000;

        /// <summary>行星表面本体：地形/海洋/冰/未生成部分，四种材质同一个队列。</summary>
        public const int Terrain = 3500;
        public const int Ocean = 3500;
        public const int Ice = 3500;
        public const int UngeneratedPlanetParts = 3500;

        public const int Hills = 3510;
        public const int RiversBorder = 3520;
        public const int Rivers = 3530;
        public const int Roads = 3540;
        public const int VertexColorTransparent = 3545;
        public const int WorldObject = 3550;
        public const int MouseTile = 3560;
        public const int SelectedTile = 3560;
        public const int ClosestTile = 3560;
        public const int CurrentMapTile = 3560;
        public const int WorldLine = 3590;
        public const int DynamicObject = 3600;
        public const int FeatureName = 3610;
        public const int Clouds = 3700;

        /// <summary>
        /// 去重后的占用点（队列 → 占用者），校验与自检共用这一份。
        /// 新增/改动原版队列时只改这里，带表校验会自动跟着变。
        /// </summary>
        public static IReadOnlyList<(int Queue, string Owner)> All { get; } = new[]
        {
            (Stars, "Stars"),
            (Sun, "Sun"),
            (OverlayCutout, "WorldOverlayCutout / WorldVertexColor"),
            (Terrain, "WorldTerrain / WorldOcean / WorldIce / UngeneratedPlanetParts"),
            (Hills, "Hills"),
            (RiversBorder, "RiversBorder"),
            (Rivers, "Rivers"),
            (Roads, "Roads"),
            (VertexColorTransparent, "WorldVertexColorTransparent"),
            (WorldObject, "WorldObjects"),
            (MouseTile, "MouseTile / SelectedTile / ClosestTile / CurrentMapTile"),
            (WorldLine, "WorldLine"),
            (DynamicObject, "DynamicObject"),
            (FeatureName, "FeatureName / WorldText"),
            (Clouds, "Clouds"),
        };
    }

    /// <summary>
    /// 队列带表（**唯一真值**）：每个带 = **底队列 + 槽位数**，两者都在这里写死一次。
    ///
    /// 为什么是"底 + 宽"而不是"用下一带的底当上界"：香草队列图是**稀疏**的
    /// （3501..3509、3541..3544、3546..3549 这些空档只有几个数），
    /// 靠隐式上界会把区间铺满香草占用的队列，带就永远落不进空档。
    ///
    /// 新带次必须改这里 + 文档，不许在绘制层就地写魔数
    /// （检查脚本 `tools/check-stage-deps.ps1` 的 [render] 段 + <see cref="RenderBands.Validate"/> 会拦）。
    /// </summary>
    public static class RenderBands
    {
        /// <summary>引擎判据：<c>renderQueue &gt; 2500</c> 才算半透明（见 <c>DrawSortKey</c>）。</summary>
        public const int EngineOpaqueTransparentBoundary = 2500;

        /// <summary>引擎队列掩码（<c>DrawSortKey</c> 只取低 13 位）。</summary>
        public const int EngineQueueMask = 0x1FFF;

        /// <summary>带表上界（不含）：所有带必须整体落在 0..<c>TopQueue</c> 之内。</summary>
        private const int TopQueue = 4000;

        /// <summary>带底队列，下标 = <see cref="RenderBand"/> 的整数值；必须严格递增。</summary>
        private static readonly int[] BaseQueues = { 940, 1002, 2400, 2500, 3546, 3620, 3750, 3900 };

        /// <summary>
        /// 每带占用的队列槽位数（下标同 <see cref="BaseQueues"/>）。
        /// 槽位数 ≥ 1；带区间 = <c>[底, 底+宽)</c>，**不得含任何 <see cref="VanillaWorldQueues"/> 的数**。
        /// </summary>
        private static readonly int[] BandWidths = { 60, 998, 100, 1000, 4, 80, 150, 100 };

        /// <summary>按数值顺序的带清单（排序/文档/自检共用同一份）。</summary>
        public static IReadOnlyList<RenderBand> Ordered { get; } = new[]
        {
            RenderBand.SpaceBackground,
            RenderBand.CelestialBody,
            RenderBand.StructureOpaque,
            RenderBand.SurfaceTerrain,
            RenderBand.SurfaceOverlay,
            RenderBand.StructureGlow,
            RenderBand.Ghost,
            RenderBand.Highlight,
        };

        /// <summary>带的底队列（该带的第 0 个槽位）。</summary>
        public static int BaseQueue(RenderBand band) => BaseQueues[IndexOf(band)];

        /// <summary>该带占用的槽位数（= 区间宽度）。</summary>
        public static int BandWidth(RenderBand band) => BandWidths[IndexOf(band)];

        /// <summary>带的总数（枚举条数）。</summary>
        public static int Count => BaseQueues.Length;

        /// <summary>本带上界（不含）= 底 + 宽。</summary>
        public static int CeilingQueue(RenderBand band) => BaseQueue(band) + BandWidth(band);

        /// <summary>本带可用的队列槽位数（每槽 = 一个 draw 的队列，用来在同带内定序）。</summary>
        public static int SlotCount(RenderBand band) => BandWidth(band);

        /// <summary>带内第 <paramref name="slot"/> 个槽位的实际队列值（越界夹住，不抛）。</summary>
        public static int QueueForSlot(RenderBand band, int slot)
            => BaseQueue(band) + Math.Clamp(slot, 0, SlotCount(band) - 1);

        /// <summary>该带是否走半透明排序（引擎的 <c>&gt; 2500</c> 判据）。</summary>
        public static bool IsTransparent(RenderBand band) => BaseQueue(band) > EngineOpaqueTransparentBoundary;

        /// <summary>该带是否允许进世界背景 pass（只有 <see cref="RenderBand.SpaceBackground"/>）。</summary>
        public static bool IsBackground(RenderBand band) => band == RenderBand.SpaceBackground;

        /// <summary>带表的自检；返回空表示合格。纯函数，可在 Pure.Tests 里直接调。</summary>
        public static IReadOnlyList<string> Validate()
        {
            var errors = new List<string>(8);

            for (int i = 0; i < BaseQueues.Length; i++)
            {
                int queue = BaseQueues[i];
                int width = BandWidths[i];
                if (width < 1)
                {
                    errors.Add($"带 {(RenderBand)i} 的槽位数 {width} 必须 ≥ 1");
                    continue;
                }
                if (queue < 0 || queue + width - 1 > EngineQueueMask)
                {
                    errors.Add($"带 {(RenderBand)i} 的区间 {queue}..{queue + width - 1} 超出引擎 13 位范围 0..{EngineQueueMask}");
                }
                if (i > 0 && queue <= BaseQueues[i - 1])
                {
                    errors.Add($"带 {(RenderBand)i} 的队列 {queue} 不大于前一带 {BaseQueues[i - 1]}：带序表必须严格递增");
                }
                if (i > 0 && queue < BaseQueues[i - 1] + BandWidths[i - 1])
                {
                    errors.Add($"带 {(RenderBand)i} 的底 {queue} 压在前一带 {BaseQueues[i - 1]}..{BaseQueues[i - 1] + BandWidths[i - 1] - 1} 上：区间不许重叠");
                }
                if (queue + width > TopQueue)
                {
                    errors.Add($"带 {(RenderBand)i} 的上界 {queue + width} 超过带表上界 {TopQueue}");
                }
            }

            // 核心判据：任何带的区间都不许含原版世界队列（撞上 = 同队列 = 按提交序定先后）。
            for (int i = 0; i < BaseQueues.Length; i++)
            {
                int from = BaseQueues[i];
                int to = from + BandWidths[i] - 1;
                for (int v = 0; v < VanillaWorldQueues.All.Count; v++)
                {
                    (int Queue, string Owner) entry = VanillaWorldQueues.All[v];
                    if (entry.Queue >= from && entry.Queue <= to)
                    {
                        errors.Add($"带 {(RenderBand)i} 的区间 {from}..{to} 含原版 {entry.Owner} 的队列 {entry.Queue}："
                                   + "同队列只能按提交序定先后，必须挪到空档");
                    }
                }
            }

            if (BaseQueues[(int)RenderBand.SurfaceTerrain] != EngineOpaqueTransparentBoundary)
            {
                errors.Add("SurfaceTerrain 必须正好是引擎的不透明/半透明分界 2500，否则 2500 这一带的排序会翻面");
            }
            if (Ordered.Count != BaseQueues.Length || BandWidths.Length != BaseQueues.Length)
            {
                errors.Add("Ordered / BaseQueues / BandWidths 条数不一致");
            }

            // 表面覆盖层（壳面）必须排在原版地形之后：这是"壳被行星整片盖掉"的根因修复。
            if (BaseQueue(RenderBand.SurfaceOverlay) <= VanillaWorldQueues.Terrain)
            {
                errors.Add("SurfaceOverlay 必须 > 原版地形队列 3500：否则壳先落笔、行星后画并写深度，整圈壳被盖掉");
            }

            bool anyOpaque = false;
            bool anyTransparent = false;
            for (int i = 0; i < BaseQueues.Length; i++)
            {
                if (IsTransparent((RenderBand)i))
                {
                    anyTransparent = true;
                }
                else
                {
                    anyOpaque = true;
                }
            }
            if (!anyOpaque)
            {
                errors.Add("带表里没有任何不透明带");
            }
            if (!anyTransparent)
            {
                errors.Add("带表里没有任何半透明带");
            }

            return errors;
        }

        private static int IndexOf(RenderBand band)
        {
            int index = (int)band;
            if ((uint)index >= (uint)BaseQueues.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(band), band, "未登记的队列带");
            }
            return index;
        }
    }
}
