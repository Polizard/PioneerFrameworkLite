using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 迁移规划纯核规则测试（交接稿 §5.3/§5.5，验收 T09–T12 的格映射/朝向/事务/回滚部分）。
    /// 真实 Map/Thing/区划/存档由运行时人工验收，此处只用纯核映射做可复现的规则与回滚模型校验。
    /// </summary>
    public class CraftMigrationCoreTests
    {
        private static List<DockCell> Block(int minX, int minZ, int maxX, int maxZ)
        {
            var cells = new List<DockCell>();
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                    cells.Add(new DockCell(x, z));
            return cells;
        }

        private static List<DockCell> ToMapCells(CraftGridTransform transform, IEnumerable<DockCell> localCells)
            => localCells.Select(c => transform.LocalToMap(c)).ToList();

        private static CraftMigrationPlanRequest BaseRequest(CraftGridTransform source, CraftGridTransform target,
            int sourceW, int sourceH, int targetW, int targetH, List<DockCell> sourceCells)
            => new()
            {
                operationId = "op-test", craftId = 7,
                sourceMapId = 101, targetMapId = 202,
                sourceMapWidth = sourceW, sourceMapHeight = sourceH,
                targetMapWidth = targetW, targetMapHeight = targetH,
                source = source, target = target,
                sourceCells = sourceCells
            };

        // ── 1. 旋转下的格映射与朝向 ──

        [Fact]
        public void PlanMapsCellsAndThingsUnderRotation()
        {
            // 源图：船原点 (10,10)、相对地图转 90°；目标图：原点 (20,20)、不旋转。
            var source = new CraftGridTransform(10, 10, 1);
            var target = new CraftGridTransform(20, 20, 0);
            List<DockCell> localDeck = Block(-1, -1, 1, 2); // 3x4 甲板
            List<DockCell> sourceCells = ToMapCells(source, localDeck);
            Assert.Equal(12, sourceCells.Count);
            Assert.Contains(new DockCell(9, 11), sourceCells);  // local (-1,-1) → (10-1, 10+1)
            Assert.Contains(new DockCell(12, 9), sourceCells);  // local (1,2) → (10+2, 10-1)

            var request = BaseRequest(source, target, 20, 20, 30, 30, sourceCells);
            // 一个 2x1 建筑（源图位置 (9,11)/(10,11)，朝北 rot=0）+ 一个殖民者（源图 (10,11)，rot=2）。
            request.things.Add(new CraftMigrationThingInput
            {
                thingId = "bed-1", position = new DockCell(9, 11), rotation = 0,
                footprint = { new DockCell(9, 11), new DockCell(10, 11) }
            });
            request.things.Add(new CraftMigrationThingInput
            {
                thingId = "pawn-1", position = new DockCell(10, 11), rotation = 2
            });

            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);

            Assert.True(plan.Success, string.Join("; ", plan.failures));
            Assert.Equal(12, plan.cells.Count);
            var expectedTargets = new HashSet<DockCell>();
            foreach (DockCell local in localDeck) expectedTargets.Add(new DockCell(20 + local.x, 20 + local.z));
            Assert.True(expectedTargets.SetEquals(plan.cells.Select(c => c.target)));

            // 来船局部 (-1,-1) 在源图是 (9,11)，在目标图是 (19,19)；朝向 0 → 0 - 1 + 0 = 3（西）。
            CraftMigrationThing bed = plan.things.Single(t => t.thingId == "bed-1");
            Assert.Equal(new DockCell(19, 19), bed.targetPosition);
            Assert.Equal(0, bed.sourceRotation);
            Assert.Equal(3, bed.targetRotation);
            Assert.Equal(new[] { new DockCell(19, 19), new DockCell(19, 20) }, bed.targetFootprint.ToArray());
            Assert.True(CraftMigrationCore.IsAxisAlignedRectangle(bed.targetFootprint));
            // 源图 2x1 横向占地，旋转后变成 1x2 纵向。
            Assert.True(CraftMigrationCore.FootprintMatches(bed.targetFootprint,
                new[] { new DockCell(19, 19), new DockCell(19, 20) }));
            Assert.False(CraftMigrationCore.FootprintMatches(bed.targetFootprint,
                new[] { new DockCell(19, 19), new DockCell(20, 19) }));

            CraftMigrationThing pawn = plan.things.Single(t => t.thingId == "pawn-1");
            Assert.Equal(new DockCell(19, 20), pawn.targetPosition);
            Assert.Equal(2, pawn.sourceRotation);
            Assert.Equal(1, pawn.targetRotation); // 2 - 1 + 0
            Assert.Equal(new[] { new DockCell(19, 20) }, pawn.targetFootprint.ToArray());
        }

        [Fact]
        public void GridTransformRoundTripsLocalAndMapCoordinates()
        {
            foreach (int yaw in new[] { 0, 1, 2, 3 })
            {
                var t = new CraftGridTransform(13, -4, yaw);
                foreach (DockCell local in new[] { new DockCell(0, 0), new DockCell(3, -2), new DockCell(-7, 5) })
                {
                    DockCell map = t.LocalToMap(local);
                    Assert.Equal(local, t.MapToLocal(map));
                }
                // 同一局部格在两套变换（不同原点/朝向下）的地图格。
                var other = new CraftGridTransform(-2, 9, (yaw + 3) % 4);
                foreach (DockCell local in new[] { new DockCell(1, 1), new DockCell(-3, 4) })
                {
                    DockCell fromSource = t.MapToMap(other, t.LocalToMap(local));
                    Assert.Equal(other.LocalToMap(local), fromSource);
                }
            }
            // 与 DockMapPlanner.RotateCell 同一约定（RotateCell 即局部格到“原点 0”的图格）。
            for (int yaw = 0; yaw < 4; yaw++)
                foreach (var (x, z) in new[] { (2, 5), (-1, 3), (0, -4) })
                {
                    DockCell a = DockMapPlanner.RotateCell(new DockCell(x, z), yaw);
                    (int rx, int rz) = CraftMigrationCore.RotateCell(x, z, yaw);
                    Assert.Equal((a.x, a.z), (rx, rz));
                }
        }

        // ── 2. 预检拒绝：跨边界 / 越界 / 占用 / 第三方 ──

        [Fact]
        public void CrossBoundaryThingIsRejectedWithLocation()
        {
            var source = new CraftGridTransform(10, 10, 1);
            var target = new CraftGridTransform(20, 20, 0);
            List<DockCell> sourceCells = ToMapCells(source, Block(-1, -1, 1, 1)); // 3x3 甲板
            var request = BaseRequest(source, target, 20, 20, 30, 30, sourceCells);
            // (8,11) 在船体甲板之外：跨边界建筑（如半截墙/工作台）必须整体拒绝，不能裁剪。
            request.things.Add(new CraftMigrationThingInput
            {
                thingId = "bench", position = new DockCell(9, 11), rotation = 1,
                footprint = { new DockCell(9, 11), new DockCell(8, 11) }
            });
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);

            Assert.False(plan.Success);
            CraftMigrationFailure failure = Assert.Single(plan.failures);
            Assert.Equal(CraftMigrationFailureCode.CrossBoundaryThing, failure.code);
            Assert.Equal("bench", failure.thingId);
            Assert.Equal(8, failure.sourceX);
            Assert.Equal(11, failure.sourceZ);
            Assert.DoesNotContain(plan.things, t => t.thingId == "bench");
        }

        [Fact]
        public void OutOfBoundsTargetIsRejectedWithTargetCell()
        {
            var source = new CraftGridTransform(5, 5, 0);
            var target = new CraftGridTransform(8, 8, 0);
            List<DockCell> sourceCells = ToMapCells(source, Block(0, 0, 1, 1));
            var request = BaseRequest(source, target, 10, 10, 9, 9, sourceCells); // 目标图 x/z 仅 0..8
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);

            Assert.False(plan.Success);
            Assert.Contains(plan.failures, f => f.code == CraftMigrationFailureCode.TargetCellOutOfBounds
                && f.targetX == 9 && f.targetZ == 8);
            Assert.Contains(plan.failures, f => f.code == CraftMigrationFailureCode.TargetCellOutOfBounds
                && f.targetX == 9 && f.targetZ == 9);
            // 放不下的格不进入落位列表（不会“裁掉一半”后偷偷成功）；只有 (8,8) 合法。
            Assert.Single(plan.cells);
            Assert.Equal(new DockCell(8, 8), plan.cells[0].target);
        }

        [Fact]
        public void BlockedTargetCellIsRejectedWithExactLocation()
        {
            var source = new CraftGridTransform(5, 5, 0);
            var target = new CraftGridTransform(8, 8, 0);
            List<DockCell> sourceCells = ToMapCells(source, Block(0, 0, 1, 1));
            var request = BaseRequest(source, target, 10, 10, 10, 10, sourceCells);
            request.targetBlockedCells.Add(new DockCell(9, 8)); // 站体/他船/建筑/屋顶/非空地形占用
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);

            Assert.False(plan.Success);
            CraftMigrationFailure failure = Assert.Single(plan.failures);
            Assert.Equal(CraftMigrationFailureCode.TargetCellBlocked, failure.code);
            Assert.Equal(9, failure.targetX);
            Assert.Equal(8, failure.targetZ);
            Assert.Equal(3, plan.cells.Count);
        }

        [Fact]
        public void UnsupportedThingAndPreflightFailuresAreReported()
        {
            var source = new CraftGridTransform(5, 5, 0);
            var target = new CraftGridTransform(8, 8, 0);
            List<DockCell> sourceCells = ToMapCells(source, Block(0, 0, 1, 1));
            var request = BaseRequest(source, target, 10, 10, 10, 10, sourceCells);
            request.things.Add(new CraftMigrationThingInput
            {
                thingId = "mod-widget", position = new DockCell(5, 5), migratable = false,
                rejectReason = "第三方载具组件不支持跨图迁移"
            });
            request.preflightFailures.Add(new CraftMigrationFailure
            {
                code = CraftMigrationFailureCode.UnsupportedZone, message = "存在不支持的区划类型 ModZone_Foo。"
            });
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);

            Assert.False(plan.Success);
            Assert.Contains(plan.failures, f => f.code == CraftMigrationFailureCode.UnsupportedThing
                && f.thingId == "mod-widget" && f.message.Contains("第三方载具组件"));
            Assert.Contains(plan.failures, f => f.code == CraftMigrationFailureCode.UnsupportedZone
                && f.message.Contains("ModZone_Foo"));
            Assert.Empty(plan.things);
        }

        [Fact]
        public void EmptyRegionIsRejected()
        {
            var source = new CraftGridTransform(5, 5, 0);
            var target = new CraftGridTransform(8, 8, 0);
            var request = BaseRequest(source, target, 10, 10, 10, 10, new List<DockCell>());
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);
            Assert.False(plan.Success);
            Assert.Contains(plan.failures, f => f.code == CraftMigrationFailureCode.InvalidRequest);
        }

        // ── 3. 通道连通性 / 坐标反演 ──

        [Fact]
        public void ChannelConnectivityRequiresContinuousConnection()
        {
            var host = new List<DockCell> { new(0, 0), new(1, 0) };
            var visitor = new List<DockCell> { new(4, 0), new(5, 0) };
            Assert.True(CraftMigrationCore.AreChannelCellsConnected(host, visitor,
                new[] { new DockCell(2, 0), new DockCell(3, 0) }));
            Assert.False(CraftMigrationCore.AreChannelCellsConnected(host, visitor,
                new[] { new DockCell(2, 0) })); // 差一格：取整后未接上
            Assert.False(CraftMigrationCore.AreChannelCellsConnected(host, visitor, Array.Empty<DockCell>()));
            // 通道斜向错开（四邻接不通）。
            Assert.False(CraftMigrationCore.AreChannelCellsConnected(
                new[] { new DockCell(0, 0) }, new[] { new DockCell(2, 2) },
                new[] { new DockCell(1, 1) }));
            Assert.True(CraftMigrationCore.AreChannelCellsConnected(
                new[] { new DockCell(0, 0) }, new[] { new DockCell(2, 2) },
                new[] { new DockCell(1, 0), new DockCell(1, 1), new DockCell(1, 2), new DockCell(2, 1) }));
        }

        [Fact]
        public void InvertOffsetUndoesPoseOffset()
        {
            foreach (int yaw in new[] { 0, 1, 2, 3 })
            {
                (int ox, int oz) = (6, -2);
                (int ix, int iz) = CraftDockingFrame.InvertOffset(ox, oz, yaw);
                int invYaw = CraftMigrationCore.NormalizeYaw(-yaw);
                foreach (var (vx, vz) in new[] { (0, 0), (2, -3), (-1, 4) })
                {
                    (int rx, int rz) = CraftMigrationCore.RotateCell(vx, vz, yaw);
                    (int hx, int hz) = (ox + rx, oz + rz); // p_host = offset + R(yaw) p_visitor
                    (int bx, int bz) = CraftMigrationCore.RotateCell(hx, hz, invYaw);
                    Assert.Equal((vx, vz), (ix + bx, iz + bz)); // p_visitor = invOffset + R(-yaw) p_host
                }
            }
        }

        [Fact]
        public void MirrorCandidateInvertsPoseAndSwapsInterfaces()
        {
            var hostPort = new DockInterface { craftKey = "host", ownerPartId = "hull", interfaceId = "port", key = "hull/port" };
            var visitorPort = new DockInterface { craftKey = "visitor", ownerPartId = "hull", interfaceId = "port", key = "hull/port" };
            var candidate = new DockCandidate
            {
                hostInterface = hostPort, visitorInterface = visitorPort,
                visitorPosition = new Vector3(6, 0, 0),
                visitorRotation = CraftDockingFrame.YawQuat(1),
                channelLength = 1f, channelWidth = 1f, channelHeight = 1f,
                channelCenter = new Vector3(3.5f, 0, 0),
                channelRotation = Quaternion.Identity,
                traversable = true, mapAligned = true,
                yawSteps = 1, offsetX = 6, offsetZ = 0
            };

            DockCandidate mirrored = CraftDockingFrame.Mirror(candidate);
            Assert.Same(visitorPort, mirrored.hostInterface);
            Assert.Same(hostPort, mirrored.visitorInterface);
            Assert.Equal(3, mirrored.yawSteps);
            Assert.Equal(0, mirrored.offsetX);
            Assert.Equal(-6, mirrored.offsetZ);
            Assert.Equal(-6f, mirrored.visitorPosition.Z, 3);
            Assert.Equal(-8.5f, mirrored.channelCenter.Z, 3);

            DockCandidate back = CraftDockingFrame.Mirror(mirrored);
            Assert.Equal(candidate.yawSteps, back.yawSteps);
            Assert.Equal(candidate.offsetX, back.offsetX);
            Assert.Equal(candidate.offsetZ, back.offsetZ);
            Assert.Equal(candidate.visitorPosition.X, back.visitorPosition.X, 4);
            Assert.Equal(candidate.visitorPosition.Z, back.visitorPosition.Z, 4);
            Assert.Equal(candidate.channelCenter.X, back.channelCenter.X, 4);
            Assert.Equal(candidate.channelCenter.Z, back.channelCenter.Z, 4);
            Assert.Equal(candidate.visitorRotation.X, back.visitorRotation.X, 5);
            Assert.Equal(candidate.visitorRotation.Y, back.visitorRotation.Y, 5);
            Assert.Equal(candidate.visitorRotation.Z, back.visitorRotation.Z, 5);
            Assert.Equal(candidate.visitorRotation.W, back.visitorRotation.W, 5);
        }

        // ── 4. 事务/回滚模型：用纯核映射核对“整体成功或整体恢复” ──

        private sealed class FakeThing
        {
            public string id = "";
            public int map;
            public int x, z, rot;
            public List<DockCell> footprint = new();
        }

        private sealed class FakeWorld
        {
            public readonly Dictionary<DockCell, string> terrain = new();
            public readonly Dictionary<DockCell, int> owner = new();
            public readonly Dictionary<string, FakeThing> things = new();

            public FakeWorld Clone()
            {
                var copy = new FakeWorld();
                foreach (var kv in terrain) copy.terrain[kv.Key] = kv.Value;
                foreach (var kv in owner) copy.owner[kv.Key] = kv.Value;
                foreach (var kv in things) copy.things[kv.Key] = new FakeThing
                {
                    id = kv.Value.id, map = kv.Value.map, x = kv.Value.x, z = kv.Value.z, rot = kv.Value.rot,
                    footprint = new List<DockCell>(kv.Value.footprint)
                };
                return copy;
            }

        }

        /// <summary>按纯核计划把源图模型整体搬到目标图模型：地形/归属落位、Thing 实例原样移动（模拟运行期事务）。</summary>
        private static void ApplyPlan(CraftMigrationPlan plan, FakeWorld source, FakeWorld target)
        {
            foreach (CraftMigrationCell cell in plan.cells)
            {
                target.terrain[cell.target] = source.terrain.TryGetValue(cell.source, out string t) ? t : "deck";
                target.owner[cell.target] = plan.craftId;
                source.terrain[cell.source] = "Space";
                source.owner[cell.source] = 0;
            }
            foreach (CraftMigrationThing move in plan.things)
            {
                FakeThing thing = source.things[move.thingId];
                source.things.Remove(move.thingId);
                thing.map = plan.targetMapId;
                thing.x = move.targetPosition.x; thing.z = move.targetPosition.z;
                thing.rot = move.targetRotation;
                thing.footprint = new List<DockCell>(move.targetFootprint);
                target.things[move.thingId] = thing;
            }
        }

        private static (CraftMigrationPlan plan, FakeWorld sourceWorld, FakeWorld targetWorld, FakeWorld snapshotSource, FakeWorld snapshotTarget) BuildScenario()
        {
            var source = new CraftGridTransform(10, 10, 1);
            var target = new CraftGridTransform(20, 20, 0);
            List<DockCell> localDeck = Block(-1, -1, 1, 2);
            List<DockCell> sourceCells = ToMapCells(source, localDeck);
            var request = BaseRequest(source, target, 20, 20, 30, 30, sourceCells);
            request.things.Add(new CraftMigrationThingInput
            {
                thingId = "bench", position = new DockCell(9, 11), rotation = 0,
                footprint = { new DockCell(9, 11), new DockCell(10, 11) }
            });
            request.things.Add(new CraftMigrationThingInput { thingId = "pawn-a", position = new DockCell(10, 11), rotation = 2 });
            request.things.Add(new CraftMigrationThingInput { thingId = "item-a", position = new DockCell(11, 11), rotation = 0 });
            CraftMigrationPlan plan = CraftMigrationCore.Plan(request);
            Assert.True(plan.Success, string.Join("; ", plan.failures));

            var sourceWorld = new FakeWorld();
            foreach (DockCell c in sourceCells)
            {
                sourceWorld.terrain[c] = "PFL_ShipDeck";
                sourceWorld.owner[c] = plan.craftId;
            }
            // 源图上站体/无关物：不属于该船，必须原样留在源图。
            var stationCell = new DockCell(9, 8); // 船上甲板格之外：源图上站体/无关物必须原样留在源图
            sourceWorld.terrain[stationCell] = "Concrete";
            sourceWorld.owner[stationCell] = 999;
            sourceWorld.things["station-thing"] = new FakeThing { id = "station-thing", map = 101, x = 9, z = 8, rot = 1, footprint = { stationCell } };
            // 船上对象：实例身份按 id 保留。
            sourceWorld.things["bench"] = new FakeThing
            {
                id = "bench", map = 101, x = 9, z = 11, rot = 0,
                footprint = { new DockCell(9, 11), new DockCell(10, 11) }
            };
            sourceWorld.things["pawn-a"] = new FakeThing { id = "pawn-a", map = 101, x = 10, z = 11, rot = 2, footprint = { new DockCell(10, 11) } };
            sourceWorld.things["item-a"] = new FakeThing { id = "item-a", map = 101, x = 11, z = 11, rot = 0, footprint = { new DockCell(11, 11) } };

            var targetWorld = new FakeWorld();
            // 目标图：另一艘船占据与来船目标相邻的一格（不会被覆盖）。
            targetWorld.terrain[new DockCell(18, 18)] = "Concrete";
            targetWorld.owner[new DockCell(18, 18)] = 555;
            targetWorld.things["resident"] = new FakeThing { id = "resident", map = 202, x = 18, z = 18, rot = 0, footprint = { new DockCell(18, 18) } };

            return (plan, sourceWorld, targetWorld, sourceWorld.Clone(), targetWorld.Clone());
        }

        [Fact]
        public void TransactionMovesEverythingExactlyOnceAndKeepsUnrelatedObjects()
        {
            var (plan, source, target, snapshotSource, snapshotTarget) = BuildScenario();
            ApplyPlan(plan, source, target);

            // 身份/位置/朝向/数量：每件船上对象仅存在于目标图一次，按映射后的位置与朝向落位。
            foreach (CraftMigrationThing move in plan.things)
            {
                FakeThing thing = target.things[move.thingId];
                Assert.Equal(202, thing.map);
                Assert.Equal(move.targetPosition.x, thing.x);
                Assert.Equal(move.targetPosition.z, thing.z);
                Assert.Equal(move.targetRotation, thing.rot);
                Assert.True(CraftMigrationCore.FootprintMatches(move.targetFootprint, thing.footprint));
                // 目标图上同格不存在第二件相同 id 的东西（无复制）。
                Assert.Single(target.things.Values.Where(t => t.map == 202 && t.id == move.thingId));
            }
            // 全部落位格归属本船、地形来自源图；源格清空成 Space 且不再归属。
            foreach (CraftMigrationCell cell in plan.cells)
            {
                Assert.Equal(plan.craftId, target.owner[cell.target]);
                Assert.Equal("PFL_ShipDeck", target.terrain[cell.target]);
                Assert.Equal("Space", source.terrain[cell.source]);
                Assert.Equal(0, source.owner[cell.source]);
            }
            // 站体/无关对象与目标图原住民保持原样（站图实例/对象不被重建或吞并）。
            Assert.Equal("Concrete", source.terrain[new DockCell(9, 8)]);
            Assert.Equal(999, source.owner[new DockCell(9, 8)]);
            Assert.Equal(101, source.things["station-thing"].map);
            Assert.Equal(555, target.owner[new DockCell(18, 18)]);
            Assert.Equal(202, target.things["resident"].map);
            Assert.Equal(18, target.things["resident"].x);
            // 数量守恒：源图船上对象数 = 计划数，且都在目标图上。
            int movedIds = plan.things.Count;
            Assert.Equal(movedIds, target.things.Values.Count(t => t.map == 202 && t.id != "resident"));
        }

        [Fact]
        public void FailedTransactionRestoresBothMapsAndThings()
        {
            var (plan, source, target, snapshotSource, snapshotTarget) = BuildScenario();

            // 模拟“已落位 2/3 件后抛错”：目标格/地形/归属已写、前两件已移动。
            var workSource = source.Clone();
            var workTarget = target.Clone();
            try
            {
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    workTarget.terrain[cell.target] = workSource.terrain[cell.source];
                    workTarget.owner[cell.target] = plan.craftId;
                    workSource.terrain[cell.source] = "Space";
                    workSource.owner[cell.source] = 0;
                }
                int moved = 0;
                foreach (CraftMigrationThing move in plan.things)
                {
                    if (moved == 2) throw new InvalidOperationException("injected failure after 2 things");
                    FakeThing thing = workSource.things[move.thingId];
                    thing.map = 202; thing.x = move.targetPosition.x; thing.z = move.targetPosition.z;
                    thing.rot = move.targetRotation; thing.footprint = new List<DockCell>(move.targetFootprint);
                    workTarget.things[move.thingId] = thing;
                    workSource.things.Remove(move.thingId);
                    moved++;
                }
            }
            catch (InvalidOperationException)
            {
                // 整体回滚：恢复开始时快照（等价于运行时把源/目标格、Thing 实例、区划/归属全部还原）。
                workSource = snapshotSource.Clone();
                workTarget = snapshotTarget.Clone();
            }

            // 回滚后：源图完全恢复（身份/位置/朝向/归属/地形/数量），目标图无残留。
            AssertSameWorld(snapshotSource, workSource);
            AssertSameWorld(snapshotTarget, workTarget);
            Assert.Equal(101, workSource.things["bench"].map);
            Assert.Equal(9, workSource.things["bench"].x);
            Assert.Equal(11, workSource.things["bench"].z);
            Assert.Equal(0, workSource.things["bench"].rot);
            Assert.Equal(plan.craftId, workSource.owner[new DockCell(9, 11)]);
            Assert.DoesNotContain(workTarget.owner.Values, v => v == plan.craftId);
            Assert.Equal(new[] { "resident" }, workTarget.things.Keys.ToArray());
        }

        private static void AssertSameWorld(FakeWorld expected, FakeWorld actual)
        {
            Assert.Equal(expected.terrain.Count, actual.terrain.Count);
            foreach (var kv in expected.terrain)
            {
                Assert.True(actual.terrain.TryGetValue(kv.Key, out string v), $"missing terrain {kv.Key}");
                Assert.Equal(kv.Value, v);
            }
            Assert.Equal(expected.owner.Count, actual.owner.Count);
            foreach (var kv in expected.owner) Assert.Equal(kv.Value, actual.owner[kv.Key]);
            Assert.Equal(expected.things.Count, actual.things.Count);
            foreach (var kv in expected.things)
            {
                FakeThing a = kv.Value;
                FakeThing b = actual.things[kv.Key];
                Assert.Equal(a.map, b.map);
                Assert.Equal((a.x, a.z), (b.x, b.z));
                Assert.Equal(a.rot, b.rot);
                Assert.True(CraftMigrationCore.FootprintMatches(a.footprint, b.footprint));
            }
        }
    }
}
