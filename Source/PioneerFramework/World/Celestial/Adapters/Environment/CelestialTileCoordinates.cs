// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：c9003a3
using System.Collections.Generic;
using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;

namespace PioneerFramework.Celestial
{
    /// <summary>
    /// 2026-12-23 W6-D1：统一给出“该瓦片方向对应的宿主球面经纬度”。
    /// 宿主球面瓦片保持原版 PlanetLayer.LongLatOf 逐位不变；对半径明确大于宿主层半径的
    /// 离球面瓦片（壳/环追加瓦片），原版 center.y / Radius 会 NaN 或越界，改用球心指向
    /// 瓦片中心的方向求纬度/经度（经度公式仍与原版 Atan2(x,-z) 一致）。
    /// </summary>
    public static class CelestialTileCoordinates
    {
        public static Vector2 LongLat(PlanetLayer layer, int tileId)
        {
            if (layer == null || tileId < 0 || tileId >= layer.TilesCount) return Vector2.zero;
            Vector2 legacy = layer.LongLatOf(tileId);
            Vector3 center = layer.GetTileCenter(tileId);
            float radius = layer.Radius;
            float length = center.magnitude;
            bool outsideHostSphere = radius > 0f && length > radius * 1.001f;
            bool legacyInvalid = !float.IsFinite(legacy.x) || !float.IsFinite(legacy.y) || Mathf.Abs(legacy.y) > 90f;
            if ((outsideHostSphere || legacyInvalid) && length > 1e-6f)
            {
                float longitude = Mathf.Atan2(center.x, -center.z) * Mathf.Rad2Deg;
                float latitude = Mathf.Asin(Mathf.Clamp(center.y / length, -1f, 1f)) * Mathf.Rad2Deg;
                if (float.IsFinite(longitude) && float.IsFinite(latitude)) return new Vector2(longitude, latitude);
            }
            return legacy;
        }

        /// <summary>Harmony postfix：离球面瓦片覆盖原版 LongLatOf 的结果；宿主球面瓦片完全不动。</summary>
        public static void LongLatOf_Postfix(PlanetLayer __instance, int tileID, ref Vector2 __result)
        {
            if (__instance == null || tileID < 0 || tileID >= __instance.TilesCount) return;
            Vector3 center = __instance.GetTileCenter(tileID);
            float radius = __instance.Radius;
            float length = center.magnitude;
            if (!(radius > 0f && length > radius * 1.001f) || length <= 1e-6f) return;
            float longitude = Mathf.Atan2(center.x, -center.z) * Mathf.Rad2Deg;
            float latitude = Mathf.Asin(Mathf.Clamp(center.y / length, -1f, 1f)) * Mathf.Rad2Deg;
            if (float.IsFinite(longitude) && float.IsFinite(latitude)) __result = new Vector2(longitude, latitude);
        }

        public static Vector2 LongLat(PlanetTile tile)
        {
            if (!tile.Valid) return Vector2.zero;
            try { PlanetLayer layer = tile.Layer; return layer != null ? LongLat(layer, tile.tileId) : Vector2.zero; }
            catch (KeyNotFoundException) { return Vector2.zero; }
        }
    }
}
