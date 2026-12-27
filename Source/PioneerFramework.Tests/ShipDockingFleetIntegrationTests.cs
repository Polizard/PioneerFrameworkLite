using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Verse;
using Xunit;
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
}
