using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 层状态指纹（PlanetLayerHash）：稳定/逐字段敏感/-0 与 +0 同值/顺序敏感。
    /// NaN、±Inf 由 PlanetTileRules 先拒（见 PlanetTileRulesTests），哈希只保证确定性编码。
    /// </summary>
    public class PlanetLayerHashTests
    {
        private static readonly PlanetLayerState Base = TileTestStates.Tetra();

        [Fact]
        public void Hashes_AreStable_16LowerHex_AndDomainSeparated()
        {
            string geometry = Base.GeometryHash();
            string state = Base.StateHash();
            Assert.Matches("^[0-9a-f]{16}$", geometry);
            Assert.Matches("^[0-9a-f]{16}$", state);
            Assert.NotEqual(geometry, state);
            // 同内容、不同对象 → 同指纹
            PlanetLayerState again = TileTestStates.Tetra();
            Assert.NotSame(Base, again);
            Assert.Equal(geometry, again.GeometryHash());
            Assert.Equal(state, again.StateHash());
            // 反复算稳定
            Assert.Equal(geometry, Base.GeometryHash());
            Assert.Equal(state, Base.StateHash());
        }

        public static IEnumerable<object[]> GeometryAffectingVariants()
        {
            PlanetLayerState s = Base;
            // 顶点坐标（第 0 个点）
            yield return new object[] { "vertex", TileTestStates.WithVertex(s, 0, new TileVec3(0f, 0f, 0.5f)) };
            // 顶点偏移
            yield return new object[] { "vertexOffsets", TileTestStates.Copy(s, vertexOffsets: new[] { 0, 3, 6, 10 }) };
            // 邻居偏移
            yield return new object[] { "neighborOffsets", TileTestStates.Copy(s, neighborOffsets: new[] { 0, 3, 6, 10 }) };
            // 邻居值（把格 0 的第一个邻居改成格 2）
            yield return new object[] { "neighbors", TileTestStates.WithNeighborAt(s, 0, 2) };
            // 邻居值的顺序（同集合换序：交换格 0 的两个邻居）
            yield return new object[] { "neighborOrder", SwapFirstTwoNeighbors(s) };
            // averageTileSize
            yield return new object[] { "averageTileSize", TileTestStates.Copy(s, averageTileSize: 3.5f) };
        }

        [Theory]
        [MemberData(nameof(GeometryAffectingVariants))]
        public void GeometryHash_ChangesForEveryGeometryField(string name, PlanetLayerState variant)
        {
            Assert.NotEqual(Base.GeometryHash(), variant.GeometryHash());
            Assert.NotEqual(Base.StateHash(), variant.StateHash());
            Assert.True(name.Length > 0);
        }

        public static IEnumerable<object[]> IdentityAffectingVariants()
        {
            PlanetLayerState s = Base;
            yield return new object[] { "layerId", TileTestStates.Copy(s, layerId: 8) };
            yield return new object[] { "defName", TileTestStates.Copy(s, defName: "OtherSurface") };
            yield return new object[] { "radius", TileTestStates.Copy(s, radius: 101f) };
            yield return new object[] { "origin", TileTestStates.Copy(s, origin: new TileVec3(0.5f, 0.25f, -0.5f)) };
            yield return new object[] { "viewCenter", TileTestStates.Copy(s, viewCenter: new TileVec3(0f, 0.5f, -0.4f)) };
            yield return new object[] { "viewAngle", TileTestStates.Copy(s, viewAngle: 90f) };
        }

        [Theory]
        [MemberData(nameof(IdentityAffectingVariants))]
        public void StateHash_ChangesForIdentityFields_GeometryHashDoesNot(string name, PlanetLayerState variant)
        {
            Assert.NotEqual(Base.StateHash(), variant.StateHash());
            Assert.Equal(Base.GeometryHash(), variant.GeometryHash());
            Assert.True(name.Length > 0);
        }

        public static IEnumerable<object[]> CellAffectingVariants()
        {
            PlanetLayerState s = Base;
            TileCellState c = s.Cells[0];
            yield return new object[] { "tileId", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, tileId: 1)) };
            yield return new object[] { "layerId", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, layerId: 9)) };
            yield return new object[] { "biome", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, biome: 999)) };
            yield return new object[] { "elevation", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, elevation: 11.5f)) };
            yield return new object[] { "hilliness", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, hilliness: 4)) };
            yield return new object[] { "temperature", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, temperature: 21.5f)) };
            yield return new object[] { "rainfall", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, rainfall: 101.5f)) };
            yield return new object[] { "swampiness", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, swampiness: 0.9f)) };
            yield return new object[] { "pollution", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, pollution: 0.5f)) };
            yield return new object[] { "feature", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, feature: 42)) };
            yield return new object[] { "mutators", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, mutators: new[] { 3, 5 })) };
            yield return new object[] { "riverDist", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, riverDist: 7)) };
            yield return new object[] { "roads", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(1, 10) })) };
            yield return new object[] { "rivers", TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, rivers: new[] { new TileLink(1, 10) })) };
        }

        [Theory]
        [MemberData(nameof(CellAffectingVariants))]
        public void StateHash_ChangesForEveryCellField_GeometryHashDoesNot(string name, PlanetLayerState variant)
        {
            Assert.NotEqual(Base.StateHash(), variant.StateHash());
            Assert.Equal(Base.GeometryHash(), variant.GeometryHash());
            Assert.True(name.Length > 0);
        }

        [Fact]
        public void StateHash_IsSensitiveToLinkDef_AndMutatorOrder()
        {
            PlanetLayerState s = Base;
            TileCellState c = s.Cells[0];
            PlanetLayerState roadDefA = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(1, 10) }));
            PlanetLayerState roadDefB = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(1, 11) }));
            Assert.NotEqual(roadDefA.StateHash(), roadDefB.StateHash());

            PlanetLayerState riverDefA = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, rivers: new[] { new TileLink(2, 10) }));
            PlanetLayerState riverDefB = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, rivers: new[] { new TileLink(2, 11) }));
            Assert.NotEqual(riverDefA.StateHash(), riverDefB.StateHash());

            PlanetLayerState mutA = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, mutators: new[] { 3, 5 }));
            PlanetLayerState mutB = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, mutators: new[] { 5, 3 }));
            Assert.NotEqual(mutA.StateHash(), mutB.StateHash());

            PlanetLayerState roadsA = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(1, 10), new TileLink(2, 20) }));
            PlanetLayerState roadsB = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(2, 20), new TileLink(1, 10) }));
            Assert.NotEqual(roadsA.StateHash(), roadsB.StateHash());
        }

        [Fact]
        public void NegativeZero_EqualsPositiveZero_InEveryFloatChannel()
        {
            PlanetLayerState s = Base;
            // 顶点：P0 在格 0 的那一份写成 -0
            PlanetLayerState vertexPlus = TileTestStates.WithVertex(s, 0, new TileVec3(0f, 0f, 0f));
            PlanetLayerState vertexMinus = TileTestStates.WithVertex(s, 0, new TileVec3(-0f, -0f, -0f));
            Assert.Equal(vertexPlus.GeometryHash(), vertexMinus.GeometryHash());
            Assert.Equal(vertexPlus.StateHash(), vertexMinus.StateHash());

            // 逐格 float：elevation / temperature / pollution ...
            TileCellState c = s.Cells[0];
            PlanetLayerState cellPlus = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, elevation: 0f, temperature: 0f, rainfall: 0f, swampiness: 0f, pollution: 0f));
            PlanetLayerState cellMinus = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(c, elevation: -0f, temperature: -0f, rainfall: -0f, swampiness: -0f, pollution: -0f));
            Assert.Equal(cellPlus.StateHash(), cellMinus.StateHash());

            // 身份 float + averageTileSize + origin/viewCenter
            PlanetLayerState avgPlus = TileTestStates.Copy(s, averageTileSize: 0f, radius: 0f, viewAngle: 0f, origin: new TileVec3(0f, 0f, 0f), viewCenter: new TileVec3(0f, 0f, 0f));
            PlanetLayerState avgMinus = TileTestStates.Copy(s, averageTileSize: -0f, radius: -0f, viewAngle: -0f, origin: new TileVec3(-0f, -0f, -0f), viewCenter: new TileVec3(-0f, -0f, -0f));
            Assert.Equal(avgPlus.GeometryHash(), avgMinus.GeometryHash());
            Assert.Equal(avgPlus.StateHash(), avgMinus.StateHash());
        }

        [Fact]
        public void GeometryHash_IsSensitiveToVertexCount_AndNeighborCount()
        {
            PlanetLayerState s = Base;
            TileVec3[] fewerVertices = new TileVec3[s.Vertices.Count - 1];
            Array.Copy(s.Vertices.ToArray(), fewerVertices, fewerVertices.Length);
            PlanetLayerState shorter = TileTestStates.Copy(s, vertices: fewerVertices);
            Assert.NotEqual(s.GeometryHash(), shorter.GeometryHash());

            PlanetTileRef[] fewerNeighbors = new PlanetTileRef[s.Neighbors.Count - 1];
            Array.Copy(s.Neighbors.ToArray(), fewerNeighbors, fewerNeighbors.Length);
            PlanetLayerState fewer = TileTestStates.Copy(s, neighbors: fewerNeighbors);
            Assert.NotEqual(s.GeometryHash(), fewer.GeometryHash());
        }

        private static PlanetLayerState SwapFirstTwoNeighbors(PlanetLayerState s)
        {
            PlanetTileRef[] neighbors = s.Neighbors.ToArray();
            (neighbors[0], neighbors[1]) = (neighbors[1], neighbors[0]);
            return TileTestStates.Copy(s, neighbors: neighbors);
        }
    }
}
