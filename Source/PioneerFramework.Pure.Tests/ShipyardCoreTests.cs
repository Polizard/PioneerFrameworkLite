using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    /// <summary>
    /// 工作项 D（船坞与工程）纯核规则测试：只测 ShipyardCore / PartGeometry 的公开纯逻辑，
    /// 不造 Map、不依赖 Verse/Unity。运行时（Manager/组件/UI/存档）见结果里的未验证项。
    /// 覆盖：区域/能力/设备范围、安装碰撞、折叠展开、前置依赖、缺料软阻塞、扣料幂等、暂停恢复取消幂等、
    /// Refresh 能力变化与进度保留、T07 图外安装目标与操作位/交付位分离。
    /// </summary>
    public sealed class ShipyardCoreTests
    {
        // ── 测试夹具 ─────────────────────────────────────────────────────

        private static readonly Dictionary<string, CraftPartShape> Shapes = new()
        {
            ["mount"] = new CraftPartShape
            {
                defName = "mount", bounds = new Vector3(2f, 1f, 2f), foldedBounds = new Vector3(2f, 1f, 2f),
                surfaceMountable = true,
                materialDefNames = new[] { "Steel" }, materialCounts = new[] { 20 },
                interfaces = new[]
                {
                    new CraftPartInterfaceDef
                    {
                        id = "socket-a", kind = CraftMountKind.Socket, y = 0.5f,
                        normalX = 0f, normalY = 1f, normalZ = 0f,
                        upX = 0f, upY = 0f, upZ = 1f, width = 3f, height = 3f,
                        allowRotation = false, allowContinuousRotation = false,
                        fineOffsetMeters = 0.25f, fineRotationDegrees = 15f
                    }
                }
            },
            ["heavy"] = new CraftPartShape
            {
                defName = "heavy", bounds = new Vector3(2f, 2f, 2f), foldedBounds = new Vector3(2f, 2f, 2f),
                requiresSocket = true, surfaceMountable = true,
                materialDefNames = new[] { "Steel", "ComponentIndustrial" }, materialCounts = new[] { 40, 2 },
                interfaces = Array.Empty<CraftPartInterfaceDef>()
            },
            ["small"] = new CraftPartShape
            {
                defName = "small", bounds = new Vector3(1f, 1f, 1f), foldedBounds = new Vector3(1f, 1f, 1f),
                surfaceMountable = true,
                materialDefNames = new[] { "Steel" }, materialCounts = new[] { 10 },
                interfaces = Array.Empty<CraftPartInterfaceDef>()
            },
            ["radiator"] = new CraftPartShape
            {
                defName = "radiator", bounds = new Vector3(6f, 2f, 1f), foldedBounds = new Vector3(1f, 0.5f, 1f),
                folds = true, deployedClearance = new Vector3(0.5f, 0f, 0f), surfaceMountable = true,
                materialDefNames = new[] { "Steel" }, materialCounts = new[] { 15 },
                interfaces = Array.Empty<CraftPartInterfaceDef>()
            }
        };

        private static bool LookupShape(string defName, out CraftPartShape shape)
            => Shapes.TryGetValue(defName, out shape);

        private static CraftDesign Hull() => new()
        {
            designId = "ship-design-1", name = "测试船", kind = CraftKind.Ship,
            hull = new CraftHullSpec
            {
                instanceId = "hull", defName = "", bounds = new Vector3(10f, 4f, 10f), surfaceMountable = true
            }
        };

        /// <summary>默认船坞布局：40×40 施工范围 + 原点处一台具备 HullBuild/InstallPart/MaterialDelivery 的设备。</summary>
        private static ShipyardLayoutData Layout(Vector3? facilityPos = null, float workRange = 40f,
            ShipyardCapabilities caps = ShipyardCapabilities.HullBuild | ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery)
        {
            var layout = new ShipyardLayoutData
            {
                shipyardId = 7, label = "test-yard", isPrefab = true,
                region = ShipyardRegion.FromRect(-20, -20, 40, 40)
            };
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "f1", label = "prefab", definitionId = "PF_Shipyard_Prefab",
                kind = ShipyardFacilityKind.Prefab, capabilities = caps,
                position = facilityPos ?? Vector3.Zero, workRange = workRange,
                workPerSecond = 1f, automation = 0f, isOperational = true
            });
            return layout;
        }

        private static PartPlacement AddRoot(CraftDesign design, string defName, Vector3 localPosition, string instanceId)
        {
            var placement = new PartPlacement
            {
                instanceId = instanceId, defName = defName, localPosition = localPosition,
                localRotation = Quaternion.Identity
            };
            design.parts.Add(placement);
            return placement;
        }

        private static ShipyardOrder OrderFrom(ShipyardPlan plan, string orderId = "order-1", int craftId = 1)
            => ShipyardPlanner.CreateOrder(plan, orderId, 7, craftId, "ship-design-1", "在建飞船", 1);

        // ── 区域 / 能力 / 设备范围 ────────────────────────────────────────

        [Fact]
        public void RegionCapabilityAndEquipmentRangeFailuresAreReportedSeparately()
        {
            CraftDesign design = Hull();
            AddRoot(design, "small", new Vector3(0f, 3f, 0f), "p1");

            // 正常：区域非空 + 能力齐 → 无失败、item 待施工
            ShipyardLayoutData ok = Layout();
            ShipyardPlan okPlan = ShipyardPlanner.Plan(design, ok, Vector3.Zero, null, LookupShape);
            Assert.Single(okPlan.items);
            Assert.DoesNotContain(okPlan.failures, f => !f.soft); // 缺料是软失败，不应有硬阻塞
            Assert.Contains(okPlan.failures, f => f.code == ShipyardFailureCode.MissingMaterial && f.soft);
            Assert.Equal(ShipyardItemStatus.Pending, okPlan.items[0].status);

            // 区域为空 → RegionEmpty（硬阻塞，订单拿不到“开工成功”）
            ShipyardLayoutData emptyRegion = Layout();
            emptyRegion.region = new ShipyardRegion();
            ShipyardPlan emptyPlan = ShipyardPlanner.Plan(design, emptyRegion, Vector3.Zero, null, LookupShape);
            Assert.Contains(emptyPlan.failures, f => f.code == ShipyardFailureCode.RegionEmpty && !f.soft);
            ShipyardOrder emptyOrder = OrderFrom(emptyPlan);
            Assert.False(emptyOrder.TryStart(out string emptyReason));
            Assert.Equal(ShipyardOrderStatus.Blocked, emptyOrder.status);
            Assert.False(string.IsNullOrEmpty(emptyReason));

            // 缺 InstallPart（且没有 MaterialDelivery）→ 两个硬失败分别挂在 item 上
            ShipyardLayoutData noInstall = Layout(caps: ShipyardCapabilities.HullBuild);
            ShipyardPlan noInstallPlan = ShipyardPlanner.Plan(design, noInstall, Vector3.Zero, null, LookupShape);
            Assert.Contains(noInstallPlan.failures,
                f => f.code == ShipyardFailureCode.MissingInstallCapability && f.itemId == "part:p1" && !f.soft);
            Assert.Contains(noInstallPlan.failures,
                f => f.code == ShipyardFailureCode.MissingMaterialDelivery && f.itemId == "part:p1" && !f.soft);
            Assert.Equal(ShipyardItemStatus.Blocked, noInstallPlan.items[0].status);
            // Plan 不落 lastFailure；CreateOrder 才挂到 item 上（首条硬失败）
            ShipyardOrder noInstallOrder = OrderFrom(noInstallPlan);
            Assert.Equal(ShipyardFailureCode.MissingInstallCapability, noInstallOrder.FindItem("part:p1")!.lastFailure!.code);

            // 有 InstallPart 但设备够不到目标 → EquipmentOutOfRange（超范围 ≠ 缺设备）
            ShipyardLayoutData tooShort = Layout(facilityPos: new Vector3(100f, 0f, 0f), workRange: 5f);
            ShipyardPlan shortPlan = ShipyardPlanner.Plan(design, tooShort, Vector3.Zero, null, LookupShape);
            Assert.Contains(shortPlan.failures,
                f => f.code == ShipyardFailureCode.EquipmentOutOfRange && f.itemId == "part:p1" && !f.soft);
            Assert.DoesNotContain(shortPlan.failures, f => f.code == ShipyardFailureCode.MissingInstallCapability);
            Assert.Equal(ShipyardItemStatus.Blocked, shortPlan.items[0].status);

            // 能力汇总按位判断（HullBuild+InstallPart+MaterialDelivery）
            Assert.True(ok.HasCapability(ShipyardCapabilities.HullBuild));
            Assert.True(ok.HasCapability(ShipyardCapabilities.InstallPart));
            Assert.True(ok.HasCapability(ShipyardCapabilities.MaterialDelivery));
            Assert.False(ok.HasCapability(ShipyardCapabilities.Automation));
            Assert.Equal(ShipyardCapabilities.HullBuild | ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery, ok.Capabilities);
        }

        [Fact]
        public void PendingDeckCellsOutsideRegionOrWithoutHullBuildAreReported()
        {
            CraftDesign design = Hull();
            AddRoot(design, "small", new Vector3(0f, 3f, 0f), "p1");
            ShipyardLayoutData layout = Layout();
            layout.region = ShipyardRegion.FromRect(0, 0, 5, 5);
            var deckCells = new List<ShipyardCell> { new(1, 1), new(9, 9) };

            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, deckCells, LookupShape);
            Assert.DoesNotContain(plan.failures, f => f.code == ShipyardFailureCode.CellOutsideRegion && f.itemId == "deck:1,1");
            Assert.Contains(plan.failures, f => f.code == ShipyardFailureCode.CellOutsideRegion && f.itemId == "deck:9,9" && !f.soft);
            Assert.Contains(plan.failures, f => f.code == ShipyardFailureCode.CellOutsideRegion && f.itemId == "deck:9,9" && f.message.Contains("(9,9)"));

            // 有待完工甲板单但船坞没有 HullBuild → NoHullBuildCapability（硬）
            ShipyardLayoutData noHull = Layout(caps: ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery);
            ShipyardPlan noHullPlan = ShipyardPlanner.Plan(design, noHull, Vector3.Zero, deckCells, LookupShape);
            Assert.Contains(noHullPlan.failures, f => f.code == ShipyardFailureCode.NoHullBuildCapability && !f.soft);

            // 没有待完工甲板单时，不因缺 HullBuild 报错（只影响甲板格）
            ShipyardPlan noDeckPlan = ShipyardPlanner.Plan(design, noHull, Vector3.Zero, null, LookupShape);
            Assert.DoesNotContain(noDeckPlan.failures, f => f.code == ShipyardFailureCode.NoHullBuildCapability);
        }

        // ── T07：图外安装目标 + 操作位/交付位分离 ─────────────────────────

        [Fact]
        public void ExternalTargetBeyondRegionAndMapOnlyNeedsEquipmentRangeAndKeepsPositionsSeparate()
        {
            CraftDesign design = Hull();
            // 安装目标在施工范围（0..4）与地图之外：局部 (100,6,100) → 世界 (100,6,100)
            AddRoot(design, "small", new Vector3(100f, 6f, 100f), "far");
            var layout = new ShipyardLayoutData
            {
                shipyardId = 9, label = "external-target", isPrefab = false,
                region = ShipyardRegion.FromRect(0, 0, 4, 4)
            };
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "arm-1", label = "arm", kind = ShipyardFacilityKind.Module,
                capabilities = ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery,
                position = new Vector3(96f, 0f, 100f), workRange = 8f,
                operatorPosition = new Vector3(95f, 0f, 99f), hasOperatorPosition = true,
                deliveryPosition = new Vector3(96f, 0f, 101f), hasDeliveryPosition = true
            });
            Assert.False(layout.region.Contains(100, 100));

            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            Assert.DoesNotContain(plan.failures, f => !f.soft);
            ShipyardWorkItem item = Assert.Single(plan.items);
            Assert.Equal(new Vector3(100f, 6f, 100f), item.targetPosition);
            // 操作位/交付位与安装位置分开，并记录在 item 上（T07）
            Assert.True(item.hasOperatorPosition);
            Assert.True(item.hasDeliveryPosition);
            Assert.Equal(new Vector3(95f, 0f, 99f), item.operatorPosition);
            Assert.Equal(new Vector3(96f, 0f, 101f), item.deliveryPosition);
            Assert.NotEqual(item.targetPosition, item.operatorPosition);
            Assert.NotEqual(item.targetPosition, item.deliveryPosition);
            // 目标越出施工范围不产生区域失败（区域只约束甲板格）；订单可正常开工
            ShipyardOrder order = OrderFrom(plan);
            Assert.True(order.TryStart(out string reason), reason);

            // 设备 workRange 不够 → EquipmentOutOfRange；此时不记录操作位/交付位
            layout.facilities[0].workRange = 3f;
            ShipyardPlan outPlan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            ShipyardWorkItem outItem = Assert.Single(outPlan.items);
            Assert.Contains(outPlan.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange && f.itemId == outItem.itemId);
            Assert.False(outItem.hasOperatorPosition);
            Assert.False(outItem.hasDeliveryPosition);

            // 设施停用（仍在布局但 isOperational=false）：核心按“有安装能力但无可用设备”报 EquipmentOutOfRange（非缺设备）；
            // 运行时 ShipyardManager.RefreshOrder 会再用 ShipyardWorkRules.FindDisabledInstallFacilityCovering 细化为 EquipmentDisabled，见集成测试
            layout.facilities[0].workRange = 8f;
            layout.facilities[0].isOperational = false;
            ShipyardPlan disabledPlan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            Assert.Contains(disabledPlan.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange);
            Assert.DoesNotContain(disabledPlan.failures, f => f.code == ShipyardFailureCode.MissingInstallCapability);
        }

        // ── 安装碰撞 / 折叠展开 ──────────────────────────────────────────

        [Fact]
        public void InstallCollisionIsHardAndLocatesTheAffectedParts()
        {
            CraftDesign design = Hull();
            AddRoot(design, "small", new Vector3(0f, 3f, 0f), "a");
            AddRoot(design, "small", new Vector3(0.2f, 3f, 0f), "b"); // 与 a 的 1×1×1 包围盒重叠

            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, LookupShape);
            Assert.Contains(plan.failures,
                f => f.code == ShipyardFailureCode.Collision && !f.soft && (f.itemId == "part:a" || f.itemId == "part:b"));
            ShipyardWorkItem itemA = plan.items.Single(i => i.partInstanceId == "a");
            ShipyardWorkItem itemB = plan.items.Single(i => i.partInstanceId == "b");
            Assert.Equal(ShipyardItemStatus.Blocked, itemA.status);
            Assert.Equal(ShipyardItemStatus.Blocked, itemB.status);
            // Plan 不落 lastFailure；CreateOrder 才把它挂到 item 上（UI/推进都读 lastFailure）
            ShipyardOrder order = OrderFrom(plan);
            ShipyardWorkItem orderItemA = order.FindItem("part:a")!;
            Assert.NotNull(orderItemA.lastFailure);
            Assert.Equal(ShipyardFailureCode.Collision, orderItemA.lastFailure!.code);
            Assert.Equal("a", orderItemA.lastFailure!.partId);
            Assert.False(order.TryStart(out string collisionReason));
            Assert.Equal(ShipyardOrderStatus.Blocked, order.status);
            Assert.False(string.IsNullOrEmpty(collisionReason));

            // 移开重叠件后碰撞失败消失
            design.parts.Single(p => p.instanceId == "b").localPosition = new Vector3(4f, 3f, 0f);
            ShipyardPlan movedPlan = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, LookupShape);
            Assert.DoesNotContain(movedPlan.failures, f => f.code == ShipyardFailureCode.Collision);
        }

        [Fact]
        public void FoldedPartCanBeInstalledWhileDeployedClearanceIsReportedAsSoft()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "radiator", "", "surface+y", LookupShape,
                out PartPlacement? radiator, out PartPlacementReport addReport), addReport.issues.FirstOrDefault()?.message);
            Assert.NotNull(radiator);
            Assert.Equal(CraftFoldState.Folded, radiator!.foldState);
            // 另一件根件放在“展开后净空”覆盖范围内：折叠态不碰，展开态才碰。
            AddRoot(design, "small", new Vector3(3.2f, 3.02f, 0f), "other");

            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(workRange: 40f), Vector3.Zero, null, LookupShape);
            ShipyardWorkItem radItem = plan.items.Single(i => i.partInstanceId == radiator.instanceId);
            Assert.Contains(plan.failures,
                f => f.code == ShipyardFailureCode.DeployedBlocked && f.soft && f.itemId == radItem.itemId);
            Assert.DoesNotContain(plan.failures, f => f.code == ShipyardFailureCode.Collision && f.itemId == radItem.itemId);
            Assert.NotEqual(ShipyardItemStatus.Blocked, radItem.status);

            // 展开受阻是软失败：订单里不挂硬阻塞，收拢仍可安装、可推进到完工
            ShipyardOrder order = OrderFrom(plan);
            ShipyardWorkItem orderRad = order.FindItem(radItem.itemId)!;
            Assert.Null(orderRad.lastFailure);
            Assert.True(order.TryStart(out string reason), reason);
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            Assert.True(order.AdvanceWork(orderRad.itemId, orderRad.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, orderRad.status);

            // 非折叠件被标成 Folded → FoldedNotSupported 映射为硬 Collision（不可静默通过）
            CraftDesign bad = Hull();
            AddRoot(bad, "small", new Vector3(0f, 3f, 0f), "flat").foldState = CraftFoldState.Folded;
            ShipyardPlan badPlan = ShipyardPlanner.Plan(bad, Layout(), Vector3.Zero, null, LookupShape);
            Assert.Contains(badPlan.failures, f => f.code == ShipyardFailureCode.Collision && !f.soft && f.itemId == "part:flat");
            Assert.Equal(ShipyardItemStatus.Blocked, badPlan.items[0].status);
        }

        // ── 前置依赖 ─────────────────────────────────────────────────────

        private static CraftDesign DesignWithParentAndIndependent(
            out PartPlacement mount, out PartPlacement heavy, out PartPlacement independent)
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", LookupShape,
                out PartPlacement? m, out _));
            mount = m!;
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount.instanceId, "socket-a", LookupShape,
                out PartPlacement? h, out PartPlacementReport heavyReport), heavyReport.issues.FirstOrDefault()?.message);
            heavy = h!;
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface-x", LookupShape,
                out PartPlacement? i, out PartPlacementReport indReport), indReport.issues.FirstOrDefault()?.message);
            independent = i!;
            return design;
        }

        [Fact]
        public void UnfinishedParentBlocksOnlyDependentItemWhileIndependentItemsProceed()
        {
            CraftDesign design = DesignWithParentAndIndependent(out PartPlacement mount, out PartPlacement heavy, out PartPlacement independent);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(workRange: 40f), Vector3.Zero, null, LookupShape);
            Assert.DoesNotContain(plan.failures, f => !f.soft);
            ShipyardWorkItem mountItem = plan.items.Single(i => i.partInstanceId == mount.instanceId);
            ShipyardWorkItem heavyItem = plan.items.Single(i => i.partInstanceId == heavy.instanceId);
            ShipyardWorkItem indItem = plan.items.Single(i => i.partInstanceId == independent.instanceId);

            // 前置只挂在子件上；父件/独立件没有前置
            Assert.Contains(mountItem.itemId, heavyItem.prerequisites);
            Assert.Empty(indItem.prerequisites);
            Assert.Empty(mountItem.prerequisites);
            // 父件未完成只阻塞该子件（item 级），不是订单硬失败
            Assert.Equal(mountItem.itemId, heavyItem.blockedByItemId);
            Assert.Equal(ShipyardItemStatus.Blocked, heavyItem.status);
            Assert.Equal(ShipyardItemStatus.Pending, mountItem.status);
            Assert.Equal(ShipyardItemStatus.Pending, indItem.status);
            Assert.DoesNotContain(plan.failures, f => f.code == ShipyardFailureCode.MissingPrerequisite);

            ShipyardOrder order = OrderFrom(plan);
            Assert.True(order.TryStart(out string startReason), startReason);
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status); // 缺料是软等待，不是 Blocked
            Assert.True(order.TryChargeMaterials((d, n) => n, out string chargeReason), chargeReason);
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);

            // 父件未完成：子件拒绝推进（工时不变）
            Assert.False(order.AdvanceWork(heavyItem.itemId, 100f));
            Assert.Equal(0f, heavyItem.workDone);
            // 独立件可继续并完工
            Assert.True(order.AdvanceWork(indItem.itemId, indItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, indItem.status);
            // 父件完工后子件才能推进
            Assert.True(order.AdvanceWork(mountItem.itemId, mountItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, mountItem.status);
            Assert.True(order.AdvanceWork(heavyItem.itemId, heavyItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, heavyItem.status);
            Assert.Equal(ShipyardOrderStatus.Completed, order.status);
        }

        [Fact]
        public void RefreshUnblocksDependentItemAfterParentCompletes()
        {
            CraftDesign design = DesignWithParentAndIndependent(out PartPlacement mount, out PartPlacement heavy, out _);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(workRange: 40f), Vector3.Zero, null, LookupShape);
            ShipyardOrder order = OrderFrom(plan);
            Assert.True(order.TryStart(out _));
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            ShipyardWorkItem mountItem = order.FindItem("part:" + mount.instanceId)!;
            ShipyardWorkItem heavyItem = order.FindItem("part:" + heavy.instanceId)!;
            Assert.Equal(mountItem.itemId, heavyItem.blockedByItemId);

            Assert.True(order.AdvanceWork(mountItem.itemId, mountItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, mountItem.status);
            // 刷新：父件已完成 → 子件解除前置阻塞（材料已扣且尚未开工 → Ready）
            ShipyardPlanner.Refresh(design, Layout(workRange: 40f), order, Vector3.Zero, LookupShape);
            Assert.Equal("", heavyItem.blockedByItemId);
            Assert.Null(heavyItem.lastFailure);
            Assert.Equal(ShipyardItemStatus.Ready, heavyItem.status);
        }

        // ── 缺料软阻塞 / 扣料幂等 ────────────────────────────────────────

        [Fact]
        public void MaterialChargingIsIdempotentAndMissingMaterialIsOnlySoft()
        {
            CraftDesign design = DesignWithParentAndIndependent(out _, out _, out _);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(workRange: 40f), Vector3.Zero, null, LookupShape);
            ShipyardOrder order = OrderFrom(plan); // mount: Steel 20；heavy: Steel 40 + ComponentIndustrial 2；small: Steel 10

            Assert.True(order.TryStart(out _)); // 缺料不算硬阻塞：能提交，状态 WaitingForMaterials
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status);
            Assert.Null(order.FirstHardFailure);
            Assert.Contains(order.SoftFailures, f => f.code == ShipyardFailureCode.MissingMaterial);
            Assert.DoesNotContain(order.HardFailures, f => f.code == ShipyardFailureCode.MissingMaterial);
            Assert.False(order.AdvanceWork(plan.items[0].itemId, 10f)); // 未扣料不能推进

            // 总需求：Steel 70（mount 20 + heavy 40 + small 10）、ComponentIndustrial 2。
            // 库存只够部分 Steel（30/70）与全部 ComponentIndustrial（2）
            var stock = new Dictionary<string, int> { ["Steel"] = 30, ["ComponentIndustrial"] = 2 };
            int consumedSteel = 0, consumedComp = 0;
            int Consume(string def, int need)
            {
                if (!stock.TryGetValue(def, out int have) || have <= 0) return 0;
                int take = Math.Min(have, need);
                stock[def] = have - take;
                if (def == "Steel") consumedSteel += take; else consumedComp += take;
                return take;
            }

            Assert.False(order.TryChargeMaterials(Consume, out _));
            Assert.Equal(30, consumedSteel);
            Assert.Equal(2, consumedComp);
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status);

            // 幂等：库存已空，再调不会重复扣已 charged 的部分
            Assert.False(order.TryChargeMaterials(Consume, out _));
            Assert.Equal(30, consumedSteel);
            Assert.Equal(2, consumedComp);

            // 再补 50 Steel：只需再扣缺口 40（heavy 30 + small 10），不能把已扣的 30 重复扣掉
            stock["Steel"] = 50;
            Assert.True(order.TryChargeMaterials(Consume, out _));
            Assert.Equal(70, consumedSteel);
            Assert.Equal(2, consumedComp);
            Assert.Equal(10, stock["Steel"]); // 多出的 10 不动
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);

            // 材料齐备后重复调用不再扣任何东西
            Assert.True(order.TryChargeMaterials(Consume, out _));
            Assert.Equal(70, consumedSteel);
            Assert.Equal(2, consumedComp);
            Assert.Equal(10, stock["Steel"]);

            // 每行 charged == required、delivered == charged，且不会超扣
            foreach (ShipyardWorkItem item in order.items)
            {
                Assert.True(item.materialsCharged);
                foreach (ShipyardMaterialRequirement row in item.materials)
                {
                    Assert.Equal(row.required, row.charged);
                    Assert.Equal(row.charged, row.delivered);
                    Assert.Equal(0, row.Remaining);
                }
            }
        }

        // ── 暂停 / 继续 / 取消幂等 ────────────────────────────────────────

        [Fact]
        public void PauseResumeCancelAreIdempotentAndTerminalOrdersRejectWork()
        {
            CraftDesign design = Hull();
            AddRoot(design, "small", new Vector3(0f, 3f, 0f), "p1");
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, LookupShape);
            ShipyardOrder order = OrderFrom(plan);
            Assert.True(order.TryStart(out _));
            Assert.True(order.TryStart(out _)); // 提交幂等
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);
            ShipyardWorkItem item = order.items[0];

            // 暂停：重复调用不改变状态；暂停中拒绝推进
            Assert.True(order.Pause());
            Assert.False(order.Pause());
            Assert.Equal(ShipyardOrderStatus.Paused, order.status);
            Assert.False(order.AdvanceWork(item.itemId, 5f));
            // 继续：重复调用无效；恢复后可推进
            Assert.True(order.Resume());
            Assert.False(order.Resume());
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);
            Assert.True(order.AdvanceWork(item.itemId, 1f));
            Assert.Equal(1f, item.workDone, 3);

            // 取消：只结算一次（cancelSettled 只置一次）；不自动清材料账；取消后拒绝推进/扣料/暂停/继续
            Assert.True(order.Cancel("test-cancel"));
            Assert.False(order.Cancel("again"));
            Assert.True(order.cancelSettled);
            Assert.Equal("test-cancel", order.cancelReason);
            Assert.Equal(ShipyardOrderStatus.Cancelled, order.status);
            Assert.False(order.Pause());
            Assert.False(order.Resume());
            Assert.False(order.AdvanceWork(item.itemId, 5f));
            Assert.False(order.TryChargeMaterials((d, n) => n, out _));
            Assert.Equal(1f, item.workDone, 3);
            Assert.True(item.materials[0].charged > 0); // 留账：已扣材料记录仍在
            ShipyardWorkItem cancelledItem = order.items[0];
            Assert.Equal(ShipyardItemStatus.Cancelled, cancelledItem.status);

            // 已完成的订单不能再取消/暂停/继续/扣料
            CraftDesign design2 = Hull();
            AddRoot(design2, "small", new Vector3(0f, 3f, 0f), "p2");
            ShipyardPlan plan2 = ShipyardPlanner.Plan(design2, Layout(), Vector3.Zero, null, LookupShape);
            ShipyardOrder done = OrderFrom(plan2, "order-2", 2);
            Assert.True(done.TryStart(out _));
            Assert.True(done.TryChargeMaterials((d, n) => n, out _));
            Assert.True(done.AdvanceWork(done.items[0].itemId, 1000f));
            Assert.Equal(ShipyardOrderStatus.Completed, done.status);
            Assert.False(done.Cancel("nope"));
            Assert.False(done.Cancel("nope-again"));
            Assert.False(done.Pause());
            Assert.False(done.Resume());
            Assert.False(done.TryChargeMaterials((d, n) => n, out _));
            Assert.False(done.AdvanceWork(done.items[0].itemId, 1f));
        }

        // ── Refresh：能力变化与进度保留 ──────────────────────────────────

        [Fact]
        public void RefreshPreservesProgressAndFailureReasonsFollowCapabilityChanges()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface+y", LookupShape,
                out PartPlacement? part, out _));
            Assert.NotNull(part);
            ShipyardLayoutData layout = Layout(workRange: 40f);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            ShipyardOrder order = OrderFrom(plan);
            Assert.True(order.TryStart(out _));
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            ShipyardWorkItem item = order.items[0];
            Assert.True(order.AdvanceWork(item.itemId, 10f));
            float before = item.workDone;
            Assert.True(before > 0f);

            // 设施停用（仍在布局，isOperational=false）：核心报 EquipmentOutOfRange（有 InstallPart 设施但无可用设备）
            layout.facilities[0].isOperational = false;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Equal(ShipyardItemStatus.Blocked, item.status);
            ShipyardFailure? failure = order.failures.FirstOrDefault(f => f.itemId == item.itemId && !f.soft);
            Assert.NotNull(failure);
            Assert.Equal(ShipyardFailureCode.EquipmentOutOfRange, failure!.code);
            Assert.Same(failure, item.lastFailure); // lastFailure 与 failures 是同一对象，UI 与推进判断一致
            Assert.Equal(before, item.workDone);     // 进度保留
            Assert.True(item.materialsCharged);      // 已扣料保留
            Assert.False(order.AdvanceWork(item.itemId, 5f));

            // 设施失去 InstallPart 能力：失败原因变成“缺设备”
            layout.facilities[0].isOperational = true;
            layout.facilities[0].capabilities = ShipyardCapabilities.HullBuild | ShipyardCapabilities.MaterialDelivery;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Contains(order.failures,
                f => f.code == ShipyardFailureCode.MissingInstallCapability && f.itemId == item.itemId && !f.soft);
            Assert.NotNull(order.FirstHardFailure);
            Assert.Equal(ShipyardFailureCode.MissingInstallCapability, item.lastFailure!.code);

            // 恢复能力：硬失败清除、进度保留、可继续推进
            layout.facilities[0].capabilities = ShipyardCapabilities.HullBuild | ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Null(item.lastFailure);
            Assert.Equal(ShipyardItemStatus.InProgress, item.status);
            Assert.Equal(before, item.workDone);
            Assert.True(order.AdvanceWork(item.itemId, 5f));
            Assert.Equal(before + 5f, item.workDone, 3);

            // 设施 range 缩小导致目标超出：再次变回超范围（软硬区分仍正确）
            layout.facilities[0].workRange = 0.5f;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Contains(order.failures,
                f => f.code == ShipyardFailureCode.EquipmentOutOfRange && f.itemId == item.itemId && !f.soft);
            Assert.Equal(before + 5f, item.workDone, 3);
        }

        [Fact]
        public void BlockedOrderRecoversAfterCapabilityRefreshWithoutLosingStartedState()
        {
            CraftDesign design = Hull();
            AddRoot(design, "small", new Vector3(0f, 3f, 0f), "p1");
            ShipyardLayoutData layout = Layout(caps: ShipyardCapabilities.HullBuild);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            ShipyardOrder order = OrderFrom(plan);
            Assert.False(order.TryStart(out string reason));
            Assert.True(order.started);            // 硬阻塞也保留已提交登记（船坞可先开工铺甲板、后补设备）
            Assert.Equal(ShipyardOrderStatus.Blocked, order.status);
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.False(order.AdvanceWork(order.items[0].itemId, 10f));

            layout.facilities[0].capabilities = ShipyardCapabilities.HullBuild | ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Null(order.FirstHardFailure);
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status);
            Assert.True(order.TryStart(out _)); // 已 started：幂等返回
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);
            Assert.True(order.AdvanceWork(order.items[0].itemId, order.items[0].workRequired));
            Assert.Equal(ShipyardOrderStatus.Completed, order.status);
        }
    }
}
