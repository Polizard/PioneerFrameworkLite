using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 阶段二 S03 蓝图调试夹具（仅 DevMode 调试菜单调用，不属于生产玩法）：
    /// 创建“缺 4 张床 + 缺发动机 + 一个类型不符定义”的蓝图夹具，演示保存/导出/自动替换缺件/恢复缺失模组/捕获现有航天器/打开蓝图库。
    /// 缺失模组通过本地装饰探针模拟（只影响本演示会话的蓝图服务调用；恢复动作后清除隐藏集合并还原默认探针）。
    /// </summary>
    public static partial class StageTwoDebugActions
    {
        private const string BlueprintDemoId = "blueprint-s03-demo";
        private const string BlueprintDemoEngineDef = "PF_ShipPart_Thruster_Debug";
        private const string BlueprintDemoBedDef = "Bed";
        private const string BlueprintDemoWallDef = "Wall";
        private const string BlueprintDemoDeckDef = "Concrete";
        private const string BlueprintDemoHullDef = "PF_ShipPart_Debug_HullFrame";
        private const string BlueprintDemoTankDef = "PF_ShipPart_Tank_Debug";
        private const string BlueprintDemoMissingMod = "community.missingmod";

        /// <summary>演示用内容探针：在真实探针之上隐藏指定定义/模组（模拟未安装模组与已装模组内缺定义）。</summary>
        private sealed class BlueprintDemoProbe : IBlueprintContentProbe
        {
            public static readonly BlueprintDemoProbe Instance = new BlueprintDemoProbe();
            private readonly BlueprintGameContentProbe inner = BlueprintGameContentProbe.Shared;
            private readonly HashSet<string> hiddenDefs = new(StringComparer.Ordinal);
            private readonly HashSet<string> hiddenMods = new(StringComparer.Ordinal);

            public void HideDef(string defName) { if (!string.IsNullOrEmpty(defName)) hiddenDefs.Add(defName); }
            public void HideMod(string mod, params string[] defNames)
            {
                if (!string.IsNullOrEmpty(mod)) hiddenMods.Add(mod);
                foreach (string def in defNames) HideDef(def);
            }

            public void ClearHidden() { hiddenDefs.Clear(); hiddenMods.Clear(); }

            public bool IsSourceModLoaded(string sourceMod)
                => string.IsNullOrEmpty(sourceMod) || (!hiddenMods.Contains(sourceMod) && inner.IsSourceModLoaded(sourceMod));

            public bool DefExists(BlueprintDefKind kind, string defName)
                => !string.IsNullOrEmpty(defName) && !hiddenDefs.Contains(defName) && inner.DefExists(kind, defName);

            public bool DefTypeMatches(BlueprintDefKind kind, string defName)
                => !string.IsNullOrEmpty(defName) && !hiddenDefs.Contains(defName) && inner.DefTypeMatches(kind, defName);

            public BlueprintDefInfo Describe(BlueprintDefKind kind, string defName)
            {
                if (!string.IsNullOrEmpty(defName) && hiddenDefs.Contains(defName))
                    return new BlueprintDefInfo { defName = defName, kind = kind };
                return inner.Describe(kind, defName);
            }

            public IReadOnlyList<BlueprintDefInfo> Enumerate(BlueprintDefKind kind)
            {
                var list = new List<BlueprintDefInfo>();
                foreach (BlueprintDefInfo info in inner.Enumerate(kind))
                    if (info != null && (string.IsNullOrEmpty(info.defName) || !hiddenDefs.Contains(info.defName))) list.Add(info);
                return list;
            }
        }

        /// <summary>创建并保存 S03 缺依赖夹具（缺 4 张床 + 缺发动机 + 类型不符示例）。</summary>
        public static void BlueprintCreateMissingFixture()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            BlueprintDemoProbe probe = BlueprintDemoProbe.Instance;
            probe.ClearHidden();
            probe.HideMod(BlueprintDemoMissingMod, BlueprintDemoEngineDef);
            probe.HideDef(BlueprintDemoBedDef);
            BlueprintService.ContentProbe = probe;
            BlueprintDocument doc = BuildBlueprintDemoFixture();
            doc.RefreshDependencies(probe);
            BlueprintOperationResult added = BlueprintService.AddToLibrary(doc);
            Log.Message("[PFL 蓝图][演示] 夹具：" + added.message);
            LogBlueprintDemoPlan(doc, probe);
            Messages.Message("S03 蓝图夹具已加入蓝图库：4 张床缺定义、发动机缺模组（另含类型不符示例）。可继续「替换缺件」/「恢复缺失模组」/打开蓝图库。", MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>演示自动替换缺件：发动机替换为真实兼容件；床/类型不符项保持占位（日志给出原因）。</summary>
        public static void BlueprintReplaceMissingDemo()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            if (BlueprintService.GetBlueprint(BlueprintDemoId) == null) BlueprintCreateMissingFixture();
            BlueprintDemoProbe probe = BlueprintDemoProbe.Instance;
            BlueprintService.ContentProbe = probe;
            BlueprintBatchEditResult result = BlueprintService.ReplaceMissing(BlueprintDemoId, null, probe);
            Log.Message("[PFL 蓝图][演示] 自动替换缺件：" + result.message);
            foreach (BlueprintEditRecord c in result.changed)
                Log.Message("  替换 " + c.entryId + "：" + c.fromDefName + " -> " + c.toDefName + "（" + c.reason + "）");
            foreach (BlueprintEditRecord s in result.skipped)
                Log.Message("  未替换 " + s.entryId + "：" + s.reason);
            LogBlueprintDemoPlan(BlueprintService.GetBlueprint(BlueprintDemoId), probe);
            Messages.Message(result.message, result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>演示恢复缺失模组：只回填未替换/未修改的占位；已替换的发动机保留替代件。</summary>
        public static void BlueprintRestoreMissingDemo()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            if (BlueprintService.GetBlueprint(BlueprintDemoId) == null) BlueprintCreateMissingFixture();
            BlueprintDemoProbe probe = BlueprintDemoProbe.Instance;
            BlueprintService.ContentProbe = probe;
            probe.ClearHidden(); // 模拟缺失模组重新加载 / 已装模组定义回归
            BlueprintRestoreResult result = BlueprintService.RestoreDependencies(BlueprintDemoId, probe);
            Log.Message("[PFL 蓝图][演示] 恢复依赖：" + result.message);
            foreach (BlueprintRestoreItem item in result.restored) Log.Message("  已恢复 " + item.entryId + "：" + item.reason);
            foreach (BlueprintRestoreItem item in result.skipped) Log.Message("  不覆盖 " + item.entryId + "：" + item.reason);
            foreach (BlueprintRestoreItem item in result.stillMissing) Log.Message("  仍缺 " + item.entryId + "：" + item.reason);
            LogBlueprintDemoPlan(BlueprintService.GetBlueprint(BlueprintDemoId), probe);
            BlueprintService.ResetContentProbe();
            Messages.Message(result.message, MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>演示导出：把 S03 夹具写到 SaveDataFolder/PFLBlueprints/PF_Blueprint_S03Demo.json（UTF-8）。</summary>
        public static void BlueprintExportDemo()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            if (BlueprintService.GetBlueprint(BlueprintDemoId) == null) BlueprintCreateMissingFixture();
            string path = BlueprintDemoFilePath();
            BlueprintOperationResult result = BlueprintService.ExportToFile(BlueprintDemoId, path);
            Log.Message("[PFL 蓝图][演示] 导出：" + result.message);
            Messages.Message(result.message, result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>演示导入：从 PFLBlueprints/PF_Blueprint_S03Demo.json 导入并加入蓝图库。</summary>
        public static void BlueprintImportDemo()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            string path = BlueprintDemoFilePath();
            BlueprintImportResult result = BlueprintService.ImportFromFile(path, true, BlueprintDemoProbe.Instance);
            Log.Message("[PFL 蓝图][演示] 导入：" + result.message);
            if (result.success && result.document != null) LogBlueprintDemoPlan(result.document, BlueprintDemoProbe.Instance);
            Messages.Message(result.message, result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>从当前图飞船/空间站或首个设计草稿捕获蓝图（保存、连接、变换、结构分级；不含乘员/库存/燃料/损伤/进度）。</summary>
        public static void BlueprintCaptureDemo()
        {
            if (Current.Game == null) { Log.Warning("[PFL 蓝图][演示] 需要活动存档。"); return; }
            Map? map = Find.CurrentMap;
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? craft = map != null && registry != null
                ? registry.GetOnMap(map).Where(c => c != null && c.state != CraftState.Merged).OrderByDescending(c => !c.isBaseCraft).FirstOrDefault()
                : null;
            BlueprintCaptureResult result;
            if (craft != null)
            {
                result = BlueprintService.CaptureFromCraft(craft, map, null, true, BlueprintService.ContentProbe);
            }
            else
            {
                CraftDesign? design = CraftDesignStore.Instance?.AllDesigns.FirstOrDefault();
                if (design == null)
                {
                    Messages.Message("当前图没有航天器，也没有设计草稿可供捕获。", MessageTypeDefOf.RejectInput, false);
                    return;
                }
                result = BlueprintService.CaptureFromDesign(design, null, true, BlueprintService.ContentProbe);
            }
            Log.Message("[PFL 蓝图][演示] 捕获：" + result.message);
            if (result.document != null) LogBlueprintDemoPlan(result.document, BlueprintService.ContentProbe);
            Messages.Message(result.message, result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>打开蓝图库窗口（玩家入口）。</summary>
        public static void BlueprintOpenLibrary()
        {
            Window_BlueprintLibrary? window = BlueprintLibraryWindowLauncher.Open();
            if (window == null) Messages.Message("需要活动存档才能打开蓝图库。", MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>日志打印蓝图库与当前计划摘要（只读）。</summary>
        public static void BlueprintInspectLibrary()
        {
            if (Current.Game == null) return;
            IReadOnlyList<BlueprintDocument> docs = BlueprintService.ListBlueprints();
            Log.Message("[PFL 蓝图][演示] 蓝图库共 " + docs.Count + " 份：");
            foreach (BlueprintDocument doc in docs)
            {
                if (doc == null) continue;
                Log.Message("  " + doc.blueprintId + " | " + doc.name + " | 条目 " + doc.entries.Count + " | 依赖 " + doc.dependencies.Count);
                LogBlueprintDemoPlan(doc, BlueprintService.ContentProbe);
            }
        }

        private static string BlueprintDemoFilePath()
        {
            try { return Path.Combine(GenFilePaths.SaveDataFolderPath, "PFLBlueprints", "PF_Blueprint_S03Demo.json"); }
            catch { return Path.Combine(Path.GetTempPath(), "PF_Blueprint_S03Demo.json"); }
        }

        private static BlueprintDocument BuildBlueprintDemoFixture()
        {
            var doc = new BlueprintDocument
            {
                blueprintId = BlueprintDemoId,
                name = "S03 示例：缺 4 张床 + 缺发动机",
                sourceName = "调试夹具",
                author = "PFL 调试",
                description = "仅用于验收 S03：4 张床（已装模组内缺定义）、发动机（缺来源模组）、以及一个类型不符定义（Steel 当建筑）。不含乘员、库存、实际燃料、损伤或施工进度。",
                hull = new CraftHullSpec { instanceId = "hull", defName = BlueprintDemoHullDef, bounds = new Vector3(12f, 4f, 10f), hasMap = true, mapWidth = 8, mapHeight = 8 }
            };
            doc.entries.Add(new BlueprintEntry { entryId = "hull", kind = BlueprintEntryKind.Hull, originalDefName = BlueprintDemoHullDef, currentDefName = BlueprintDemoHullDef, displayName = "船体" });
            for (int x = 0; x < 2; x++)
            {
                for (int z = 0; z < 2; z++)
                {
                    doc.entries.Add(new BlueprintEntry
                    {
                        entryId = "terrain:" + x + ":" + z, kind = BlueprintEntryKind.Terrain,
                        originalDefName = BlueprintDemoDeckDef, currentDefName = BlueprintDemoDeckDef,
                        x = x, z = z, width = 1, height = 1, originalWidth = 1, originalHeight = 1
                    });
                }
            }
            doc.entries.Add(new BlueprintEntry
            {
                entryId = "wall", kind = BlueprintEntryKind.Building,
                originalDefName = BlueprintDemoWallDef, currentDefName = BlueprintDemoWallDef,
                originalCategory = "Structure", x = 0, z = 0, width = 1, height = 1, originalWidth = 1, originalHeight = 1,
                building = new CraftLayoutBuilding { x = 0, z = 0, width = 1, height = 1, defName = BlueprintDemoWallDef, rotation = 0, quality = -1 }
            });
            for (int i = 0; i < 4; i++)
            {
                doc.entries.Add(new BlueprintEntry
                {
                    entryId = "bed:" + i, kind = BlueprintEntryKind.Building,
                    originalDefName = BlueprintDemoBedDef, currentDefName = BlueprintDemoBedDef,
                    displayName = "示例床（缺定义）", sourceModName = "已装模组（演示中隐藏定义）",
                    originalCategory = "Furniture", originalTags = new List<string> { "Bed" },
                    originalWidth = 1, originalHeight = 5, width = 1, height = 5, x = i, z = 2,
                    originalConfig = "{\"demoBed\":true}", currentConfig = "{\"demoBed\":true}",
                    building = new CraftLayoutBuilding { x = i, z = 2, width = 1, height = 5, defName = BlueprintDemoBedDef, rotation = 0, quality = -1, config = "{\"demoBed\":true}" }
                });
            }
            doc.entries.Add(new BlueprintEntry
            {
                entryId = "steel-as-building", kind = BlueprintEntryKind.Building,
                originalDefName = "Steel", currentDefName = "Steel",
                displayName = "类型不符示例（Steel 原本是物品）",
                originalWidth = 1, originalHeight = 1, width = 1, height = 1, x = 3, z = 0,
                building = new CraftLayoutBuilding { x = 3, z = 0, width = 1, height = 1, defName = "Steel", rotation = 0, quality = -1 }
            });
            doc.entries.Add(new BlueprintEntry
            {
                entryId = "engine", kind = BlueprintEntryKind.Part,
                originalDefName = BlueprintDemoEngineDef, currentDefName = BlueprintDemoEngineDef,
                sourceMod = BlueprintDemoMissingMod, sourceModName = "社区发动机模组（演示中视为未安装）",
                displayName = "示例发动机（缺来源模组）",
                originalCategory = "thruster", originalSizeX = 2f, originalSizeY = 4f, originalSizeZ = 2f,
                originalWidth = 2, originalHeight = 2, width = 2, height = 2, stageId = 0, blockId = 0,
                part = new PartPlacement { instanceId = "engine", defName = BlueprintDemoEngineDef, stageId = 0, blockId = 0 }
            });
            doc.entries.Add(new BlueprintEntry
            {
                entryId = "tank", kind = BlueprintEntryKind.Part,
                originalDefName = BlueprintDemoTankDef, currentDefName = BlueprintDemoTankDef,
                displayName = "示例储罐",
                originalCategory = "tank", originalSizeX = 2f, originalSizeY = 2f, originalSizeZ = 2f,
                originalWidth = 2, originalHeight = 2, width = 2, height = 2, stageId = 0, blockId = 0,
                part = new PartPlacement { instanceId = "tank", defName = BlueprintDemoTankDef, stageId = 0, blockId = 0, localPosition = new Vector3(2f, 0f, 0f) }
            });
            doc.RecomputeExtent();
            doc.SyncStages();
            return doc;
        }

        private static void LogBlueprintDemoPlan(BlueprintDocument? doc, IBlueprintContentProbe probe)
        {
            if (doc == null) return;
            BlueprintPlanResult plan = BlueprintService.GetBuildPlan(doc.blueprintId, null, probe: probe);
            Log.Message("[PFL 蓝图][演示] 计划（无地图输入未校验）：" + plan.message);
            if (plan.plan == null) return;
            foreach (BlueprintBuildStep step in plan.plan.steps)
                Log.Message("  [" + step.status + "] " + step.entryId + "（" + BlueprintDependencyRules.KindLabel(step.kind) + " / " + step.currentDefName + "）" + (step.canStart ? " 可开工" : " " + step.reason));
        }
    }
}
