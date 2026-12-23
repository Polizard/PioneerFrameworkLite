// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：cad78ec
using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 巨构的结构种类。只是**分类**，不改变能力：
    /// Orbital = 挂在父节点坐标链上的几何巨构（球壳、星环、哨卫、电梯）；
    /// Ground  = 挂在"可开地图的瓦片"上的点状巨构（投射装置、引力井、港口…）。
    ///
    /// 来源：2026-11 RimMegaStructure 侧引入，2026-11-26 收回主线（用户确认：PFL 即本仓库，不再区分彼此）。
    /// </summary>
    public enum StructureKind
    {
        Orbital = 0,
        Ground = 1
    }

    /// <summary>
    /// 地面巨构可挂载的"瓦片宿主"种类。瓦片 = **能承载一张具体地图的表面**：
    /// PlanetSurface   = 星球表面地格（原版）；
    /// PflRingInstance = PFL 星环实例上能生成具体地图的 obj（数据/呈现已具备，地图能力待验证）。
    /// </summary>
    public enum TileHostKind
    {
        None = 0,
        PlanetSurface = 1,
        PflRingInstance = 2
    }

    /// <summary>
    /// 结构种类与宿主种类的纯校验（无 Unity/Verse 依赖，可在 Pure.Tests 里直接测）。
    /// 规则刻意保持最少：只挡"地面巨构却没说挂在哪"和"轨道巨构却声明了瓦片宿主"。
    /// </summary>
    public static class StructureKindRules
    {
        public const string GroundWithoutHost = "GroundWithoutHost";
        public const string OrbitalWithHost = "OrbitalWithHost";

        public static bool Validate(StructureKind kind, TileHostKind host, out string error)
        {
            error = "";
            if (kind == StructureKind.Ground && host == TileHostKind.None)
            {
                error = GroundWithoutHost;
                return false;
            }
            if (kind == StructureKind.Orbital && host != TileHostKind.None)
            {
                error = OrbitalWithHost;
                return false;
            }
            return true;
        }
    }
}
