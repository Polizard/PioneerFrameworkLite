using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 批量（宏）→ 草稿：共享边推导、交换删除 + TileIdRemap、显式邻居、异形加格/改形/改属性、
    /// remap 穷举对拍、批量原子性。几何用四面体/六棱柱/双四面体（纯测试构造，无内容名）。
    /// </summary>
    public class PlanetTileDraftTests
    {
        private static readonly PlanetLayerState Tetra = TileTestStates.Tetra();

        private static PlanetTileBatch NewBatch(PlanetLayerState s, double unitsPerMeter = 1.0) => new PlanetTileBatch(s, unitsPerMeter);

        private static void AssertHasCode(IReadOnlyList<PlanetTileError> errors, string code)
        {
            foreach (PlanetTileError error in errors)
            {
                if (error.Code == code)
                {
                    return;
                }
            }
            throw new Xunit.Sdk.XunitException("缺少错误码 " + code + "；实际：" + Describe(errors));
        }

        private static string Describe(IReadOnlyList<PlanetTileError> errors)
            => string.Join(" | ", errors.Select(e => e.ToString()));

        private static int[] NeighborIds(PlanetLayerState state, int tileId)
            => state.CellNeighbors(tileId).Select(n => n.TileId).ToArray();

        // ── 邻接推导 ──

        [Fact]
        public void SharedEdgeInference_MatchesExpected_ForTetrahedron_AndPrism()
        {
            PlanetTileDraftResult tetra = PlanetTileDraft.Apply(NewBatch(Tetra));
            Assert.True(tetra.Success, Describe(tetra.Errors));
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(TileTestStates.TetraNeighbors[i], NeighborIds(tetra.State!, i));
            }

            PlanetLayerState prism = TileTestStates.Prism();
            PlanetTileDraftResult result = PlanetTileDraft.Apply(NewBatch(prism));
            Assert.True(result.Success, Describe(result.Errors));
            int[][] expected = TileTestStates.SharedEdgeNeighbors(TileTestStates.PrismFaces());
            for (int i = 0; i < 8; i++)
            {
                Assert.Equal(expected[i], NeighborIds(result.State!, i));
            }
            // 六边形 6 邻居（6 边）、四边形 4 邻居（4 边）
            Assert.Equal(6, NeighborIds(result.State!, 0).Length);
            Assert.Equal(4, NeighborIds(result.State!, 2).Length);
        }

        [Fact]
        public void SharedEdgeInference_IsBitExact_OneUlpOffIsTreatedAsBoundary()
        {
            // 与 AddTile_SubdividesFace 同样的补面，但第三格的顶点 X 比另两格多 1 ULP ⇒ 共享边对不上：
            // 那几条边被当作"边界边"（没有邻居），邻接表因此缺项 —— 不会把 1 ULP 之差的点焊在一起。
            PlanetLayerState tetra = Tetra;
            TileVec3 x = new TileVec3(0.25f, 0.25f, -0.25f);
            TileVec3 almostX = new TileVec3(x.X, x.Y, MathF.BitIncrement(x.Z));
            PlanetTileBatch batch = NewBatch(tetra);
            batch.RemoveTile(batch.HandleFor(0));
            batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, x }));      // 槽 3 = A
            batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, x }));      // 槽 4 = B
            batch.AddTile(new TileShape(new[] { TileTestStates.P1, TileTestStates.P0, almostX })); // 槽 5 = C'
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(6, state.CellCount);
            // F3=槽0 邻 [1,2,3]；F1=槽1 邻 [5,2,0]；F2=槽2 邻 [4,0,1]
            Assert.Equal(new[] { 1, 2, 3 }, NeighborIds(state, 0));
            Assert.Equal(new[] { 5, 2, 0 }, NeighborIds(state, 1));
            Assert.Equal(new[] { 4, 0, 1 }, NeighborIds(state, 2));
            // A 少了经 X 与 C' 的那条边：只有 2 个邻居（顶点 3 个）
            Assert.Equal(new[] { 0, 4 }, NeighborIds(state, 3));
            Assert.Equal(new[] { 2, 3 }, NeighborIds(state, 4));
            // C' 只剩与 F1 共享的 (P1,P0) 那条边
            Assert.Equal(new[] { 1 }, NeighborIds(state, 5));
            Assert.Equal(3, state.CellVertices(5).Length);
            Assert.Empty(PlanetTileRules.Validate(state));
            Assert.Equal(TileTestStates.Tetra().StateHash(), tetra.StateHash());
        }

        [Fact]
        public void SharedEdgeInference_TreatsNegativeZeroAsSamePoint()
        {
            TileVec3[][] faces = TileTestStates.TetraFaces();
            TileVec3 negativeZero = new TileVec3(-0f, -0f, -0f);
            faces[0] = new[] { negativeZero, TileTestStates.P2, TileTestStates.P1 };
            PlanetLayerState state = TileTestStates.BuildState(faces, TileTestStates.TetraNeighbors);
            Assert.Empty(PlanetTileRules.Validate(state));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(NewBatch(state));
            Assert.True(result.Success, Describe(result.Errors));
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(TileTestStates.TetraNeighbors[i], NeighborIds(result.State!, i));
            }
            // 与全 +0 的四面体同指纹（-0 与 +0 同值）
            PlanetTileDraftResult plusZero = PlanetTileDraft.Apply(NewBatch(TileTestStates.Tetra()));
            Assert.Equal(plusZero.State!.StateHash(), result.State!.StateHash());
        }

        // ── 加格 / 改形 ──

        [Fact]
        public void AddTile_SubdividingAFace_ClosesTheMesh_AndReportsRemap()
        {
            PlanetLayerState tetra = Tetra;
            string before = tetra.StateHash();
            TileVec3 x = new TileVec3(0.25f, 0.25f, -0.25f);
            PlanetTileBatch batch = NewBatch(tetra);
            batch.RemoveTile(batch.HandleFor(0));
            TileHandle a = batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, x }));
            TileHandle b = batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, x }));
            TileHandle c = batch.AddTile(new TileShape(new[] { TileTestStates.P1, TileTestStates.P0, x }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);

            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(6, state.CellCount);
            Assert.Equal(18, state.Vertices.Count);
            Assert.Equal(18, state.Neighbors.Count);
            Assert.Empty(PlanetTileRules.Validate(state));
            // 源状态不动
            Assert.Equal(before, tetra.StateHash());
            Assert.Equal(4, tetra.CellCount);

            // 交换删除：删 0 ⇒ 末格(旧 3)搬进 0
            TileIdRemap remap = result.Remap!;
            Assert.Equal(4, remap.OldCount);
            Assert.Equal(6, remap.NewCount);
            Assert.True(remap.IsDeleted(0));
            Assert.Equal(-1, remap.MapOld(0));
            Assert.Equal(1, remap.MapOld(1));
            Assert.Equal(2, remap.MapOld(2));
            Assert.Equal(0, remap.MapOld(3));
            Assert.True(remap.TryMapAdded(a, out int idA));
            Assert.True(remap.TryMapAdded(b, out int idB));
            Assert.True(remap.TryMapAdded(c, out int idC));
            Assert.Equal(new[] { 3, 4, 5 }, new[] { idA, idB, idC });
            Assert.False(remap.TryMapAdded(TileHandle.Existing(1), out _));
            Assert.False(remap.TryMapOld(0, out _));
            Assert.True(remap.TryMapOld(3, out int mappedOld3));
            Assert.Equal(0, mappedOld3);

            // 槽位身份（用逐格数据里的 Elevation=10+旧id 认人）
            Assert.Equal(10f + 3, state.Cells[0].Elevation);
            Assert.Equal(10f + 1, state.Cells[1].Elevation);
            Assert.Equal(10f + 2, state.Cells[2].Elevation);
            Assert.Equal(0f, state.Cells[3].Elevation);  // 新格默认初值 0
            Assert.Equal(0f, state.Cells[4].Elevation);
            Assert.Equal(0f, state.Cells[5].Elevation);
            // 邻接（按边序）
            int[][] expected =
            {
                new[] { 1, 2, 3 }, // 旧 3 = F3
                new[] { 5, 2, 0 }, // 旧 1 = F1
                new[] { 4, 0, 1 }, // 旧 2 = F2
                new[] { 0, 4, 5 }, // A
                new[] { 2, 5, 3 }, // B
                new[] { 1, 3, 4 }, // C
            };
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(expected[i], NeighborIds(state, i));
                Assert.All(state.CellNeighbors(i), n => Assert.Equal(7, n.LayerId));
            }
            Assert.NotEqual(tetra.GeometryHash(), state.GeometryHash());
        }

        [Fact]
        public void AddTile_Disconnected_IsAllowed_AsOpenBoundary()
        {
            // 边界边合法（原版地球层就是开口球冠）⇒ 追加一块不与任何格共享边的三角也合法：0 邻居 ≤ 3 顶点
            PlanetLayerState tetra = Tetra;
            string before = tetra.StateHash();
            PlanetTileBatch batch = NewBatch(tetra);
            TileHandle added = batch.AddTile(new TileShape(new[]
            {
                new TileVec3(5f, 5f, 5f), new TileVec3(6f, 5f, 5f), new TileVec3(5f, 6f, 5f),
            }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(5, state.CellCount);
            Assert.Empty(state.CellNeighbors(4));
            Assert.Equal(3, state.CellVertices(4).Length);
            Assert.Equal(TileTestStates.TetraNeighbors[0], NeighborIds(state, 0));
            Assert.True(result.Remap!.TryMapAdded(added, out int newId));
            Assert.Equal(4, newId);
            Assert.NotEqual(before, state.StateHash());
            Assert.Equal(before, tetra.StateHash());
        }

        [Fact]
        public void ReshapeTile_MovingTheSharedApex_KeepsMeshClosed()
        {
            PlanetLayerState tetra = Tetra;
            TileVec3 moved = new TileVec3(0f, 0f, 2f);
            PlanetTileBatch batch = NewBatch(tetra);
            batch.ReshapeTile(batch.HandleFor(1), new TileShape(new[] { TileTestStates.P0, TileTestStates.P1, moved }));
            batch.ReshapeTile(batch.HandleFor(2), new TileShape(new[] { TileTestStates.P1, TileTestStates.P2, moved }));
            batch.ReshapeTile(batch.HandleFor(3), new TileShape(new[] { TileTestStates.P0, moved, TileTestStates.P2 }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);

            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(4, state.CellCount);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(i, result.Remap!.MapOld(i));
                Assert.Equal(TileTestStates.TetraNeighbors[i], NeighborIds(state, i));
            }
            Assert.NotEqual(tetra.GeometryHash(), state.GeometryHash());
            Assert.NotEqual(tetra.StateHash(), state.StateHash());
            // 改形后的顶点确实换了：格 1 的第 3 个顶点 Z=2
            Assert.Equal(2f, state.CellVertices(1)[2].Z);
        }

        [Fact]
        public void ReshapeTile_SingleFace_OpensBoundaryButIsAllowed()
        {
            // 只改一格（F1 的顶点 P3 挪到 M）：F1 的两条边与 F2/F3 各一条边变成边界边（开口）——
            // 边界合法 ⇒ 整批成功，邻接按新几何重推，其余格保留能对上的原顺序。
            PlanetLayerState tetra = Tetra;
            string before = tetra.StateHash();
            PlanetTileBatch batch = NewBatch(tetra);
            TileVec3 moved = new TileVec3(0f, 0f, 2f);
            batch.ReshapeTile(batch.HandleFor(1), new TileShape(new[] { TileTestStates.P0, TileTestStates.P1, moved }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(4, state.CellCount);
            Assert.Equal(new[] { 3, 2, 1 }, NeighborIds(state, 0)); // F0 不变
            Assert.Equal(new[] { 0 }, NeighborIds(state, 1));       // 改形后的 F1：只剩 (P0,P1) 一条共享边
            Assert.Equal(new[] { 0, 3 }, NeighborIds(state, 2));    // F2 丢了 (P1,P3)
            Assert.Equal(new[] { 2, 0 }, NeighborIds(state, 3));    // F3 丢了 (P0,P3)
            Assert.Empty(PlanetTileRules.Validate(state));
            Assert.Equal(3, state.CellVertices(1).Length);
            Assert.NotEqual(tetra.GeometryHash(), state.GeometryHash());
            Assert.NotEqual(before, state.StateHash());
            Assert.Equal(before, tetra.StateHash());
        }

        // ── 改属性 ──

        [Fact]
        public void UpdateTile_ChangesStateHash_Only()
        {
            PlanetLayerState tetra = Tetra;
            string geometry = tetra.GeometryHash();
            string before = tetra.StateHash();
            PlanetTileBatch batch = NewBatch(tetra);
            batch.UpdateTile(batch.HandleFor(2), init =>
            {
                init.BiomeShortHash = 777;
                init.Elevation = 12.5f;
                init.Hilliness = 3;
                init.Temperature = 30f;
                init.Rainfall = 200f;
                init.Swampiness = 0.75f;
                init.Pollution = 0.6f;
                init.FeatureUniqueId = 42;
                init.Mutators = new[] { 9, 8 };
                init.RiverDist = 5;
                init.PotentialRoads = new[] { new TileLink(1, 10) };
                init.PotentialRivers = new[] { new TileLink(0, 20), new TileLink(1, 21) };
            });
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);

            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(geometry, state.GeometryHash());
            Assert.NotEqual(before, state.StateHash());
            Assert.Equal(before, tetra.StateHash()); // 源不动
            TileCellState cell = state.Cells[2];
            Assert.Equal(777, cell.BiomeShortHash);
            Assert.Equal(12.5f, cell.Elevation);
            Assert.Equal(3, cell.Hilliness);
            Assert.Equal(30f, cell.Temperature);
            Assert.Equal(200f, cell.Rainfall);
            Assert.Equal(0.75f, cell.Swampiness);
            Assert.Equal(0.6f, cell.Pollution);
            Assert.Equal(42, cell.FeatureUniqueId);
            Assert.Equal(new[] { 9, 8 }, cell.Mutators.ToArray());
            Assert.Equal(5, cell.RiverDist);
            Assert.Equal(new[] { new TileLink(1, 10) }, cell.PotentialRoads.ToArray());
            Assert.Equal(new[] { new TileLink(0, 20), new TileLink(1, 21) }, cell.PotentialRivers.ToArray());
            Assert.Equal(2, cell.TileId);
            Assert.Equal(7, cell.LayerId);
            for (int i = 0; i < 4; i++)
            {
                if (i == 2)
                {
                    continue; // 只有格 2 被改
                }
                Assert.Equal(tetra.Cells[i].BiomeShortHash, state.Cells[i].BiomeShortHash);
                Assert.Equal(tetra.Cells[i].Elevation, state.Cells[i].Elevation);
            }
            Assert.Equal(tetra.CellVertices(2), state.CellVertices(2));
        }

        [Fact]
        public void UpdateTile_OnNewHandle_And_NaNsAreRejected()
        {
            TileVec3 x = new TileVec3(0.25f, 0.25f, -0.25f);
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.RemoveTile(batch.HandleFor(0));
            TileHandle a = batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P1, TileTestStates.P0, x }));
            batch.UpdateTile(a, init => init.Elevation = 99f);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.True(result.Remap!.TryMapAdded(a, out int newId));
            Assert.Equal(3, newId);
            Assert.Equal(99f, result.State!.Cells[newId].Elevation);

            PlanetTileBatch bad = NewBatch(Tetra);
            bad.UpdateTile(bad.HandleFor(1), init => init.Elevation = float.NaN);
            PlanetTileDraftResult failed = PlanetTileDraft.Apply(bad);
            Assert.False(failed.Success);
            Assert.Null(failed.State);
            Assert.Null(failed.Remap);
            AssertHasCode(failed.Errors, PlanetTileRules.TileValueNotFinite);
            Assert.Equal(Tetra.StateHash(), TileTestStates.Tetra().StateHash());
        }

        // ── 显式邻居 ──

        [Fact]
        public void SetNeighbors_ExplicitOrderIsKept_WhenSetMatchesGeometry()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.SetNeighbors(batch.HandleFor(0), new[] { batch.HandleFor(1), batch.HandleFor(3), batch.HandleFor(2) });
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(new[] { 1, 3, 2 }, NeighborIds(result.State!, 0));
            Assert.Equal(TileTestStates.TetraNeighbors[1], NeighborIds(result.State!, 1));
        }

        [Fact]
        public void SetNeighbors_NullRestoresDerivation()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.SetNeighbors(batch.HandleFor(0), new[] { batch.HandleFor(1), batch.HandleFor(3), batch.HandleFor(2) });
            batch.SetNeighbors(batch.HandleFor(0), null);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(TileTestStates.TetraNeighbors[0], NeighborIds(result.State!, 0));
        }

        [Fact]
        public void SetNeighbors_DisagreeingWithGeometry_IsRejected()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.SetNeighbors(batch.HandleFor(0), new[] { batch.HandleFor(1), batch.HandleFor(2), batch.HandleFor(0) });
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.False(result.Success);
            Assert.Null(result.State);
            Assert.Null(result.Remap);
            AssertHasCode(result.Errors, PlanetTileDraft.ExplicitNeighborsDisagreeWithGeometry);
        }

        [Fact]
        public void SetNeighbors_UnknownHandle_IsRejected()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.SetNeighbors(batch.HandleFor(0), new[] { batch.HandleFor(1), batch.HandleFor(2), TileHandle.Existing(7) });
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.False(result.Success);
            Assert.Null(result.State);
            AssertHasCode(result.Errors, PlanetTileDraft.UnknownTileHandle);
            Assert.Equal(TileTestStates.Tetra().StateHash(), Tetra.StateHash());
        }

        // ── 删除 / remap ──

        [Fact]
        public void RemoveTile_UnknownHandle_AndOtherHandleErrors_ListedTogether()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.RemoveTile(TileHandle.Existing(9));
            batch.UpdateTile(TileHandle.Existing(8), init => init.Elevation = 1f);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.False(result.Success);
            Assert.Null(result.State);
            int handleErrors = result.Errors.Count(e => e.Code == PlanetTileDraft.UnknownTileHandle);
            Assert.Equal(2, handleErrors);
        }

        [Fact]
        public void AddThenRemoveSameHandle_IsExactNoOp()
        {
            PlanetLayerState tetra = Tetra;
            string before = tetra.StateHash();
            PlanetTileBatch batch = NewBatch(tetra);
            TileHandle transient = batch.AddTile(new TileShape(new[]
            {
                new TileVec3(3f, 3f, 3f), new TileVec3(4f, 3f, 3f), new TileVec3(3f, 4f, 3f),
            }));
            batch.RemoveTile(transient);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(tetra.StateHash(), result.State!.StateHash());
            Assert.Equal(tetra.GeometryHash(), result.State.GeometryHash());
            Assert.Equal(4, result.State.CellCount);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(i, result.Remap!.MapOld(i));
            }
            Assert.False(result.Remap!.TryMapAdded(transient, out _));
            Assert.Equal(before, tetra.StateHash());
        }

        [Fact]
        public void RemoveWholeComponent_ReportsSwapDeleteRemap()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            PlanetTileBatch batch = NewBatch(two);
            for (int i = 4; i < 8; i++)
            {
                batch.RemoveTile(batch.HandleFor(i));
            }
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(4, result.State!.CellCount);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(i, result.Remap!.MapOld(i));
            }
            for (int i = 4; i < 8; i++)
            {
                Assert.True(result.Remap!.IsDeleted(i));
                Assert.Equal(-1, result.Remap.MapOld(i));
            }
            Assert.NotEqual(two.GeometryHash(), result.State.GeometryHash());
            Assert.Equal(two.StateHash(), TileTestStates.TwoTetrahedra().StateHash());
        }

        [Fact]
        public void RemoveAllTiles_ProducesEmptyValidState()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            for (int i = 0; i < 4; i++)
            {
                batch.RemoveTile(batch.HandleFor(i));
            }
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(0, result.State!.CellCount);
            Assert.Empty(PlanetTileRules.Validate(result.State));
            Assert.Equal(0, result.Remap!.NewCount);
            for (int i = 0; i < 4; i++)
            {
                Assert.True(result.Remap.IsDeleted(i));
            }
        }

        [Fact]
        public void DeleteThenAdd_NewTilesSitAtTheTail()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            PlanetTileBatch batch = NewBatch(two);
            for (int i = 4; i < 8; i++)
            {
                batch.RemoveTile(batch.HandleFor(i));
            }
            List<TileHandle> added = AddShiftedTetrahedron(batch, 20f);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(8, result.State!.CellCount);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(i, result.Remap!.MapOld(i));
            }
            for (int i = 4; i < 8; i++)
            {
                Assert.True(result.Remap!.IsDeleted(i));
            }
            for (int k = 0; k < added.Count; k++)
            {
                Assert.True(result.Remap!.TryMapAdded(added[k], out int newId));
                Assert.Equal(4 + k, newId);
            }
        }

        [Fact]
        public void AddThenDelete_SwapDeleteMovesNewCellsAndRemapFollowsThem()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            PlanetTileBatch batch = NewBatch(two);
            List<TileHandle> added = AddShiftedTetrahedron(batch, 30f);
            for (int i = 4; i < 8; i++)
            {
                batch.RemoveTile(batch.HandleFor(i));
            }
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            Assert.Equal(8, result.State!.CellCount);
            // 删 4 时末格 = new3(句柄序号 3) 搬进 4；删 5 时末格 = new2 → 5；删 6 时 new1 → 6；删 7 时 new0 → 7
            Assert.True(result.Remap!.TryMapAdded(added[3], out int id3));
            Assert.True(result.Remap!.TryMapAdded(added[2], out int id2));
            Assert.True(result.Remap!.TryMapAdded(added[1], out int id1));
            Assert.True(result.Remap!.TryMapAdded(added[0], out int id0));
            Assert.Equal(4, id3);
            Assert.Equal(5, id2);
            Assert.Equal(6, id1);
            Assert.Equal(7, id0);
            for (int i = 4; i < 8; i++)
            {
                Assert.True(result.Remap!.IsDeleted(i));
            }
            // 逐格数据跟着格走：旧组(槽 0..3) Elevation=10..13；被搬过来的新格(槽 4..7) 默认 0
            Assert.Equal(0f, result.State.Cells[4].Elevation);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(10f + i, result.State.Cells[i].Elevation);
                Assert.Equal(0f, result.State.Cells[4 + i].Elevation);
            }
        }

        [Fact]
        public void Remap_ExhaustiveOverAllSubsets_MatchesReferenceSwapDelete()
        {
            // 边界边合法之后：任意子集删除都应成功（开口不拒）；remap / 逐格身份 / 邻接表与独立参考模型逐一对拍。
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            int successes = 0;
            for (int mask = 0; mask < 256; mask++)
            {
                PlanetTileBatch batch = NewBatch(two);
                List<int> removed = new List<int>();
                for (int i = 0; i < 8; i++)
                {
                    if ((mask & (1 << i)) != 0)
                    {
                        batch.RemoveTile(batch.HandleFor(i));
                        removed.Add(i);
                    }
                }
                // 参考模型（独立写）：标签表 + 原地交换删除
                List<int> labels = Enumerable.Range(0, 8).ToList();
                foreach (int id in removed)
                {
                    int index = labels.IndexOf(id);
                    labels[index] = labels[labels.Count - 1];
                    labels.RemoveAt(labels.Count - 1);
                }
                int[] expected = new int[8];
                Array.Fill(expected, -1);
                for (int k = 0; k < labels.Count; k++)
                {
                    expected[labels[k]] = k;
                }
                // 参考邻接：按 labels 顺序拼剩余格，用测试侧独立共享边算法（边界边不计邻居）
                TileVec3[][] remaining = new TileVec3[labels.Count][];
                for (int k = 0; k < labels.Count; k++)
                {
                    remaining[k] = two.CellVertices(labels[k]);
                }
                int[][] referenceNeighbors = TileTestStates.SharedEdgeNeighbors(remaining);
                PlanetLayerState reference = TileTestStates.BuildState(remaining, referenceNeighbors, two.LayerId, two.DefName);
                Assert.True(PlanetTileRules.IsValid(reference));

                PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
                Assert.True(result.Success, "mask=" + mask + " 错误=" + Describe(result.Errors));
                successes++;
                PlanetLayerState state = result.State!;
                Assert.Equal(labels.Count, state.CellCount);
                Assert.Equal(labels.Count, result.Remap!.NewCount);
                for (int old = 0; old < 8; old++)
                {
                    Assert.Equal(expected[old], result.Remap.MapOld(old));
                }
                for (int k = 0; k < labels.Count; k++)
                {
                    // 身份对拍：构造时 Elevation = 10 + 旧 id
                    Assert.Equal(10f + labels[k], state.Cells[k].Elevation);
                    Assert.Equal(k, state.Cells[k].TileId);
                    // 邻接对拍（顺序 = 边序里跳掉边界边）
                    Assert.Equal(referenceNeighbors[k], NeighborIds(state, k));
                }
            }
            Assert.Equal(256, successes);
        }

        // ── 原子性 / 源状态 / 确定性 / 参数校验 ──

        [Fact]
        public void Batch_IsAtomic_WhenOneOperationIsBad()
        {
            PlanetLayerState tetra = Tetra;
            string before = tetra.StateHash();
            PlanetTileBatch batch = NewBatch(tetra);
            batch.UpdateTile(batch.HandleFor(0), init => init.Elevation = 999f);
            batch.RemoveTile(TileHandle.Existing(9));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.False(result.Success);
            Assert.Null(result.State);
            Assert.Null(result.Remap);
            AssertHasCode(result.Errors, PlanetTileDraft.UnknownTileHandle);
            Assert.Equal(before, tetra.StateHash());
        }

        [Fact]
        public void InvalidSource_IsRejected_WithSourceErrors()
        {
            PlanetLayerState broken = TileTestStates.WithNeighborAt(Tetra, 0, 1);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(NewBatch(broken));
            Assert.False(result.Success);
            Assert.Null(result.State);
            Assert.Null(result.Remap);
            AssertHasCode(result.Errors, PlanetTileRules.NeighborNotSymmetric);
        }

        [Fact]
        public void Apply_IsDeterministic_AndReusable()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.RemoveTile(batch.HandleFor(0));
            TileVec3 x = new TileVec3(0.25f, 0.25f, -0.25f);
            batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P1, TileTestStates.P0, x }));
            PlanetTileDraftResult first = PlanetTileDraft.Apply(batch);
            PlanetTileDraftResult second = PlanetTileDraft.Apply(batch);
            Assert.True(first.Success, Describe(first.Errors));
            Assert.True(second.Success, Describe(second.Errors));
            Assert.Equal(first.State!.StateHash(), second.State!.StateHash());
            Assert.Equal(first.State.GeometryHash(), second.State.GeometryHash());
            Assert.Equal(first.Remap!.OldToNew.ToArray(), second.Remap!.OldToNew.ToArray());
        }

        [Fact]
        public void UnitsPerMeter_ConvertsShapeVerticesWhenAdding()
        {
            const double unitsPerMeter = 1.0 / 50000.0;
            TileVec3 p0m = new TileVec3(0f, 0f, 0f);
            TileVec3 p1m = new TileVec3(1f * 50000f, 0f, 0f);
            TileVec3 p2m = new TileVec3(0f, 1f * 50000f, 0f);
            TileVec3 p3m = new TileVec3(0f, 0f, 1f * 50000f);
            TileVec3 xm = new TileVec3(0.25f * 50000f, 0.25f * 50000f, -0.25f * 50000f);
            PlanetTileBatch batch = NewBatch(Tetra, unitsPerMeter);
            batch.RemoveTile(batch.HandleFor(0));
            batch.AddTile(new TileShape(new[] { p0m, p2m, xm }));
            batch.AddTile(new TileShape(new[] { p2m, p1m, xm }));
            batch.AddTile(new TileShape(new[] { p1m, p0m, xm }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            TileVec3[] added = result.State!.CellVertices(3);
            Assert.Equal(new TileVec3(0f, 0f, 0f), added[0]);
            Assert.Equal(new TileVec3(0f, 1f, 0f), added[1]);
            Assert.Equal(0.25f, added[2].X, 5);
            Assert.Equal(-0.25f, added[2].Z, 5);
            // 删 0 后槽位 0 = 旧 F3；它现在经 (P2,P0) 边邻接新格 A（槽位 3）
            Assert.Equal(new[] { 1, 2, 3 }, NeighborIds(result.State!, 0));
        }

        [Fact]
        public void Batch_RejectsBadArguments()
        {
            Assert.Throws<ArgumentNullException>(() => new PlanetTileBatch(null!, 1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlanetTileBatch(Tetra, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlanetTileBatch(Tetra, -1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlanetTileBatch(Tetra, double.NaN));
            PlanetTileBatch batch = NewBatch(Tetra);
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.HandleFor(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.HandleFor(4));
            Assert.Throws<ArgumentNullException>(() => batch.AddTile(null!));
            Assert.Throws<ArgumentNullException>(() => batch.ReshapeTile(batch.HandleFor(0), null!));
            Assert.Throws<ArgumentNullException>(() => batch.UpdateTile(batch.HandleFor(0), null!));
            Assert.Throws<ArgumentNullException>(() => PlanetTileDraft.Apply(null!));
            Assert.Throws<ArgumentNullException>(() => new TileShape(null!));
        }

        [Fact]
        public void Handles_AreValueEqual_AndDistinctBetweenExistingAndAdded()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            TileHandle existing = TileHandle.Existing(3);
            Assert.Equal(batch.HandleFor(3), existing);
            Assert.True(existing == batch.HandleFor(3));
            Assert.True(existing.IsExisting);
            Assert.False(TileHandle.Existing(0).IsExisting == false);
            TileHandle a = batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, new TileVec3(0.25f, 0.25f, -0.25f) }));
            TileHandle b = batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, new TileVec3(0.25f, 0.25f, -0.25f) }));
            Assert.NotEqual(a, b);
            Assert.False(a.IsExisting);
            Assert.Throws<ArgumentOutOfRangeException>(() => TileHandle.Existing(-1));
        }

        // ── 道路/河流链接按 remap 改写（P4a：删除后链接指向新 id；指向已删格则丢弃）──

        [Fact]
        public void RemoveTile_RemapsRoadAndRiverLinks_AndDropsLinksToDeletedCell()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            // 旧 id 语义的链接：cell0 的 road 指向 1/2/7；cell7(末格) 的 river 指向 0/2/5，road 指向 6；cell4 的 road 指向 7
            two = TileTestStates.WithCell(two, 0, TileTestStates.CopyCell(two.Cells[0],
                roads: new[] { new TileLink(1, 101), new TileLink(2, 102), new TileLink(7, 107) }));
            two = TileTestStates.WithCell(two, 7, TileTestStates.CopyCell(two.Cells[7],
                rivers: new[] { new TileLink(0, 201), new TileLink(2, 202), new TileLink(5, 205) },
                roads: new[] { new TileLink(6, 301) }));
            two = TileTestStates.WithCell(two, 4, TileTestStates.CopyCell(two.Cells[4],
                roads: new[] { new TileLink(7, 401) }));
            string before = two.StateHash();

            PlanetTileBatch batch = NewBatch(two);
            batch.RemoveTile(batch.HandleFor(2)); // 删 2（非末格）⇒ 末格 7 搬到 2
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(7, state.CellCount);
            Assert.Equal(2, result.Remap!.MapOld(7));
            Assert.True(result.Remap.IsDeleted(2));

            // cell0：1 保持 1；(2,102) 指向被删格 → 丢弃；(7,107) → (2,107)
            Assert.Equal(new[] { new TileLink(1, 101), new TileLink(2, 107) }, state.Cells[0].PotentialRoads.ToArray());
            // 槽 2 = 旧 cell7：river (0,201) 留、(2,202) 删、(5,205) 留；road (6,301) 留
            Assert.Equal(17f, state.Cells[2].Elevation); // 10 + 旧 id 7
            Assert.Equal(new[] { new TileLink(0, 201), new TileLink(5, 205) }, state.Cells[2].PotentialRivers.ToArray());
            Assert.Equal(new[] { new TileLink(6, 301) }, state.Cells[2].PotentialRoads.ToArray());
            // cell4 的 road 指向旧 7 → 新 2
            Assert.Equal(new[] { new TileLink(2, 401) }, state.Cells[4].PotentialRoads.ToArray());
            Assert.Empty(PlanetTileRules.Validate(state));
            Assert.Equal(before, two.StateHash()); // 源状态不动

            // 链接改写的可逆性：只做"改属性/加格"时不改 id 的链接原样
            PlanetTileBatch noop = NewBatch(two);
            PlanetTileDraftResult same = PlanetTileDraft.Apply(noop);
            Assert.True(same.Success);
            Assert.Equal(new[] { new TileLink(1, 101), new TileLink(2, 102), new TileLink(7, 107) }, same.State!.Cells[0].PotentialRoads.ToArray());
        }

        [Fact]
        public void AddedTile_InitLinks_UseSourceOldIds_AreRemapped_AndOutOfRangeDropped()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            PlanetTileBatch batch = NewBatch(two);
            batch.RemoveTile(batch.HandleFor(2)); // 旧 7 → 新 2；旧 2 被删
            TileInit init = new TileInit
            {
                BiomeShortHash = 123,
                PotentialRoads = new[] { new TileLink(7, 10), new TileLink(1, 11), new TileLink(2, 12), new TileLink(99, 13) },
                PotentialRivers = new[] { new TileLink(0, 20) },
            };
            TileHandle added = batch.AddTile(new TileShape(new[]
            {
                new TileVec3(20f, 20f, 20f), new TileVec3(21f, 20f, 20f), new TileVec3(20f, 21f, 20f),
            }), init);
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, Describe(result.Errors));
            PlanetLayerState state = result.State!;
            Assert.True(result.Remap!.TryMapAdded(added, out int newId));
            Assert.Equal(7, newId); // 8 - 1 删 + 1 加 = 8 格，新格在尾部 id 7
            TileCellState cell = state.Cells[newId];
            Assert.Equal(123, cell.BiomeShortHash);
            // 旧 7→2（保留）、旧 1→1（保留）、旧 2（已删）丢弃、旧 99（越界）丢弃
            Assert.Equal(new[] { new TileLink(2, 10), new TileLink(1, 11) }, cell.PotentialRoads.ToArray());
            Assert.Equal(new[] { new TileLink(0, 20) }, cell.PotentialRivers.ToArray());
            Assert.Empty(PlanetTileRules.Validate(state));
        }

        /// <summary>给 batch 追加一组平移到 x=shift 的四面体（4 个三角面），返回 4 个新句柄。</summary>
        private static List<TileHandle> AddShiftedTetrahedron(PlanetTileBatch batch, float shift)
        {
            TileVec3[][] faces = TileTestStates.TetraFaces();
            List<TileHandle> handles = new List<TileHandle>();
            foreach (TileVec3[] face in faces)
            {
                TileVec3[] shifted = new TileVec3[face.Length];
                for (int k = 0; k < face.Length; k++)
                {
                    shifted[k] = new TileVec3(face[k].X + shift, face[k].Y, face[k].Z);
                }
                handles.Add(batch.AddTile(new TileShape(shifted)));
            }
            return handles;
        }
    }
}
