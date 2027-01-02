using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>T8 离坞结果/预检代码（稳定字符串，供 UI/子模组/测试判断）。</summary>
    public static class ShipyardLeaveDockCodes
    {
        public const string Ok = "ok";
        public const string CraftMissing = "craft-missing";
        public const string NotShip = "not-ship";
        public const string CraftNotReady = "craft-not-ready";
        public const string AlreadyHasEntity = "already-has-entity";
        public const string NoShipyardOrder = "no-shipyard-order";
        public const string OrderCancelled = "order-cancelled";
        public const string OrderNotCompleted = "order-not-completed";
        public const string SourceMapMissing = "source-map-missing";
        public const string SourceMapNotTracked = "source-map-not-tracked";
        public const string IsBaseCraft = "is-base-craft";
        public const string PrimaryMapKeeper = "primary-map-keeper";
        public const string NoOwnedCells = "no-owned-cells";
        public const string PendingDeck = "pending-deck";
        public const string PendingConstruction = "pending-construction";
        public const string CrossBoundaryThing = "cross-boundary-thing";
        public const string AnchorInvalid = "anchor-invalid";
        public const string MissingPartDef = "missing-part-def";
        public const string DestroyedTankFuel = "destroyed-tank-fuel";
        public const string UnbackedFuelTank = "unbacked-fuel-tank";
        public const string MapPlanInvalid = "map-plan-invalid";
        public const string StationMissing = "station-missing";
        public const string MapCreateFailed = "map-create-failed";
        public const string MigrationRejected = "migration-rejected";
        public const string MigrationFailedRecovered = "migration-failed-recovered";
        public const string MigrationFailedUnrecovered = "migration-failed-unrecovered";
        public const string EntityBindFailed = "entity-bind-failed";
        public const string AlreadyCompleted = "already-completed";
        public const string PostVerifyFailed = "post-verify-failed";
    }

    /// <summary>
    /// 离坞预检的只读事实输入（纯数据；由运行时适配器采集，规则不读 Map/CraftRegistry）。
    /// 任一项为 false/非零即给出对应阻塞码；全部通过才允许离坞。
    /// </summary>
    public sealed class ShipyardLeaveDockFacts
    {
        public bool craftExists;
        public int craftId = -1;
        public CraftKind craftKind = CraftKind.Ship;
        public CraftState craftState = CraftState.Designing;
        public bool hasShipyardRuntime;
        public int shipyardId = -1;
        public bool hasOrder;
        public bool orderTargetsCraft;
        public bool orderCompleted;
        public bool orderCancelled;
        public bool sourceMapLoaded;
        public bool sourceMapTracked;
        public int sourceMapId = -1;
        public bool isBaseCraft;
        public bool hasPrimaryMapKeeper;
        public bool hasExistingEntity;
        public int ownedCellCount;
        public int pendingDeckOrderCount;
        public int pendingConstructionCount;
        public int crossBoundaryThingCount;
        public string crossBoundaryDetail = "";
        public bool anchorCraftExists;
        public bool anchorCraftIsBase;
        public bool anchorEntityExists;
        public bool anchorGroupActive;
        public bool anchorEntityInGroup;
        public bool anchorOrbitValid;
        public string anchorDetail = "";
        public bool sourceMapOwnerMatchesAnchor;
        public string sourceMapOwnerDetail = "";
        public int installedPartCount;
        public int missingPartDefCount;
        public int cancelledPartCount;
        public int destroyedTankWithFuelCount;
        public int unbackedTankCount;
        public string unbackedTankDetail = "";
        public bool mapPlanValid = true;
        public int mapWidth;
        public int mapHeight;
        public int mapOriginX;
        public int mapOriginZ;
        public string mapPlanDetail = "";
    }

    /// <summary>离坞预检结论（allowed/code/blockers/notes）。</summary>
    public sealed class ShipyardLeaveDockAssessment
    {
        public bool allowed;
        public string code = ShipyardLeaveDockCodes.Ok;
        public string message = "";
        public List<string> blockers = new();
        public List<string> notes = new();
    }

    /// <summary>
    /// T8 离坞纯规则（不依赖 Verse/Unity/Map）：
    /// · 预检事实 → 是否允许离坞 + 首个阻塞码 + 可读原因；
    /// · 独立图尺寸/原点规划（沿用 CraftMapMigration 的边距/下限/上限口径）；
    /// · 离坞编队与站体不重叠的安全间距（包围球半径 + 间隙）与偏移位置。
    /// </summary>
    public static class ShipyardLeaveDockRules
    {
        /// <summary>独立图边距（与 CraftMapMigration.DefaultExtractMargin 一致）。</summary>
        public const int ExtractMargin = 4;
        /// <summary>独立图最小边长（与 CraftMapMigration.MinIndependentMapSize 一致）。</summary>
        public const int MinIndependentMapSide = 12;
        /// <summary>单图技术上限（与 CraftDockingService.MaxMapSide 一致）。</summary>
        public const int MaxIndependentMapSide = 250;
        /// <summary>离坞时新编队相对站体编队的最小安全间隙（米，额外留白）。</summary>
        public const float SeparationClearanceMeters = 20f;
        /// <summary>有效轨道锚点的最低位置/速度模长（与 T3 核心舱部署判据同口径）。</summary>
        public const double MinAnchorPositionMagnitude = 1.0;
        public const double MinAnchorVelocityMagnitude = 1.0;

        public static ShipyardLeaveDockAssessment Evaluate(ShipyardLeaveDockFacts facts)
        {
            var a = new ShipyardLeaveDockAssessment();
            if (facts == null)
            {
                a.code = ShipyardLeaveDockCodes.CraftMissing;
                a.blockers.Add("缺少离坞预检输入。");
                a.message = a.blockers[0];
                return a;
            }
            if (!facts.craftExists)
            {
                a.code = ShipyardLeaveDockCodes.CraftMissing;
                a.blockers.Add($"找不到航天器 #{facts.craftId}。");
            }
            else
            {
                if (facts.craftKind != CraftKind.Ship)
                    a.blockers.Add($"航天器 #{facts.craftId} 不是飞船（{facts.craftKind}），不能按在建船离坞。");
                if (facts.craftState != CraftState.Ready)
                    a.blockers.Add($"航天器 #{facts.craftId} 状态为 {facts.craftState}，需要交付完工就绪（Ready）才能离坞。");
                if (facts.hasExistingEntity)
                    a.blockers.Add($"航天器 #{facts.craftId} 已绑定实体/编队；不能重复创建离坞实体。");
                if (!facts.hasShipyardRuntime || !facts.hasOrder || !facts.orderTargetsCraft)
                    a.blockers.Add($"航天器 #{facts.craftId} 不是当前船坞订单的目标船（需已交付完工的订单）。");
                else if (facts.orderCancelled)
                    a.blockers.Add($"船坞订单已取消，不能离坞。");
                else if (!facts.orderCompleted)
                    a.blockers.Add($"船坞订单尚未交付完工，不能离坞。");
                if (!facts.sourceMapLoaded)
                    a.blockers.Add($"航天器 #{facts.craftId} 的来源图 #{facts.sourceMapId} 未加载。");
                else if (!facts.sourceMapTracked)
                    a.blockers.Add($"航天器 #{facts.craftId} 所在的图 #{facts.sourceMapId} 不是受管的航天器/空间站图。");
                if (facts.isBaseCraft)
                    a.blockers.Add($"航天器 #{facts.craftId} 是所在图的基准船籍，不能当离坞船提取（基准图由主站/主船保留）。");
                if (facts.hasPrimaryMapKeeper)
                    a.blockers.Add($"航天器 #{facts.craftId} 具有主图保护能力，不能离坞。");
                if (facts.ownedCellCount <= 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 在来源图上没有归属甲板格，无法按归属提取。");
                if (facts.pendingDeckOrderCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 仍有 {facts.pendingDeckOrderCount} 个待完工的甲板订单，请先取消蓝图或完成施工。");
                if (facts.pendingConstructionCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 仍有 {facts.pendingConstructionCount} 个待施工站用甲板格，请先完工或取消。");
                if (facts.crossBoundaryThingCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 上有 {facts.crossBoundaryThingCount} 个跨界物件（{facts.crossBoundaryDetail}），不能带走站体/他船格。");
                if (!facts.anchorCraftExists || !facts.anchorCraftIsBase || !facts.anchorEntityExists || !facts.anchorGroupActive
                    || !facts.anchorEntityInGroup || !facts.anchorOrbitValid)
                    a.blockers.Add($"来源图没有可用于继承运动状态的有效站体锚点：{facts.anchorDetail}。");
                else if (!facts.sourceMapOwnerMatchesAnchor)
                    a.blockers.Add($"来源图的宿主绑定与站体锚点不一致：{facts.sourceMapOwnerDetail}。");
                if (facts.missingPartDefCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 有 {facts.missingPartDefCount} 个已装件的 ShipPartDef 缺失，无法恢复真实外部 Part。");
                if (facts.destroyedTankWithFuelCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 有 {facts.destroyedTankWithFuelCount} 个已损毁储罐仍登记燃料；请先修理/核对燃料账。");
                if (facts.unbackedTankCount > 0)
                    a.blockers.Add($"航天器 #{facts.craftId} 有 {facts.unbackedTankCount} 个不属于已装件的燃料账（{facts.unbackedTankDetail}），离坞会丢失这部分工质；请先处理。");
                if (!facts.mapPlanValid)
                    a.blockers.Add($"独立图规划失败：{facts.mapPlanDetail}");
            }
            a.allowed = a.blockers.Count == 0;
            a.code = a.allowed ? ShipyardLeaveDockCodes.Ok : FirstFailureCode(facts, a.blockers);
            a.message = a.allowed ? "预检通过。" : string.Join("；", a.blockers);
            return a;
        }

        private static string FirstFailureCode(ShipyardLeaveDockFacts f, List<string> blockers)
        {
            if (!f.craftExists) return ShipyardLeaveDockCodes.CraftMissing;
            if (f.craftKind != CraftKind.Ship) return ShipyardLeaveDockCodes.NotShip;
            if (f.craftState != CraftState.Ready) return ShipyardLeaveDockCodes.CraftNotReady;
            if (f.hasExistingEntity) return ShipyardLeaveDockCodes.AlreadyHasEntity;
            if (!f.hasShipyardRuntime || !f.hasOrder || !f.orderTargetsCraft) return ShipyardLeaveDockCodes.NoShipyardOrder;
            if (f.orderCancelled) return ShipyardLeaveDockCodes.OrderCancelled;
            if (!f.orderCompleted) return ShipyardLeaveDockCodes.OrderNotCompleted;
            if (!f.sourceMapLoaded) return ShipyardLeaveDockCodes.SourceMapMissing;
            if (!f.sourceMapTracked) return ShipyardLeaveDockCodes.SourceMapNotTracked;
            if (f.isBaseCraft) return ShipyardLeaveDockCodes.IsBaseCraft;
            if (f.hasPrimaryMapKeeper) return ShipyardLeaveDockCodes.PrimaryMapKeeper;
            if (f.ownedCellCount <= 0) return ShipyardLeaveDockCodes.NoOwnedCells;
            if (f.pendingDeckOrderCount > 0) return ShipyardLeaveDockCodes.PendingDeck;
            if (f.pendingConstructionCount > 0) return ShipyardLeaveDockCodes.PendingConstruction;
            if (f.crossBoundaryThingCount > 0) return ShipyardLeaveDockCodes.CrossBoundaryThing;
            if (!f.anchorCraftExists || !f.anchorCraftIsBase || !f.anchorEntityExists || !f.anchorGroupActive
                || !f.anchorEntityInGroup || !f.anchorOrbitValid || !f.sourceMapOwnerMatchesAnchor)
                return ShipyardLeaveDockCodes.AnchorInvalid;
            if (f.missingPartDefCount > 0) return ShipyardLeaveDockCodes.MissingPartDef;
            if (f.destroyedTankWithFuelCount > 0) return ShipyardLeaveDockCodes.DestroyedTankFuel;
            if (f.unbackedTankCount > 0) return ShipyardLeaveDockCodes.UnbackedFuelTank;
            if (!f.mapPlanValid) return ShipyardLeaveDockCodes.MapPlanInvalid;
            return blockers.Count > 0 ? ShipyardLeaveDockCodes.MapPlanInvalid : ShipyardLeaveDockCodes.Ok;
        }

        /// <summary>
        /// 由本船归属格的船体局部坐标（已按 yawSteps 反旋转）计算独立图尺寸与原点。
        /// 与原 Undock 提取同一口径：边距 ExtractMargin、最小边 12、超过 250 明确拒绝。
        /// </summary>
        public static (bool ok, int width, int height, int originX, int originZ, string error) PlanExtractionMap(
            IReadOnlyList<int> localXs, IReadOnlyList<int> localZs)
        {
            if (localXs == null || localZs == null || localXs.Count == 0 || localXs.Count != localZs.Count)
                return (false, 0, 0, 0, 0, "没有可用的船体局部甲板格坐标。");
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            for (int i = 0; i < localXs.Count; i++)
            {
                int x = localXs[i], z = localZs[i];
                if (x < minX) minX = x;
                if (z < minZ) minZ = z;
                if (x > maxX) maxX = x;
                if (z > maxZ) maxZ = z;
            }
            long widthL = (long)maxX - minX + 1 + ExtractMargin * 2;
            long heightL = (long)maxZ - minZ + 1 + ExtractMargin * 2;
            int width = (int)Math.Min(widthL, int.MaxValue);
            int height = (int)Math.Min(heightL, int.MaxValue);
            width = Math.Max(width, MinIndependentMapSide);
            height = Math.Max(height, MinIndependentMapSide);
            if (width > MaxIndependentMapSide || height > MaxIndependentMapSide)
                return (false, width, height, 0, 0, $"甲板范围对应 {width}x{height} 地图，超过单图上限 {MaxIndependentMapSide}，不自动拆分/缩放。");
            int originX = ExtractMargin - minX;
            int originZ = ExtractMargin - minZ;
            return (true, width, height, originX, originZ, "");
        }

        /// <summary>
        /// 新编队与站体编队的安全间距（米）：按两船水平包围半径（hullBounds.x/z 的对角半长）之和 + 固定间隙，
        /// 无论双方朝向如何，中心距大于该值即可保证包围球不相交（不与站体重叠）。
        /// </summary>
        public static float ComputeSeparationDistance(float stationHullX, float stationHullZ, float shipHullX, float shipHullZ, float clearanceMeters = SeparationClearanceMeters)
        {
            double sx = Math.Abs((double)stationHullX), sz = Math.Abs((double)stationHullZ);
            double vx = Math.Abs((double)shipHullX), vz = Math.Abs((double)shipHullZ);
            double stationRadius = 0.5 * Math.Sqrt(sx * sx + sz * sz);
            double shipRadius = 0.5 * Math.Sqrt(vx * vx + vz * vz);
            double clearance = Math.Max(0.0, clearanceMeters);
            return (float)(stationRadius + shipRadius + clearance);
        }

        /// <summary>把安全间距沿站体局部 +X 旋转到系统系，叠加到站体锚点位置；速度/姿态由调用方继承站体。</summary>
        public static DVector3 ComputeSeparatedPosition(DVector3 anchorPosition, DQuaternion anchorRotation, float distanceMeters)
        {
            if (!(distanceMeters > 0f) || float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters)) distanceMeters = 0f;
            DVector3 offset = DVector3.Rotate(new DVector3(distanceMeters, 0.0, 0.0), anchorRotation);
            return anchorPosition + offset;
        }
    }
}