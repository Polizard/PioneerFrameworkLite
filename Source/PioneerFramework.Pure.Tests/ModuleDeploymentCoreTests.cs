using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 S01 预制模块部署纯核：布局校验、核心地图尺寸/原点、扩建空位搜索、Def 默认条件与注册规则拒绝、布局快照编解码。
    /// 真实地图生成/建筑落位/Thing 生成不在纯核范围（运行时/游戏内验收）。</summary>
    public sealed class ModuleDeploymentCoreTests
    {
        private static CraftLayoutSnapshot ValidLayout(int w = 3, int h = 3)
        {
            var layout = new CraftLayoutSnapshot { width = w, height = h, hull = new CraftHullSpec { bounds = new Vector3(w, 4f, h) } };
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    layout.cells.Add(new CraftLayoutCell(x, z, "Concrete", "RoofConstructed"));
            return layout;
        }

        private static CraftModuleSpec CoreSpec(CraftLayoutSnapshot? layout = null) => new()
        {
            defName = "TestCore", label = "测试核心", category = CraftModuleCategory.Core,
            layout = layout ?? ValidLayout(), crewCapacity = 4f, requiresHostCore = false,
            deploymentMethod = ModuleDeploymentRules.DeploymentMethodIndependentMap, resultKind = CraftKind.Station
        };

        private static CraftModuleSpec ExpansionSpec(bool requiresCore = true) => new()
        {
            defName = "TestExpansion", label = "测试扩建", category = CraftModuleCategory.Expansion,
            layout = ValidLayout(5, 5), requiresHostCore = requiresCore,
            deploymentMethod = ModuleDeploymentRules.DeploymentMethodInPlaceAttach, resultKind = CraftKind.Ship,
            requiredHostCapabilities = new List<string> { "Expansion" },
            requiredFacilityDefNames = new List<string> { "PF_CraftModule_ExpansionDock" }
        };

        private static ModuleDeploymentContext CoreContext(CraftModuleSpec? spec, CraftLayoutSnapshot? layout = null) => new()
        {
            category = CraftModuleCategory.Core, moduleDefName = spec?.defName ?? "layout-only", spec = spec,
            layout = layout ?? spec?.layout, craftId = 1, craftExists = true, craftOperational = true,
            craftHasMap = false, craftState = CraftState.Ready, craftPayloadBound = true, craftAlreadyDeployed = false,
            payloadOccupantCount = 0
        };

        private static ModuleDeploymentContext ExpansionContext(CraftModuleSpec spec)
        {
            var ctx = new ModuleDeploymentContext
            {
                category = CraftModuleCategory.Expansion, moduleDefName = spec.defName, spec = spec, layout = spec.layout,
                craftId = 11, craftExists = true, craftOperational = true, craftHasMap = false, craftState = CraftState.Ready,
                craftPayloadBound = true, hostCraftId = 2, hostExists = true, hostOperational = true, hostHasMap = true,
                hostMapId = 7, hostCapabilities = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost | CraftCapabilities.Expansion,
                hostHasDeployedCore = true, hostMapWidth = 30, hostMapHeight = 30,
                hostFacilityDefNames = new List<string> { "PF_CraftModule_ExpansionDock", "PF_CraftModule_CommandConsole" }
            };
            return ctx;
        }

        [Fact]
        public void ValidateLayout_AcceptsValidAndRejectsBrokenLayouts()
        {
            CraftLayoutSnapshot ok = ValidLayout();
            ok.buildings.Add(new CraftLayoutBuilding { x = 0, z = 0, width = 2, height = 1, defName = "Wall" });
            Assert.True(ModuleDeploymentRules.ValidateLayout(ok).allowed);

            Assert.False(ModuleDeploymentRules.ValidateLayout(null).allowed);
            Assert.Equal(ModuleDeploymentCodes.LayoutInvalid, ModuleDeploymentRules.ValidateLayout(null).code);
            Assert.False(ModuleDeploymentRules.ValidateLayout(new CraftLayoutSnapshot { width = 3, height = 3 }).allowed);

            CraftLayoutSnapshot negative = ValidLayout();
            negative.cells.Add(new CraftLayoutCell(-1, 0, "Concrete"));
            Assert.False(ModuleDeploymentRules.ValidateLayout(negative).allowed);

            CraftLayoutSnapshot duplicate = ValidLayout();
            duplicate.cells.Add(new CraftLayoutCell(0, 0, "Concrete"));
            ModuleDeploymentDecision dup = ModuleDeploymentRules.ValidateLayout(duplicate);
            Assert.False(dup.allowed);
            Assert.Contains("重复", dup.message);

            CraftLayoutSnapshot overlap = ValidLayout();
            overlap.buildings.Add(new CraftLayoutBuilding { x = 0, z = 0, width = 2, height = 2, defName = "Wall" });
            overlap.buildings.Add(new CraftLayoutBuilding { x = 1, z = 1, width = 2, height = 2, defName = "Door" });
            ModuleDeploymentDecision overlapDecision = ModuleDeploymentRules.ValidateLayout(overlap);
            Assert.False(overlapDecision.allowed);
            Assert.Contains("重叠", overlapDecision.message);

            CraftLayoutSnapshot missingDef = ValidLayout();
            missingDef.buildings.Add(new CraftLayoutBuilding { x = 0, z = 0, width = 1, height = 1, defName = "" });
            Assert.False(ModuleDeploymentRules.ValidateLayout(missingDef).allowed);

            CraftLayoutSnapshot outOfBounds = ValidLayout();
            outOfBounds.buildings.Add(new CraftLayoutBuilding { x = 2, z = 2, width = 2, height = 2, defName = "Wall" });
            Assert.False(ModuleDeploymentRules.ValidateLayout(outOfBounds).allowed);

            CraftLayoutSnapshot duplicatePart = ValidLayout();
            duplicatePart.parts.Add(new PartPlacement { instanceId = "p1", defName = "PF_ShipPart_Tank_Debug" });
            duplicatePart.parts.Add(new PartPlacement { instanceId = "p1", defName = "PF_ShipPart_Tank_Debug" });
            Assert.False(ModuleDeploymentRules.ValidateLayout(duplicatePart).allowed);
        }

        [Fact]
        public void CoreMapSize_DefaultsToLayoutPlusMargin_ClampsToTechnicalRange_AndRejectsTooSmallRequests()
        {
            Assert.True(ModuleDeploymentRules.TryComputeCoreMapSize(7, 7, 0, 0, 4, out int w, out int h, out string note));
            Assert.Equal(20, w); // 7+8=15 → 技术下限 20
            Assert.Equal(20, h);
            Assert.Contains("夹取", note);

            Assert.True(ModuleDeploymentRules.TryComputeCoreMapSize(30, 30, 0, 0, 4, out w, out h, out _));
            Assert.Equal(38, w);
            Assert.Equal(38, h);

            Assert.True(ModuleDeploymentRules.TryComputeCoreMapSize(30, 30, 40, 36, 0, out w, out h, out _));
            Assert.Equal(40, w);
            Assert.Equal(36, h);

            Assert.False(ModuleDeploymentRules.TryComputeCoreMapSize(30, 30, 29, 40, 4, out _, out _, out string small));
            Assert.Contains("小于布局宽度", small);
            Assert.False(ModuleDeploymentRules.TryComputeCoreMapSize(300, 30, 0, 0, 4, out _, out _, out string tooBig));
            Assert.Contains("超过", tooBig);

            (int ox, int oz) = ModuleDeploymentRules.CenterOrigin(7, 7, 20, 20);
            Assert.Equal(6, ox);
            Assert.Equal(6, oz);
            Assert.Equal((0, 0), ModuleDeploymentRules.CenterOrigin(20, 20, 20, 20));
        }

        [Fact]
        public void FindExpansionOrigin_PicksAdjacentFreeArea_Deterministically_AndReportsNoSpace()
        {
            var hostCells = new List<(int x, int z)>();
            for (int x = 6; x <= 12; x++)
                for (int z = 6; z <= 12; z++)
                    hostCells.Add((x, z));
            var blocked = new HashSet<(int x, int z)>(hostCells);
            var result = ModuleDeploymentRules.FindExpansionOrigin(5, 5, 20, 20, hostCells, blocked, 1);
            Assert.True(result.HasValue);
            Assert.True(result!.Value.x >= 1 && result.Value.x + 5 <= 19);
            Assert.True(result.Value.z >= 1 && result.Value.z + 5 <= 19);
            foreach (var c in hostCells) Assert.False(c.x >= result.Value.x && c.x < result.Value.x + 5 && c.z >= result.Value.z && c.z < result.Value.z + 5);
            // 相邻优先：右侧/下方贴边候选应被选中（gap=0），且确定性排序。
            Assert.Equal(result, ModuleDeploymentRules.FindExpansionOrigin(5, 5, 20, 20, hostCells, blocked, 1));
            int gapX = result.Value.x > 12 ? result.Value.x - 12 - 1 : (result.Value.x + 4 < 6 ? 6 - (result.Value.x + 4) - 1 : 0);
            int gapZ = result.Value.z > 12 ? result.Value.z - 12 - 1 : (result.Value.z + 4 < 6 ? 6 - (result.Value.z + 4) - 1 : 0);
            Assert.Equal(0, gapX + gapZ);

            // 地图铺满阻塞格 ⇒ 明确返回 null（运行时给 NoSpace 原因）。
            var full = new List<(int x, int z)>();
            for (int x = 0; x < 20; x++) for (int z = 0; z < 20; z++) full.Add((x, z));
            Assert.Null(ModuleDeploymentRules.FindExpansionOrigin(5, 5, 20, 20, hostCells, full, 1));
            Assert.Null(ModuleDeploymentRules.FindExpansionOrigin(25, 5, 20, 20, hostCells, blocked, 1));
        }

        [Fact]
        public void Evaluate_AllowsMaplessPayload_ButRejectsHasMap_AlreadyDeployed_CategoryMismatch_AndOccupants()
        {
            CraftModuleSpec spec = CoreSpec();
            ModuleDeploymentContext ctx = CoreContext(spec);
            Assert.True(ModuleDeploymentRules.Evaluate(ctx, spec).allowed);
            Assert.Equal(ModuleDeploymentCodes.Ok, ModuleDeploymentRules.Evaluate(ctx, spec).code);

            ctx.craftHasMap = true;
            ModuleDeploymentDecision hasMap = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(hasMap.allowed);
            Assert.Equal(ModuleDeploymentCodes.CraftHasMap, hasMap.code);
            Assert.Contains("无 Map 载荷", hasMap.message);
            ctx.craftHasMap = false;

            ctx.craftAlreadyDeployed = true;
            Assert.Equal(ModuleDeploymentCodes.AlreadyDeployed, ModuleDeploymentRules.Evaluate(ctx, spec).code);
            ctx.craftAlreadyDeployed = false;

            ctx.category = CraftModuleCategory.Expansion;
            ModuleDeploymentDecision mismatch = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(mismatch.allowed);
            Assert.Contains(mismatch.code, new[] { ModuleDeploymentCodes.CategoryMismatch, ModuleDeploymentCodes.ConditionNotMet });
            ctx.category = CraftModuleCategory.Core;

            ctx.payloadOccupantCount = 2;
            ModuleDeploymentDecision occupied = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(occupied.allowed);
            Assert.Equal(ModuleDeploymentCodes.PayloadHasOccupants, occupied.code);
            ctx.payloadOccupantCount = 0;

            ctx.craftExists = false;
            Assert.Equal(ModuleDeploymentCodes.CraftMissing, ModuleDeploymentRules.Evaluate(ctx, spec).code);
            ctx.craftExists = true;
            ctx.craftOperational = false;
            Assert.Equal(ModuleDeploymentCodes.CraftNotOperational, ModuleDeploymentRules.Evaluate(ctx, spec).code);
        }

        [Fact]
        public void Evaluate_DefDeclaredConditions_ForExpansion_RejectWithReasons_AndAllowWhenMet()
        {
            CraftModuleSpec spec = ExpansionSpec();
            ModuleDeploymentContext ctx = ExpansionContext(spec);
            Assert.True(ModuleDeploymentRules.Evaluate(ctx, spec).allowed);

            ctx.hostExists = false;
            ModuleDeploymentDecision noHost = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(noHost.allowed);
            Assert.Contains("宿主", noHost.message);
            ctx.hostExists = true;

            ctx.hostCapabilities = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost;
            ModuleDeploymentDecision noCap = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(noCap.allowed);
            Assert.Contains("扩展", noCap.message);
            ctx.hostCapabilities = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost | CraftCapabilities.Expansion;

            ctx.hostFacilityDefNames = new List<string> { "PF_CraftModule_CommandConsole" };
            ModuleDeploymentDecision noFacility = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(noFacility.allowed);
            Assert.Contains("PF_CraftModule_ExpansionDock", noFacility.message);
            Assert.Contains("实际设施", noFacility.message);
            ctx.hostFacilityDefNames.Add("PF_CraftModule_ExpansionDock");

            ctx.hostHasDeployedCore = false;
            ModuleDeploymentDecision noCore = ModuleDeploymentRules.Evaluate(ctx, spec);
            Assert.False(noCore.allowed);
            Assert.Contains("核心舱", noCore.message);
            ctx.hostHasDeployedCore = true;

            ctx.hostMapWidth = 10;
            spec.minHostMapWidth = 20;
            Assert.False(ModuleDeploymentRules.Evaluate(ctx, spec).allowed);
            spec.minHostMapWidth = 0;
            ctx.hostMapWidth = 30;
            Assert.True(ModuleDeploymentRules.Evaluate(ctx, spec).allowed);

            // requiresHostCore=false 时无已部署核心也可扩建。
            CraftModuleSpec relaxed = ExpansionSpec(requiresCore: false);
            ModuleDeploymentContext relaxedCtx = ExpansionContext(relaxed);
            relaxedCtx.hostHasDeployedCore = false;
            Assert.True(ModuleDeploymentRules.Evaluate(relaxedCtx, relaxed).allowed);
        }

        [Fact]
        public void Evaluate_UnsupportedDeploymentMethod_IsRejected()
        {
            CraftModuleSpec core = CoreSpec();
            core.deploymentMethod = "some_future_method";
            ModuleDeploymentDecision coreDecision = ModuleDeploymentRules.Evaluate(CoreContext(core), core);
            Assert.False(coreDecision.allowed);
            Assert.Contains("部署方式", coreDecision.message);

            CraftModuleSpec expansion = ExpansionSpec();
            expansion.deploymentMethod = "independent_map";
            ModuleDeploymentDecision expDecision = ModuleDeploymentRules.Evaluate(ExpansionContext(expansion), expansion);
            Assert.False(expDecision.allowed);
            Assert.Contains("部署方式", expDecision.message);
        }

        private sealed class DenyRule : ICraftModuleDeploymentRule
        {
            public string Id { get; }
            public Func<ModuleDeploymentContext, ModuleDeploymentDecision> EvaluateFn;
            public DenyRule(string id, Func<ModuleDeploymentContext, ModuleDeploymentDecision> fn) { Id = id; EvaluateFn = fn; }
            public ModuleDeploymentDecision Evaluate(ModuleDeploymentContext context) => EvaluateFn(context);
        }

        [Fact]
        public void RegisteredRules_CanRejectWithReasons_AreIsolatedOnException_AndCanBeUnregistered()
        {
            CraftModuleSpec spec = CoreSpec();
            ModuleDeploymentContext ctx = CoreContext(spec);
            string id = "test.deny-" + Guid.NewGuid().ToString("N");
            try
            {
                Assert.True(ModuleDeploymentRegistry.Register(new DenyRule(id, c =>
                    c.craftId == 1 ? ModuleDeploymentDecision.Reject("custom-condition", "子模组条件：缺少在轨施工许可。") : ModuleDeploymentDecision.Allow()), out string err), err);
                ModuleDeploymentDecision denied = ModuleDeploymentRules.Evaluate(ctx, spec);
                Assert.False(denied.allowed);
                Assert.Equal("custom-condition", denied.code);
                Assert.Contains("缺少在轨施工许可", denied.message);
                Assert.Contains("[规则 " + id + "]", denied.message);

                Assert.False(ModuleDeploymentRegistry.Register(new DenyRule(id, _ => ModuleDeploymentDecision.Allow()), out string dup));
                Assert.Contains("已注册", dup);

                Assert.True(ModuleDeploymentRegistry.Unregister(id));
                Assert.True(ModuleDeploymentRules.Evaluate(ctx, spec).allowed);

                string throwId = "test.throw-" + Guid.NewGuid().ToString("N");
                Assert.True(ModuleDeploymentRegistry.Register(new DenyRule(throwId, _ => throw new InvalidOperationException("rule boom")), out _));
                ModuleDeploymentDecision thrown = ModuleDeploymentRules.Evaluate(ctx, spec);
                Assert.False(thrown.allowed);
                Assert.Equal(ModuleDeploymentCodes.RuleRejected, thrown.code);
                Assert.Contains("已隔离", thrown.message);
                ModuleDeploymentRegistry.Unregister(throwId);
            }
            finally
            {
                ModuleDeploymentRegistry.Unregister(id);
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void LayoutCodec_RoundTripsCellsBuildingsPartsInterfaces_AndRejectsMalformedJson()
        {
            var layout = new CraftLayoutSnapshot
            {
                width = 4, height = 4, sourceDesignId = "design-1", sourceName = "测试布局", sourceRevision = 3,
                sourceKind = CraftKind.Station, moduleConfig = "{\"submodule\":true}",
                hull = new CraftHullSpec { defName = "HullTest", bounds = new Vector3(4f, 4.5f, 4f), surfaceMountable = true }
            };
            layout.hull.interfaces.Add(new CraftPartInterfaceDef
            {
                id = "port-x", kind = CraftMountKind.Docking, x = 2f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f,
                upX = 0f, upY = 0f, upZ = 1f, width = 2f, height = 2f, channelMinLength = 0.5f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true, allowedRollDegrees = new[] { 0f, 90f }
            });
            layout.cells.Add(new CraftLayoutCell(0, 0, "Concrete", "RoofConstructed"));
            layout.cells.Add(new CraftLayoutCell(3, 3, "MetalTile", ""));
            layout.buildings.Add(new CraftLayoutBuilding { x = 1, z = 1, width = 2, height = 1, defName = "Wall", stuffDefName = "Steel", rotation = 2, quality = 3, config = "cfg", sourceMod = "PFL" });
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
            layout.parts.Add(new PartPlacement
            {
                instanceId = "p1", defName = "PF_ShipPart_Tank_Debug", parentPartId = "hull", parentInterfaceId = "port-x",
                localPosition = new Vector3(1.25f, 2f, -3.5f), localRotation = rotation, stageId = 2, blockId = 1, foldState = CraftFoldState.Folded
            });

            string json = ModuleDeploymentCodec.SerializeLayout(layout);
            Assert.False(string.IsNullOrWhiteSpace(json));
            Assert.True(ModuleDeploymentCodec.TryParseLayout(json, out CraftLayoutSnapshot parsed, out string error), error);
            Assert.Equal(4, parsed.width);
            Assert.Equal(4, parsed.height);
            Assert.Equal("design-1", parsed.sourceDesignId);
            Assert.Equal("测试布局", parsed.sourceName);
            Assert.Equal(3, parsed.sourceRevision);
            Assert.Equal(CraftKind.Station, parsed.sourceKind);
            Assert.Equal("{\"submodule\":true}", parsed.moduleConfig);
            Assert.Equal(new Vector3(4f, 4.5f, 4f), parsed.hull.bounds);
            Assert.Single(parsed.hull.interfaces);
            Assert.Equal("port-x", parsed.hull.interfaces[0].id);
            Assert.Equal(2, parsed.hull.interfaces[0].allowedRollDegrees.Length);
            Assert.Equal(2, parsed.cells.Count);
            Assert.Equal("MetalTile", parsed.cells[1].terrainDefName);
            Assert.Single(parsed.buildings);
            Assert.Equal("Wall", parsed.buildings[0].defName);
            Assert.Equal("Steel", parsed.buildings[0].stuffDefName);
            Assert.Equal(2, parsed.buildings[0].rotation);
            Assert.Equal("cfg", parsed.buildings[0].config);
            Assert.Single(parsed.parts);
            PartPlacement part = parsed.parts[0];
            Assert.Equal("p1", part.instanceId);
            Assert.Equal("hull", part.parentPartId);
            Assert.Equal(1.25f, part.localPosition.X, 4);
            Assert.Equal(-3.5f, part.localPosition.Z, 4);
            Assert.Equal(rotation.X, part.localRotation.X, 4);
            Assert.Equal(rotation.Y, part.localRotation.Y, 4);
            Assert.Equal(rotation.Z, part.localRotation.Z, 4);
            Assert.Equal(rotation.W, part.localRotation.W, 4);
            Assert.Equal(2, part.stageId);
            Assert.Equal(1, part.blockId);
            Assert.Equal(CraftFoldState.Folded, part.foldState);

            Assert.False(ModuleDeploymentCodec.TryParseLayout("{not-json", out _, out string bad));
            Assert.Contains("解析失败", bad);
            Assert.False(ModuleDeploymentCodec.TryParseLayout("", out _, out _));
            Assert.Equal(0, ModuleDeploymentCodec.ParseLayout(null).cells.Count);

            // Clone 深拷贝：改副本不影响原布局。
            CraftLayoutSnapshot clone = ModuleDeploymentCodec.CloneLayout(layout);
            clone.cells[0].terrainDefName = "PavedTile";
            Assert.Equal("Concrete", layout.cells[0].terrainDefName);
        }
    }
}
