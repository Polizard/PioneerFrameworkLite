// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：15a801c
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class SurfaceExplicitBridgeTests
    {
        private static SurfacePanelSpec Panel(int group) =>
            new SurfacePanelSpec { Group = group, Label = "g" + group };

        private static SurfaceExplicitCellSpec Cell(int group, double x, double y, double z,
                                                    double angleDeg = 0)
        {
            return new SurfaceExplicitCellSpec
            {
                Group = group,
                Position = new DVector3(x, y, z),
                Normal = new DVector3(0, 0, 1),
                Tangent = new DVector3(1, 0, 0),
                AngleDeg = angleDeg
            };
        }

        [Fact]
        public void Groups_AreDense_AndFramesKeepPositions()
        {
            var panels = new List<SurfacePanelSpec> { Panel(7), Panel(9) };
            var cells = new List<SurfaceExplicitCellSpec>
            {
                Cell(7, 1, 2, 3),
                Cell(7, 2, 2, 3),
                Cell(9, -1, 0, 0)
            };
            Assert.True(SurfaceExplicitBridge.TryBuild(panels, cells, out GridTopology? topo,
                out ExplicitFrameSource? source, out Dictionary<int, int>? map, out string? error), error);
            Assert.NotNull(topo);
            Assert.NotNull(source);
            Assert.NotNull(map);
            Assert.Equal(2, topo!.Groups.Count);
            Assert.Equal(3, topo.Cells.Count);
            Assert.Equal(0, map![7]);
            Assert.Equal(1, map[9]);

            GridCell c = topo.Cells[0];
            Assert.True(source!.TryGetLocalFrame(c, out DVector3 pos, out _, out string? frameError), frameError);
            Assert.Equal(1, pos.x, 6);
            Assert.Equal(2, pos.y, 6);
            Assert.Equal(3, pos.z, 6);
        }

        [Fact]
        public void UnknownGroup_IsRejected()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1) };
            var cells = new List<SurfaceExplicitCellSpec> { Cell(2, 0, 0, 0) };
            Assert.False(SurfaceExplicitBridge.TryBuild(panels, cells, out _, out _, out _, out string? error));
            Assert.StartsWith("UnknownGroup:", error);
        }

        [Fact]
        public void NoCells_IsRejected()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1) };
            Assert.False(SurfaceExplicitBridge.TryBuild(panels, new List<SurfaceExplicitCellSpec>(),
                out _, out _, out _, out string? error));
            Assert.Equal("NoCells", error);
        }

        [Fact]
        public void ZeroNormal_IsRejected()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1) };
            var bad = Cell(1, 0, 0, 0);
            bad.Normal = new DVector3(0, 0, 0);
            Assert.False(SurfaceExplicitBridge.TryBuild(panels, new List<SurfaceExplicitCellSpec> { bad },
                out _, out _, out _, out string? error));
            Assert.StartsWith("InvalidNormal:", error);
        }

        [Fact]
        public void DuplicateGroup_IsRejected()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1), Panel(1) };
            var cells = new List<SurfaceExplicitCellSpec> { Cell(1, 0, 0, 0) };
            Assert.False(SurfaceExplicitBridge.TryBuild(panels, cells, out _, out _, out _, out string? error));
            Assert.StartsWith("DuplicateGroup:", error);
        }

        [Fact]
        public void GridCoords_MakeNeighborsAdjacent()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1) };
            SurfaceExplicitCellSpec a = Cell(1, 0, 0, 0);
            a.GridX = 0; a.GridY = 0;
            SurfaceExplicitCellSpec b = Cell(1, 1, 0, 0);
            b.GridX = 1; b.GridY = 0;
            Assert.True(SurfaceExplicitBridge.TryBuild(panels,
                new List<SurfaceExplicitCellSpec> { a, b },
                out GridTopology? topo, out _, out _, out string? error), error);
            Assert.NotNull(topo);
            Assert.True(topo!.Adjacent(topo.Cells[0], topo.Cells[1]));
        }

        [Fact]
        public void GridCoords_GroupsStaySeparated()
        {
            var panels = new List<SurfacePanelSpec> { Panel(1), Panel(2) };
            SurfaceExplicitCellSpec a = Cell(1, 0, 0, 0);
            a.GridX = 0; a.GridY = 0;
            SurfaceExplicitCellSpec b = Cell(2, 1, 0, 0);
            b.GridX = 0; b.GridY = 0;
            Assert.True(SurfaceExplicitBridge.TryBuild(panels,
                new List<SurfaceExplicitCellSpec> { a, b },
                out GridTopology? topo, out _, out _, out string? error), error);
            Assert.False(topo!.Adjacent(topo.Cells[0], topo.Cells[1]));
        }

        [Fact]
        public void DuplicateGridCoords_AreSkipped_NotRejected()
        {
            // bbb8816 起语义：单格坐标冲突只丢这一格，不毁整片网格
            // （曾因 "DuplicateCell:6,0" 整批拒收，导致 32 面壳一片都交不出去）
            var panels = new List<SurfacePanelSpec> { Panel(1) };
            SurfaceExplicitCellSpec a = Cell(1, 0, 0, 0);
            a.GridX = 0; a.GridY = 0;
            SurfaceExplicitCellSpec b = Cell(1, 1, 0, 0);
            b.GridX = 0; b.GridY = 0;
            Assert.True(SurfaceExplicitBridge.TryBuild(panels,
                new List<SurfaceExplicitCellSpec> { a, b },
                out GridTopology? topo, out _, out Dictionary<int, int>? map, out string? error), error);
            Assert.NotNull(topo);
            Assert.Equal(1, topo!.Cells.Count);
            Assert.Equal(map![1], topo.Cells[0].Group);
        }
    }
}
