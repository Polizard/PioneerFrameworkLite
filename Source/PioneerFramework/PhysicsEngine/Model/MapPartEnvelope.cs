using System;

namespace PioneerFramework
{
    /// <summary>
    /// **MapPart 物理包络**（2026-12-20，授权件 `后端变更授权-20261220-50mAABB改MapPart尺寸.md`）。
    ///
    /// 地图件（站体 / 组装舱盒）的物理 AABB 不再用旧的 50 m 厚盒，而直接用地图体素带：
    ///   · 平面 = 地图足迹（mapWidth × mapHeight），x/z 以地图中心为 0；
    ///   · 厚度 = <see cref="VoxelMapSource.LayerCount"/>（7 m），y ∈ [−1, 6)，中心 **+2.5**。
    /// 包络中心相对 `SpacePart.positionShip` 的偏移是**件局部**量（随 rotationShip 旋转），
    /// 存 `SpacePart.boundsCenterShip`；`positionShip` / `MapCoordMapper` 的地图坐标约定不动。
    ///
    /// 唯一实现：`SpaceMapGenerator.CreateStationEntity` 与 `DesignPartAssembler.BuildParts`
    /// 都必须从这里取，禁止两处各写魔法数。
    /// </summary>
    public static class MapPartEnvelope
    {
        /// <summary>物理厚度（米） = 体素带层数（7）。</summary>
        public const int ThicknessMeters = VoxelMapSource.LayerCount;

        /// <summary>包络在件局部的 y 下界（= 体素带原点 y，层 1 地板底）。</summary>
        public const double BottomY = VoxelMapSource.BandOriginY;

        /// <summary>包络在件局部的 y 上界（= BottomY + 厚度 = +6）。</summary>
        public const double TopY = BottomY + ThicknessMeters;

        /// <summary>包络中心在件局部的 y 偏移（+2.5）。</summary>
        public const double CenterY = BottomY + ThicknessMeters * 0.5;

        /// <summary>地图足迹 × 7 m 厚（物理米）。</summary>
        public static DVector3 Size(int mapWidth, int mapHeight)
            => new DVector3(Math.Max(1, mapWidth), ThicknessMeters, Math.Max(1, mapHeight));

        /// <summary>件局部的包络中心偏移（x/z = 0，y = +2.5）。</summary>
        public static DVector3 CenterOffset => new DVector3(0.0, CenterY, 0.0);

        /// <summary>把地图件的物理包络写到 part：尺寸 + 件局部中心偏移；positionShip 不动。</summary>
        public static void Apply(SpacePart part, int mapWidth, int mapHeight)
        {
            part.boundsSizeShip = Size(mapWidth, mapHeight);
            part.boundsCenterShip = CenterOffset;
            part.NotifyGeometryChanged();   // P0-4：运行时改 bounds/中心是几何事件（创建期无 owner，由 SetParts 再递增）
        }
    }
}
