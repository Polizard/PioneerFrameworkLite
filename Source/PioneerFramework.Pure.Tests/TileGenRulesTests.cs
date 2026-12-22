using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// [M8-1] 瓦片生成声明与桥接：
    /// 声明必须自洽（轨道不造瓦片、地面造瓦片要有宿主），
    /// 且**每一种非 None 的声明都必须在桥接表里有实现**（否则就是"声明了却不会生效"）。
    /// </summary>
    public class TileGenRulesTests
    {
        [Fact]
        public void NoDeclarationIsAlwaysValid()
        {
            bool ok = TileGenRules.Validate(StructureKind.Orbital, TileHostKind.None, TileGenKind.None, out string error);

            Assert.True(ok);
            Assert.Equal("", error);
        }

        [Fact]
        public void OrbitalCannotGenerateTiles()
        {
            bool ok = TileGenRules.Validate(StructureKind.Orbital, TileHostKind.None, TileGenKind.PlanetSurface, out string error);

            Assert.False(ok);
            Assert.Equal(TileGenRules.TileGenOnOrbital, error);
        }

        [Fact]
        public void GroundWithGenerationRequiresHost()
        {
            bool ok = TileGenRules.Validate(StructureKind.Ground, TileHostKind.None, TileGenKind.PlanetSurface, out string error);

            Assert.False(ok);
            Assert.Equal(TileGenRules.TileGenWithoutHost, error);
        }

        [Fact]
        public void GroundWithHostAndGenerationIsValid()
        {
            bool ok = TileGenRules.Validate(StructureKind.Ground, TileHostKind.PlanetSurface, TileGenKind.PlanetSurface, out string error);

            Assert.True(ok);
            Assert.Equal("", error);
        }

        [Fact]
        public void PlanetSurfaceBridgesWithoutOdyssey()
        {
            Assert.True(TileGenRules.TryResolve(TileGenKind.PlanetSurface, out TileGenTarget target));
            Assert.Equal("pfl.tilegen.planet", target.Id);
            Assert.False(target.RequiresOdyssey);
            Assert.False(TileGenRules.RequiresOdyssey(TileGenKind.PlanetSurface));
        }

        [Fact]
        public void RingSurfaceKindIsRetiredWithoutBuiltinBridge()
        {
            // W5（2026-12-22）：旧星环专属层已归档；去层星环由 RMS 的 rms.tilegen.ring 生成器直接写宿主层，不经过 PFL 桥接表。
            Assert.False(TileGenRules.TryResolve(TileGenKind.RingSurface, out _));
            bool ok = TileGenRules.Validate(StructureKind.Ground, TileHostKind.PlanetSurface, TileGenKind.RingSurface, out string error);
            Assert.False(ok);
            Assert.Equal(TileGenRules.MissingBridge, error);
        }

        /// <summary>完整性守卫：枚举里每个在用的非 None 取值都必须能桥接；W5 退役的 RingSurface 必须没有桥。</summary>
        [Fact]
        public void EveryDeclaredTileGenKindHasBridge()
        {
            foreach (TileGenKind kind in System.Enum.GetValues(typeof(TileGenKind)))
            {
                if (kind == TileGenKind.None)
                {
                    continue;
                }
                if (kind == TileGenKind.RingSurface)
                {
                    Assert.False(TileGenRules.TryResolve(kind, out _), "退役的 RingSurface 不应再有 PFL 内置桥");
                    continue;
                }
                Assert.True(TileGenRules.TryResolve(kind, out _), "缺少桥接实现: " + kind);
            }
        }
    }
}
