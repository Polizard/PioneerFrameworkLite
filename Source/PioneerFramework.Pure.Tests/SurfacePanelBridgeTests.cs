using System;
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class SurfacePanelBridgeTests
    {
        private static void Near(double expected, double actual, double eps = 1e-6)
        {
            Assert.True(Math.Abs(expected - actual) <= eps,
                $"期望 {expected}，实际 {actual}（差 {Math.Abs(expected - actual)}）");
        }

        private static List<SurfacePanelSpec> Panels()
        {
            return new List<SurfacePanelSpec>
            {
                // 一个朝 +Z 的面板
                new SurfacePanelSpec { Group = 7, Center = new DVector3(0, 0, 100), Normal = new DVector3(0, 0, 1), Tangent = new DVector3(1, 0, 0) },
                // 一个倾斜面板，检验基向量是否被正交化
                new SurfacePanelSpec { Group = 8, Center = new DVector3(50, 0, 100), Normal = new DVector3(1, 0, 1), Tangent = new DVector3(0, 1, 0) }
            };
        }

        private static List<SurfacePanelCellSpec> Cells()
        {
            return new List<SurfacePanelCellSpec>
            {
                new SurfacePanelCellSpec { Group = 7, X = 0, Y = 0, AngleDeg = 0 },
                new SurfacePanelCellSpec { Group = 7, X = 1, Y = 0, AngleDeg = 0 },
                new SurfacePanelCellSpec { Group = 7, X = 0, Y = 1, AngleDeg = 90 },
                new SurfacePanelCellSpec { Group = 8, X = 0, Y = 0, AngleDeg = 30 }
            };
        }

        /// <summary>每个面板一个组，格子数量与输入一致。</summary>
        [Fact]
        public void BuildsOneGroupPerPanelWithAllCells()
        {
            Assert.True(SurfacePanelBridge.TryBuild(Panels(), Cells(), 1.0,
                out GridTopology? topology, out ExplicitFrameSource? frames, out Dictionary<int,int>? map, out string? error), error);

            Assert.NotNull(topology);
            Assert.Equal(2, topology!.Groups.Count);
            Assert.Equal(4, topology.Cells.Count);
            Assert.Equal(3, topology.Group(map![7])!.Cells.Count);
            Assert.Single(topology.Group(map[8])!.Cells);
            Assert.NotNull(frames);
        }

        /// <summary>格子必须落在所属面板的平面上（法向偏移为 0）。</summary>
        [Fact]
        public void CellsLieOnTheirPanelPlane()
        {
            List<SurfacePanelSpec> panels = Panels();
            Assert.True(SurfacePanelBridge.TryBuild(panels, Cells(), 1.0,
                out _, out ExplicitFrameSource? frames, out _, out string? error), error);

            // 取面板 7 中心与法线，检查它所有格子的位置
            SurfacePanelSpec panel = panels[0];
            var cells = new List<SurfacePanelCellSpec>
            {
                new SurfacePanelCellSpec { Group = 7, X = 0, Y = 0 },
                new SurfacePanelCellSpec { Group = 7, X = 2, Y = 1 }
            };
            Assert.True(SurfacePanelBridge.TryBuild(panels, cells, 1.0,
                out _, out ExplicitFrameSource? src, out _, out string? error2), error2);

            foreach (GridCell cell in new[] { new GridCell { X = 0, Y = 0 }, new GridCell { X = 1, Y = 0 } })
            {
                Assert.True(src!.TryGetLocalFrame(cell, out DVector3 pos, out _, out _));
                double offset = (pos.x - panel.Center.x) * panel.Normal.x
                                + (pos.y - panel.Center.y) * panel.Normal.y
                                + (pos.z - panel.Center.z) * panel.Normal.z;
                Near(0.0, offset);
            }
        }

        /// <summary>格子旋转必须把局部 +Z 映射到面板法线（否则渲染会歪）。</summary>
        [Fact]
        public void CellRotationMapsUpToPanelNormal()
        {
            Assert.True(SurfacePanelBridge.TryBuild(Panels(), Cells(), 1.0,
                out _, out ExplicitFrameSource? frames, out _, out string? error), error);

            Assert.True(frames!.TryGetLocalFrame(new GridCell { X = 0, Y = 0 }, out _, out RotationData rot, out _));
            DVector3 up = rot.Rotate(new DVector3(0, 0, 1));
            Near(0.0, up.x);
            Near(0.0, up.y);
            Near(1.0, up.z);
        }

        /// <summary>格子指向不存在的面板：稳定错误码。</summary>
        [Fact]
        public void UnknownGroupIsRejected()
        {
            var cells = new List<SurfacePanelCellSpec> { new SurfacePanelCellSpec { Group = 99 } };
            Assert.False(SurfacePanelBridge.TryBuild(Panels(), cells, 1.0,
                out _, out _, out _, out string? error));
            Assert.Equal("UnknownGroup:99", error);
        }

        /// <summary>空面板表 / 空格子表 / 非法格边都要拒绝。</summary>
        [Fact]
        public void EmptyOrInvalidInputsAreRejected()
        {
            Assert.False(SurfacePanelBridge.TryBuild(new List<SurfacePanelSpec>(), Cells(), 1.0,
                out _, out _, out _, out string? e1));
            Assert.Equal("NoPanels", e1);

            Assert.False(SurfacePanelBridge.TryBuild(Panels(), new List<SurfacePanelCellSpec>(), 1.0,
                out _, out _, out _, out string? e2));
            Assert.Equal("NoCells", e2);

            Assert.False(SurfacePanelBridge.TryBuild(Panels(), Cells(), 0,
                out _, out _, out _, out string? e3));
            Assert.Equal("InvalidCellSize", e3);
        }

        /// <summary>同输入产出逐位相同（确定性，便于对拍）。</summary>
        [Fact]
        public void BuildIsDeterministic()
        {
            Assert.True(SurfacePanelBridge.TryBuild(Panels(), Cells(), 1.0,
                out GridTopology? a, out ExplicitFrameSource? fa, out _, out _));
            Assert.True(SurfacePanelBridge.TryBuild(Panels(), Cells(), 1.0,
                out GridTopology? b, out ExplicitFrameSource? fb, out _, out _));

            Assert.Equal(a!.Cells.Count, b!.Cells.Count);
            Assert.True(fa!.TryGetLocalFrame(new GridCell { X = 1, Y = 0 }, out DVector3 pa, out RotationData ra, out _));
            Assert.True(fb!.TryGetLocalFrame(new GridCell { X = 1, Y = 0 }, out DVector3 pb, out RotationData rb, out _));
            Assert.Equal(pa.x, pb.x);
            Assert.Equal(ra.W, rb.W);
        }
    }
}
