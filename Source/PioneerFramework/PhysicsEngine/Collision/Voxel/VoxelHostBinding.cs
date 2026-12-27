using System.Collections.Generic;
using System.Diagnostics;

namespace PioneerFramework
{
    /// <summary>
    /// 体素宿主的**生产生命周期**（2026-11-28，授权件 `后端变更授权-20261128-体素宿主接线`）。
    ///
    /// 每 game tick 调一次 <see cref="Sync"/>（**不进物理步**）：
    ///   · 开关关 ⇒ 立即返回（零烘焙、零指纹；若之前挂过宿主则一次清掉）；
    ///   · 开关开 ⇒ 按指纹（`entitySetVersion ⊕ Σ partSetVersion`，XOR 与遍历序无关）判脏；
    ///     脏或没宿主 ⇒ `VoxelShipSource.Build` → `VoxelPartRegistry.Attach`；
    ///   · 每 tick 最多烘焙 <see cref="MaxBuildsPerTick"/> 艘，其余下个 tick 继续（避免单帧尖峰）；
    ///   · 不活跃/不可碰撞/已销毁的组 ⇒ Detach（宿主数 == 活跃船数）。
    ///
    /// 宿主**不进存档**：读档后由 <see cref="Reset"/> + 下一 tick 的 <see cref="Sync"/> 重建。
    /// 单帧成本：稳定态 = 遍历组 + 比较指纹（O(组数)）；变化态 = 2 × 烘焙（约 0.1–1 ms/艘）。
    /// </summary>
    public static class VoxelHostBinding
    {
        /// <summary>每 tick 烘焙上限（超出排队到下一 tick）。</summary>
        public const int MaxBuildsPerTick = 2;

        private static readonly Dictionary<int, int> Stamps = new(64);
        private static readonly HashSet<int> Live = new(64);
        private static readonly List<int> Stale = new(16);

        /// <summary>当前挂了宿主的组数（诊断）。</summary>
        public static int AttachedCount => Stamps.Count;
        /// <summary>累计烘焙次数 / 因预算跳过次数 / 退化（空/超限）次数。</summary>
        public static long Builds, BudgetSkips, Degenerate;
        /// <summary>最近一次烘焙耗时（ms）。</summary>
        public static double LastBuildMs;

        /// <summary>清空全部宿主与指纹（读档/新局/关开关时用）。</summary>
        public static void Reset()
        {
            VoxelPartRegistry.Clear();
            Stamps.Clear();
        }

        /// <summary>每 game tick 一次。2026-11-28 P1：总闸废弃，宿主常开（新船最多 2 艘/tick）。</summary>
        public static void Sync()
        {
            var sg = SpaceGameComp.GetCached();
            if (sg == null)
            {
                if (Stamps.Count > 0) Reset();
                return;
            }

            int built = 0;
            Live.Clear();
            foreach (var g in sg.GetAllGroups())
            {
                if (g == null) continue;
                if (!g.IsActive || !g.IsCollidable) continue;   // 不 live ⇒ 下面按 stale 摘掉

                int gid = g.GroupId;
                Live.Add(gid);

                int stamp = CalcStamp(g, sg);
                if (Stamps.TryGetValue(gid, out int old) && old == stamp) continue;
                if (built >= MaxBuildsPerTick) { BudgetSkips++; continue; }

                long t0 = Stopwatch.GetTimestamp();
                // 2b（2026-11-30）：单 Mappart 船（全船只此一件、有壳、件无旋转）⇒ 共享地图体素块。
                // 地图内容变化由 `MapComponent_VoxelWatcher` 原地增量，宿主不重建。
                bool mapHull = VoxelShipSource.TryBuildMapHull(g, sg, out VoxelGrid? grid, out DVector3 offset);
                if (!mapHull)
                    grid = VoxelShipSource.Build(g, sg, out offset);
                LastBuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

                if (grid == null)
                {
                    Degenerate++;
                    Stamps[gid] = stamp;   // 记指纹：退化船别每 tick 重试
                    continue;
                }

                VoxelPartRegistry.Attach(gid, new VoxelPart
                {
                    Grid = grid,
                    LocalOffset = offset,
                    Density = mapHull ? 0f : 1f,   // 地图块质量走 HullMass，体素只做碰撞（防双计）
                });
                // 盒集在 **tick 内**预建：物理步的 `PrepareStep` 只命中缓存（G4 要求步内 0 烘焙）
                VoxelBoxSet.Of(grid);
                Stamps[gid] = stamp;
                built++;
                Builds++;
            }

            // 已死/失活/不可碰撞的组：摘宿主（宿主数 == 活跃船数）
            if (Stamps.Count > 0)
            {
                Stale.Clear();
                foreach (var kv in Stamps)
                    if (!Live.Contains(kv.Key)) Stale.Add(kv.Key);
                for (int i = 0; i < Stale.Count; i++)
                {
                    VoxelPartRegistry.Detach(Stale[i]);
                    Stamps.Remove(Stale[i]);
                }
            }
        }

        /// <summary>该组是否**待烘焙**（还没有宿主指纹；下一个 tick 会补）。本步该对跳过，不造接触。</summary>
        public static bool IsPending(int groupId) => !Stamps.ContainsKey(groupId);

        /// <summary>该组是否**永久无网格**（已判退化/超 MaxCells；不会再尝试烘焙）。走组盒回退。</summary>
        public static bool IsDegenerate(int groupId)
            => Stamps.ContainsKey(groupId) && VoxelPartRegistry.Get(groupId)?.Grid == null;

        /// <summary>组销毁收束点调用（与 `CombatManager.OnGroupDestroyed` 同点）。</summary>
        public static void OnGroupDestroyed(int groupId)
        {
            VoxelPartRegistry.Detach(groupId);
            Stamps.Remove(groupId);
        }

        /// <summary>指纹：组实体集版本 ⊕ 各实体零件集版本（XOR 与遍历序无关，与惯量缓存同款口径）。</summary>
        private static int CalcStamp(SpaceEntityGroup group, SpaceGameComp sg)
        {
            int stamp = group.entitySetVersion * 397;

            // 2b：单 Mappart 船的宿主 = 地图体素块。块“有无”必须进指纹（箱 ↔ 块换一次）；
            // 块**内容**不进指纹（watcher 原地增量，共享同一个 VoxelGrid，重建宿主没必要）。
            bool mapHull = VoxelShipSource.TryGetMapHullPart(group, sg, out _, out var hullPart);
            if (mapHull)
            {
                bool hasBlock = MappartVoxelRegistry.TryGetForPart(hullPart, out _);
                stamp ^= hasBlock ? unchecked((int)0x5A5A5A5A) : 0x11111111;
            }

            foreach (int eid in group.GetEntityIds())
            {
                var e = sg.GetEntityById(eid);
                if (e != null)
                {
                    // 地图内容变化会经质量 → InvalidateStats → partSetVersion++；对单 Mappart 船
                    // 这种“零件几何没变”的抖动不能算脏，否则每建一堵墙都重挂宿主。
                    if (!mapHull) stamp ^= e.partSetVersion * 31;
                    stamp ^= e.IsCollidable ? 1 : 0;
                    stamp ^= e.Position.x.GetHashCode();
                    stamp ^= e.Position.y.GetHashCode();
                    stamp ^= e.Position.z.GetHashCode();
                }
            }
            return stamp;
        }

        /// <summary>一行诊断（验收/日志用）。</summary>
        public static string DebugLine()
            => $"宿主={VoxelPartRegistry.Count}｜烘焙累计={Builds}｜预算跳过={BudgetSkips}｜退化={Degenerate}" +
               $"｜最近烘焙={LastBuildMs:F2} ms";
    }
}
