using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework;
using PioneerFramework.Ships;
using Verse;
using Xunit;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 工作项 F 的集成层测试（不启动游戏、不创建真实 Map）：钉住
    /// CraftMapMath ↔ CraftMigrationCore 坐标一致、由 CraftRecord 合成对接设计、资源能力交集规则、建站尺寸选项、主动扩图不可用。
    /// 真实 Map 迁移/存档/寻路/通道可行走性需游戏内人工验收（见交付报告未验证项）。
    /// </summary>
    public class ShipDockingFleetIntegrationTests
    {
        private static CraftPartInterfaceDef Dock(string id, float x, float y, float z, float nx, float ny, float nz,
            bool traversable = true, bool mechanical = true, bool power = true, bool fuel = false, bool cargo = true,
            float min = 1f, float max = 2f)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = y, z = z,
                normalX = nx, normalY = ny, normalZ = nz, upX = 0, upY = 0, upZ = 1,
                width = 2f, height = 2f, channelMinLength = min, channelMaxLength = max,
                supportsTraversable = traversable, supportsMechanical = mechanical,
                sharePower = power, shareFuel = fuel, shareCargo = cargo
            };

        [Fact]
        public void CraftMapMathMatchesMigrationCoreRotations()
        {
            foreach (int yaw in new[] { 0, 1, 2, 3 })
            {
                var record = new CraftRecord { craftId = 42, mapId = 7, originX = 10, originZ = -3, yawSteps = yaw };
                var transform = new CraftGridTransform(record.originX, record.originZ, yaw);
                foreach (var (x, z) in new[] { (0, 0), (1, 2), (-4, 3), (7, -5) })
                {
                    // 纯核旋转 = 运行时 CraftMapMath（同一约定，不允许两套坐标各自漂移）。
                    Assert.Equal(CraftMapMath.RotateCell(x, z, yaw), CraftMigrationCore.RotateCell(x, z, yaw));
                    Assert.Equal(CraftMapMath.InverseRotateCell(x, z, yaw), CraftMigrationCore.InverseRotateCell(x, z, yaw));

                    IntVec3 runtimeMap = CraftMapMath.LocalCellToMap(record, x, z);
                    DockCell coreMap = transform.LocalToMap(x, z);
                    Assert.Equal((runtimeMap.x, runtimeMap.z), (coreMap.x, coreMap.z));

                    (int lx, int lz) = CraftMapMath.MapCellToLocal(record, runtimeMap);
                    Assert.Equal((x, z), (lx, lz));
                    Assert.Equal(new DockCell(x, z), transform.MapToLocal(coreMap));
                }
            }
        }

        [Fact]
        public void DockingDesignIsBuiltFromRecordWhenNoSavedDesign()
        {
            var record = new CraftRecord
            {
                craftId = 5, name = "测试站", kind = CraftKind.Station, mapId = -1,
                originX = 30, originZ = 30, yawSteps = 0,
                hullBounds = new Vector3(64f, 4f, 56f),
                dockingInterfaces = { Dock("port-east", 32f, 0f, 0f, 1f, 0f, 0f), Dock("port-south", 0f, 0f, -28f, 0f, 0f, -1f) },
                installedParts = { new PartPlacement { instanceId = "p1", defName = "PF_SomePart", localPosition = new Vector3(34f, 0f, 0f) } }
            };
            CraftDesign? design = CraftDockingService.BuildDockingDesign(record, out string note);
            Assert.NotNull(design);
            Assert.True(string.IsNullOrEmpty(note), note); // 无 designId 时不报“设计不在库”
            Assert.Equal(new Vector3(64f, 4f, 56f), design!.hull.bounds);
            Assert.Equal(new[] { "port-east", "port-south" }, design.hull.interfaces.Select(i => i.id).ToArray());
            Assert.Single(design.parts);
            Assert.Equal("p1", design.parts[0].instanceId);

            // 无需 DefDatabase：船体接口可直接枚举成对接接口（主船 key = hull/port-east）。
            List<DockInterface> interfaces = DockPlanner.EnumerateDockingInterfaces(design, "host", null);
            Assert.Equal(2, interfaces.Count);
            Assert.Contains(interfaces, i => i.key == "hull/port-east" && i.SupportsTraversable);
            Assert.Equal(32f, interfaces.First(i => i.key == "hull/port-east").localPosition.X, 3);

            // 设计库没有该 designId → 回退到船籍记录构造并说明原因。
            record.designId = "missing-design";
            CraftDesign? fallback = CraftDockingService.BuildDockingDesign(record, out string note2);
            Assert.NotNull(fallback);
            Assert.Contains("临时设计", note2);
            Assert.Equal(2, fallback!.hull.interfaces.Count);
        }

        [Fact]
        public void TransferCapabilitiesAreIntersectionAndMechanicalHasNoCrew()
        {
            var host = new DockInterface { definition = Dock("h", 3, 0, 0, 1, 0, 0, power: true, fuel: false, cargo: true) };
            var visitor = new DockInterface { definition = Dock("v", -2, 0, 0, -1, 0, 0, power: true, fuel: true, cargo: true) };
            var traversable = new DockCandidate { hostInterface = host, visitorInterface = visitor, traversable = true };
            Assert.Equal(DockTransferCapabilities.Power | DockTransferCapabilities.Cargo | DockTransferCapabilities.Crew,
                CraftDockingService.GetTransferCapabilities(traversable));
            var mechanical = new DockCandidate { hostInterface = host, visitorInterface = visitor, traversable = false };
            Assert.Equal(DockTransferCapabilities.Power | DockTransferCapabilities.Cargo,
                CraftDockingService.GetTransferCapabilities(mechanical));
            // 双方接口能力交集：来船没有的（或被主船禁的）不会出现。
            var visitorNoCargo = new DockInterface { definition = Dock("v2", -2, 0, 0, -1, 0, 0, power: true, fuel: true, cargo: false) };
            Assert.Equal(DockTransferCapabilities.Power | DockTransferCapabilities.Crew,
                CraftDockingService.GetTransferCapabilities(new DockCandidate { hostInterface = host, visitorInterface = visitorNoCargo, traversable = true }));
            Assert.Equal(DockTransferCapabilities.None, CraftDockingService.GetTransferCapabilities(null));
        }

        [Fact]
        public void StationSizeOptionsHaveDefault60AndAreExtensible()
        {
            IReadOnlyList<StationSizeOption> options = StationCreationService.SizeOptions;
            Assert.Contains(options, o => o.id == "compact" && o.width == 40 && o.height == 40);
            StationSizeOption def = StationCreationService.DefaultOption;
            Assert.Equal(60, def.width);
            Assert.Equal(60, def.height);
            Assert.True(def.isDefault);
            Assert.Equal(new[] { 40, 60, 80 }, options.Select(o => o.width).OrderBy(w => w).ToArray());

            StationCreationService.RegisterSizeOption(new StationSizeOption { id = "huge", label = "测试大站", width = 120, height = 120 });
            Assert.NotNull(StationCreationService.FindSize("huge"));
            Assert.Equal(120, StationCreationService.FindSize("huge")!.width);

            StationCreationService.NormalizeSize(1, 999, out int w, out int h, out string note);
            Assert.Equal(StationCreationService.MinMapSide, w);
            Assert.Equal(StationCreationService.MaxMapSide, h);
            Assert.Contains("夹取", note);
            StationCreationService.ResetSizeOptionsToDefault();
            Assert.Null(StationCreationService.FindSize("huge"));
            Assert.Equal(60, StationCreationService.DefaultOption.width);
        }

        [Fact]
        public void ActiveExpansionIsExplicitlyUnavailableAndRecorded()
        {
            int before = StationExpansionService.EvaluationLog.Count;
            bool ok = StationExpansionService.TryExpand(424242, 80, 80, out StationExpansionPreview preview);
            Assert.False(ok); // 绝不伪装成可无损扩图
            Assert.False(preview.available);
            Assert.Equal("Unavailable", preview.status);
            Assert.Contains("扩图", preview.reason);
            Assert.Contains("不提供原地无损扩图", preview.reason);
            Assert.NotEmpty(preview.requiredAssessments);
            Assert.True(StationExpansionService.EvaluationLog.Count >= Math.Min(before + 1, StationExpansionService.MaxEvaluationLog));
            Assert.Same(preview, StationExpansionService.LastEvaluation);
        }

        [Fact]
        public void DockRelationPartnerLookup()
        {
            var rel = new CraftDockRelation
            {
                operationId = "op-1", hostCraftId = 10, visitorCraftId = 20, keeperCraftId = 10,
                mode = DockMode.Traversable, mapMode = DockingMapMode.ReuseExistingMap, mapId = 7
            };
            Assert.True(rel.Involves(10));
            Assert.True(rel.Involves(20));
            Assert.False(rel.Involves(30));
            Assert.Equal(20, rel.PartnerOf(10));
            Assert.Equal(10, rel.PartnerOf(20));
            Assert.Equal(-1, rel.PartnerOf(30));
        }

        [Fact]
        public void DockingSearchBuildsTemporaryDesignsFromRecords()
        {
            var host = new CraftRecord
            {
                craftId = 1, name = "测试站", kind = CraftKind.Station, hullBounds = new Vector3(6, 4, 6),
                dockingInterfaces = { Dock("port", 3f, 0f, 0f, 1f, 0f, 0f) }
            };
            var visitor = new CraftRecord
            {
                craftId = 2, name = "测试船", kind = CraftKind.Ship, hullBounds = new Vector3(4, 4, 4),
                dockingInterfaces = { Dock("port", -2f, 0f, 0f, -1f, 0f, 0f) }
            };
            CraftDockingSearchResult r = CraftDockingService.Search(host, visitor,
                new DockRequest { mode = DockMode.Traversable, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f });
            Assert.True(r.success, r.message + " / " + r.designNote);
            Assert.NotEmpty(r.candidates);
            Assert.NotNull(r.hostDesign);
            Assert.NotNull(r.visitorDesign);
            Assert.Equal(new Vector3(6, 4, 6), r.hostDesign!.hull.bounds);
            Assert.Equal(new Vector3(4, 4, 4), r.visitorDesign!.hull.bounds);
            DockCandidate best = r.best!;
            Assert.True(best.traversable && best.mapAligned);
            Assert.Equal(0, best.yawSteps);
            Assert.Equal(6, best.offsetX);
            Assert.Equal(3f, best.hostInterface.localPosition.X, 3); // 接口在主船局部 (3,0,0)
            Assert.Equal(6f, best.visitorPosition.X, 3); // 来船原点在主机系 (6,~0,0)（浮点误差内）
            Assert.Equal(0f, best.visitorPosition.Y, 3);
            Assert.Equal(0f, best.visitorPosition.Z, 3);
            Assert.Equal(DockTransferCapabilities.Power | DockTransferCapabilities.Cargo | DockTransferCapabilities.Crew,
                CraftDockingService.GetTransferCapabilities(best));
        }
    }

    /// <summary>
    /// 服务层（无真实 Map）流程测试：用未初始化 Game + 最小 components（CraftRegistry / CraftDockingLedger）
    /// 验证机械对接不降级/显式降级/关系记录/幂等/机械分离；可通行对接的地图迁移仍需真实 Map 人工验收。
    /// </summary>
    public class ShipDockingServiceMechanicsTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDockingLedger Ledger;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Ledger = new CraftDockingLedger(Game);
                Game.components = new List<GameComponent> { Registry, Ledger };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private static CraftPartInterfaceDef MechPort(string id, float x, float z, float nx, float nz)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = 0, z = z,
                normalX = nx, normalY = 0, normalZ = nz, upX = 0, upY = 0, upZ = 1,
                width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 2f,
                supportsTraversable = false, supportsMechanical = true,
                sharePower = true, shareFuel = false, shareCargo = true
            };

        private static (CraftRecord host, CraftRecord visitor) Setup(FakeGame world, bool traversable = false)
        {
            CraftRecord host = world.Registry.CreateCraft(null, CraftKind.Station, "主站", factionId: 0, isBaseCraft: true);
            host.hullBounds = new Vector3(6, 4, 6);
            host.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = "port", kind = CraftMountKind.Docking, x = 3, y = 0, z = 0,
                normalX = 1, normalY = 0, normalZ = 0, upX = 0, upY = 0, upZ = 1,
                width = 2, height = 2, channelMinLength = 1, channelMaxLength = 2,
                supportsTraversable = traversable, supportsMechanical = true,
                sharePower = true, shareCargo = true
            });
            CraftRecord visitor = world.Registry.CreateCraft(null, CraftKind.Ship, "来船", factionId: 0);
            visitor.hullBounds = new Vector3(4, 4, 4);
            visitor.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = "port", kind = CraftMountKind.Docking, x = -2, y = 0, z = 0,
                normalX = -1, normalY = 0, normalZ = 0, upX = 0, upY = 0, upZ = 1,
                width = 2, height = 2, channelMinLength = 1, channelMaxLength = 2,
                supportsTraversable = traversable, supportsMechanical = true,
                sharePower = true, shareCargo = true
            });
            return (host, visitor);
        }

        private static DockRequest Request(DockMode mode, bool allowFallback = false)
            => new() { mode = mode, allowMechanicalFallback = allowFallback, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f };

        [Fact]
        public void TraversableRequestOnMechanicalOnlyInterfacesIsRejectedWithoutFallback()
        {
            using var world = new FakeGame();
            (CraftRecord host, CraftRecord visitor) = Setup(world, traversable: false);
            CraftDockResult r = CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Traversable));
            Assert.False(r.success);
            Assert.Equal(CraftDockStatus.Rejected, r.status);
            Assert.True(r.mechanicalAlternativeAvailable);
            Assert.Contains("机械", r.message);
            // 不静默降级：不写关系、不改 Docked 状态。
            Assert.Equal(-1, host.dockedWithCraftId);
            Assert.Equal(-1, visitor.dockedWithCraftId);
            Assert.NotEqual(CraftState.Docked, visitor.state);
            Assert.Empty(world.Ledger.Relations);
        }

        [Fact]
        public void ExplicitMechanicalFallbackDocksAsMechanicalAndRecordsRelation()
        {
            using var world = new FakeGame();
            (CraftRecord host, CraftRecord visitor) = Setup(world, traversable: false);
            CraftDockResult r = CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Traversable, allowFallback: true));
            Assert.True(r.success, r.message);
            Assert.Equal(CraftDockStatus.Completed, r.status);
            Assert.Equal(DockMode.Mechanical, r.mode);
            Assert.Equal(DockingMapMode.SeparateMaps, r.mapMode);
            Assert.Equal(DockTransferCapabilities.Power | DockTransferCapabilities.Cargo, r.capabilities); // 机械不含 Crew
            Assert.Equal(visitor.craftId, host.dockedWithCraftId);
            Assert.Equal(host.craftId, visitor.dockedWithCraftId);
            Assert.Equal(DockMode.Mechanical, visitor.dockMode);
            Assert.Equal(CraftState.Docked, visitor.state);
            Assert.Equal(-1, r.createdMapId); // 机械对接不建图
            CraftDockRelation rel = Assert.Single(world.Ledger.Relations);
            Assert.Equal(DockMode.Mechanical, rel.mode);
            Assert.Equal(DockingMapMode.SeparateMaps, rel.mapMode);

            // 重复调用幂等：不重复建关系。
            CraftDockResult again = CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Mechanical));
            Assert.True(again.success);
            Assert.Equal(CraftDockStatus.AlreadyDocked, again.status);
            Assert.Single(world.Ledger.Relations);
        }

        [Fact]
        public void MechanicalUndockClearsRelationAndKeepsMaps()
        {
            using var world = new FakeGame();
            (CraftRecord host, CraftRecord visitor) = Setup(world, traversable: false);
            Assert.True(CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Mechanical)).success);
            CraftDockResult sep = CraftDockingService.Undock(visitor.craftId);
            Assert.True(sep.success, sep.message);
            Assert.Equal(DockMode.Mechanical, sep.mode);
            Assert.Contains("机械分离", sep.message);
            Assert.Equal(-1, host.dockedWithCraftId);
            Assert.Equal(-1, visitor.dockedWithCraftId);
            Assert.Equal(CraftState.Ready, visitor.state);
            Assert.Empty(world.Ledger.Relations);
            // 再次分离（无关系、非主图/无地图）→ 幂等成功且不迁移。
            CraftDockResult again = CraftDockingService.Undock(visitor.craftId);
            Assert.True(again.success);
            Assert.Equal(-1, again.createdMapId);
        }

        [Fact]
        public void AlreadyDockedMechanicalDockIsIdempotent()
        {
            using var world = new FakeGame();
            (CraftRecord host, CraftRecord visitor) = Setup(world, traversable: false);
            CraftDockResult first = CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Mechanical));
            Assert.True(first.success, first.message);
            CraftDockResult second = CraftDockingService.Dock(host.craftId, visitor.craftId, Request(DockMode.Mechanical));
            Assert.Equal(CraftDockStatus.AlreadyDocked, second.status);
            Assert.True(second.success);
            Assert.Single(world.Ledger.Relations);
        }
    }

    /// <summary>
    /// T5 回归：通用实体口、指定口、双端原子预留/占用、按关系分离、旧档迁移、机械不开放跨图步行、
    /// 接近校验与停靠相对位姿耦合。仍不建真实 Map；真实地图迁移/存档/寻路需游戏内验收。
    /// </summary>
    public class ShipDockingPortMechanicsTests
    {
        private sealed class PortWorld : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDockingLedger Ledger;
            public readonly SpaceGameComp? Space;

            public PortWorld(bool withSpace = false)
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Ledger = new CraftDockingLedger(Game);
                Game.components = new List<GameComponent> { Registry, Ledger };
                Current.Game = Game;
                if (withSpace)
                {
                    Space = new SpaceGameComp(Game);
                    Game.components.Add(Space);
                }
            }

            public void Dispose() => Current.Game = previous;
        }

        private static CraftPartInterfaceDef Port(string id, float x, float z, float nx, float nz,
            bool traversable = true, bool mechanical = true, bool power = true, bool fuel = true, bool cargo = true,
            float min = 1f, float max = 2f)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = 0, z = z,
                normalX = nx, normalY = 0, normalZ = nz, upX = 0, upY = 0, upZ = 1,
                width = 2f, height = 2f, channelMinLength = min, channelMaxLength = max,
                supportsTraversable = traversable, supportsMechanical = mechanical,
                sharePower = power, shareFuel = fuel, shareCargo = cargo
            };

        private static CraftRecord Host(PortWorld w, bool portBMechanical = true)
        {
            CraftRecord host = w.Registry.CreateCraft(null, CraftKind.Station, "主站", factionId: 0, isBaseCraft: true);
            host.capabilities = CraftCapabilities.DockHost;
            host.hullBounds = new Vector3(6, 4, 6);
            host.dockingInterfaces.Add(Port("port-a", 3, 0, 1, 0));
            host.dockingInterfaces.Add(Port("port-b", -3, 0, -1, 0, mechanical: portBMechanical));
            return host;
        }

        private static CraftRecord Visitor(PortWorld w, string name)
        {
            CraftRecord v = w.Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
            v.hullBounds = new Vector3(4, 4, 4);
            v.dockingInterfaces.Add(Port("port", -2, 0, -1, 0));
            return v;
        }

        private static DockRequest Mech(PortWorld w, CraftRecord host, string hostPort = "", CraftRecord? visitor = null,
            string visitorPort = "")
            => new()
            {
                mode = DockMode.Mechanical, allowMechanicalFallback = false,
                gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f,
                hostPort = string.IsNullOrEmpty(hostPort) ? null : new PortRef(host.craftId, hostPort),
                visitorPort = visitor == null || string.IsNullOrEmpty(visitorPort) ? null : new PortRef(visitor.craftId, visitorPort)
            };

        private static void RegisterGroup(PortWorld w, CraftRecord craft, int groupId, DVector3 position, DVector3 velocity)
        {
            var group = new SpaceEntityGroup(groupId, 0)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)position, velocitySystem = (SystemVec3)velocity,
                    rotation = DQuaternion.identity
                }
            };
            w.Space!.RegisterGroup(group);
            craft.groupId = groupId;
        }

        [Fact]
        public void TwoPortsHostThreeShips_OnlyTwoPortsOccupied_ThirdRejected()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w);
            CraftRecord v1 = Visitor(w, "甲");
            CraftRecord v2 = Visitor(w, "乙");
            CraftRecord v3 = Visitor(w, "丙");
            CraftDockResult r1 = CraftDockingService.Dock(host.craftId, v1.craftId, Mech(w, host, "port-a"));
            Assert.True(r1.success, r1.message);
            Assert.Equal("port-a", r1.hostPortId);
            CraftDockResult r2 = CraftDockingService.Dock(host.craftId, v2.craftId, Mech(w, host, "port-b"));
            Assert.True(r2.success, r2.message);
            Assert.Equal("port-b", r2.hostPortId);
            Assert.Equal(2, w.Ledger.FindAll(host.craftId).Count);
            Assert.Equal(2, CraftDockingService.GetPortStates(host).Count(s => s.occupiedByCraftId >= 0));

            CraftDockResult r3 = CraftDockingService.Dock(host.craftId, v3.craftId, Mech(w, host));
            Assert.False(r3.success, "两口头都已占用时第三艘不能挤入。");
            Assert.Contains("口", r3.message);
            Assert.Equal(2, w.Ledger.FindAll(host.craftId).Count);
            Assert.Equal(-1, v3.dockedWithCraftId);
            // dockedWithCraftId 仅兼容读数（只指第一艘）；多口事实来自关系表。
            Assert.Equal(v1.craftId, host.dockedWithCraftId);
            Assert.Equal(host.craftId, v1.dockedWithCraftId);
            Assert.Equal(host.craftId, v2.dockedWithCraftId);
        }

        [Fact]
        public void SpecifiedPortsAreRecorded_AndRelationStoresBothEndsAndRelativePose()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w);
            CraftRecord visitor = Visitor(w, "货船");
            DockRequest request = Mech(w, host, "port-b", visitor, "port");
            CraftDockingPlan plan = CraftDockingService.PlanDock(host, visitor, request);
            Assert.True(plan.success, plan.message);
            Assert.Equal("port-b", plan.candidate!.hostInterface.interfaceId);

            CraftDockResult r = CraftDockingService.Dock(host.craftId, visitor.craftId, request);
            Assert.True(r.success, r.message);
            Assert.Equal(CraftDockStatus.Completed, r.status);
            Assert.False(string.IsNullOrEmpty(r.relationId));
            Assert.Equal("port-b", r.hostPortId);
            Assert.Equal("port", r.visitorPortId);
            CraftDockRelation rel = Assert.Single(w.Ledger.Relations);
            Assert.Equal(r.relationId, rel.relationId);
            Assert.Equal("port-b", rel.hostPortId);
            Assert.Equal("port", rel.visitorPortId);
            Assert.Equal(DockMode.Mechanical, rel.mode);
            Assert.Equal(DockingMapMode.SeparateMaps, rel.mapMode);
            Assert.Equal(plan.candidate.visitorPosition.X, rel.RelativePosition.X, 2);
            Assert.Equal(plan.candidate.visitorPosition.Y, rel.RelativePosition.Y, 2);
            Assert.Equal(plan.candidate.visitorPosition.Z, rel.RelativePosition.Z, 2);
            Assert.Equal(plan.candidate.visitorRotation.X, rel.RelativeRotation.X, 2);
            Assert.Equal(plan.candidate.visitorRotation.Y, rel.RelativeRotation.Y, 2);
            Assert.Equal(plan.candidate.visitorRotation.Z, rel.RelativeRotation.Z, 2);
            Assert.Equal(plan.candidate.visitorRotation.W, rel.RelativeRotation.W, 2);

            Assert.True(CraftDockingService.TryGetRelationAtPort(
                new PortRef(host.craftId, "port-b"), new PortRef(visitor.craftId, "port"), out CraftDockRelation? found, out string why), why);
            Assert.Same(rel, found);
            Assert.True(CraftDockingService.ValidateDockedRelation(rel, out string validWhy), validWhy);

            // 指定不存在的口必须被拒（不静默挑别的口）。
            CraftRecord v2 = Visitor(w, "第二艘");
            CraftDockResult bad = CraftDockingService.Dock(host.craftId, v2.craftId, Mech(w, host, "port-z"));
            Assert.False(bad.success);
            Assert.Contains("口", bad.message);
        }

        [Fact]
        public void SinglePortCompetition_ReservationIsAtomic_AndReleasedOnFailureOrUndock()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w, portBMechanical: false);
            CraftRecord v1 = Visitor(w, "甲");
            CraftRecord v2 = Visitor(w, "乙");
            var hostPort = new PortRef(host.craftId, "port-a");
            var v1Port = new PortRef(v1.craftId, "port");
            var v2Port = new PortRef(v2.craftId, "port");

            Assert.True(CraftDockingService.TryReservePorts(hostPort, v1Port, "op-1", DockMode.Mechanical, out CraftDockPortReservation? res1, out string why1), why1);
            Assert.NotNull(res1);
            Assert.False(CraftDockingService.TryReservePorts(hostPort, v2Port, "op-2", DockMode.Mechanical, out _, out string why2));
            Assert.Contains("预留", why2);
            CraftDockResult blocked = CraftDockingService.Dock(host.craftId, v2.craftId, Mech(w, host, "port-a"), operationId: "op-2");
            Assert.False(blocked.success);
            Assert.Empty(w.Ledger.Relations);
            Assert.NotNull(w.Ledger.FindReservation("op-1"));

            CraftDockResult r1 = CraftDockingService.Dock(host.craftId, v1.craftId, Mech(w, host, "port-a"), operationId: "op-1");
            Assert.True(r1.success, r1.message);
            Assert.Null(w.Ledger.FindReservation("op-1"));
            CraftDockResult r2 = CraftDockingService.Dock(host.craftId, v2.craftId, Mech(w, host, "port-a"), operationId: "op-2");
            Assert.False(r2.success);
            Assert.Contains("占用", r2.message);
            Assert.Single(w.Ledger.Relations);

            CraftDockRelation rel = Assert.Single(w.Ledger.Relations);
            Assert.True(CraftDockingService.UndockRelation(rel.relationId).success);
            Assert.True(CraftDockingService.TryReservePorts(hostPort, v2Port, "op-3", DockMode.Mechanical, out _, out string why3), why3);
            Assert.True(CraftDockingService.ReleaseReservation("op-3"));
            Assert.Null(w.Ledger.FindReservation("op-3"));
            // 已预约但对接被拒（指定口与预约不符）⇒ 释放本次预约。
            Assert.True(CraftDockingService.TryReservePorts(hostPort, v2Port, "op-5", DockMode.Mechanical, out _, out string why5), why5);
            CraftDockResult mismatch = CraftDockingService.Dock(host.craftId, v2.craftId, Mech(w, host, "port-z"), operationId: "op-5");
            Assert.False(mismatch.success);
            Assert.Null(w.Ledger.FindReservation("op-5"));
            Assert.Empty(w.Ledger.Relations);
        }

        [Fact]
        public void ModeFollowsVisitorMapPresence_SealedMapNeverDowngradesToMechanical()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w);
            // port-b 只支持机械；port-a 同时支持两种。
            host.dockingInterfaces[1].supportsTraversable = false;
            // 先验封存/未加载地图：有图一律可通行，端口不支持/地图未加载时都不静默降级。
            CraftRecord sealedVisitor = Visitor(w, "带图艇");
            sealedVisitor.mapId = 4242; // 有图但未加载（封存/暂未加载）
            Assert.True(CraftDockingService.VisitorHasMap(sealedVisitor));
            Assert.Equal(DockMode.Traversable, CraftDockingService.DockingModeForVisitor(sealedVisitor));
            CraftDockResult rs = CraftDockingService.DockAuto(host.craftId, sealedVisitor.craftId, "port-b");
            Assert.False(rs.success);
            Assert.Contains("可通行", rs.message);
            Assert.Contains("不会", rs.message);
            Assert.Empty(w.Ledger.Relations);
            Assert.Equal(-1, sealedVisitor.dockedWithCraftId);
            CraftRecord sealedOnDual = Visitor(w, "带图艇2");
            sealedOnDual.mapId = 4242;
            CraftDockResult rs2 = CraftDockingService.DockAuto(host.craftId, sealedOnDual.craftId, "port-a");
            Assert.False(rs2.success);
            Assert.Contains("未加载", rs2.message);
            Assert.Contains("不会", rs2.message);
            Assert.Empty(w.Ledger.Relations);

            CraftRecord mapless = Visitor(w, "无图艇");
            Assert.False(CraftDockingService.VisitorHasMap(mapless));
            Assert.Equal(DockMode.Mechanical, CraftDockingService.DockingModeForVisitor(mapless));
            CraftDockResult r = CraftDockingService.DockAuto(host.craftId, mapless.craftId, "port-b");
            Assert.True(r.success, r.message);
            Assert.Equal(DockMode.Mechanical, r.mode);
            CraftDockRelation rel = w.Ledger.FindAll(host.craftId).Single(x => x.visitorCraftId == mapless.craftId);
            Assert.Equal(DockMode.Mechanical, rel.mode);
            Assert.Equal("port-b", rel.hostPortId);
            Assert.True((rel.capabilities & DockTransferCapabilities.Crew) == 0);

            CraftRecord mapless2 = Visitor(w, "无图艇2");
            CraftDockResult r2 = CraftDockingService.DockAuto(host.craftId, mapless2.craftId, "port-a");
            Assert.True(r2.success, r2.message);
            CraftDockRelation rel2 = w.Ledger.FindAll(host.craftId).Single(x => x.visitorCraftId == mapless2.craftId);
            Assert.True((rel2.capabilities & DockTransferCapabilities.Boarding) != 0);
            Assert.True((rel2.capabilities & DockTransferCapabilities.Crew) == 0);
            Assert.True((CraftDockingService.GetRelationCapabilities(rel2) & DockTransferCapabilities.Crew) == 0);

            // 可通行候选含 Crew；机械候选不含 Crew（不开放跨图步行）。
            CraftRecord probe = Visitor(w, "测");
            CraftDockingSearchResult trav = CraftDockingService.Search(host, probe,
                new DockRequest { mode = DockMode.Traversable, hostPort = new PortRef(host.craftId, "port-a") });
            Assert.NotNull(trav.best);
            Assert.True((CraftDockingService.GetTransferCapabilities(trav.best) & DockTransferCapabilities.Crew) != 0);
            CraftDockingSearchResult mech = CraftDockingService.Search(host, probe,
                new DockRequest { mode = DockMode.Mechanical, hostPort = new PortRef(host.craftId, "port-a") });
            Assert.NotNull(mech.best);
            Assert.True((CraftDockingService.GetTransferCapabilities(mech.best) & DockTransferCapabilities.Crew) == 0);
            DockTransferCapabilities relationCaps = CraftDockingService.GetRelationCapabilities(host, probe, mech.best, DockMode.Mechanical);
            Assert.True((relationCaps & DockTransferCapabilities.Crew) == 0);
            Assert.True((relationCaps & DockTransferCapabilities.Boarding) != 0);
        }

        [Fact]
        public void UndockRelationReleasesOnlyOneVisitor_AndRebuildsSummaries()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w);
            CraftRecord a = Visitor(w, "A艇");
            CraftRecord b = Visitor(w, "B艇");
            CraftDockResult ra = CraftDockingService.Dock(host.craftId, a.craftId, Mech(w, host, "port-a"));
            CraftDockResult rb = CraftDockingService.Dock(host.craftId, b.craftId, Mech(w, host, "port-b"));
            Assert.True(ra.success && rb.success, ra.message + " / " + rb.message);
            CraftDockRelation relA = w.Ledger.FindAll(host.craftId).Single(r => r.visitorCraftId == a.craftId);
            CraftDockRelation relB = w.Ledger.FindAll(host.craftId).Single(r => r.visitorCraftId == b.craftId);

            CraftDockResult hostAttempt = CraftDockingService.UndockRelation(relB.relationId, host.craftId);
            Assert.False(hostAttempt.success);
            Assert.Contains("来访船", hostAttempt.message);
            CraftDockResult hostUndock = CraftDockingService.Undock(host.craftId);
            Assert.False(hostUndock.success);
            Assert.Equal(2, w.Ledger.FindAll(host.craftId).Count);

            CraftDockResult sepB = CraftDockingService.UndockRelation(relB.relationId, b.craftId);
            Assert.True(sepB.success, sepB.message);
            Assert.Equal(DockMode.Mechanical, sepB.mode);
            Assert.Equal(relB.relationId, sepB.relationId);
            Assert.Single(w.Ledger.FindAll(host.craftId));
            Assert.Same(relA, w.Ledger.FindByRelationId(relA.relationId));
            Assert.Empty(w.Ledger.FindAll(b.craftId));
            Assert.Equal(-1, b.dockedWithCraftId);
            Assert.Equal(CraftState.Ready, b.state);
            Assert.Equal(host.craftId, a.dockedWithCraftId);
            Assert.Equal(a.craftId, host.dockedWithCraftId);
            Assert.Equal(CraftState.Docked, a.state);
            Assert.False(w.Ledger.IsPortOccupied(new PortRef(host.craftId, "port-b"), out _));
            Assert.True(w.Ledger.IsPortOccupied(new PortRef(host.craftId, "port-a"), out CraftDockRelation? occupied));
            Assert.Equal(a.craftId, occupied!.visitorCraftId);

            CraftDockResult sepA = CraftDockingService.Undock(a.craftId);
            Assert.True(sepA.success, sepA.message);
            Assert.Empty(w.Ledger.FindAll(host.craftId));
            Assert.Equal(-1, host.dockedWithCraftId);
            Assert.False(CraftDockingService.UndockRelation("missing-relation").success);
        }

        [Fact]
        public void LegacyRelationWithoutPorts_InfersOnlyWhenUnique_OtherwiseNeedsRepair()
        {
            using (var w = new PortWorld())
            {
                CraftRecord host = Host(w);
                CraftRecord v = Visitor(w, "旧艇");
                var legacy = new CraftDockRelation
                {
                    operationId = "dock-mech:" + host.craftId + ">" + v.craftId,
                    hostCraftId = host.craftId, visitorCraftId = v.craftId,
                    mode = DockMode.Mechanical, mapMode = DockingMapMode.SeparateMaps
                };
                w.Ledger.AddOrReplace(legacy);
                host.dockedWithCraftId = v.craftId;
                v.dockedWithCraftId = host.craftId;
                v.state = CraftState.Docked;
                CraftReconcileReport report = CraftDockingService.Reconcile();
                Assert.Contains(report.issues, i => i.Contains("端口") && (i.Contains("待解除") || i.Contains("修复") || i.Contains("无法唯一推断")));
                CraftReconcileReport repaired = CraftDockingService.ReconcileAndRepair();
                CraftDockRelation kept = Assert.Single(w.Ledger.FindAll(v.craftId));
                Assert.True(kept.needsRepair);
                Assert.True(string.IsNullOrEmpty(kept.hostPortId));
                Assert.True(string.IsNullOrEmpty(kept.visitorPortId));
                Assert.NotEmpty(repaired.issues);
                Assert.False(string.IsNullOrEmpty(kept.relationId));
                Assert.Equal(v.craftId, host.dockedWithCraftId);
                CraftRecord extra = Visitor(w, "新艇");
                CraftDockResult blocked = CraftDockingService.Dock(host.craftId, extra.craftId, Mech(w, host));
                Assert.False(blocked.success);
                Assert.Contains("待解除", blocked.message + " " + string.Join(";", blocked.failures.Select(f => f.message)));
                Assert.Single(w.Ledger.FindAll(host.craftId)); // 旧关系保留；新对接被拒（不随机占位）
            }
            using (var w = new PortWorld())
            {
                CraftRecord host = Host(w, portBMechanical: false);
                CraftRecord v = Visitor(w, "旧艇");
                var legacy = new CraftDockRelation
                {
                    operationId = "dock-mech:" + host.craftId + ">" + v.craftId,
                    hostCraftId = host.craftId, visitorCraftId = v.craftId,
                    mode = DockMode.Mechanical, mapMode = DockingMapMode.SeparateMaps
                };
                w.Ledger.AddOrReplace(legacy);
                host.dockedWithCraftId = v.craftId;
                v.dockedWithCraftId = host.craftId;
                v.state = CraftState.Docked;
                CraftReconcileReport repaired = CraftDockingService.ReconcileAndRepair();
                CraftDockRelation kept = Assert.Single(w.Ledger.FindAll(v.craftId));
                Assert.False(kept.needsRepair);
                Assert.Equal("port-a", kept.hostPortId);
                Assert.Equal("port", kept.visitorPortId);
                Assert.False(string.IsNullOrEmpty(kept.relationId));
                Assert.DoesNotContain(repaired.issues, i => i.Contains("待解除"));
            }
        }

        [Fact]
        public void ReconcileAcceptsMultiVisitorHostSummary_WithoutFalseAsymmetry()
        {
            using var w = new PortWorld();
            CraftRecord host = Host(w);
            CraftRecord a = Visitor(w, "A");
            CraftRecord b = Visitor(w, "B");
            Assert.True(CraftDockingService.Dock(host.craftId, a.craftId, Mech(w, host, "port-a")).success);
            Assert.True(CraftDockingService.Dock(host.craftId, b.craftId, Mech(w, host, "port-b")).success);
            CraftReconcileReport report = CraftDockingService.Reconcile();
            Assert.DoesNotContain(report.issues, i => i.Contains("不对称"));
            Assert.DoesNotContain(report.issues, i => i.Contains("同一张图"));
            Assert.DoesNotContain(report.issues, i => i.Contains("对接关系"));
        }

        [Fact]
        public void MechanicalDockValidatesApproach_CouplesPose_AndFollowsHostManeuver()
        {
            using var w = new PortWorld(withSpace: true);
            CraftRecord host = Host(w);
            CraftRecord visitor = Visitor(w, "来船");
            RegisterGroup(w, host, 501, new DVector3(7_000_000, 0, 0), new DVector3(0, 0, 7500));
            RegisterGroup(w, visitor, 601, new DVector3(7_100_000, 0, 0), new DVector3(0, 0, 7500));

            CraftDockResult far = CraftDockingService.DockAuto(host.craftId, visitor.craftId, "port-a", operationId: "op-far");
            Assert.False(far.success);
            Assert.Contains("距离", far.message);
            Assert.Empty(w.Ledger.Relations);
            Assert.Null(w.Ledger.FindReservation("op-far"));

            SpaceEntityGroup visitorGroup = w.Space!.GetGroupById(601)!;
            visitorGroup.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
            };
            CraftDockResult ok = CraftDockingService.DockAuto(host.craftId, visitor.craftId, "port-a", operationId: "op-near");
            Assert.True(ok.success, ok.message);
            Assert.True(ok.physicalCoupled);
            CraftDockRelation rel = Assert.Single(w.Ledger.Relations);
            Assert.True(rel.physicalCoupled);
            Assert.True(rel.approachVerified);
            Assert.True(rel.approachDistanceKm >= 0f, rel.approachDistanceKm.ToString());

            SpaceEntityGroup hostGroup = w.Space.GetGroupById(501)!;
            DQuaternion hostRotNative = hostGroup.CurrentOrbit.rotation;
            var hostRotManaged = new Quaternion((float)hostRotNative.x, (float)hostRotNative.y, (float)hostRotNative.z, (float)hostRotNative.w);
            Vector3 rotatedOffset = ShipMath.Rotate(rel.RelativePosition, hostRotManaged);
            DVector3 offset = new DVector3(rotatedOffset.X, rotatedOffset.Y, rotatedOffset.Z);
            DVector3 expected = hostGroup.CurrentOrbit.positionSystem.v + offset;
            Assert.Equal((float)expected.x, visitorGroup.CurrentOrbit.positionSystem.v.x, 2);
            Assert.Equal((float)expected.y, visitorGroup.CurrentOrbit.positionSystem.v.y, 2);
            Assert.Equal((float)expected.z, visitorGroup.CurrentOrbit.positionSystem.v.z, 2);

            // 主机机动 100 m：耦合节拍让来船保持同一相对位姿（不是独立漂移）。
            hostGroup.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(7_000_100, 0, 0),
                velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
            };
            Assert.True(CraftDockingService.TickPhysicalCoupling() >= 1);
            DVector3 moved = hostGroup.CurrentOrbit.positionSystem.v + offset;
            Assert.Equal((float)moved.x, visitorGroup.CurrentOrbit.positionSystem.v.x, 2);
            Assert.Equal((float)moved.y, visitorGroup.CurrentOrbit.positionSystem.v.y, 2);
            Assert.Equal((float)moved.z, visitorGroup.CurrentOrbit.positionSystem.v.z, 2);
            Assert.True(w.Ledger.FindByRelationId(rel.relationId)!.physicalCoupled);
        }
    }
}
