using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 校验器（PlanetTileRules）：异形多边形合法；对称/越界/自邻/重复/邻居数≠边数/退化/非有限等正反用例；
    /// 多错一次列全。
    /// </summary>
    public class PlanetTileRulesTests
    {
        private static readonly PlanetLayerState Base = TileTestStates.Tetra();

        private static void AssertHasCode(IReadOnlyList<PlanetTileError> errors, string code)
        {
            foreach (PlanetTileError error in errors)
            {
                if (error.Code == code)
                {
                    return;
                }
            }
            throw new Xunit.Sdk.XunitException("缺少错误码 " + code + "；实际：" + string.Join(" | ", errors));
        }

        [Fact]
        public void Tetrahedron_Prism_IregularPolygons_AreValid()
        {
            Assert.Empty(PlanetTileRules.Validate(TileTestStates.Tetra()));
            Assert.Empty(PlanetTileRules.Validate(TileTestStates.Prism()));
            Assert.Empty(PlanetTileRules.Validate(TileTestStates.TwoTetrahedra()));
            Assert.True(PlanetTileRules.IsValid(TileTestStates.Tetra()));
            // 六棱柱确实是异形：有 6 边形也有 4 边形
            PlanetLayerState prism = TileTestStates.Prism();
            Assert.Equal(8, prism.CellCount);
            Assert.Equal(6, prism.CellVertices(0).Length);
            Assert.Equal(6, prism.CellNeighbors(0).Length);
            Assert.Equal(4, prism.CellVertices(2).Length);
            Assert.Equal(4, prism.CellNeighbors(2).Length);
        }

        [Fact]
        public void Null_State_Reports_StateNull()
        {
            AssertHasCode(PlanetTileRules.Validate(null), PlanetTileRules.StateNull);
        }

        // ── 邻居：自邻 / 越界 / 层不一致 / 重复 / 不对称 / 数量 ──

        [Fact]
        public void NeighborSelf_IsRejected()
        {
            PlanetLayerState s = TileTestStates.WithNeighborAt(Base, 0, 0);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborSelf);
        }

        [Fact]
        public void NeighborOutOfRange_IsRejected()
        {
            PlanetLayerState s = TileTestStates.WithNeighborAt(Base, 0, 99);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborOutOfRange);

            PlanetLayerState negative = TileTestStates.WithNeighborAt(Base, 0, -1);
            AssertHasCode(PlanetTileRules.Validate(negative), PlanetTileRules.NeighborOutOfRange);
        }

        [Fact]
        public void NeighborLayerMismatch_IsRejected()
        {
            PlanetTileRef[] neighbors = Base.Neighbors.ToArray();
            neighbors[0] = new PlanetTileRef(3, 8);
            PlanetLayerState s = TileTestStates.Copy(Base, neighbors: neighbors);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborLayerMismatch);
        }

        [Fact]
        public void NeighborDuplicate_IsRejected()
        {
            PlanetLayerState s = TileTestStates.WithNeighborAt(Base, 0, 2);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborDuplicate);
        }

        [Fact]
        public void NeighborAsymmetry_IsRejected()
        {
            PlanetLayerState s = TileTestStates.WithNeighborAt(Base, 0, 1);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborNotSymmetric);
        }

        [Fact]
        public void NeighborCountExceedingEdgeCount_IsRejected()
        {
            List<PlanetTileRef> neighbors = new List<PlanetTileRef>(Base.Neighbors);
            neighbors.Insert(3, new PlanetTileRef(1, 7)); // 格 0 变成 4 个邻居（3 个顶点）
            PlanetLayerState s = TileTestStates.Copy(Base, neighborOffsets: new[] { 0, 4, 7, 10 }, neighbors: neighbors);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborCountExceedsEdgeCount);
        }

        [Fact]
        public void OpenBoundary_IsAllowed_NeighborCountMayBeLessThanEdgeCount()
        {
            // 开口补丁：两块三角共享一条边（P0-P1）；其余边是边界边（没有邻格）
            TileVec3[][] cells =
            {
                new[] { TileTestStates.P0, TileTestStates.P1, TileTestStates.P2 },
                new[] { TileTestStates.P1, TileTestStates.P0, TileTestStates.P3 },
            };
            int[][] neighbors = { new[] { 1 }, new[] { 0 } };
            PlanetLayerState patch = TileTestStates.BuildState(cells, neighbors);
            Assert.Empty(PlanetTileRules.Validate(patch));
            Assert.Equal(1, patch.CellNeighbors(0).Length); // 3 个顶点，只有 1 个邻居（另两条边开口）
            Assert.Equal(3, patch.CellVertices(0).Length);

            // 原版地球层就是这种形态：整层 1132 个球冠边缘格邻居数 3~5 < 顶点数 6（实测见 §18）
            // 孤立单格（0 邻居）也是合法态：平均格大小在"没有任何邻居对"时取 1f（与空层同值；原版 0/0=NaN 不能存档）
            PlanetLayerState isolated = TileTestStates.BuildState(new[] { cells[0] }, new[] { Array.Empty<int>() });
            Assert.Equal(1f, isolated.AverageTileSize);
            Assert.Empty(PlanetTileRules.Validate(isolated));
        }

        [Fact]
        public void NeighborNotSharingEdge_IsRejected()
        {
            PlanetLayerState two = TileTestStates.TwoTetrahedra();
            PlanetLayerState s = TileTestStates.WithNeighborAt(two, 0, 4); // 格 0 把另一组四面体的格 4 列为邻居
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborNotSharingEdge);
        }

        [Fact]
        public void NeighborMissingAcrossSharedEdge_IsRejected()
        {
            PlanetLayerState s = TileTestStates.WithNeighborAt(Base, 0, 2); // 格 0 丢了与格 3 的邻居关系（但几何边还在）
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.NeighborMissingAcrossSharedEdge);
        }

        [Fact]
        public void EdgeSharedByMoreThanTwoCells_IsRejected()
        {
            TileVec3[] a = { TileTestStates.P0, TileTestStates.P1, TileTestStates.P2 };
            TileVec3[] b = { TileTestStates.P1, TileTestStates.P0, TileTestStates.P3 };
            TileVec3[] c = { TileTestStates.P0, TileTestStates.P1, new TileVec3(0f, 0f, 2f) };
            int[][] neighbors = { new[] { 1 }, new[] { 0 }, new[] { 0 } };
            PlanetLayerState s = TileTestStates.BuildState(new[] { a, b, c }, neighbors);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.EdgeSharedByMoreThanTwoCells);
        }

        // ── 顶点 / 扇形 ──

        [Fact]
        public void TileWithLessThanThreeVertices_IsRejected()
        {
            PlanetLayerState s = TileTestStates.Copy(Base, vertexOffsets: new[] { 0, 2, 6, 9 });
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.TileVerticesTooFew);
        }

        [Fact]
        public void NonFiniteVertex_IsRejected()
        {
            PlanetLayerState nan = TileTestStates.WithVertex(Base, 1, new TileVec3(float.NaN, 0f, 0f));
            AssertHasCode(PlanetTileRules.Validate(nan), PlanetTileRules.TileVertexNotFinite);

            PlanetLayerState inf = TileTestStates.WithVertex(Base, 1, new TileVec3(float.PositiveInfinity, 0f, 0f));
            AssertHasCode(PlanetTileRules.Validate(inf), PlanetTileRules.TileVertexNotFinite);
        }

        [Fact]
        public void NonFiniteCellFloat_IsRejected()
        {
            PlanetLayerState nan = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(Base.Cells[0], elevation: float.NaN));
            AssertHasCode(PlanetTileRules.Validate(nan), PlanetTileRules.TileValueNotFinite);

            PlanetLayerState inf = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(Base.Cells[0], temperature: float.PositiveInfinity));
            AssertHasCode(PlanetTileRules.Validate(inf), PlanetTileRules.TileValueNotFinite);

            PlanetLayerState swamp = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(Base.Cells[0], swampiness: float.NegativeInfinity));
            AssertHasCode(PlanetTileRules.Validate(swamp), PlanetTileRules.TileValueNotFinite);
        }

        [Fact]
        public void CollinearFan_IsRejected()
        {
            TileVec3[][] faces = TileTestStates.TetraFaces();
            faces[0] = new[] { new TileVec3(0f, 0f, 0f), new TileVec3(0.5f, 0f, 0f), new TileVec3(1f, 0f, 0f) };
            PlanetLayerState s = TileTestStates.BuildState(faces, TileTestStates.TetraNeighbors);
            AssertHasCode(PlanetTileRules.Validate(s), PlanetTileRules.TileFanDegenerate);
        }

        // ── offsets / 格身份 ──

        [Fact]
        public void OffsetsCountMismatch_And_Invalid_AreRejected()
        {
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, vertexOffsets: new[] { 0, 3, 6 })),
                PlanetTileRules.VertexOffsetsCountMismatch);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, vertexOffsets: new[] { 1, 3, 6, 9 })),
                PlanetTileRules.VertexOffsetsInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, vertexOffsets: new[] { 0, 3, 6, 99 })),
                PlanetTileRules.VertexOffsetsInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, vertexOffsets: new[] { 0, 6, 3, 9 })),
                PlanetTileRules.VertexOffsetsInvalid);

            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, neighborOffsets: new[] { 0, 3, 6, 9, 12 })),
                PlanetTileRules.NeighborOffsetsCountMismatch);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, neighborOffsets: new[] { 0, 3, 6, 99 })),
                PlanetTileRules.NeighborOffsetsInvalid);
        }

        [Fact]
        public void CellTileIdOutOfOrder_And_LayerMismatch_AreRejected()
        {
            PlanetLayerState outOfOrder = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(Base.Cells[0], tileId: 2));
            AssertHasCode(PlanetTileRules.Validate(outOfOrder), PlanetTileRules.CellIdOutOfOrder);

            PlanetLayerState wrongLayer = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(Base.Cells[0], layerId: 9));
            AssertHasCode(PlanetTileRules.Validate(wrongLayer), PlanetTileRules.CellLayerMismatch);
        }

        [Fact]
        public void IdentityFields_AreValidated()
        {
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, layerId: -1)), PlanetTileRules.LayerIdInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, defName: "")), PlanetTileRules.LayerDefNameMissing);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, radius: 0f)), PlanetTileRules.LayerRadiusInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, radius: float.NaN)), PlanetTileRules.LayerRadiusInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, viewAngle: float.NaN)), PlanetTileRules.LayerViewAngleNotFinite);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, origin: new TileVec3(float.NaN, 0f, 0f))), PlanetTileRules.LayerPointNotFinite);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, viewCenter: new TileVec3(0f, float.PositiveInfinity, 0f))), PlanetTileRules.LayerPointNotFinite);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, averageTileSize: -1f)), PlanetTileRules.AverageTileSizeInvalid);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.Copy(Base, averageTileSize: float.NaN)), PlanetTileRules.AverageTileSizeInvalid);
        }

        [Fact]
        public void ShortHashes_FeatureId_Hilliness_Links_AreValidated()
        {
            TileCellState c = Base.Cells[0];
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, biome: 70000))), PlanetTileRules.ShortHashOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, mutators: new[] { -1 }))), PlanetTileRules.ShortHashOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, feature: -2))), PlanetTileRules.FeatureUniqueIdOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, hilliness: 300))), PlanetTileRules.HillinessOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(99, 1) }))), PlanetTileRules.RoadNeighborOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, rivers: new[] { new TileLink(-1, 1) }))), PlanetTileRules.RiverNeighborOutOfRange);
            AssertHasCode(PlanetTileRules.Validate(TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c, roads: new[] { new TileLink(1, 70000) }))), PlanetTileRules.ShortHashOutOfRange);
        }

        [Fact]
        public void Links_ValidReferences_AreAccepted()
        {
            TileCellState c = Base.Cells[0];
            PlanetLayerState s = TileTestStates.WithCell(Base, 0, TileTestStates.CopyCell(c,
                mutators: new[] { 1, 2, 65535 },
                feature: 42,
                roads: new[] { new TileLink(1, 10), new TileLink(2, 65535) },
                rivers: new[] { new TileLink(3, 0) }));
            Assert.Empty(PlanetTileRules.Validate(s));
        }

        [Fact]
        public void Validate_ListsAllErrorsAtOnce()
        {
            PlanetLayerState s = Base;
            s = TileTestStates.WithCell(s, 0, TileTestStates.CopyCell(s.Cells[0], tileId: 2));
            s = TileTestStates.WithCell(s, 1, TileTestStates.CopyCell(s.Cells[1], elevation: float.NaN));
            s = TileTestStates.WithCell(s, 2, TileTestStates.CopyCell(s.Cells[2], layerId: 9, biome: 70000));
            s = TileTestStates.WithNeighborAt(s, 9, 3);
            IReadOnlyList<PlanetTileError> errors = PlanetTileRules.Validate(s);
            AssertHasCode(errors, PlanetTileRules.CellIdOutOfOrder);
            AssertHasCode(errors, PlanetTileRules.TileValueNotFinite);
            AssertHasCode(errors, PlanetTileRules.CellLayerMismatch);
            AssertHasCode(errors, PlanetTileRules.ShortHashOutOfRange);
            AssertHasCode(errors, PlanetTileRules.NeighborSelf);
            Assert.True(errors.Count >= 5, "应一次列全 ≥5 条，实际 " + errors.Count);
        }

        // ── TileShape / 点 key ──

        [Fact]
        public void PointKey_IsBitExact_AndNormalizesNegativeZero()
        {
            Assert.Equal(TilePointKey.Of(new TileVec3(1.5f, -2.25f, 0f)), TilePointKey.Of(new TileVec3(1.5f, -2.25f, -0f)));
            Assert.NotEqual(TilePointKey.Of(new TileVec3(1.5f, -2.25f, 0f)), TilePointKey.Of(new TileVec3(1.5f, -2.25f, 1e-45f)));
            Assert.True(TilePointKey.Of(new TileVec3(0f, 0f, 0f)).CompareTo(TilePointKey.Of(new TileVec3(1f, 0f, 0f))) != 0);
        }

        [Fact]
        public void TileShape_ConvertsMetersToWorldUnits_AndRejectsBadFactor()
        {
            TileShape shape = new TileShape(new[]
            {
                new TileVec3(0f, 0f, 0f), new TileVec3(1000f, 0f, 0f), new TileVec3(0f, 2000f, 3000f),
            });
            TileVec3[] world = shape.ToWorldVertices(0.00002);
            Assert.Equal(0.02f, world[1].X, 6);
            Assert.Equal(0.04f, world[2].Y, 6);
            Assert.Equal(0.06f, world[2].Z, 6);
            Assert.Equal(3, shape.VertexCount);

            Assert.Throws<ArgumentOutOfRangeException>(() => shape.ToWorldVertices(0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => shape.ToWorldVertices(-1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => shape.ToWorldVertices(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => shape.ToWorldVertices(double.PositiveInfinity));
        }
    }
}
