// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 瓦片编辑子系统里**唯一**集中写反射的地方（字段名 / 方法名全在这里）。
    /// 任何字段改名都在这里以 <see cref="MissingFieldException"/> 响亮失败，而不是静默不生效。
    ///
    /// 触及的原版私有成员（均在 1.7.5041 反编译里核对过，见 文档\瓦片生成逻辑_查明.md §16）：
    /// <list type="bullet">
    /// <item><c>PlanetLayer</c>：<c>verts</c> / <c>tileIDToVerts_offsets</c> / <c>tileIDToNeighbors_offsets</c> /
    /// <c>tileIDToNeighbors_values</c> / <c>averageTileSize</c> / <c>tiles</c> / <c>finder</c> / <c>pather</c> / <c>filler</c> / <c>tileBiome</c>；</item>
    /// <item><c>WorldPathGrid</c>：<c>layerAllPathCostsRecalculatedDayOfYear</c>；</item>
    /// <item><c>WorldReachability</c>：<c>layerFields</c>；</item>
    /// <item><c>WorldTilesInRandomOrder</c>：<c>randomizedTiles</c>；</item>
    /// <item><c>TileTemperaturesComp</c>：<c>cache</c>（只读它判断 ClearCaches 是否生效）；</item>
    /// <item><c>SurfaceLayer.TilesToRawData()</c>（protected 虚方法；<see cref="MethodInfo.Invoke"/> 照样虚派发到实际子类重写）。</item>
    /// </list>
    /// </summary>
    internal static class PlanetLayerReflection
    {
        internal static readonly FieldInfo VertsField = RequireField(typeof(PlanetLayer), "verts");
        internal static readonly FieldInfo VertexOffsetsField = RequireField(typeof(PlanetLayer), "tileIDToVerts_offsets");
        internal static readonly FieldInfo NeighborOffsetsField = RequireField(typeof(PlanetLayer), "tileIDToNeighbors_offsets");
        internal static readonly FieldInfo NeighborValuesField = RequireField(typeof(PlanetLayer), "tileIDToNeighbors_values");
        internal static readonly FieldInfo AverageTileSizeField = RequireField(typeof(PlanetLayer), "averageTileSize");
        internal static readonly FieldInfo TilesField = RequireField(typeof(PlanetLayer), "tiles");
        internal static readonly FieldInfo FinderField = RequireField(typeof(PlanetLayer), "finder");
        internal static readonly FieldInfo PatherField = RequireField(typeof(PlanetLayer), "pather");
        internal static readonly FieldInfo FillerField = RequireField(typeof(PlanetLayer), "filler");
        internal static readonly FieldInfo TileBiomeField = RequireField(typeof(PlanetLayer), "tileBiome");

        internal static readonly FieldInfo PathGridDayField = RequireField(typeof(WorldPathGrid), "layerAllPathCostsRecalculatedDayOfYear");
        internal static readonly FieldInfo ReachabilityFieldsField = RequireField(typeof(WorldReachability), "layerFields");
        internal static readonly FieldInfo RandomizedTilesField = RequireField(typeof(WorldTilesInRandomOrder), "randomizedTiles");
        internal static readonly FieldInfo TemperatureCacheField = RequireField(typeof(TileTemperaturesComp), "cache");
        /// <summary>WorldSelector.selectedTile（私有）：删除/搬动格时直接改这个字段，避免 SelectedTile setter 连带切 SelectedLayer。</summary>
        internal static readonly FieldInfo SelectedTileField = RequireField(typeof(WorldSelector), "selectedTile");

        /// <summary>WorldObject.tile（私有）：仅当被搬旧 id 在覆写后的层里已越界时绕过 <c>WorldObject.Tile</c> setter 的 DirtyTile(previous)。</summary>
        internal static readonly FieldInfo WorldObjectTileField = RequireField(typeof(WorldObject), "tile");

        /// <summary>反射调用 <c>WorldObject.PositionChanged(previous, current)</c>（protected virtual，虚派发到实际子类重写）。</summary>
        internal static void InvokeWorldObjectPositionChanged(WorldObject obj, PlanetTile previous, PlanetTile current)
        {
            if (obj == null)
            {
                throw new ArgumentNullException(nameof(obj));
            }
            MethodInfo method = AccessTools.Method(obj.GetType(), "PositionChanged", new[] { typeof(PlanetTile), typeof(PlanetTile) })
                ?? throw new MissingMethodException(obj.GetType().FullName, "PositionChanged");
            try
            {
                method.Invoke(obj, new object[] { previous, current });
            }
            catch (TargetInvocationException invocation)
            {
                throw new InvalidOperationException("WorldObject " + obj.GetType().Name + " 的 PositionChanged 抛异常", invocation.InnerException ?? invocation);
            }
        }

        internal static readonly MethodInfo TilesToRawDataMethod = RequireTilesToRawData();

        private static FieldInfo RequireField(Type type, string name)
            => AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name);

        private static MethodInfo RequireTilesToRawData()
        {
            for (Type? type = typeof(SurfaceLayer); type != null && type != typeof(PlanetLayer); type = type.BaseType)
            {
                MethodInfo? method = type.GetMethod("TilesToRawData",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (method != null)
                {
                    return method;
                }
            }
            throw new MissingMethodException(typeof(SurfaceLayer).FullName, "TilesToRawData");
        }

        /// <summary>调一次原版 <c>SurfaceLayer.TilesToRawData()</c>，让 16 个存档 byte[] 缓冲（含 tileFeature/tileBiome）与 tiles 对齐。</summary>
        internal static void InvokeTilesToRawData(SurfaceLayer layer)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            try
            {
                TilesToRawDataMethod.Invoke(layer, null);
            }
            catch (TargetInvocationException invocation)
            {
                throw new InvalidOperationException("SurfaceLayer.TilesToRawData 抛异常", invocation.InnerException ?? invocation);
            }
        }

        /// <summary>温度缓存当前条目数（反射读 TileTemperaturesComp.cache，Dictionary 实现非泛型 ICollection）。</summary>
        internal static int TemperatureCacheCount(TileTemperaturesComp comp)
        {
            object? cache = TemperatureCacheField.GetValue(comp);
            if (cache is System.Collections.ICollection collection)
            {
                return collection.Count;
            }
            throw new InvalidOperationException("TileTemperaturesComp.cache 不是可计数的集合：" + (cache == null ? "null" : cache.GetType().FullName));
        }
    }
}
