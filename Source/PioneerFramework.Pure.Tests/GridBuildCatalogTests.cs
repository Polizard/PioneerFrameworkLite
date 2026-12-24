using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridBuildCatalogTests
    {
        /// <summary>内置项目表本身必须合法（id 唯一、工时为正）。</summary>
        [Fact]
        public void DefaultCatalogIsValid()
        {
            Assert.True(GridBuildCatalog.Validate(GridBuildCatalog.Default, out string? error), error);
            Assert.True(GridBuildCatalog.Default.Count >= 4);
        }

        /// <summary>按 id 能查到；未知 id 返回 null 而不是抛异常。</summary>
        [Fact]
        public void FindReturnsProjectOrNull()
        {
            Assert.NotNull(GridBuildCatalog.Find("store"));
            Assert.Equal(100.0, GridBuildCatalog.Find("store")!.TotalWork);
            Assert.Null(GridBuildCatalog.Find("nope"));
            Assert.Null(GridBuildCatalog.Find(null));
            Assert.Null(GridBuildCatalog.Find(""));
        }

        /// <summary>校验能抓出空 id / 重复 id / 非正工时。</summary>
        [Fact]
        public void ValidateRejectsBadCatalogs()
        {
            Assert.False(GridBuildCatalog.Validate(new List<GridBuildProject>(), out string? e1));
            Assert.Equal("NoProjects", e1);

            var empty = new List<GridBuildProject> { new GridBuildProject { Type = "", Label = "x", TotalWork = 10 } };
            Assert.False(GridBuildCatalog.Validate(empty, out string? e2));
            Assert.Equal("EmptyType", e2);

            var dup = new List<GridBuildProject>
            {
                new GridBuildProject { Type = "a", Label = "A", TotalWork = 10 },
                new GridBuildProject { Type = "a", Label = "A2", TotalWork = 20 }
            };
            Assert.False(GridBuildCatalog.Validate(dup, out string? e3));
            Assert.Equal("DuplicateType:a", e3);

            var badWork = new List<GridBuildProject> { new GridBuildProject { Type = "a", Label = "A", TotalWork = 0 } };
            Assert.False(GridBuildCatalog.Validate(badWork, out string? e4));
            Assert.Equal("InvalidWork:a", e4);
        }

        /// <summary>项目顺序必须稳定（界面按钮不能每帧重排）。</summary>
        [Fact]
        public void OrderIsStable()
        {
            string first = GridBuildCatalog.Default[0].Type;
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal(first, GridBuildCatalog.Default[0].Type);
            }
        }
    }
}
