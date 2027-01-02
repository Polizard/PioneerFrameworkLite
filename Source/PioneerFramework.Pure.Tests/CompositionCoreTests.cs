using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 阶段二 S02 纯核：永久并入（同图）的坐标/旋转换算、重复 ID 重命名与父子引用修复、hullBounds 扩张、能力/标签并集与预检。
    /// 纯测试不依赖 Verse/Unity，也不触碰真实 Map；运行时事务/回滚见 CompositionRuntimeTests。
    /// </summary>
    public sealed class CompositionCoreTests
    {
        private static CraftMergeRequest Request() => new()
        {
            operationId = "merge-op",
            targetCraftId = 10,
            sourceCraftId = 20,
            targetMapId = 7,
            sourceMapId = 7,
            targetOriginX = 10,
            targetOriginZ = 10,
            targetYawSteps = 0,
            sourceOriginX = 10,
            sourceOriginZ = 10,
            sourceYawSteps = 0,
            targetMapWidth = 60,
            targetMapHeight = 60,
            targetHullBounds = new Vector3(10f, 4f, 10f),
            sourceHullBounds = new Vector3(6f, 4f, 6f),
            targetCells = { new DockCell(5, 5), new DockCell(6, 5) },
            sourceCells = { new DockCell(7, 5), new DockCell(8, 5) },
            targetKind = CraftKind.Ship,
            sourceKind = CraftKind.Ship,
            targetCapabilities = CraftCapabilities.Cargo,
            sourceCapabilities = CraftCapabilities.Crew,
            targetCapabilityTags = { "A", "B" },
            sourceCapabilityTags = { "B", "C" }
        };

        private static void AssertSameRotation(Quaternion expected, Quaternion actual)
        {
            float dot = expected.X * actual.X + expected.Y * actual.Y + expected.Z * actual.Z + expected.W * actual.W;
            Assert.True(MathF.Abs(MathF.Abs(dot) - 1f) < 1e-4f, $"四元数不一致：dot={dot} expected={expected} actual={actual}");
        }

        [Fact]
        public void SameMapMerge_KeepsCellsInPlaceAndCombinesIdentity()
        {
            CraftMergeRequest req = Request();
            req.targetInstalledParts.Add(new PartPlacement { instanceId = "t1", defName = "T", localPosition = new Vector3(1f, 0f, 0f) });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "s1", defName = "S", localPosition = new Vector3(2f, 0f, 1f) });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "s2", defName = "S2", parentPartId = "s1", localPosition = new Vector3(0f, 0f, 1f) });
            req.targetDockingInterfaces.Add(new CraftPartInterfaceDef { id = "port", x = 3f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f });
            req.sourceDockingInterfaces.Add(new CraftPartInterfaceDef { id = "sport", x = -2f, y = 0f, z = 0.5f, normalX = -1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f });

            CraftCompositionPlan plan = CraftCompositionCore.Plan(req);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            // 同图：甲板格坐标不变，只把归属转给目标。
            Assert.Equal(new[] { new DockCell(7, 5), new DockCell(8, 5) }, plan.transferredCells.ToArray());
            // 根 Part 在相同 origin/yaw 下坐标不变；子件保持相对父件的变换。
            PartPlacement root = plan.mergedParts.Single(p => p.instanceId == "s1");
            PartPlacement child = plan.mergedParts.Single(p => p.instanceId == "s2");
            Assert.Equal(new Vector3(2f, 0f, 1f), root.localPosition);
            Assert.Equal("", root.parentPartId);
            Assert.Equal("s1", child.parentPartId);
            Assert.Equal(new Vector3(0f, 0f, 1f), child.localPosition);
            // 目标原有 Part 不进入"来源并入清单"（运行时在原列表上追加，不覆盖玩家已有安装件）。
            Assert.DoesNotContain(plan.mergedParts, p => p.instanceId == "t1");
            Assert.Single(plan.mergedParts, p => p.instanceId == "s1");
            // 接口不变。
            CraftPartInterfaceDef port = Assert.Single(plan.mergedInterfaces);
            Assert.Equal("sport", port.id);
            Assert.Equal(-2f, port.x, 3);
            Assert.Equal(0.5f, port.z, 3);
            Assert.Equal(-1f, port.normalX, 3);
            // 能力与标签取并集。
            Assert.Equal(CraftCapabilities.Cargo | CraftCapabilities.Crew, plan.mergedCapabilities);
            Assert.Equal(new[] { "A", "B", "C" }, plan.mergedCapabilityTags.ToArray());
            Assert.False(plan.targetBecomesBaseCraft);
            Assert.Empty(plan.renamedPartIds); // 无重复 ID 时不应重命名
            Assert.Empty(plan.renamedInterfaceIds);
        }

        [Fact]
        public void RotatedTarget_ConvertsRootPartsInterfacesRotationsAndHullBounds()
        {
            CraftMergeRequest req = Request();
            req.targetOriginX = 10;
            req.targetOriginZ = 10;
            req.targetYawSteps = 1; // 目标在图上顺时针 90°
            req.sourceOriginX = 12;
            req.sourceOriginZ = 10;
            req.sourceYawSteps = 0;
            req.targetHullBounds = new Vector3(6f, 4f, 6f);
            req.sourceHullBounds = new Vector3(8f, 4f, 4f); // dyaw 为奇数 → 目标系内尺寸交换为 4 x 8
            Quaternion sourcePartRotation = CraftDockingFrame.YawQuat(1);
            req.sourceInstalledParts.Add(new PartPlacement
            {
                instanceId = "root", defName = "R", localPosition = new Vector3(1f, 0f, 2f), localRotation = sourcePartRotation
            });
            req.sourceInstalledParts.Add(new PartPlacement
            {
                instanceId = "child", defName = "C", parentPartId = "root", localPosition = new Vector3(0f, 0f, 1f), localRotation = Quaternion.Identity
            });
            req.sourceDockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = "sport", x = 1f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f
            });

            CraftCompositionPlan plan = CraftCompositionCore.Plan(req);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            // 来源原点在目标局部系：source map (12,10) 相对 target map (10,10) = (2,0)，逆旋转 target yaw=1 → (0,2)。
            Assert.Equal(0f, plan.sourceOriginInTarget.X, 3);
            Assert.Equal(2f, plan.sourceOriginInTarget.Z, 3);
            // 根件：source local (1,0,2) → map (13,0,12) → target local 逆旋转 (3,2) by -1 → (-2,3)。
            PartPlacement root = plan.mergedParts.Single(p => p.instanceId == "root");
            Assert.Equal(-2f, root.localPosition.X, 3);
            Assert.Equal(0f, root.localPosition.Y, 3);
            Assert.Equal(3f, root.localPosition.Z, 3);
            // 旋转随体系换算：R(target.yaw - source.yaw) * q = Yaw(-1) * Yaw(1) = 单位。
            AssertSameRotation(Quaternion.Identity, root.localRotation);
            // 子件保持相对变换（只随父件整体走）。
            PartPlacement child = plan.mergedParts.Single(p => p.instanceId == "child");
            Assert.Equal(new Vector3(0f, 0f, 1f), child.localPosition);
            AssertSameRotation(Quaternion.Identity, child.localRotation);
            // 接口：local (1,0,0) → map (13,10) → target local (0,3)；法线 +X 在目标系 = R(-1)*X = +Z。
            CraftPartInterfaceDef port = Assert.Single(plan.mergedInterfaces);
            Assert.Equal(0f, port.x, 3);
            Assert.Equal(3f, port.z, 3);
            Assert.Equal(0f, port.normalX, 3);
            Assert.Equal(1f, port.normalZ, 3);
            // 上方向 (0,0,1) 在目标系 = R(-1)*Z = -X。
            Assert.Equal(-1f, port.upX, 3);
            Assert.Equal(0f, port.upZ, 3);
            // hullBounds：目标盒 ±3；来源盒在目标系中心 (0,2)、尺寸 4x8 → z ∈ [-2,6]；并集 z ∈ [-3,6] → 对称扩张 Z = 12。
            Assert.Equal(6f, plan.mergedHullBounds.X, 3);
            Assert.Equal(4f, plan.mergedHullBounds.Y, 3);
            Assert.Equal(12f, plan.mergedHullBounds.Z, 3);
            Assert.Equal(-3f, plan.hullMin.Z, 3);
            Assert.Equal(6f, plan.hullMax.Z, 3);
        }

        [Fact]
        public void HullBounds_SymmetricExpansionEnclosesOffCenterSource()
        {
            CraftMergeRequest req = Request();
            req.targetOriginX = 10;
            req.targetOriginZ = 10;
            req.sourceOriginX = 25;
            req.sourceOriginZ = 10;
            req.targetHullBounds = new Vector3(10f, 4f, 10f);
            req.sourceHullBounds = new Vector3(20f, 4f, 6f);
            req.sourceCells.Clear();
            req.sourceCells.Add(new DockCell(20, 10));
            req.sourceCells.Add(new DockCell(21, 10));

            CraftCompositionPlan plan = CraftCompositionCore.Plan(req);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            // 来源盒在目标局部系中心 x=15、半宽 10 → x ∈ [5,25]；目标 x ∈ [-5,5]；并集 [-5,25] → 对称尺寸 50。
            Assert.Equal(50f, plan.mergedHullBounds.X, 3);
            Assert.Equal(4f, plan.mergedHullBounds.Y, 3);
            Assert.Equal(10f, plan.mergedHullBounds.Z, 3);
            Assert.Equal(-5f, plan.hullMin.X, 3);
            Assert.Equal(25f, plan.hullMax.X, 3);
            // 对称扩张后的盒必须包住原始并集。
            Assert.True(plan.mergedHullBounds.X * 0.5f >= MathF.Abs(plan.hullMin.X) - 1e-3f);
            Assert.True(plan.mergedHullBounds.X * 0.5f >= MathF.Abs(plan.hullMax.X) - 1e-3f);
            Assert.True(plan.mergedHullBounds.Z * 0.5f >= MathF.Abs(plan.hullMin.Z) - 1e-3f);
            Assert.True(plan.mergedHullBounds.Z * 0.5f >= MathF.Abs(plan.hullMax.Z) - 1e-3f);
        }

        [Fact]
        public void DuplicateInstanceIds_AreRenamedAndParentReferencesFixed()
        {
            CraftMergeRequest req = Request();
            req.targetInstalledParts.Add(new PartPlacement { instanceId = "p1", defName = "T" });
            // 来源与目标重复、来源内部重复、自定义 hull 父引用、空 ID。
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "p1", defName = "S", parentPartId = "custom-hull" });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "p1", defName = "S", localPosition = new Vector3(5f, 0f, 0f) });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "c1", defName = "C", parentPartId = "p1" });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "c2", defName = "C", parentPartId = "p1" });
            req.sourceInstalledParts.Add(new PartPlacement { instanceId = "", defName = "E" });
            req.targetDockingInterfaces.Add(new CraftPartInterfaceDef { id = "port" });
            req.sourceDockingInterfaces.Add(new CraftPartInterfaceDef { id = "port", x = 1f });
            req.sourceDockingInterfaces.Add(new CraftPartInterfaceDef { id = "port", x = 2f });
            req.sourceDockingInterfaces.Add(new CraftPartInterfaceDef { id = "", x = 3f });

            CraftCompositionPlan plan = CraftCompositionCore.Plan(req);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            Assert.Equal(5, plan.mergedParts.Count);
            string[] ids = plan.mergedParts.Select(p => p.instanceId).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count()); // 全部唯一
            Assert.DoesNotContain(ids, id => id == "hull");
            // 来源第一个 p1 被改名为 p1-src20，第二个改名为 p1-src20-2。
            Assert.Contains("p1-src20", ids);
            Assert.Contains("p1-src20-2", ids);
            // 子件 parentPartId 修复到第一个改名后的根件；自定义 hull 父引用归一到 hull；根件位置按根件处理。
            PartPlacement c1 = plan.mergedParts.Single(p => p.instanceId == "c1");
            PartPlacement c2 = plan.mergedParts.Single(p => p.instanceId == "c2");
            Assert.Equal("p1-src20", c1.parentPartId);
            Assert.Equal("p1-src20", c2.parentPartId);
            PartPlacement renamedRoot = plan.mergedParts.Single(p => p.instanceId == "p1-src20");
            Assert.Equal("hull", renamedRoot.parentPartId);
            PartPlacement secondRoot = plan.mergedParts.Single(p => p.instanceId == "p1-src20-2");
            Assert.Equal(new Vector3(5f, 0f, 0f), secondRoot.localPosition);
            // 空 instanceId 被分配新 ID；重命名列表含 3 项（p1 两次 + 空 ID）。
            Assert.Equal(3, plan.renamedPartIds.Count);
            // 接口重复/空 id 同样重命名。
            Assert.Equal(3, plan.mergedInterfaces.Count);
            string[] portIds = plan.mergedInterfaces.Select(i => i.id).ToArray();
            Assert.Equal(portIds.Length, portIds.Distinct().Count());
            Assert.Contains("port-src20", portIds);
            Assert.Contains("port-src20-2", portIds);
            Assert.Equal(3, plan.renamedInterfaceIds.Count);
        }

        [Fact]
        public void Capabilities_UnionExplicitAndFreezeLegacyFallback()
        {
            // 旧版站（capabilities=None、base=true）并入普通船：目标成为基准并继承旧版站保护，不丢主图保护。
            CraftMergeRequest req = Request();
            req.targetKind = CraftKind.Ship;
            req.sourceKind = CraftKind.Station;
            req.targetCapabilities = CraftCapabilities.None;
            req.sourceCapabilities = CraftCapabilities.None;
            req.sourceIsBaseCraft = true;
            req.targetCapabilityTags = new List<string>();
            req.sourceCapabilityTags = new List<string>();

            CraftCompositionPlan plan = CraftCompositionCore.Plan(req);

            Assert.True(plan.Success);
            CraftCapabilities stationLegacy = CraftCapabilityRules.LegacyDefaults(CraftKind.Station, true);
            Assert.Equal(CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost | CraftCapabilities.Expansion | CraftCapabilities.Service, stationLegacy);
            Assert.Equal(stationLegacy, plan.mergedCapabilities);
            Assert.True(plan.targetBecomesBaseCraft);
            Assert.Contains(plan.notes, n => n.Contains("旧版回退"));

            // 目标旧版站 + 来源显式机动：保留站默认并追加机动。
            CraftMergeRequest req2 = Request();
            req2.targetKind = CraftKind.Station;
            req2.targetCapabilities = CraftCapabilities.None;
            req2.targetIsBaseCraft = true;
            req2.sourceCapabilities = CraftCapabilities.Mobility;
            req2.targetCapabilityTags = new List<string>();
            req2.sourceCapabilityTags = new List<string>();
            CraftCompositionPlan plan2 = CraftCompositionCore.Plan(req2);
            Assert.True(plan2.Success);
            Assert.Equal(stationLegacy | CraftCapabilities.Mobility, plan2.mergedCapabilities);
            Assert.True(plan2.targetBecomesBaseCraft);
        }

        [Fact]
        public void Prechecks_RejectInvalidRequestsWithReadableReasons()
        {
            Assert.Equal(CraftCompositionFailureCode.InvalidRequest, CraftCompositionCore.Plan(null).failures[0].code);

            CraftMergeRequest same = Request();
            same.sourceCraftId = same.targetCraftId;
            Assert.Equal(CraftCompositionFailureCode.SameCraft, CraftCompositionCore.Plan(same).failures[0].code);

            CraftMergeRequest noMap = Request();
            noMap.sourceMapId = -1;
            Assert.Equal(CraftCompositionFailureCode.NotOnMap, CraftCompositionCore.Plan(noMap).failures[0].code);

            CraftMergeRequest crossMap = Request();
            crossMap.sourceMapId = 8;
            CraftCompositionPlan cross = CraftCompositionCore.Plan(crossMap);
            Assert.Equal(CraftCompositionFailureCode.CrossMap, cross.failures[0].code);
            Assert.Contains("同", cross.failures[0].message);
            Assert.Contains("不迁移", cross.failures[0].message);

            CraftMergeRequest noCells = Request();
            noCells.sourceCells.Clear();
            Assert.Equal(CraftCompositionFailureCode.SourceHasNoCells, CraftCompositionCore.Plan(noCells).failures[0].code);

            CraftMergeRequest overlap = Request();
            overlap.targetCells.Add(new DockCell(7, 5));
            Assert.Equal(CraftCompositionFailureCode.CellConflict, CraftCompositionCore.Plan(overlap).failures[0].code);

            CraftMergeRequest outOfBounds = Request();
            outOfBounds.sourceCells.Add(new DockCell(60, 5));
            Assert.Equal(CraftCompositionFailureCode.CellOutOfBounds, CraftCompositionCore.Plan(outOfBounds).failures[0].code);

            CraftMergeRequest diffGroups = Request();
            diffGroups.targetEntityId = 1;
            diffGroups.targetGroupId = 100;
            diffGroups.sourceEntityId = 2;
            diffGroups.sourceGroupId = 200;
            CraftCompositionFailure groupFailure = CraftCompositionCore.Plan(diffGroups).failures[0];
            Assert.Equal(CraftCompositionFailureCode.EntityGroupConflict, groupFailure.code);
            Assert.Contains("编组", groupFailure.message);

            CraftMergeRequest sameEntity = Request();
            sameEntity.targetEntityId = 5;
            sameEntity.targetGroupId = 50;
            sameEntity.sourceEntityId = 5;
            sameEntity.sourceGroupId = 50;
            Assert.Equal(CraftCompositionFailureCode.EntityGroupConflict, CraftCompositionCore.Plan(sameEntity).failures[0].code);

            CraftMergeRequest incomplete = Request();
            incomplete.sourceEntityId = 6;
            incomplete.sourceGroupId = -1;
            Assert.Equal(CraftCompositionFailureCode.EntityGroupConflict, CraftCompositionCore.Plan(incomplete).failures[0].code);
        }

        [Fact]
        public void EntityBinding_TargetWithoutEntityAbsorbsSourceEntity_AndSameGroupKeepsTarget()
        {
            CraftMergeRequest adopt = Request();
            adopt.targetEntityId = -1;
            adopt.targetGroupId = -1;
            adopt.sourceEntityId = 31;
            adopt.sourceGroupId = 300;
            CraftCompositionPlan plan = CraftCompositionCore.Plan(adopt);
            Assert.True(plan.Success);
            Assert.True(plan.adoptedSourceEntity);
            Assert.Equal(31, plan.targetEntityId);
            Assert.Equal(300, plan.targetGroupId);

            CraftMergeRequest sameGroup = Request();
            sameGroup.targetEntityId = 11;
            sameGroup.targetGroupId = 100;
            sameGroup.sourceEntityId = 12;
            sameGroup.sourceGroupId = 100;
            CraftCompositionPlan keep = CraftCompositionCore.Plan(sameGroup);
            Assert.True(keep.Success);
            Assert.False(keep.adoptedSourceEntity);
            Assert.Equal(11, keep.targetEntityId);
            Assert.Equal(100, keep.targetGroupId);
            Assert.Contains(keep.notes, n => n.Contains("解除挂图"));
        }
    }
}
