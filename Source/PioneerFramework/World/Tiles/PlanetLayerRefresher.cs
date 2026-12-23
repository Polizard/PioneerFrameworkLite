// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// **唯一**刷新外部状态的地方（计划 §六 第 6 步 / §16.3 的按 TilesCount 定长的六处）。
    /// 全部走"替换该层数组 → 清缓存/重算"的路线；**不广播** <c>OnPlanetLayerAdded</c>（不惊动其它订阅者）。
    ///
    /// 刷新顺序（顺序即契约）：
    /// ① WorldPathGrid：公开字典 <c>layerMovementDifficulty[layer] = new float[N]</c>、私有日标记 <c>-1</c>，
    ///    再 public <c>RecalculateLayerPerceivedPathCosts(layer)</c>（会置日并遍历新长度；可通行性变化时它自己会 ClearCache）；
    /// ② WorldReachability：反射换私有 <c>layerFields[layer] = new int[N]</c>，再 public <c>ClearCache()</c>；
    /// ③ TileTemperaturesComp：public <c>ClearCaches()</c>（不拷贝，清后按新 tiles 惰性重算）；
    /// ④ WorldTilesInRandomOrder：反射把私有 <c>randomizedTiles = null</c>（下次用按 root 新格数重建）；
    /// ⑤ SurfaceLayer.TilesToRawData()：让 16 个存档 byte[] 缓冲 / tileFeature / tileBiome 与 tiles 对齐；
    /// ⑥ layer.SetAllLayersDirty()：绘制层下次 Render 从层数组重建（不删层、不重建绘制层对象）。
    /// 每步之后都有长度/值域/可见结果的校验，问题一次返回（<see cref="Refresh"/> 的 issues）。
    ///
    /// 回滚（<see cref="RestoreExternal"/>）把快照里的旧影子写回：旧 float[] / 旧日标记 / 旧 int[] / 旧随机表引用，
    /// 再 ClearCache、ClearCaches、TilesToRawData、SetAllLayersDirty。
    /// </summary>
    internal static class PlanetLayerRefresher
    {
        /// <summary>刷新该层的全部外部状态（S4）。返回问题列表（空 = 全部通过）。</summary>
        internal static List<string> Refresh(PlanetLayer layer, int newCount)
        {
            List<string> issues = new List<string>();
            if (layer == null)
            {
                issues.Add("layer=null");
                return issues;
            }
            if (!(layer is SurfaceLayer surface))
            {
                issues.Add("层不是 SurfaceLayer：" + layer.GetType().FullName);
                return issues;
            }
            World world = Find.World;
            if (world == null)
            {
                issues.Add("Find.World 为空");
                return issues;
            }
            WorldPathGrid pathGrid = world.pathGrid;
            if (pathGrid == null)
            {
                issues.Add("World.pathGrid 为空");
                return issues;
            }

            // ① WorldPathGrid
            Dictionary<PlanetLayer, float[]> difficulty = pathGrid.layerMovementDifficulty;
            float[] fresh = new float[newCount];
            difficulty[layer] = fresh;
            Dictionary<PlanetLayer, int> days = (Dictionary<PlanetLayer, int>)(PlanetLayerReflection.PathGridDayField.GetValue(pathGrid)
                ?? throw new InvalidOperationException("WorldPathGrid.layerAllPathCostsRecalculatedDayOfYear 为 null"));
            days[layer] = -1;
            pathGrid.RecalculateLayerPerceivedPathCosts(layer);
            if (!difficulty.TryGetValue(layer, out float[]? afterPath) || !ReferenceEquals(afterPath, fresh) || afterPath.Length != newCount)
            {
                issues.Add("WorldPathGrid：该层移动难度数组未换成 new float[" + newCount + "]");
            }
            if (!days.TryGetValue(layer, out int day) || day == -1)
            {
                issues.Add("WorldPathGrid：该层日标记未被 RecalculateLayerPerceivedPathCosts 置上（仍为 -1）");
            }

            // ② WorldReachability
            WorldReachability reachability = world.reachability;
            if (reachability == null)
            {
                issues.Add("World.reachability 为空");
            }
            else
            {
                Dictionary<PlanetLayer, int[]> fields = (Dictionary<PlanetLayer, int[]>)(PlanetLayerReflection.ReachabilityFieldsField.GetValue(reachability)
                    ?? throw new InvalidOperationException("WorldReachability.layerFields 为 null"));
                int[] freshFields = new int[newCount];
                fields[layer] = freshFields;
                reachability.ClearCache();
                if (!fields.TryGetValue(layer, out int[]? afterReach) || !ReferenceEquals(afterReach, freshFields) || afterReach.Length != newCount)
                {
                    issues.Add("WorldReachability：该层层场数组未换成 new int[" + newCount + "]");
                }
            }

            // ③ 温度缓存（清，不拷贝）
            if (world.tileTemperatures == null)
            {
                issues.Add("World.tileTemperatures 为空");
            }
            else
            {
                world.tileTemperatures.ClearCaches();
                int remaining = PlanetLayerReflection.TemperatureCacheCount(world.tileTemperatures);
                if (remaining != 0)
                {
                    issues.Add("TileTemperaturesComp：ClearCaches 后缓存仍有 " + remaining + " 条");
                }
            }

            // ④ 随机格表
            if (world.tilesInRandomOrder == null)
            {
                issues.Add("World.tilesInRandomOrder 为空");
            }
            else
            {
                PlanetLayerReflection.RandomizedTilesField.SetValue(world.tilesInRandomOrder, null);
                if (PlanetLayerReflection.RandomizedTilesField.GetValue(world.tilesInRandomOrder) != null)
                {
                    issues.Add("WorldTilesInRandomOrder.randomizedTiles 未置空");
                }
            }

            // ⑤ 存档缓冲（16 个 byte[] / tileFeature / tileBiome）
            PlanetLayerReflection.InvokeTilesToRawData(surface);
            if (PlanetLayerReflection.TileBiomeField.GetValue(layer) is not byte[] biomeBytes || biomeBytes.Length == 0)
            {
                issues.Add("SurfaceLayer.TilesToRawData 之后 tileBiome 仍为空（tiles 未灌入？）");
            }

            // ⑥ 绘制层置脏
            layer.SetAllLayersDirty();
            List<WorldDrawLayer> drawLayers = layer.WorldDrawLayers;
            for (int i = 0; i < drawLayers.Count; i++)
            {
                if (!drawLayers[i].Dirty)
                {
                    issues.Add("绘制层未置脏：" + drawLayers[i].GetType().Name);
                }
            }

            // 层自洽：tiles 列表长度 / 每格 tile 指向
            List<Tile> tiles = PlanetLayerSnapshot.ReadTileList(layer);
            if (tiles.Count != newCount)
            {
                issues.Add("tiles 列表长度 " + tiles.Count + " ≠ " + newCount);
            }
            else
            {
                for (int i = 0; i < newCount; i++)
                {
                    Tile tile = tiles[i];
                    if (tile == null)
                    {
                        issues.Add("tiles[" + i + "] 为 null");
                        break;
                    }
                    if (tile.tile.tileId != i || !ReferenceEquals(tile.tile.Layer, layer))
                    {
                        issues.Add("tiles[" + i + "].tile 指向错误（" + tile.tile.tileId + "）");
                        break;
                    }
                }
            }
            return issues;
        }

        /// <summary>
        /// 回滚 R2 前：把快照的外部影子写回（旧 float[] / 旧日标记 / 旧 int[] / 旧随机表引用），
        /// 再 ClearCache、ClearCaches、TilesToRawData、SetAllLayersDirty。
        /// </summary>
        internal static void RestoreExternal(PlanetLayer layer, PlanetLayerSnapshot snapshot)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }
            if (!(layer is SurfaceLayer surface))
            {
                throw new InvalidOperationException("层不是 SurfaceLayer：" + layer.GetType().FullName);
            }
            World world = Find.World;
            WorldPathGrid pathGrid = snapshot.PathGrid;
            pathGrid.layerMovementDifficulty[layer] = snapshot.OldPathDifficulty;
            Dictionary<PlanetLayer, int> days = (Dictionary<PlanetLayer, int>)(PlanetLayerReflection.PathGridDayField.GetValue(pathGrid)
                ?? throw new InvalidOperationException("WorldPathGrid.layerAllPathCostsRecalculatedDayOfYear 为 null"));
            days[layer] = snapshot.OldPathDay;
            Dictionary<PlanetLayer, int[]> reachFields = (Dictionary<PlanetLayer, int[]>)(PlanetLayerReflection.ReachabilityFieldsField.GetValue(snapshot.Reachability)
                ?? throw new InvalidOperationException("WorldReachability.layerFields 为 null"));
            reachFields[layer] = snapshot.OldReachField;
            snapshot.Reachability.ClearCache();
            world.tileTemperatures.ClearCaches();
            PlanetLayerReflection.RandomizedTilesField.SetValue(snapshot.RandomOrder, snapshot.OldRandomizedTiles);
            PlanetLayerReflection.InvokeTilesToRawData(surface);
            layer.SetAllLayersDirty();
        }

        /// <summary>R2 的核对：外部影子当前值必须与快照记录一致（且温度缓存已清）。返回问题列表。</summary>
        internal static List<string> VerifyExternalRestored(PlanetLayer layer, PlanetLayerSnapshot snapshot, World world)
        {
            List<string> issues = new List<string>();
            if (!snapshot.PathGrid.layerMovementDifficulty.TryGetValue(layer, out float[]? difficulty) || difficulty == null)
            {
                issues.Add("R2：WorldPathGrid 没有该层数组");
            }
            else
            {
                if (difficulty.Length != snapshot.OldPathDifficulty.Length)
                {
                    issues.Add("R2：WorldPathGrid 该层数组长度 " + difficulty.Length + " ≠ 旧长度 " + snapshot.OldPathDifficulty.Length);
                }
                else
                {
                    for (int i = 0; i < difficulty.Length; i++)
                    {
                        if (!difficulty[i].Equals(snapshot.OldPathDifficulty[i]))
                        {
                            issues.Add("R2：WorldPathGrid 该层数组第 " + i + " 项 " + difficulty[i] + " ≠ 旧值 " + snapshot.OldPathDifficulty[i]);
                            break;
                        }
                    }
                }
            }
            Dictionary<PlanetLayer, int> days = (Dictionary<PlanetLayer, int>)(PlanetLayerReflection.PathGridDayField.GetValue(snapshot.PathGrid)
                ?? throw new InvalidOperationException("WorldPathGrid.layerAllPathCostsRecalculatedDayOfYear 为 null"));
            if (!days.TryGetValue(layer, out int day) || day != snapshot.OldPathDay)
            {
                issues.Add("R2：WorldPathGrid 日标记未恢复到旧值 " + snapshot.OldPathDay + "（当前 " + (days.TryGetValue(layer, out int d) ? d.ToString() : "缺") + "）");
            }
            Dictionary<PlanetLayer, int[]> reachFields = (Dictionary<PlanetLayer, int[]>)(PlanetLayerReflection.ReachabilityFieldsField.GetValue(snapshot.Reachability)
                ?? throw new InvalidOperationException("WorldReachability.layerFields 为 null"));
            if (!reachFields.TryGetValue(layer, out int[]? reach) || reach == null)
            {
                issues.Add("R2：WorldReachability 没有该层数组");
            }
            else if (reach.Length != snapshot.OldReachField.Length)
            {
                issues.Add("R2：WorldReachability 该层数组长度 " + reach.Length + " ≠ 旧长度 " + snapshot.OldReachField.Length);
            }
            else
            {
                for (int i = 0; i < reach.Length; i++)
                {
                    if (reach[i] != snapshot.OldReachField[i])
                    {
                        issues.Add("R2：WorldReachability 该层数组第 " + i + " 项 " + reach[i] + " ≠ 旧值 " + snapshot.OldReachField[i]);
                        break;
                    }
                }
            }
            if (world.tileTemperatures != null)
            {
                int remaining = PlanetLayerReflection.TemperatureCacheCount(world.tileTemperatures);
                if (remaining != 0)
                {
                    issues.Add("R2：温度缓存未清（仍有 " + remaining + " 条）");
                }
            }
            object? randomized = PlanetLayerReflection.RandomizedTilesField.GetValue(snapshot.RandomOrder);
            if (!ReferenceEquals(randomized, snapshot.OldRandomizedTiles))
            {
                issues.Add("R2：WorldTilesInRandomOrder.randomizedTiles 未恢复成旧表引用（旧=" + DescribeList(snapshot.OldRandomizedTiles) + " 现=" + DescribeList(randomized as List<int>) + "）");
            }
            return issues;
        }

        private static string DescribeList(List<int>? list) => list == null ? "null" : "List(" + list.Count + ")";
    }
}
