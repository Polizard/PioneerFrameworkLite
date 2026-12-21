using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 平均格大小（PlanetTileGeometry）与草稿重算：公式与测试侧独立镜像逐位一致；几何变化后草稿会重算；
    /// 只改属性 / 同态时不变；空层为 1f。
    /// </summary>
    public class PlanetTileGeometryTests
    {
        private static float MirrorOfState(PlanetLayerState state)
        {
            TileVec3[][] cells = new TileVec3[state.CellCount][];
            int[][] neighbors = new int[state.CellCount][];
            for (int i = 0; i < state.CellCount; i++)
            {
                cells[i] = state.CellVertices(i);
                neighbors[i] = state.CellNeighbors(i).Select(n => n.TileId).ToArray();
            }
            return TileTestStates.AverageTileSizeMirror(cells, neighbors);
        }

        [Fact]
        public void AverageTileSize_MatchesIndependentMirror()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            Assert.Equal(TileTestStates.AverageTileSizeMirror(TileTestStates.TetraFaces(), TileTestStates.TetraNeighbors), tetra.AverageTileSize);
            Assert.Equal(tetra.AverageTileSize, PlanetTileGeometry.AverageTileSize(tetra));

            PlanetLayerState prism = TileTestStates.Prism();
            Assert.Equal(TileTestStates.AverageTileSizeMirror(TileTestStates.PrismFaces(), TileTestStates.SharedEdgeNeighbors(TileTestStates.PrismFaces())), prism.AverageTileSize);
            Assert.Equal(prism.AverageTileSize, PlanetTileGeometry.AverageTileSize(prism));
            Assert.True(prism.AverageTileSize > 0f);
        }

        [Fact]
        public void EmptyLayer_IsOne()
        {
            PlanetLayerState empty = TileTestStates.BuildState(Array.Empty<TileVec3[]>(), Array.Empty<int[]>());
            Assert.Equal(0, empty.CellCount);
            Assert.Equal(1f, empty.AverageTileSize);
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(empty));
            // 只有 1 个孤立格（没有任何邻居对）→ 同为 1f（确定约定，见 PlanetTileGeometry 注释）
            PlanetLayerState isolated = TileTestStates.BuildState(new[] { new[] { TileTestStates.P0, TileTestStates.P1, TileTestStates.P2 } }, new[] { Array.Empty<int>() });
            Assert.Equal(1f, isolated.AverageTileSize);
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(isolated));
        }

        [Fact]
        public void Draft_KeepsAverage_WhenGeometryUnchanged()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            PlanetTileDraftResult noop = PlanetTileDraft.Apply(new PlanetTileBatch(tetra, 1.0));
            Assert.True(noop.Success);
            Assert.Equal(tetra.AverageTileSize, noop.State!.AverageTileSize);

            PlanetTileBatch update = new PlanetTileBatch(tetra, 1.0);
            update.UpdateTile(update.HandleFor(1), init => init.Elevation = 55f);
            PlanetTileDraftResult updated = PlanetTileDraft.Apply(update);
            Assert.True(updated.Success);
            Assert.Equal(tetra.AverageTileSize, updated.State!.AverageTileSize);
            Assert.Equal(tetra.GeometryHash(), updated.State.GeometryHash());
        }

        [Fact]
        public void Draft_RecomputesAverage_WhenGeometryChanges()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            TileVec3 x = new TileVec3(0.25f, 0.25f, -0.25f);
            PlanetTileBatch batch = new PlanetTileBatch(tetra, 1.0);
            batch.RemoveTile(batch.HandleFor(0));
            batch.AddTile(new TileShape(new[] { TileTestStates.P0, TileTestStates.P2, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P2, TileTestStates.P1, x }));
            batch.AddTile(new TileShape(new[] { TileTestStates.P1, TileTestStates.P0, x }));
            PlanetTileDraftResult result = PlanetTileDraft.Apply(batch);
            Assert.True(result.Success, string.Join(" | ", result.Errors));
            PlanetLayerState state = result.State!;
            Assert.Equal(MirrorOfState(state), state.AverageTileSize);
            Assert.NotEqual(tetra.AverageTileSize, state.AverageTileSize);
            Assert.Equal(state.AverageTileSize, PlanetTileGeometry.AverageTileSize(state));
        }

        [Fact]
        public void AverageTileSize_ThrowsOnOutOfRangeNeighbor()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            PlanetTileRef[] neighbors = tetra.Neighbors.ToArray();
            neighbors[0] = new PlanetTileRef(99, tetra.LayerId);
            Assert.Throws<InvalidOperationException>(() => PlanetTileGeometry.AverageTileSize(tetra.Vertices, tetra.VertexOffsets, tetra.NeighborOffsets, neighbors));
            Assert.Throws<ArgumentNullException>(() => PlanetTileGeometry.AverageTileSize(null!));
        }
    }
}
