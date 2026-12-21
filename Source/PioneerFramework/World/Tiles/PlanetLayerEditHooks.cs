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
    /// 同层瓦片增删（World/Tiles 子系统）的持久化接点。
    ///
    /// P0 阶段**只装探针**：在 <c>PlanetLayer.ExposeData</c> 与 <c>PlanetLayer.ExposeBody</c> 上各挂
    /// 一个前缀 + 一个后缀，只读/只打日志，不改任何层状态。要回答计划 §七/§十 的两个问题：
    ///   1. LoadingVars 的 <c>ExposeData</c> 前缀能否用 <c>Scribe_Values.Look</c> **先读到**
    ///      "追加在层节点末尾"的子字段（在原版读 def / layerId 之前）；读的那一刻 def / layerId 是否可用。
    ///   2. <c>ExposeBody</c>（PlanetLayer 的 internal virtual，SurfaceLayer 重写里第一句是
    ///      <c>base.ExposeBody()</c>）的前缀/后缀，能否插在 <c>tileBiome</c> 与 SurfaceLayer
    ///      各数组被读之前——用"读前是 null、读后非 null"的字段状态证明先后。
    ///
    /// 写模式（Saving）时在**层节点末尾**追加探针字段 <see cref="ProbeField"/>（值恒为 <see cref="ProbeValue"/>），
    /// 供下一次读档验证问题 1。探针字段只是验证手段；正式持久化（编辑日志）属 P4，本轮不做。
    /// 安装方式：[StaticConstructorOnStartup]，游戏启动即装（默认安装）。
    /// 日志前缀：<c>[PFL Tiles/P0]</c>。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class PlanetLayerEditHooks
    {
        /// <summary>探针字段名（追加在层节点末尾；老档没有它就是"没读到"）。</summary>
        internal const string ProbeField = "pflTilesProbe";

        /// <summary>探针字段的值（固定字符串，便于在存档里 grep 与在日志里比对）。</summary>
        internal const string ProbeValue = "p0";

        private const string HarmonyId = "PioneerFrameworkLite.Tiles";
        private const string LogPrefix = "[PFL Tiles/P0] ";

        /// <summary>PlanetLayer.tileBiome（private byte[]）——读前 null、读后非 null 的证据字段。</summary>
        private static readonly FieldInfo? TileBiomeField = AccessTools.Field(typeof(PlanetLayer), "tileBiome");

        /// <summary>SurfaceLayer 自己声明的 byte[] 字段（16 个存档缓冲）——用来数"读前有几个非空"。</summary>
        private static readonly FieldInfo[] SurfaceByteArrayFields = CollectSurfaceByteArrayFields();

        static PlanetLayerEditHooks()
        {
            Harmony harmony = new Harmony(HarmonyId);
            MethodInfo exposeData = AccessTools.Method(typeof(PlanetLayer), nameof(PlanetLayer.ExposeData))
                ?? throw new MissingMethodException(typeof(PlanetLayer).FullName, nameof(PlanetLayer.ExposeData));
            MethodInfo exposeBody = AccessTools.Method(typeof(PlanetLayer), "ExposeBody")
                ?? throw new MissingMethodException(typeof(PlanetLayer).FullName, "ExposeBody");
            // 前缀 Priority.First：保证在别的 ExposeData 前缀（例如人工表面读存档头）之前跑；
            // 后缀 Priority.Last：保证在原版写完/读完之后跑（追加字段落在层节点末尾）。
            harmony.Patch(exposeData,
                prefix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeDataPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeDataPostfix)) { priority = Priority.Last });
            harmony.Patch(exposeBody,
                prefix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeBodyPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(ExposeBodyPostfix)) { priority = Priority.Last });
            // 世界换新/读档完成（World.FinalizeInit）后清空扩展点注册表：迁移器/参与者可能持有旧世界的对象。
            MethodInfo worldFinalize = AccessTools.Method(typeof(World), nameof(World.FinalizeInit), new[] { typeof(bool) })
                ?? throw new MissingMethodException(typeof(World).FullName, nameof(World.FinalizeInit));
            harmony.Patch(worldFinalize, postfix: new HarmonyMethod(typeof(PlanetLayerEditHooks), nameof(WorldFinalizeInitPostfix)));
        }

        /// <summary>清空 <see cref="PlanetTileEditExtensions"/> 的迁移器/参与者注册（静态注册表；见 §19 生命周期说明）。</summary>
        private static void WorldFinalizeInitPostfix()
        {
            PlanetTileEditExtensions.Reset();
        }

        private static FieldInfo[] CollectSurfaceByteArrayFields()
        {
            List<FieldInfo> list = new List<FieldInfo>();
            foreach (FieldInfo field in typeof(SurfaceLayer).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType == typeof(byte[]))
                {
                    list.Add(field);
                }
            }
            return list.ToArray();
        }

        // ── ExposeData：问题 1 ─────────────────────────────────────────────

        [HarmonyPriority(Priority.First)]
        private static void ExposeDataPrefix(PlanetLayer __instance)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            string probe = string.Empty;
            Scribe_Values.Look(ref probe, ProbeField, string.Empty);
            Log.Message(LogPrefix + "ExposeData 前缀 mode=" + Scribe.mode
                        + " type=" + __instance.GetType().Name
                        + " 读回" + ProbeField + "=[" + probe + "]"
                        + "（空串=没有这个子节点/没读到）"
                        + " 此刻 def=" + (__instance.Def?.defName ?? "null")
                        + " layerId=" + __instance.LayerID.ToString(CultureInfo.InvariantCulture)
                        + " TilesCount=" + __instance.TilesCount.ToString(CultureInfo.InvariantCulture));
        }

        [HarmonyPriority(Priority.Last)]
        private static void ExposeDataPostfix(PlanetLayer __instance)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                string probe = ProbeValue;
                Scribe_Values.Look(ref probe, ProbeField, string.Empty);
                Log.Message(LogPrefix + "ExposeData 后缀(Saving) type=" + __instance.GetType().Name
                            + " def=" + (__instance.Def?.defName ?? "null")
                            + " 已追加 " + ProbeField + "=[" + ProbeValue + "] 到层节点末尾");
                return;
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Log.Message(LogPrefix + "ExposeData 后缀(已读完) type=" + __instance.GetType().Name
                            + " def=" + (__instance.Def?.defName ?? "null")
                            + " layerId=" + __instance.LayerID.ToString(CultureInfo.InvariantCulture)
                            + " TilesCount=" + __instance.TilesCount.ToString(CultureInfo.InvariantCulture)
                            + " tiles=" + __instance.Tiles.Count.ToString(CultureInfo.InvariantCulture));
            }
        }

        // ── ExposeBody：问题 2 ─────────────────────────────────────────────

        [HarmonyPriority(Priority.First)]
        private static void ExposeBodyPrefix(PlanetLayer __instance)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            Log.Message(LogPrefix + "ExposeBody 前缀(数组读取之前) type=" + __instance.GetType().Name + " " + DescribeArrays(__instance));
        }

        [HarmonyPriority(Priority.Last)]
        private static void ExposeBodyPostfix(PlanetLayer __instance)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            Log.Message(LogPrefix + "ExposeBody 后缀(base 已返回、本层后续读取之前) type=" + __instance.GetType().Name + " " + DescribeArrays(__instance));
        }

        /// <summary>tileBiome 与 SurfaceLayer 各 byte[] 缓冲的当前状态（null = 还没读）。</summary>
        private static string DescribeArrays(PlanetLayer layer)
        {
            object? biome = TileBiomeField?.GetValue(layer);
            int biomeLength = biome is byte[] bytes ? bytes.Length : -1;
            int declared = 0;
            int nonNull = 0;
            if (layer is SurfaceLayer)
            {
                foreach (FieldInfo field in SurfaceByteArrayFields)
                {
                    declared++;
                    if (field.GetValue(layer) is byte[] array && array.Length > 0)
                    {
                        nonNull++;
                    }
                }
            }
            return "tileBiome=" + (biome == null ? "null" : "len" + biomeLength.ToString(CultureInfo.InvariantCulture))
                 + " Surface数组非空=" + nonNull.ToString(CultureInfo.InvariantCulture) + "/" + declared.ToString(CultureInfo.InvariantCulture);
        }

        // ── 层概况：实测 TilesCount 与 PlanetLayers ────────────────────────

        /// <summary>
        /// 调试动作（开发者模式 → PFL 菜单）：把所有 PlanetLayer 的类型/def/LayerID/TilesCount/数组长度
        /// 打进一行日志（只读）。用来实测各层格数，并确认 PlanetLayers 这到底是什么集合。
        /// </summary>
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
                  .Append("]");
            }
            sb.Append(" 共").Append(count.ToString(CultureInfo.InvariantCulture)).Append("层");
            Log.Message(sb.ToString());
        }
    }
}
