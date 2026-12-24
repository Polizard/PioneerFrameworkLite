using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridTopologyTests
    {
        private static GridCell Cell(GridTopology t, int x, int y, int group = -1)
        {
            var c = new GridCell { X = x, Y = y, Group = group };
            t.Cells.Add(c);
            return c;
        }

        private static GridTopology Flat(int w, int h)
        {
            var t = new GridTopology();
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    Cell(t, x, y);
                }
            }
            return t;
        }

        private static string? Why(GridTopology t)
        {
            t.Validate(out string? reason);
            return reason;
        }

        /// <summary>同一格点被两个格子占用 → 必须拒绝，错误码带坐标，便于定位。</summary>
        [Fact]
        public void DuplicateLatticeIsRejected()
        {
            var t = new GridTopology();
            Cell(t, 0, 0);
            Cell(t, 0, 0);

            Assert.False(t.Validate(out string? reason));
            Assert.Equal("DuplicateCell:0,0", reason);
        }

        /// <summary>相邻两格被分到不同组 → 拒绝：否则邻接关系会被“分组”切断。</summary>
        [Fact]
        public void AdjacentCellsSplitAcrossGroupsAreRejected()
        {
            var t = new GridTopology();
            Cell(t, 0, 0, 0);
            Cell(t, 1, 0, 1);

            Assert.False(t.Validate(out string? reason));
            Assert.Equal("AdjacentSplit:0,0/1,0", reason);
        }

        /// <summary>互不接触的格子允许同组（整组一起变换），且组内成员数正确。</summary>
        [Fact]
        public void DisjointCellsMayShareOneGroup()
        {
            var t = new GridTopology();
            for (int i = 0; i < 10; i++)
            {
                Cell(t, i * 2, 0, 0);
            }

            Assert.True(t.Validate(out string? reason), reason);
            Assert.Single(t.Groups);
            Assert.Equal(10, t.Groups[0].Cells.Count);
        }

        /// <summary>孤立格自成一组：大小为 1 的组等价于“自由摆放”。</summary>
        [Fact]
        public void IsolatedCellBecomesItsOwnGroup()
        {
            var t = new GridTopology();
            Cell(t, 0, 0);
            Cell(t, 5, 5);

            Assert.True(t.Validate(out string? reason), reason);
            Assert.Equal(2, t.Groups.Count);
            Assert.All(t.Groups, g => Assert.Single(g.Cells));
        }

        /// <summary>平面面板（矩形）整块连通 → 恰好 1 组，成员数 = 格数。</summary>
        [Fact]
        public void FlatPanelBecomesASingleGroup()
        {
            GridTopology t = Flat(6, 4);

            Assert.True(t.Validate(out string? reason), reason);
            Assert.Single(t.Groups);
            Assert.Equal(24, t.Groups[0].Cells.Count);
        }

        /// <summary>曲面带：每列一组（列内 y 相邻、列间隔 1 格），模拟环带的内/外带。</summary>
        [Fact]
        public void CurvedBandKeepsOneGroupPerColumn()
        {
            // 内带：10 列 × 10 行，列间留缝（x 步长 2），每列一组
            var band = new GridTopology();
            var groupOfColumn = new Dictionary<int, int>();
            for (int col = 0; col < 10; col++)
            {
                int group = col;
                groupOfColumn[col] = group;
                for (int row = 0; row < 10; row++)
                {
                    Cell(band, col * 2, row, group);
                }
            }

            Assert.True(band.Validate(out string? reason), reason);
            Assert.Equal(10, band.Groups.Count);
            Assert.All(band.Groups, g => Assert.Equal(10, g.Cells.Count));
        }

        /// <summary>稀疏单行（步长 2）→ 每格独立成组，模拟环带的上/下带。</summary>
        [Fact]
        public void SparseRowKeepsCellsSeparate()
        {
            var t = new GridTopology();
            for (int i = 0; i < 10; i++)
            {
                Cell(t, i * 2, 0);
            }

            Assert.True(t.Validate(out string? reason), reason);
            Assert.Equal(10, t.Groups.Count);
        }

        /// <summary>重建分组时必须保留组上的 3D/2D 变换（偏移、缩放、排版坐标）。</summary>
        [Fact]
        public void GroupTransformsSurviveRebuild()
        {
            var t = new GridTopology();
            var group = new GridGroup
            {
                Id = 0,
                Offset = new DVector3(1, 2, 5),
                Scale = 2.5,
                UiX = 3,
                UiScale = 0.5
            };
            t.Groups.Add(group);
            Cell(t, 0, 0, 0);
            Cell(t, 0, 1, 0);

            Assert.True(t.Validate(out string? reason), reason);

            GridGroup? kept = t.Group(0);
            Assert.NotNull(kept);
            Assert.Equal(2.5, kept!.Scale);
            Assert.Equal(5.0, kept.Offset.z);
            Assert.Equal(3.0, kept.UiX);
            Assert.Equal(2, kept.Cells.Count);
        }

        /// <summary>组缩放 ≤ 0 → 拒绝：零缩放会让格子退化、负缩放会翻转。</summary>
        [Fact]
        public void NonPositiveGroupScaleIsRejected()
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup { Id = 0, Scale = 0 });
            Cell(t, 0, 0, 0);

            Assert.False(t.Validate(out string? reason));
            Assert.Equal("InvalidScale:0", reason);
        }
    }
}
