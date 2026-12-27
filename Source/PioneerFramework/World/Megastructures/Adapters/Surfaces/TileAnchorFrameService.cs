// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：f4cc081
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>一块瓦片的帧：层 + 格号 → 位置（米）。</summary>
    public struct TileFrame
    {
        public int LayerId;
        public int TileId;
        /// <summary>格中心（米，层/世界单位换算后的量）。</summary>
        public Vector3 CenterMeters;
        /// <summary>该层半径（米），供按比例摆放的调用方用。</summary>
        public float LayerRadiusMeters;
    }

    /// <summary>
    /// 瓦片锚的运行时解析（游戏侧适配）：把 `SpatialMode.TileAnchored` 的绑定换成一块真实瓦片的帧。
    ///
    /// 为什么放适配层而不是核心：层/格是否存在只有游戏世界知道；核心的
    /// <see cref="TileAnchorRules"/> 只保证声明与绑定自洽。
    ///
    /// 为什么**不进** `StructureSpatialService.Evaluate`：那套算的是系统坐标（轨道模拟），
    /// 而瓦片帧是"层内坐标"。硬塞进去会让轨道数学拿到一个单位对不上的位置 —— 宁可报
    /// `TileAnchoredFrame` 让调用方显式来问这里，也不编一个假位置。
    /// </summary>
    public static class TileAnchorFrameService
    {
        public static bool TryGetFrame(SpatialBinding binding, out TileFrame frame, out string reason)
        {
            frame = default;
            reason = "";
            if (!TileAnchorRules.ValidateBinding(binding, out reason))
            {
                return false;
            }
            if (binding.Mode != SpatialMode.TileAnchored)
            {
                reason = "NotTileAnchored";
                return false;
            }
            PlanetLayer layer;
            if (Find.WorldGrid == null
                || Find.WorldGrid.PlanetLayers == null
                || !Find.WorldGrid.PlanetLayers.TryGetValue(binding.LayerId, out layer)
                || layer == null)
            {
                reason = "LayerMissing(" + binding.LayerId + ")";
                return false;
            }
            if (binding.TileId >= layer.TilesCount)
            {
                reason = "TileMissing(" + binding.TileId + ">=" + layer.TilesCount + ")";
                return false;
            }
            Vector3 world = layer.GetTileCenter(binding.TileId);
            frame = new TileFrame
            {
                LayerId = binding.LayerId,
                TileId = binding.TileId,
                CenterMeters = world / (float)SpaceConstants.UnitsPerMeter,
                LayerRadiusMeters = layer.Radius / (float)SpaceConstants.UnitsPerMeter
            };
            return true;
        }

        /// <summary>只要位置（米）的便捷入口。</summary>
        public static bool TryGetCenterMeters(SpatialBinding binding, out Vector3 centerMeters)
        {
            TileFrame frame;
            string reason;
            bool ok = TryGetFrame(binding, out frame, out reason);
            centerMeters = ok ? frame.CenterMeters : Vector3.zero;
            return ok;
        }
    }
}
