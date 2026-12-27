using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 地表分体总装运行时适配测试（工作项 G / T03 / T13；不启动游戏）：
    /// · GroundRocketAdapter.ToRocketSpec：分开 Ship/LaunchVehicle → 既有 RocketDesignSpec，
    ///   显式位姿/父件/旋转/折叠来源/带图标记/阶段偏移；无图载荷 CabinType=None 且不生成 fake cabin；
    /// · DefaultOptions 走 DefDatabase&lt;ShipPartDef&gt; + CraftPartCatalog 的真实目录接线；
    /// · GroundFlowState 的 Scribe 往返（订单/设计快照/kit/运输路径/地图引用）。
    /// 真实地图/寻路/存档/游戏内可见转运由人工验收，不在托管测试范围内。
    /// </summary>
    public sealed class GroundCraftRuntimeTests
    {
        private static readonly Dictionary<string, GroundPartInfo> Info = new()
        {
            ["g-tank"] = new GroundPartInfo { category = "tank", massKg = 2000f, tankCapacityKg = 20000f, bounds = new Vector3(3f, 10f, 3f) },
            ["g-thruster"] = new GroundPartInfo { category = "thruster", massKg = 500f, bounds = new Vector3(2f, 4f, 2f) },
            ["g-control"] = new GroundPartInfo { category = "control", massKg = 100f, bounds = new Vector3(1f, 2f, 1f) },
            ["g-mount"] = new GroundPartInfo { category = "misc", massKg = 80f, bounds = new Vector3(2f, 1f, 2f) },
            ["g-heavy"] = new GroundPartInfo { category = "misc", massKg = 300f, bounds = new Vector3(2f, 2f, 2f) },
            ["g-radiator"] = new GroundPartInfo { category = "radiator", massKg = 150f, bounds = new Vector3(6f, 2f, 1f), folds = true }
        };

        private static GroundPartInfo? Lookup(string name) => Info.TryGetValue(name, out GroundPartInfo i) ? i : (GroundPartInfo?)null;

        private static GroundRocketAdapterOptions Options()
            => new() { PartLookup = Lookup, StackGapMeters = 0.5f };

        private static CraftDesign Ship()
        {
            var d = new CraftDesign
            {
                designId = "rt-ship", name = "运行时飞船", kind = CraftKind.Ship, revision = 5,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(8f, 4f, 4f),
                    hasMap = true, mapWidth = 30, mapHeight = 20, surfaceMountable = true
                }
            };
            var mountRot = Quaternion.Identity;
            d.parts.Add(new PartPlacement
            {
                instanceId = "mount1", defName = "g-mount", parentPartId = "hull", parentInterfaceId = "surface+y",
                localPosition = new Vector3(0f, 2.5f, 0f), localRotation = mountRot, stageId = 0
            });
            Quaternion heavyRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
            d.parts.Add(new PartPlacement
            {
                instanceId = "heavy1", defName = "g-heavy", parentPartId = "mount1", parentInterfaceId = "surface+y",
                localPosition = new Vector3(0f, 1.5f, 0f), localRotation = heavyRot, stageId = 0, blockId = 1
            });
            Quaternion radRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 6f);
            d.parts.Add(new PartPlacement
            {
                instanceId = "rad1", defName = "g-radiator", parentPartId = "hull", parentInterfaceId = "",
                localPosition = new Vector3(2f, 0f, -1f), localRotation = radRot, foldState = CraftFoldState.Folded, stageId = 0
            });
            return d;
        }

        private static CraftDesign Launcher()
        {
            var d = new CraftDesign
            {
                designId = "rt-lv", name = "运行时运载器", kind = CraftKind.LaunchVehicle, revision = 2,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(6f, 4f, 6f),
                    hasMap = false, surfaceMountable = true
                }
            };
            d.parts.Add(new PartPlacement
            {
                instanceId = "tank1", defName = "g-tank", parentPartId = "hull", parentInterfaceId = "surface+y",
                localPosition = new Vector3(0f, 3f, 0f), localRotation = Quaternion.Identity, stageId = 0
            });
            Quaternion engRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
            d.parts.Add(new PartPlacement
            {
                instanceId = "eng1", defName = "g-thruster", parentPartId = "tank1", parentInterfaceId = "surface-y",
                localPosition = new Vector3(0f, 0f, -3f), localRotation = engRot, stageId = 0
            });
            return d;
        }

        private static CraftDesign Satellite()
        {
            var d = new CraftDesign
            {
                designId = "rt-sat", name = "运行时纯 Part 卫星", kind = CraftKind.Payload, revision = 1,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(4f, 4f, 4f),
                    hasMap = false, mapWidth = 0, mapHeight = 0, surfaceMountable = true
                }
            };
            d.parts.Add(new PartPlacement { instanceId = "sat-tank", defName = "g-tank", parentPartId = "hull", localPosition = new Vector3(0f, 2f, 0f) });
            d.parts.Add(new PartPlacement { instanceId = "sat-engine", defName = "g-thruster", parentPartId = "hull", localPosition = new Vector3(0f, -2f, 0f) });
            d.parts.Add(new PartPlacement { instanceId = "sat-ctrl", defName = "g-control", parentPartId = "hull", localPosition = new Vector3(1f, 0f, 0f) });
            return d;
        }

        // ── 1. 分体适配 → 既有 RocketDesignSpec ───────────────────────────

        [Fact]
        public void ToRocketSpec_SplitShipAndLauncher_PreservesExplicitPoseParentRotationMapAndStages()
        {
            GroundRocketPlan plan = GroundRocketAdapter.BuildPlan(Ship(), Launcher(), Options());
            Assert.False(plan.HasFatalBlockers, string.Join(" | ", plan.FatalBlockerMessages()));
            Assert.True(plan.hasMap);
            Assert.Equal(30, plan.mapWidth);
            Assert.Equal(20, plan.mapHeight);
            Assert.True(plan.hasFoldedParts);
            // 分体总装对接偏移：飞船底 -2（hull z=4），运载器顶 +3（hull z=6），gap 0.5 ⇒ -5.5
            Assert.Equal(-5.5, (double)plan.dockingOffset.z, 4);

            RocketDesignSpec spec = GroundRocketAdapter.ToRocketSpec(plan);
            Assert.Equal(RocketCabinType.Spacecraft, spec.CabinType);
            Assert.Equal(30, spec.mapWidth);
            Assert.Equal(20, spec.mapHeight);
            Assert.Equal(GroundRocketAdapterOptions.DefaultRocketDefName, spec.rocketDefName);
            Assert.Equal(plan.frameSize, spec.frameSize);
            Assert.Equal(20000f, spec.fuelAmount, 3);
            Assert.Equal(5, spec.parts.Count); // mount/heavy/radiator + tank/thruster；无 fake cabin

            // 所有行都是显式位姿（既有 DesignPartSpec 字段）
            Assert.All(spec.parts, p => Assert.True(p.useExplicitPose));
            Assert.All(spec.parts, p => Assert.Equal(1, p.quantity));
            Assert.All(spec.parts, p => Assert.Equal(1, p.parallelCount));
            Assert.DoesNotContain(spec.parts, p => p.defName == "PF_ShipPart_Cube" || p.defName == "PF_ShipPart_Cabin");

            int mountIdx = spec.parts.FindIndex(p => p.installPosition.StartsWith("ship:mount1", StringComparison.Ordinal));
            int heavyIdx = spec.parts.FindIndex(p => p.installPosition.StartsWith("ship:heavy1", StringComparison.Ordinal));
            int tankIdx = spec.parts.FindIndex(p => p.installPosition.StartsWith("launcher:tank1", StringComparison.Ordinal));
            int engIdx = spec.parts.FindIndex(p => p.installPosition.StartsWith("launcher:eng1", StringComparison.Ordinal));
            // installPosition 作为旧规格里的可追踪字段：保留父件/接口（折叠件再带 fold=Folded）
            Assert.Contains("parent=mount1", spec.parts[heavyIdx].installPosition);
            Assert.Contains("iface=surface+y", spec.parts[heavyIdx].installPosition);
            Assert.Contains("parent=tank1", spec.parts[engIdx].installPosition);
            Assert.Contains("iface=surface-y", spec.parts[engIdx].installPosition);
            Assert.True(mountIdx >= 0 && heavyIdx > mountIdx && tankIdx >= 0 && engIdx > tankIdx);

            // 父件关系：heavy 的父行 = mount；eng 的父行 = tank（跨设计整体下标）
            Assert.Equal(-1, spec.parts[mountIdx].parentIndex);
            Assert.Equal(mountIdx, spec.parts[heavyIdx].parentIndex);
            Assert.Equal(tankIdx, spec.parts[engIdx].parentIndex);
            // 显式位姿保留：heavy 在 mount 上方的真实世界位姿 (0, 4, 0)；旋转 = 90° yaw
            Assert.Equal(0f, (float)spec.parts[heavyIdx].localPosition.x, 4);
            Assert.Equal(4f, (float)spec.parts[heavyIdx].localPosition.y, 4);
            Assert.Equal(0f, (float)spec.parts[heavyIdx].localPosition.z, 4);
            Assert.Equal(0.7071f, (float)spec.parts[heavyIdx].localRotation.y, 3);
            Assert.Equal(0.7071f, (float)spec.parts[heavyIdx].localRotation.w, 3);
            // radiator：fold 状态不在旧 DesignPartSpec 中，但 plan 行保留 Folded 且位姿/旋转仍被映射
            GroundPartPlan rad = plan.FindPartByInstanceId("rad1")!;
            Assert.Equal(CraftFoldState.Folded, rad.foldState);
            int radIdx = plan.parts.IndexOf(rad);
            Assert.Contains("fold=Folded", spec.parts[radIdx].installPosition); // 旧规格无折叠字段，至少 installPosition 可追踪
            Assert.Equal(2f, (float)spec.parts[radIdx].localPosition.x, 4); // 船段不偏移：radiator 在 (2,0,-1)
            Assert.Equal(-1f, (float)spec.parts[radIdx].localPosition.z, 4);
            // 运载器段：整体沿 -Z 平移 -5.5（eng 原世界 z=-3 → -8.5；tank 原世界 z=0 → -5.5），阶段号整体 +1
            Assert.Equal(tankIdx, spec.parts[engIdx].parentIndex);
            Assert.Equal(-8.5f, (float)spec.parts[engIdx].localPosition.z, 4);
            Assert.Equal(-5.5f, (float)spec.parts[tankIdx].localPosition.z, 4);
            Assert.Equal(1, spec.parts[tankIdx].stageId);
            Assert.Equal(1, spec.parts[engIdx].stageId);
            Assert.Equal(0, spec.parts[heavyIdx].stageId);
            Assert.Equal(0.7071f, (float)spec.parts[engIdx].localRotation.y, 3);
            Assert.Equal(0.7071f, (float)spec.parts[engIdx].localRotation.w, 3);
            Assert.Equal("thruster", spec.parts[engIdx].category);
            Assert.Equal("tank", spec.parts[tankIdx].category);
            Assert.Equal("misc", spec.parts[heavyIdx].category);
            Assert.True(spec.IsValid(out string why), why);
        }

        // ── 2. 纯 Part 卫星：CabinType.None，无 fake cabin ────────────────

        [Fact]
        public void ToRocketSpec_PurePartSatellite_HasCabinNoneZeroMapAndNoFakeCabin()
        {
            CraftDesign sat = Satellite();
            GroundRocketPlan plan = GroundRocketAdapter.BuildForDesign(sat, Options());
            Assert.False(plan.HasFatalBlockers, string.Join(" | ", plan.FatalBlockerMessages()));
            Assert.False(plan.hasMap);
            Assert.Equal(0, plan.mapWidth);
            Assert.Equal(0, plan.mapHeight);

            RocketDesignSpec spec = GroundRocketAdapter.ToRocketSpec(plan);
            Assert.Equal(RocketCabinType.None, spec.CabinType);
            Assert.Equal(0, spec.mapWidth);
            Assert.Equal(0, spec.mapHeight);
            Assert.Equal(3, spec.parts.Count); // 仅用户零件：tank/thruster/control
            Assert.Equal(new[] { "g-tank", "g-thruster", "g-control" }.OrderBy(x => x),
                spec.parts.Select(p => p.defName).OrderBy(x => x));
            Assert.DoesNotContain(spec.parts, p => p.defName == "PF_ShipPart_Cube" || p.defName == "PF_ShipPart_Cabin");
            Assert.All(spec.parts, p => Assert.True(p.useExplicitPose));
            Assert.Equal(20000f, spec.fuelAmount, 3);
            Assert.True(spec.IsValid(out string why), why);
            Assert.Contains(plan.assumptions, a => a.Contains("CabinType.None") && a.Contains("不生成舱盒"));
            Assert.False(plan.hasFoldedParts);
        }

        // ── 3. 真实目录接线（DefaultOptions → ShipPartDef + CraftPartCatalog）──

        private sealed class GroundTestDefs : IDisposable
        {
            private readonly ShipPartDef[] previous;

            public GroundTestDefs()
            {
                previous = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
                Add("GroundTestThruster", "thruster", 500f, 2f, 4f, 2f, 0f, 3000f, 200f);
                Add("GroundTestTank", "tank", 2000f, 3f, 10f, 3f, 20000f, 0f, 0f);
                Add("GroundTestControl", "control", 100f, 1f, 2f, 1f, 0f, 0f, 0f);
            }

            private static void Add(string name, string category, float mass, float bx, float by, float bz,
                float tankCap, float ve, float flow)
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef
                {
                    defName = name, label = name, category = category, massKg = mass,
                    boundsX = bx, boundsY = by, boundsZ = bz,
                    tankCapacityKg = tankCap, tankInitialKg = tankCap,
                    exhaustVelocity = ve, massFlowRate = flow
                });
            }

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previous);
                CraftPartCatalog.ClearOverrides();
            }
        }

        private static CraftDesign CatalogDesign(IEnumerable<PartPlacement> parts, CraftKind kind = CraftKind.Payload,
            bool hasMap = false, int mapW = 0, int mapH = 0)
        {
            var d = new CraftDesign
            {
                designId = "catalog-" + kind, name = "目录测试", kind = kind, revision = 1,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(4f, 4f, 4f),
                    hasMap = hasMap, mapWidth = mapW, mapHeight = mapH
                }
            };
            foreach (PartPlacement p in parts) d.parts.Add(p);
            return d;
        }

        [Fact]
        public void DefaultOptions_ResolvesShipPartCatalog_AndMissingCatalogIsFatalBlocker()
        {
            using var defs = new GroundTestDefs();
            CraftDesign good = CatalogDesign(new[]
            {
                new PartPlacement { instanceId = "t", defName = "GroundTestTank", parentPartId = "hull", localPosition = new Vector3(0f, 2f, 0f) },
                new PartPlacement { instanceId = "e", defName = "GroundTestThruster", parentPartId = "hull", localPosition = new Vector3(0f, -2f, 0f) },
                new PartPlacement { instanceId = "c", defName = "GroundTestControl", parentPartId = "hull", localPosition = new Vector3(1f, 0f, 0f) }
            });
            GroundRocketPlan plan = GroundRocketAdapter.BuildPlan(good, null, GroundRocketAdapter.DefaultOptions());
            Assert.False(plan.HasFatalBlockers, string.Join(" | ", plan.FatalBlockerMessages()));
            Assert.Equal("tank", plan.parts.Single(p => p.instanceId == "t").category);
            Assert.Equal("thruster", plan.parts.Single(p => p.instanceId == "e").category);
            Assert.Equal("control", plan.parts.Single(p => p.instanceId == "c").category);
            Assert.True(plan.parts.All(p => p.hasCatalogEntry));
            Assert.Equal(20000f, plan.fuelAmount, 3);
            RocketDesignSpec spec = GroundRocketAdapter.ToRocketSpec(plan);
            Assert.Equal(RocketCabinType.None, spec.CabinType);
            Assert.True(spec.IsValid(out string why), why);

            CraftDesign bad = CatalogDesign(new[]
            {
                new PartPlacement { instanceId = "t", defName = "GroundTestTank", parentPartId = "hull", localPosition = new Vector3(0f, 2f, 0f) },
                new PartPlacement { instanceId = "missing", defName = "NoSuchGroundPart", parentPartId = "hull", localPosition = new Vector3(0f, 0f, 0f) }
            });
            GroundRocketPlan badPlan = GroundRocketAdapter.BuildPlan(bad, null, GroundRocketAdapter.DefaultOptions());
            Assert.True(badPlan.HasFatalBlockers);
            Assert.Contains(badPlan.blockers, b => b.code == "catalog-missing" && b.partId == "missing" && b.fatal);
            Assert.Contains(badPlan.blockers, b => b.code == "no-thruster");
            Assert.DoesNotContain(badPlan.blockers, b => b.code == "unresolved-parent"); // 父件是 hull，位姿仍可解析
        }

        // ── 4. 订单/kit/运输/地图引用 Scribe 往返 ────────────────────────

        private sealed class TestHost : IGroundFlowHost
        {
            public readonly Dictionary<int, GroundFacilityInfo> Facilities = new();

            public void Add(int id, GroundFacilityRole role, int x, int z, float work, int ticks)
            {
                Facilities[id] = new GroundFacilityInfo
                {
                    facilityId = id, role = role, mapId = 1, cellX = x, cellZ = z,
                    mapWidth = 64, mapHeight = 64, exists = true, operational = true,
                    workPerSecond = work, ticksPerCell = ticks, autoAssemble = true
                };
            }

            public GroundFacilityInfo? FindFacility(int id) => Facilities.TryGetValue(id, out GroundFacilityInfo f) ? f : null;

            public GroundFacilityInfo? FindNearestFacility(int mapId, GroundFacilityRole role, int fromX, int fromZ)
            {
                GroundFacilityInfo? best = null;
                int bestDist = int.MaxValue;
                foreach (GroundFacilityInfo f in Facilities.Values)
                {
                    if (!f.exists || !f.operational || f.role != role || f.mapId != mapId) continue;
                    int d = Math.Abs(f.cellX - fromX) + Math.Abs(f.cellZ - fromZ);
                    if (best == null || d < bestDist || (d == bestDist && f.facilityId < best.facilityId)) { best = f; bestDist = d; }
                }
                return best;
            }

            public bool IsCellWalkable(int mapId, int x, int z) => x >= 0 && z >= 0 && x < 64 && z < 64;

            public void OnEvent(GroundFlowEvent evt) { }
        }

        [Fact]
        public void GroundFlowState_ScribeRoundTrip_PreservesOrdersDesignSnapshotsKitsTransportAndMapReference()
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl-groundflow-" + Guid.NewGuid().ToString("N") + ".rws");
            Game previousGame = Current.Game;
            try
            {
                var host = new TestHost();
                host.Add(10, GroundFacilityRole.Foundry, 2, 2, 60f, 2);
                host.Add(20, GroundFacilityRole.FinalAssembly, 10, 2, 60f, 2);
                host.Add(30, GroundFacilityRole.LaunchPad, 20, 2, 60f, 2);
                var state = new GroundFlowState();
                CraftDesign ship = Ship();
                CraftDesign lv = Launcher();
                GroundCraftOrder shipOrder = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out string err, workRequired: 2f)!;
                Assert.Equal("", err);
                GroundCraftOrder lvOrder = GroundFlowEngine.CreateOrder(state, host, lv, GroundCraftRole.LaunchVehicle, 10, out err, workRequired: 2f)!;
                Assert.Equal("", err);
                // Design/Mfg -> AwaitingTransport -> TransportingToAssembly；再走 3 tick 让运输路径处于中段
                GroundFlowEngine.Tick(state, host, 1);
                GroundFlowEngine.Tick(state, host, 1);
                GroundFlowEngine.Tick(state, host, 1);
                GroundFlowEngine.Tick(state, host, 1);
                GroundFlowEngine.Tick(state, host, 3);
                Assert.Equal(GroundOrderStage.TransportingToAssembly, shipOrder.stage);
                Assert.Equal(2, state.transports.Count);
                Assert.True(state.transports[0].plan.index > 0);

                Scribe.saver.InitSaving(path, "groundFlow");
                state.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new GroundFlowState();
                // 与 ShipDesignerControllerTests 同款收尾：FinalizeLoading 会走 Prefs.LogVerbose（需要完整游戏运行态），
                // 托管测试里用 ExitNode + mode=Inactive 结束根节点。
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Equal(state.orders.Count, loaded.orders.Count);
                Assert.Equal(state.kits.Count, loaded.kits.Count);
                Assert.Equal(state.transports.Count, loaded.transports.Count);
                Assert.Equal(state.currentTick, loaded.currentTick);
                Assert.Equal(state.nextOrderId, loaded.nextOrderId);
                Assert.Equal(state.nextKitId, loaded.nextKitId);
                Assert.Equal(state.nextTransportId, loaded.nextTransportId);
                GroundCraftOrder loadedShip = loaded.FindOrder(shipOrder.orderId)!;
                Assert.Equal(GroundOrderStage.TransportingToAssembly, loadedShip.stage);
                Assert.Equal(GroundCraftRole.Ship, loadedShip.role);
                Assert.Equal("rt-ship", loadedShip.designId);
                Assert.Equal("运行时飞船", loadedShip.designName);
                Assert.Equal(5, loadedShip.designRevision);
                Assert.NotNull(loadedShip.design);
                Assert.NotSame(ship, loadedShip.design);
                Assert.Equal("运行时飞船", loadedShip.design!.name);
                Assert.True(loadedShip.design.hull.hasMap); // 带图标记保留在订单快照
                Assert.Equal(30, loadedShip.design.hull.mapWidth);
                Assert.Equal(20, loadedShip.design.hull.mapHeight);
                Assert.Equal(3, loadedShip.design.parts.Count);
                PartPlacement loadedHeavy = loadedShip.design.FindPart("heavy1")!;
                Assert.Equal("mount1", loadedHeavy.parentPartId);
                Assert.Equal("surface+y", loadedHeavy.parentInterfaceId);
                Assert.Equal(1.5f, loadedHeavy.localPosition.Y, 4);
                GroundCraftOrder loadedLv = loaded.FindOrder(lvOrder.orderId)!;
                Assert.Equal("rt-lv", loadedLv.designId);
                Assert.Equal(2, loadedLv.design!.parts.Count);
                GroundCraftKit loadedKit = loaded.FindKit(loadedShip.kitId)!;
                Assert.True(loadedKit.hasMap);
                Assert.Equal(30, loadedKit.mapWidth);
                Assert.Equal(GroundKitState.InTransitToAssembly, loadedKit.state);
                GroundTransportState loadedTr = loaded.FindTransportForOrder(loadedShip.orderId)!;
                Assert.NotNull(loadedTr);
                Assert.Equal(GroundTransportDestination.FinalAssembly, loadedTr.destination);
                Assert.Equal(20, loadedTr.toFacilityId);
                Assert.Equal(state.transports.First(t => t.orderId == loadedShip.orderId).plan.index, loadedTr.plan.index);
                Assert.Equal(state.transports.First(t => t.orderId == loadedShip.orderId).plan.cells.Count, loadedTr.plan.cells.Count);
                Assert.Equal((10, 2), (loadedTr.plan.Goal.x, loadedTr.plan.Goal.z));
                // 读档后继续推进：不重复生成 kit / 运输，能走到总装并自动总装。
                int shipKitsBefore = loaded.kits.Count;
                GroundFlowEngine.Tick(loaded, host, 40);
                GroundCraftOrder stack = loaded.orders.Single(o => o.IsStack);
                Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage); // 40 tick 足以到达发射台并停靠
                Assert.Equal(2, stack.sourceOrderIds.Count);
                Assert.Equal(shipKitsBefore + 1, loaded.kits.Count); // 只多出整箭 kit
                Assert.Single(loaded.transports);
                Assert.Equal(GroundTransportDestination.LaunchPad, loaded.transports[0].destination);
                Assert.True(loaded.transports[0].parked);
                Assert.True(loaded.FindOrder(loadedShip.orderId)!.IsMergedSource);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                Current.Game = previousGame;
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
