// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：9c6e53c
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 同层瓦片增删（World/Tiles 子系统）的持久化接点（P4b；替换 P0 的只读探针）。
    ///
    /// 挂点（均默认安装，[StaticConstructorOnStartup]）：
    /// <list type="bullet">
    /// <item><c>PlanetLayer.ExposeData</c> 前缀（Priority.First）：读档 LoadingVars 时最先用 <c>Scribe_Values.Look</c>
    /// 按名读追加字段 <c>pflLayerTiles</c>（此刻 def/layerId 尚不可用 ⇒ pending 以 **PlanetLayer 实例**为键）；
    /// 没有该字段（旧档 / 未编辑层）→ 什么都不做。</item>
    /// <item><c>PlanetLayer.ExposeBody</c> 前缀（Priority.First，在原版读 tileBiome 与 SurfaceLayer 16 数组之前）：
    /// 有 pending → 在刚由原版 <c>InitializeLayer()</c> 建好的基线几何上重放编辑日志并直接把最终几何装进层。</item>
    /// <item><c>PlanetLayer.ExposeData</c> 后缀（Priority.Last）：Saving 时**仅对已编辑的层**在层节点末尾追加
    /// <c>pflLayerTiles</c>（未编辑层一个字段都不写）；LoadingVars 结束时用真实层重算 GeometryHash/StateHash 与存档值比对。</item>
    /// <item><c>World.FinalizeInit(bool)</c> 后缀：清空扩展点注册表 + 清理旧世界残留 + WorldPathGrid/WorldReachability 数组长度安全网。</item>
    /// </list>
    /// 业务逻辑都在 <see cref="PlanetLayerTilesPersistence"/>；本类只做 Harmony 转发（并保留一个只读调试动作"层概况"）。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class PlanetLayerEditHooks
    {
        private const string HarmonyId = "PioneerFrameworkLite.Tiles";
        private const string LogPrefix = "[lmilk] 瓦片编辑 ";

        static PlanetLayerEditHooks()
        {
            Harmony harmony = new Harmony(HarmonyId);
            MethodInfo exposeData = AccessTools.Method(typeof(PlanetLayer), nameof(PlanetLayer.ExposeData))
                ?? throw new MissingMethodException(typeof(PlanetLayer).FullName, nameof(PlanetLayer.ExposeData));
            MethodInfo exposeBody = AccessTools.Method(typeof(PlanetLayer), "ExposeBody")
                ?? throw new MissingMethodException(typeof(PlanetLayer).FullName, "ExposeBody");
            // 前缀 Priority.First：保证在别的 ExposeData 前缀之前跑；后缀 Priority.Last：保证在原版写完/读完之后跑
            // （追加字段落在层节点末尾；读档终检在 RawDataToTiles 之后）。
            harmony.Patch(exposeData,
                prefix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeDataPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeDataPostfix)) { priority = Priority.Last });
            harmony.Patch(exposeBody,
                prefix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeBodyPrefix)) { priority = Priority.First });
            // 世界换新/读档完成（World.FinalizeInit）后清空扩展点注册表并做持久化收尾。
            MethodInfo worldFinalize = AccessTools.Method(typeof(World), nameof(World.FinalizeInit), new[] { typeof(bool) })
                ?? throw new MissingMethodException(typeof(World).FullName, nameof(World.FinalizeInit));
            harmony.Patch(worldFinalize, postfix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(WorldFinalizeInitPostfix)));
            Log.Message(LogPrefix + "持久化钩子已安装（已编辑层保存追加字段 " + PlanetLayerTilesPersistence.FieldName + "；未编辑层/旧档不写不读，走原版）");
        }

        private static void WorldFinalizeInitPostfix()
        {
            PlanetTileEditExtensions.Reset();
            PlanetLayerTilesPersistence.OnWorldFinalizeInit();
        }

        // ── ExposeData ──

        [HarmonyPriority(Priority.First)]
        private static void ExposeDataPrefix(PlanetLayer __instance)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            string payload = string.Empty;
            Scribe_Values.Look(ref payload, PlanetLayerTilesPersistence.FieldName, string.Empty);
            PlanetLayerTilesPersistence.OnExposeDataPrefix(__instance, payload);
        }

        [HarmonyPriority(Priority.Last)]
        private static void ExposeDataPostfix(PlanetLayer __instance)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                string payload = PlanetLayerTilesPersistence.BuildPayloadForSaving(__instance);
                if (payload.Length == 0)
                {
                    return; // 未编辑层：一个字段都不写（原版 XML 保持原样）
                }
                string value = payload;
                Scribe_Values.Look(ref value, PlanetLayerTilesPersistence.FieldName, string.Empty, forceSave: true);
                return;
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                PlanetLayerTilesPersistence.OnExposeDataPostfix(__instance);
            }
        }

        // ── ExposeBody ──

        [HarmonyPriority(Priority.First)]
        private static void ExposeBodyPrefix(PlanetLayer __instance)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            PlanetLayerTilesPersistence.OnExposeBodyPrefix(__instance);
        }

        // ── 调试动作：层概况（只读；开发者菜单手动触发，不在启动/存档时打印）──

        [LudeonTK.DebugAction("PFL", "瓦片 P0·层概况", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugLayersOverview()
        {
            if (Find.WorldGrid == null)
            {
                Log.Warning(LogPrefix + "层概况：WorldGrid 为空");
                return;
            }
            StringBuilder sb = new StringBuilder(LogPrefix + "层概况：");
            int count = 0;
            foreach (KeyValuePair<int, PlanetLayer> pair in Find.WorldGrid.PlanetLayers)
            {
                PlanetLayer layer = pair.Value;
                count++;
                sb.Append(" [key=").Append(pair.Key.ToString(CultureInfo.InvariantCulture))
                  .Append(" id=").Append(layer.LayerID.ToString(CultureInfo.InvariantCulture))
                  .Append(" type=").Append(layer.GetType().Name)
                  .Append(" def=").Append(layer.Def?.defName ?? "null")
                  .Append(" TilesCount=").Append(layer.TilesCount.ToString(CultureInfo.InvariantCulture))
                  .Append(" tiles=").Append(layer.Tiles.Count.ToString(CultureInfo.InvariantCulture))
                  .Append(" verts=").Append(layer.UnsafeVerts.IsCreated ? layer.UnsafeVerts.Length.ToString(CultureInfo.InvariantCulture) : "-1")
                  .Append(" vOffsets=").Append(layer.UnsafeTileIDToVerts_offsets.IsCreated ? layer.UnsafeTileIDToVerts_offsets.Length.ToString(CultureInfo.InvariantCulture) : "-1")
                  .Append(" nVals=").Append(layer.UnsafeTileIDToNeighbors_values.IsCreated ? layer.UnsafeTileIDToNeighbors_values.Length.ToString(CultureInfo.InvariantCulture) : "-1")
                  .Append(" radius=").Append(layer.Radius.ToString("F1", CultureInfo.InvariantCulture))
                  .Append(" root=").Append(layer.IsRootSurface ? "true" : "false")
                  .Append(" 已编辑=").Append(PlanetLayerTilesPersistence.IsEdited(layer) ? "是" : "否")
                  .Append(" 日志步数=").Append(PlanetLayerTilesPersistence.StepCount(layer).ToString(CultureInfo.InvariantCulture))
                  .Append("]");
            }
            sb.Append(" 共").Append(count.ToString(CultureInfo.InvariantCulture)).Append("层");
            Log.Message(sb.ToString());
        }
    }
}
