using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 船坞运行时（工作项 D）里不依赖真实 Map 的纯逻辑测试：设备选择/自动化产率策略、设计同步（边建边设计）、
    /// 存档 DTO 往返、施工范围中心。Manager/Comp/UI 的 Map 生命周期与存档读写不在本文件（需游戏内人验）。
    /// </summary>
    public class ShipyardRuntimeLogicTests
    {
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
                        allowRotation = false, allowContinuousRotation = false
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
            }
        };

        private static bool LookupShape(string defName, out CraftPartShape shape)
            => Shapes.TryGetValue(defName, out shape);

        private static CraftDesign Hull() => new()
        {
            designId = "ship-design-test", name = "测试船", kind = CraftKind.Ship, revision = 1,
            hull = new CraftHullSpec
            {
                instanceId = "hull", defName = "", bounds = new Vector3(10f, 4f, 10f), surfaceMountable = true
            }
        };

        private static ShipyardLayoutData Layout()
        {
            var layout = new ShipyardLayoutData
            {
                shipyardId = 3, label = "test", isPrefab = false,
                region = ShipyardRegion.FromRect(-20, -20, 40, 40)
            };
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "core", label = "core", kind = ShipyardFacilityKind.Core,
                capabilities = ShipyardCapabilities.HullBuild | ShipyardCapabilities.MaterialDelivery,
                position = Vector3.Zero, workRange = 0f, workPerSecond = 0.5f
            });
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "arm", label = "arm", kind = ShipyardFacilityKind.Module,
                capabilities = ShipyardCapabilities.InstallPart | ShipyardCapabilities.MaterialDelivery,
                position = Vector3.Zero, workRange = 40f, workPerSecond = 1f
            });
            return layout;
        }

        // ── 设备选择 / 自动化产率 ────────────────────────────────────────

        [Fact]
        public void FindWorkFacility_PicksNearestOperationalInstallFacility_AndTieBreaksByFacilityId()
        {
            var layout = new ShipyardLayoutData
            {
                shipyardId = 1, region = ShipyardRegion.FromRect(-10, -10, 20, 20)
            };
            layout.facilities.Add(new ShipyardFacilityData { facilityId = "f-b", capabilities = ShipyardCapabilities.InstallPart, position = new Vector3(0, 0, 0), workRange = 10f, isOperational = true });
            layout.facilities.Add(new ShipyardFacilityData { facilityId = "f-a", capabilities = ShipyardCapabilities.InstallPart, position = new Vector3(0, 0, 0), workRange = 10f, isOperational = true });
            layout.facilities.Add(new ShipyardFacilityData { facilityId = "f-disabled", capabilities = ShipyardCapabilities.InstallPart, position = new Vector3(0, 0, 0), workRange = 10f, isOperational = false });
            layout.facilities.Add(new ShipyardFacilityData { facilityId = "f-hull", capabilities = ShipyardCapabilities.HullBuild, position = new Vector3(0, 0, 0), workRange = 10f, isOperational = true });
            layout.facilities.Add(new ShipyardFacilityData { facilityId = "f-far", capabilities = ShipyardCapabilities.InstallPart, position = new Vector3(50, 0, 0), workRange = 5f, isOperational = true });

            // 同距离并列 → 取 facilityId 字典序较小者（与布局顺序无关）
            ShipyardFacilityData tie = ShipyardWorkRules.FindWorkFacility(layout, new Vector3(1f, 0f, 0f));
            Assert.NotNull(tie);
            Assert.Equal("f-a", tie.facilityId);

            // 停用设施不参与选机
            ShipyardFacilityData near = ShipyardWorkRules.FindWorkFacility(layout, new Vector3(5f, 0f, 0f));
            Assert.Equal("f-a", near.facilityId);

            // 远处的 InstallPart 设备覆盖 51 附近目标
            ShipyardFacilityData far = ShipyardWorkRules.FindWorkFacility(layout, new Vector3(51f, 0f, 0f));
            Assert.NotNull(far);
            Assert.Equal("f-far", far.facilityId);

            // 没有任何 InstallPart 设备覆盖 → null（与规划器 EquipmentOutOfRange 同口径）
            Assert.Null(ShipyardWorkRules.FindWorkFacility(layout, new Vector3(30f, 0f, 0f)));

            // 不提供 InstallPart 的设备（只有 HullBuild）永远不被选来施工
            var onlyHull = new ShipyardLayoutData();
            onlyHull.facilities.Add(new ShipyardFacilityData { facilityId = "f-hull", capabilities = ShipyardCapabilities.HullBuild, position = Vector3.Zero, workRange = 100f });
            Assert.Null(ShipyardWorkRules.FindWorkFacility(onlyHull, Vector3.Zero));
            Assert.Null(ShipyardWorkRules.FindWorkFacility(null, Vector3.Zero));
        }

        [Fact]
        public void StandardWorkPolicy_ScalesByAutomationOnlyWhenAutomationCapabilityPresent()
        {
            var policy = new StandardShipyardWorkPolicy();
            var shipyard = new ShipyardRuntime { shipyardId = 1 };
            var item = new ShipyardWorkItem { itemId = "part:x", targetPosition = new Vector3(1f, 0f, 0f) };

            var manual = new ShipyardFacilityData
            {
                facilityId = "manual", capabilities = ShipyardCapabilities.InstallPart,
                workPerSecond = 2f, automation = 0.5f, isOperational = true, workRange = 10f
            };
            Assert.Equal(2f, policy.GetWorkPerSecond(shipyard, item, manual), 3); // 没有 Automation 能力 → 不看 automation 字段

            var automated = new ShipyardFacilityData
            {
                facilityId = "auto", capabilities = ShipyardCapabilities.InstallPart | ShipyardCapabilities.Automation,
                workPerSecond = 2f, automation = 0.5f, isOperational = true, workRange = 10f
            };
            Assert.Equal(3f, policy.GetWorkPerSecond(shipyard, item, automated), 3); // 2 * (1 + 0.5)

            var fullAuto = new ShipyardFacilityData
            {
                facilityId = "full", capabilities = ShipyardCapabilities.InstallPart | ShipyardCapabilities.Automation,
                workPerSecond = 2f, automation = 1.5f, isOperational = true, workRange = 10f
            };
            Assert.Equal(4f, policy.GetWorkPerSecond(shipyard, item, fullAuto), 3); // automation 夹到 1 → 2 * 2

            var disabled = new ShipyardFacilityData
            {
                facilityId = "off", capabilities = ShipyardCapabilities.InstallPart | ShipyardCapabilities.Automation,
                workPerSecond = 2f, automation = 1f, isOperational = false
            };
            Assert.Equal(0f, policy.GetWorkPerSecond(shipyard, item, disabled), 3);
            var zeroRate = new ShipyardFacilityData { facilityId = "zero", capabilities = ShipyardCapabilities.InstallPart, workPerSecond = 0f, isOperational = true };
            Assert.Equal(0f, policy.GetWorkPerSecond(shipyard, item, zeroRate), 3);
            Assert.Equal(0f, policy.GetWorkPerSecond(shipyard, item, null), 3);
        }

        [Fact]
        public void DisabledInstallFacilityHelper_DistinguishesDisabledFromOutOfRange()
        {
            var layout = new ShipyardLayoutData();
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "arm-off", label = "arm", capabilities = ShipyardCapabilities.InstallPart,
                position = Vector3.Zero, workRange = 10f, isOperational = false
            });
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "arm-far", label = "arm-far", capabilities = ShipyardCapabilities.InstallPart,
                position = new Vector3(50f, 0f, 0f), workRange = 5f, isOperational = true
            });

            // 目标在停用设备范围内 → 可细化为“设备已停用”
            ShipyardFacilityData covered = ShipyardWorkRules.FindDisabledInstallFacilityCovering(layout, new Vector3(3f, 0f, 0f));
            Assert.NotNull(covered);
            Assert.Equal("arm-off", covered.facilityId);

            // 目标超出停用设备范围 → null（保持核心的 EquipmentOutOfRange，不误报成停用）
            Assert.Null(ShipyardWorkRules.FindDisabledInstallFacilityCovering(layout, new Vector3(20f, 0f, 0f)));

            // 停用设备没有 InstallPart 能力时不算
            layout.facilities[0].capabilities = ShipyardCapabilities.None;
            Assert.Null(ShipyardWorkRules.FindDisabledInstallFacilityCovering(layout, new Vector3(3f, 0f, 0f)));
        }

        // ── 设计同步：边建边设计 ─────────────────────────────────────────

        [Fact]
        public void OrderSync_AddsNewPartsCancelsRemovedAndKeepsCompletedLedger()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", LookupShape,
                out PartPlacement mount, out PartPlacementReport mountReport), mountReport.issues.FirstOrDefault()?.message);
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface-x", LookupShape,
                out PartPlacement independent, out PartPlacementReport indReport), indReport.issues.FirstOrDefault()?.message);
            ShipyardLayoutData layout = Layout();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "order-9", 3, 42, design.designId, "在建飞船", design.revision);
            Assert.True(order.TryStart(out string startReason), startReason);
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));

            ShipyardWorkItem mountItem = order.FindItem("part:" + mount.instanceId);
            Assert.NotNull(mountItem);
            Assert.True(order.AdvanceWork(mountItem.itemId, mountItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, mountItem.status);
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);

            // 设计变更：移除独立件（标记 cancelled，等价于设计器删除），新增一个挂到已完成父件上的重件
            design.revision++;
            independent.cancelled = true;
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount.instanceId, "socket-a", LookupShape,
                out PartPlacement heavy, out PartPlacementReport heavyReport), heavyReport.issues.FirstOrDefault()?.message);
            Assert.Equal(2, design.revision);

            int smallChargedBefore = order.FindItem("part:" + independent.instanceId).materials[0].charged;
            bool changed = ShipyardOrderSync.SyncWithDesign(design, layout, order, Vector3.Zero, LookupShape);
            Assert.True(changed);

            // 删除的未完成件 → Cancelled，保留已扣材料账（不自动退款）
            ShipyardWorkItem smallItem = order.FindItem("part:" + independent.instanceId);
            Assert.Equal(ShipyardItemStatus.Cancelled, smallItem.status);
            Assert.Equal(smallChargedBefore, smallItem.materials[0].charged);
            Assert.True(smallItem.materials[0].charged > 0);
            // 已完成件保持 Completed
            Assert.Equal(ShipyardItemStatus.Completed, order.FindItem("part:" + mount.instanceId).status);
            // 新增件：带材料行与前置（父件 itemId）
            ShipyardWorkItem heavyItem = order.FindItem("part:" + heavy.instanceId);
            Assert.NotNull(heavyItem);
            Assert.Contains("part:" + mount.instanceId, heavyItem.prerequisites);
            Assert.Equal(2, heavyItem.materials.Count);
            Assert.Contains(heavyItem.materials, m => m.thingDefName == "Steel" && m.required == 40);
            Assert.Contains(heavyItem.materials, m => m.thingDefName == "ComponentIndustrial" && m.required == 2);
            Assert.False(heavyItem.materialsCharged);
            Assert.Equal(design.revision, order.designRevision);
            Assert.Equal(design.designId, order.designId);

            // Refresh：父件已完成 → 新件前置解除；缺料仍是软阻塞（Pending）
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Equal("", heavyItem.blockedByItemId);
            Assert.Null(heavyItem.lastFailure);
            Assert.Equal(ShipyardItemStatus.Pending, heavyItem.status);
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status); // 新件材料未扣：软等待，不是硬阻塞

            // 再次充值只扣新件缺口；重复同步幂等（不再新增/取消）
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            Assert.True(heavyItem.materialsCharged);
            Assert.False(ShipyardOrderSync.SyncWithDesign(design, layout, order, Vector3.Zero, LookupShape));
            Assert.Equal(3, order.items.Count);

            // 推进新件完工 → 订单完成
            Assert.True(order.AdvanceWork(heavyItem.itemId, heavyItem.workRequired));
            Assert.Equal(ShipyardItemStatus.Completed, heavyItem.status);
            Assert.Equal(ShipyardOrderStatus.Completed, order.status);
            // 完成后同步不再改动（terminal）
            Assert.False(ShipyardOrderSync.SyncWithDesign(design, layout, order, Vector3.Zero, LookupShape));
        }

        [Fact]
        public void OrderSync_AddsParentAndChildTogetherAndLinksPrerequisite()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface-x", LookupShape, out PartPlacement small, out _));
            ShipyardLayoutData layout = Layout();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, LookupShape);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "order-10", 3, 43, design.designId, "在建飞船", design.revision);
            Assert.True(order.TryStart(out _));
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));

            // 一次设计保存里同时新增父件与子件
            design.revision++;
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", LookupShape, out PartPlacement mount, out _));
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount.instanceId, "socket-a", LookupShape, out PartPlacement heavy, out _));
            Assert.True(ShipyardOrderSync.SyncWithDesign(design, layout, order, Vector3.Zero, LookupShape));

            ShipyardWorkItem mountItem = order.FindItem("part:" + mount.instanceId);
            ShipyardWorkItem heavyItem = order.FindItem("part:" + heavy.instanceId);
            Assert.NotNull(mountItem);
            Assert.NotNull(heavyItem);
            Assert.Contains(mountItem.itemId, heavyItem.prerequisites);
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, LookupShape);
            Assert.Equal(mountItem.itemId, heavyItem.blockedByItemId);
            Assert.Equal(ShipyardItemStatus.Blocked, heavyItem.status);
            Assert.Equal(ShipyardItemStatus.Pending, mountItem.status);
            Assert.Null(order.FirstHardFailure); // 前置等待不是订单级硬阻塞
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status); // 新件未扣料
        }

        [Fact]
        public void Continuation_DecidesSameCraftForCancelOrNewParts_AndFollowUpPlanMarksInstalledPartsCompleted()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", LookupShape, out PartPlacement mount, out _));
            var craft = new CraftRecord
            {
                craftId = 77, designId = design.designId, state = CraftState.Ready, mapId = 5, originX = 10, originZ = 10
            };
            craft.InstallPart(mount);
            ShipyardLayoutData layout = Layout();

            // 已完成且设计没有新件 → 不继续（重复开工 = 新建目标船）
            var completed = new ShipyardOrder
            {
                orderId = "o1", shipyardId = 3, designId = design.designId, craftId = 77,
                status = ShipyardOrderStatus.Completed, started = true
            };
            Assert.False(ShipyardOrderContinuation.ShouldContinueOnSameCraft(completed, craft, design.designId, design));

            // 已完成但设计新增了未装船的件 → 继续同一艘船补建
            design.revision++;
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount.instanceId, "socket-a", LookupShape,
                out PartPlacement added, out PartPlacementReport addReport), addReport.issues.FirstOrDefault()?.message);
            Assert.True(ShipyardOrderContinuation.ShouldContinueOnSameCraft(completed, craft, design.designId, design));

            // 已取消（同一设计、原目标船还在）→ 继续同一艘船
            var cancelled = new ShipyardOrder
            {
                orderId = "o2", shipyardId = 3, designId = design.designId, craftId = 77,
                status = ShipyardOrderStatus.Cancelled, started = true, cancelSettled = true
            };
            Assert.True(ShipyardOrderContinuation.ShouldContinueOnSameCraft(cancelled, craft, design.designId, design));
            // 设计不同 / 船的设计不匹配 / 目标船已毁 → 不继续（走新船）
            Assert.False(ShipyardOrderContinuation.ShouldContinueOnSameCraft(cancelled, craft, "other-design", design));
            Assert.False(ShipyardOrderContinuation.ShouldContinueOnSameCraft(cancelled,
                new CraftRecord { craftId = 78, designId = "other-design" }, design.designId, design));
            craft.state = CraftState.Destroyed;
            Assert.False(ShipyardOrderContinuation.ShouldContinueOnSameCraft(cancelled, craft, design.designId, design));
            craft.state = CraftState.Ready;

            // 后续订单计划：已装件记 Completed 且材料记满（不再扣料/推进），新增件照常待施工
            ShipyardPlan plan = ShipyardOrderContinuation.BuildFollowUpPlan(design, craft, layout, new Vector3(10f, 0f, 10f), LookupShape);
            ShipyardWorkItem mountItem = plan.items.Single(i => i.partInstanceId == mount.instanceId);
            ShipyardWorkItem addedItem = plan.items.Single(i => i.partInstanceId == added.instanceId);
            Assert.Equal(ShipyardItemStatus.Completed, mountItem.status);
            Assert.Equal(mountItem.workRequired, mountItem.workDone);
            Assert.True(mountItem.materialsCharged);
            Assert.All(mountItem.materials, m => Assert.Equal(m.required, m.charged));
            Assert.NotEqual(ShipyardItemStatus.Completed, addedItem.status);
            Assert.False(addedItem.materialsCharged);
            Assert.Contains(mountItem.itemId, addedItem.prerequisites);

            ShipyardOrder followUp = ShipyardPlanner.CreateOrder(plan, "o3", 3, 77, design.designId, craft.name, design.revision);
            Assert.True(followUp.TryStart(out string why), why);
            Assert.True(followUp.TryChargeMaterials((d, n) => n, out _));
            Assert.Equal(0, mountItem.materials.Sum(m => m.charged - m.required)); // 旧件不重复扣 / 不超扣
            Assert.True(addedItem.materialsCharged);
            ShipyardPlanner.Refresh(design, layout, followUp, new Vector3(10f, 0f, 10f), LookupShape);
            Assert.Null(followUp.FirstHardFailure);
            Assert.Equal("", addedItem.blockedByItemId);
            Assert.False(followUp.AdvanceWork(mountItem.itemId, 100f)); // 已完成的旧件不再推进
            Assert.True(followUp.AdvanceWork(addedItem.itemId, addedItem.workRequired));
            Assert.Equal(ShipyardOrderStatus.Completed, followUp.status);
        }

        // ── 存档 DTO 往返（不依赖 Scribe；只测字段映射）───────────────────

        [Fact]
        public void SaveDtos_RoundTripOrderAndRegionFields()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", LookupShape, out PartPlacement mount, out _));
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount.instanceId, "socket-a", LookupShape, out PartPlacement heavy, out _));
            ShipyardLayoutData layout = Layout();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, new Vector3(11f, 0f, -4f), null, LookupShape);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "order-11", 3, 44, design.designId, "在建飞船", design.revision);
            Assert.True(order.TryStart(out _));
            Assert.True(order.TryChargeMaterials((d, n) => n, out _));
            ShipyardWorkItem heavyItem = order.FindItem("part:" + heavy.instanceId);
            ShipyardWorkItem mountItem = order.FindItem("part:" + mount.instanceId);
            Assert.True(order.AdvanceWork(mountItem.itemId, mountItem.workRequired));
            order.Pause();
            order.Cancel("测试取消");

            ShipyardOrderSave save = ShipyardOrderSave.From(order);
            ShipyardOrder restored = save.ToOrder();
            Assert.Equal(order.orderId, restored.orderId);
            Assert.Equal(order.shipyardId, restored.shipyardId);
            Assert.Equal(order.designId, restored.designId);
            Assert.Equal(order.craftName, restored.craftName);
            Assert.Equal(order.craftId, restored.craftId);
            Assert.Equal(order.designRevision, restored.designRevision);
            Assert.Equal(order.status, restored.status);
            Assert.Equal(order.started, restored.started);
            Assert.Equal(order.paused, restored.paused);
            Assert.Equal(order.cancelSettled, restored.cancelSettled);
            Assert.Equal(order.cancelReason, restored.cancelReason);
            Assert.Equal(order.items.Count, restored.items.Count);
            Assert.Equal(order.failures.Count, restored.failures.Count);

            ShipyardWorkItem restoredHeavy = restored.FindItem("part:" + heavy.instanceId);
            Assert.NotNull(restoredHeavy);
            Assert.Equal(heavyItem.targetPosition, restoredHeavy.targetPosition);
            Assert.Equal(heavyItem.hasOperatorPosition, restoredHeavy.hasOperatorPosition);
            Assert.Equal(heavyItem.hasDeliveryPosition, restoredHeavy.hasDeliveryPosition);
            Assert.Equal(heavyItem.operatorPosition, restoredHeavy.operatorPosition);
            Assert.Equal(heavyItem.deliveryPosition, restoredHeavy.deliveryPosition);
            Assert.Equal(heavyItem.workRequired, restoredHeavy.workRequired);
            Assert.Equal(heavyItem.workDone, restoredHeavy.workDone);
            Assert.Equal(heavyItem.blockedByItemId, restoredHeavy.blockedByItemId);
            Assert.Equal(heavyItem.materialsCharged, restoredHeavy.materialsCharged);
            Assert.Equal(heavyItem.materials.Count, restoredHeavy.materials.Count);
            for (int i = 0; i < heavyItem.materials.Count; i++)
            {
                Assert.Equal(heavyItem.materials[i].thingDefName, restoredHeavy.materials[i].thingDefName);
                Assert.Equal(heavyItem.materials[i].required, restoredHeavy.materials[i].required);
                Assert.Equal(heavyItem.materials[i].charged, restoredHeavy.materials[i].charged);
                Assert.Equal(heavyItem.materials[i].delivered, restoredHeavy.materials[i].delivered);
            }
            Assert.Equal(heavyItem.prerequisites, restoredHeavy.prerequisites);
            // 取消后未完成件应持久化为 Cancelled，已完成件保持 Completed
            Assert.Equal(ShipyardItemStatus.Completed, restored.FindItem("part:" + mount.instanceId).status);
            Assert.Equal(ShipyardItemStatus.Cancelled, restoredHeavy.status);

            // 施工范围 DTO：矩形与显式格列表
            ShipyardRegion rect = ShipyardRegion.FromRect(3, 4, 11, 12);
            ShipyardRegion rectBack = ShipyardRegionSave.From(rect).ToRegion();
            Assert.True(rectBack.rectangular);
            Assert.Equal(3, rectBack.minX);
            Assert.Equal(4, rectBack.minZ);
            Assert.Equal(11, rectBack.width);
            Assert.Equal(12, rectBack.height);
            Assert.Equal(rect.EnumerateCells().Count, rectBack.EnumerateCells().Count);
            Assert.Contains(new ShipyardCell(13, 15), rectBack.EnumerateCells());
            Assert.DoesNotContain(new ShipyardCell(14, 15), rectBack.EnumerateCells());

            ShipyardRegion cells = ShipyardRegion.FromCells(new[] { new ShipyardCell(1, 2), new ShipyardCell(5, 6), new ShipyardCell(-3, 0) });
            ShipyardRegion cellsBack = ShipyardRegionSave.From(cells).ToRegion();
            Assert.False(cellsBack.rectangular);
            Assert.Equal(3, cellsBack.cells.Count);
            Assert.True(cellsBack.Contains(-3, 0));
            Assert.True(cellsBack.Contains(5, 6));
            Assert.False(cellsBack.Contains(1, 3));
        }

        // ── 施工范围中心（craft origin 约定）─────────────────────────────

        [Fact]
        public void RegionCenter_IsUsedAsCraftOrigin_ForRectAndExplicitCells()
        {
            Assert.Equal((25, 34), ShipyardManager.RegionCenter(ShipyardRegion.FromRect(20, 30, 10, 8)));
            Assert.Equal((20, 20), ShipyardManager.RegionCenter(ShipyardRegion.FromRect(20, 20, 1, 1)));
            Assert.Equal((0, 0), ShipyardManager.RegionCenter(null));
            Assert.Equal((0, 0), ShipyardManager.RegionCenter(new ShipyardRegion()));
            ShipyardRegion cells = ShipyardRegion.FromCells(new[]
            {
                new ShipyardCell(0, 0), new ShipyardCell(4, 0), new ShipyardCell(0, 2), new ShipyardCell(4, 2)
            });
            Assert.Equal((2, 1), ShipyardManager.RegionCenter(cells));
        }
    }
}
