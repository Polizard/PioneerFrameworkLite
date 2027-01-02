using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 运行时内容探针：从已加载 Mod 列表与 DefDatabase 判定来源模组/定义存在/类型匹配，并为替代候选提供
    /// ShipPartDef（类别/接口/尺寸）与建筑（占地/类别/标签）描述。纯核测试用假探针，不依赖本类。
    /// </summary>
    public sealed class BlueprintGameContentProbe : IBlueprintContentProbe
    {
        public static readonly BlueprintGameContentProbe Shared = new BlueprintGameContentProbe();

        public bool IsSourceModLoaded(string sourceMod)
        {
            if (string.IsNullOrEmpty(sourceMod)) return true;
            try
            {
                List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
                if (mods == null) return false;
                for (int i = 0; i < mods.Count; i++)
                {
                    ModContentPack m = mods[i];
                    if (m == null) continue;
                    if (string.Equals(m.PackageId, sourceMod, StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(m.Name, sourceMod, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        public bool DefExists(BlueprintDefKind kind, string defName) => FindAnyDef(defName) != null;

        public bool DefTypeMatches(BlueprintDefKind kind, string defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            try { return ExpectedDef(kind, defName) != null; }
            catch { return false; }
        }

        private static Def? FindAnyDef(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            try
            {
                Def? d = DefDatabase<ShipPartDef>.GetNamedSilentFail(defName);
                if (d != null) return d;
                d = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (d != null) return d;
                d = DefDatabase<TerrainDef>.GetNamedSilentFail(defName);
                if (d != null) return d;
                d = DefDatabase<RoofDef>.GetNamedSilentFail(defName);
                if (d != null) return d;
            }
            catch { }
            return null;
        }

        private static Def? ExpectedDef(BlueprintDefKind kind, string defName)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            switch (kind)
            {
                case BlueprintDefKind.ShipPart:
                    return DefDatabase<ShipPartDef>.GetNamedSilentFail(defName);
                case BlueprintDefKind.Building:
                {
                    ThingDef? d = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    return d != null && d.category == ThingCategory.Building && d.building != null ? d : null;
                }
                case BlueprintDefKind.Terrain:
                    return DefDatabase<TerrainDef>.GetNamedSilentFail(defName);
                case BlueprintDefKind.Roof:
                    return DefDatabase<RoofDef>.GetNamedSilentFail(defName);
                case BlueprintDefKind.Stuff:
                {
                    ThingDef? d = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    return d != null && d.IsStuff ? d : null;
                }
                default:
                    return null;
            }
        }

        public BlueprintDefInfo Describe(BlueprintDefKind kind, string defName)
        {
            var info = new BlueprintDefInfo { defName = defName ?? "", kind = kind };
            if (string.IsNullOrEmpty(defName)) return info;
            Def? any = FindAnyDef(defName);
            info.exists = any != null;
            info.typeMatches = DefTypeMatches(kind, defName);
            Def? expected = ExpectedDef(kind, defName);
            Def? source = expected ?? any;
            if (source != null)
            {
                info.actualTypeName = source.GetType().Name;
                info.displayName = source.label ?? defName;
                ModContentPack? mod = source.modContentPack;
                if (mod != null)
                {
                    info.sourceMod = mod.PackageId ?? "";
                    info.sourceModName = mod.Name ?? "";
                }
            }
            if (expected == null) return info;
            switch (kind)
            {
                case BlueprintDefKind.ShipPart:
                {
                    ShipPartDef sp = (ShipPartDef)expected;
                    info.category = sp.category ?? "";
                    info.sizeX = sp.boundsX;
                    info.sizeY = sp.boundsY;
                    info.sizeZ = sp.boundsZ;
                    info.width = Math.Max(1, (int)MathF.Ceiling(sp.boundsX));
                    info.height = Math.Max(1, (int)MathF.Ceiling(sp.boundsZ));
                    if (sp.interfaces != null)
                    {
                        foreach (CraftPartInterfaceDef iface in sp.interfaces)
                        {
                            if (iface == null) continue;
                            info.interfaceIds.Add(iface.id ?? "");
                            info.interfaceKinds.Add((iface.id ?? "") + ":" + (int)iface.kind);
                        }
                    }
                    if (sp.capabilityTags != null)
                        foreach (string tag in sp.capabilityTags) if (!string.IsNullOrEmpty(tag)) info.tags.Add(tag);
                    break;
                }
                case BlueprintDefKind.Building:
                {
                    ThingDef td = (ThingDef)expected;
                    info.category = td.designationCategory != null ? (td.designationCategory.defName ?? "") : td.category.ToString();
                    if (td.building != null && td.building.buildingTags != null) info.tags.AddRange(td.building.buildingTags);
                    info.width = Math.Max(1, td.size.x);
                    info.height = Math.Max(1, td.size.z);
                    info.rotatable = td.rotatable;
                    break;
                }
                case BlueprintDefKind.Stuff:
                    info.category = "stuff";
                    info.rotatable = true;
                    break;
                default:
                    break;
            }
            return info;
        }

        public IReadOnlyList<BlueprintDefInfo> Enumerate(BlueprintDefKind kind)
        {
            var list = new List<BlueprintDefInfo>();
            try
            {
                switch (kind)
                {
                    case BlueprintDefKind.ShipPart:
                        foreach (ShipPartDef d in DefDatabase<ShipPartDef>.AllDefsListForReading)
                        {
                            if (d == null || string.IsNullOrEmpty(d.defName)) continue;
                            BlueprintDefInfo i = Describe(kind, d.defName);
                            if (i.typeMatches) list.Add(i);
                        }
                        break;
                    case BlueprintDefKind.Building:
                        foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                        {
                            if (d == null || string.IsNullOrEmpty(d.defName)) continue;
                            if (d.category != ThingCategory.Building || d.building == null || d.blueprintDef == null) continue;
                            BlueprintDefInfo i = Describe(kind, d.defName);
                            if (i.typeMatches) list.Add(i);
                        }
                        break;
                    case BlueprintDefKind.Stuff:
                        foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                        {
                            if (d == null || string.IsNullOrEmpty(d.defName) || !d.IsStuff) continue;
                            BlueprintDefInfo i = Describe(kind, d.defName);
                            if (i.typeMatches) list.Add(i);
                        }
                        break;
                    case BlueprintDefKind.Terrain:
                        foreach (TerrainDef d in DefDatabase<TerrainDef>.AllDefsListForReading)
                        {
                            if (d == null || string.IsNullOrEmpty(d.defName)) continue;
                            BlueprintDefInfo i = Describe(kind, d.defName);
                            if (i.typeMatches) list.Add(i);
                        }
                        break;
                    case BlueprintDefKind.Roof:
                        foreach (RoofDef d in DefDatabase<RoofDef>.AllDefsListForReading)
                        {
                            if (d == null || string.IsNullOrEmpty(d.defName)) continue;
                            BlueprintDefInfo i = Describe(kind, d.defName);
                            if (i.typeMatches) list.Add(i);
                        }
                        break;
                }
            }
            catch { }
            return list;
        }
    }

    /// <summary>设施检查提供者（子模组）：返回 null/空 = 通过；非空 = 阻塞原因。未注册时施工计划会标记“设施未校验”。</summary>
    public interface IBlueprintFacilityProvider
    {
        string? CheckFacility(BlueprintEntry entry, Map map);
    }

    /// <summary>建筑子模组配置的捕获提供者：只读捕获（不复制库存/燃料/损伤），用于保留“原配置”供预览与恢复。</summary>
    public interface IBlueprintBuildingConfigProvider
    {
        bool TryCaptureConfig(Thing thing, out string config);
    }

    public static class BlueprintFacilityProviders
    {
        private static readonly List<IBlueprintFacilityProvider> providers = new();

        public static IReadOnlyList<IBlueprintFacilityProvider> Providers => providers;

        public static void Register(IBlueprintFacilityProvider provider)
        {
            if (provider != null && !providers.Contains(provider)) providers.Add(provider);
        }

        public static bool Unregister(IBlueprintFacilityProvider provider) => provider != null && providers.Remove(provider);

        public static void Clear() => providers.Clear();
    }

    public static class BlueprintBuildingConfigProviders
    {
        private static readonly List<IBlueprintBuildingConfigProvider> providers = new();

        public static IReadOnlyList<IBlueprintBuildingConfigProvider> Providers => providers;

        public static void Register(IBlueprintBuildingConfigProvider provider)
        {
            if (provider != null && !providers.Contains(provider)) providers.Add(provider);
        }

        public static bool Unregister(IBlueprintBuildingConfigProvider provider) => provider != null && providers.Remove(provider);

        public static void Clear() => providers.Clear();

        /// <summary>采集建筑子模组配置；第一个返回非空配置的提供者生效；异常隔离并记日志。</summary>
        public static string Collect(Thing thing)
        {
            if (thing == null) return "";
            for (int i = 0; i < providers.Count; i++)
            {
                try
                {
                    if (providers[i].TryCaptureConfig(thing, out string config) && !string.IsNullOrEmpty(config)) return config;
                }
                catch (Exception e)
                {
                    Log.Warning("[PFL 蓝图] 建筑配置提供者 " + providers[i].GetType().Name + " 失败，已隔离：" + e.Message);
                }
            }
            return "";
        }
    }

    /// <summary>
    /// 蓝图库（GameComponent，随存档持久化）：每个蓝图以版本化 JSON 字符串存档，读档后重建并做规范化。
    /// 跨存档/社区分享通过 BlueprintService.ExportToFile / ImportFromFile 走文件路径。
    /// </summary>
    public sealed class CraftBlueprintLibrary : GameComponent
    {
        private List<BlueprintDocument> blueprints = new();
        private List<string>? savedJson = new();
        private int nextNumber = 1;

        public CraftBlueprintLibrary(Game game) { }

        public IReadOnlyList<BlueprintDocument> All => blueprints;

        public static CraftBlueprintLibrary? Instance => Current.Game?.GetComponent<CraftBlueprintLibrary>();

        public static CraftBlueprintLibrary Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftBlueprintLibrary requires Current.Game.");
            CraftBlueprintLibrary? lib = game.GetComponent<CraftBlueprintLibrary>();
            if (lib == null)
            {
                lib = new CraftBlueprintLibrary(game);
                game.components.Add(lib);
            }
            return lib;
        }

        public BlueprintDocument? Get(string? blueprintId)
        {
            if (string.IsNullOrEmpty(blueprintId)) return null;
            for (int i = 0; i < blueprints.Count; i++)
                if (blueprints[i] != null && blueprints[i].blueprintId == blueprintId) return blueprints[i];
            return null;
        }

        /// <summary>加入蓝图库；空 id 自动分配，同 id 覆盖（用于导入更新）。</summary>
        public BlueprintDocument Add(BlueprintDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (string.IsNullOrEmpty(document.blueprintId)) document.blueprintId = "blueprint-" + nextNumber++;
            document.revision = Math.Max(1, document.revision);
            for (int i = 0; i < blueprints.Count; i++)
            {
                if (blueprints[i] != null && blueprints[i].blueprintId == document.blueprintId)
                {
                    blueprints[i] = document;
                    return document;
                }
            }
            blueprints.Add(document);
            return document;
        }

        public bool Remove(string? blueprintId)
        {
            if (string.IsNullOrEmpty(blueprintId)) return false;
            for (int i = 0; i < blueprints.Count; i++)
            {
                if (blueprints[i] != null && blueprints[i].blueprintId == blueprintId)
                {
                    blueprints.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public void Clear() => blueprints.Clear();

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                savedJson = new List<string>();
                foreach (BlueprintDocument doc in blueprints)
                {
                    if (doc == null) continue;
                    try { savedJson.Add(BlueprintJson.Serialize(doc, false)); }
                    catch (Exception e) { Log.Warning("[PFL 蓝图] 保存蓝图 " + doc.blueprintId + " 失败：" + e.Message); }
                }
            }
            Scribe_Collections.Look(ref savedJson, "PF_blueprintJson", LookMode.Value);
            Scribe_Values.Look(ref nextNumber, "PF_nextBlueprintNumber", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                blueprints = new List<BlueprintDocument>();
                if (savedJson != null)
                {
                    foreach (string json in savedJson)
                    {
                        if (!BlueprintJson.TryDeserialize(json, out BlueprintDocument? doc, out string message) || doc == null)
                        {
                            Log.Warning("[PFL 蓝图] 读档跳过一条损坏蓝图：" + message);
                            continue;
                        }
                        blueprints.Add(doc);
                    }
                }
                savedJson = new List<string>();
                nextNumber = Math.Max(1, nextNumber);
            }
        }

        public override void StartedNewGame()
        {
            blueprints.Clear();
            savedJson = new List<string>();
            nextNumber = 1;
        }
    }

    // ── 服务结果对象（失败不抛给玩家：success + 可读 message/reason）──
    public sealed class BlueprintCaptureResult
    {
        public bool success;
        public string message = "";
        public string blueprintId = "";
        public BlueprintDocument? document;
        public BlueprintDependencyReport? report;
        public bool addedToLibrary;
    }

    public sealed class BlueprintOperationResult
    {
        public bool success;
        public string message = "";
    }

    public sealed class BlueprintImportResult
    {
        public bool success;
        public string message = "";
        public string filePath = "";
        public BlueprintDocument? document;
        public BlueprintDependencyReport? report;
        public bool addedToLibrary;
    }

    public sealed class BlueprintDependencyResult
    {
        public bool success;
        public string message = "";
        public string blueprintId = "";
        public BlueprintDependencyReport? report;
    }

    public sealed class BlueprintPlanResult
    {
        public bool success;
        public string message = "";
        public BlueprintBuildPlan? plan;
        public BlueprintDependencyReport? report;
    }

    public sealed class BlueprintPlaceholderPreview
    {
        public string blueprintId = "";
        public string name = "";
        public List<BlueprintBuildStep> placeholders = new();
        public int startableCount;
        public bool predictionIncomplete;
        public List<string> missingInputs = new();
        public string summary = "";
        public BlueprintDependencyReport? report;
    }

    public sealed class BlueprintPreviewResult
    {
        public bool success;
        public string message = "";
        public BlueprintPlaceholderPreview? preview;
    }

    public sealed class BlueprintDesignResult
    {
        public bool success;
        public string message = "";
        public CraftDesign? design;
        public BlueprintBuildPlan? plan;
    }

    public sealed class BlueprintPlacementStepResult
    {
        public string entryId = "";
        public BlueprintEntryKind kind;
        public BlueprintEntryStatus status;
        public int order;
        public string defName = "";
        public int rotation;
        public bool hasCell;
        public IntVec3 cell;
        public bool placed;
        public bool wouldPlace;
        public bool skipped;
        public bool failed;
        public string reason = "";
    }

    public sealed class BlueprintPlacementReport
    {
        public bool success;
        public string message = "";
        public bool preview;
        public List<BlueprintPlacementStepResult> steps = new();
        public List<string> notes = new();
        public int placed;
        public int wouldPlace;
        public int skipped;
        public int failed;
        public int nextIndex;
    }

    /// <summary>
    /// 阶段二 §2 蓝图的运行时入口（S03）：捕获/导出/导入/库管理/依赖刷新/替换移除/恢复/施工计划/占位预览/
    /// 以及逐步放置内部蓝图（地形/建筑通过原版 GenConstruct 校验并放置，不绕过承重等原版规则；屋顶由原版自动屋顶处理，
    /// 外部 Part 由船坞/总装安装）。所有方法失败返回可读结果，不向玩家抛异常。
    /// </summary>
    public static class BlueprintService
    {
        private static IBlueprintContentProbe contentProbe = BlueprintGameContentProbe.Shared;

        /// <summary>当前内容探针（默认 = 已加载 Mod + DefDatabase；调试夹具可临时替换为模拟探针）。</summary>
        public static IBlueprintContentProbe ContentProbe
        {
            get => contentProbe;
            set => contentProbe = value ?? BlueprintGameContentProbe.Shared;
        }

        public static void ResetContentProbe() => contentProbe = BlueprintGameContentProbe.Shared;

        /// <summary>从设计捕获时默认甲板地形（优先真实存在的可建造地形）。</summary>
        public static string DefaultDeckTerrainDefName()
        {
            string[] names = { "MetalTile", "Concrete", "PFL_ShipDeck", "PFL_ShipFloor" };
            foreach (string name in names)
            {
                try
                {
                    TerrainDef? d = DefDatabase<TerrainDef>.GetNamedSilentFail(name);
                    if (d != null) return d.defName;
                }
                catch { }
            }
            return "Concrete";
        }

        public static BlueprintDocument? GetBlueprint(string? blueprintId)
            => CraftBlueprintLibrary.Instance?.Get(blueprintId);

        public static IReadOnlyList<BlueprintDocument> ListBlueprints()
        {
            CraftBlueprintLibrary? lib = CraftBlueprintLibrary.Instance;
            return lib != null ? lib.All : Array.Empty<BlueprintDocument>();
        }

        public static BlueprintOperationResult DeleteBlueprint(string blueprintId)
        {
            var result = new BlueprintOperationResult();
            try
            {
                CraftBlueprintLibrary? lib = CraftBlueprintLibrary.Instance;
                if (lib == null) { result.message = "当前没有蓝图库（需要活动存档）。"; return result; }
                if (!lib.Remove(blueprintId)) { result.message = "找不到蓝图：" + (blueprintId ?? ""); return result; }
                result.success = true;
                result.message = "已删除蓝图：" + blueprintId;
                return result;
            }
            catch (Exception e) { result.message = "删除蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintOperationResult AddToLibrary(BlueprintDocument document)
        {
            var result = new BlueprintOperationResult();
            if (document == null) { result.message = "没有可加入蓝图库的蓝图。"; return result; }
            result.success = TryAddToLibrary(document, out string message);
            result.message = message;
            return result;
        }

        private static bool TryAddToLibrary(BlueprintDocument document, out string message)
        {
            message = "";
            try
            {
                CraftBlueprintLibrary? lib = CraftBlueprintLibrary.Instance;
                if (lib == null && Current.Game != null) lib = CraftBlueprintLibrary.Require();
                if (lib == null) { message = "当前没有可用的蓝图库（需要活动存档）。"; return false; }
                BlueprintDocument stored = lib.Add(document);
                message = "已存入蓝图库：" + stored.blueprintId + "（" + stored.name + "）。";
                return true;
            }
            catch (Exception e)
            {
                message = "加入蓝图库失败：" + e.Message;
                return false;
            }
        }

        // ── 捕获 ────────────────────────────────────────────────────────────

        public static BlueprintCaptureResult CaptureFromDesign(CraftDesign design, string? name = null, bool addToLibrary = false,
            IBlueprintContentProbe? probe = null, BlueprintCaptureOptions? options = null)
        {
            var result = new BlueprintCaptureResult();
            try
            {
                if (design == null) { result.message = "没有可捕获的设计。"; return result; }
                probe ??= ContentProbe;
                options ??= new BlueprintCaptureOptions();
                if (!string.IsNullOrEmpty(name)) options.name = name;
                if (string.IsNullOrWhiteSpace(options.defaultDeckTerrainDefName)) options.defaultDeckTerrainDefName = DefaultDeckTerrainDefName();
                BlueprintDocument doc = BlueprintCapture.FromDesign(design, probe, options);
                if (!string.IsNullOrEmpty(name)) doc.name = name!;
                result.document = doc;
                result.blueprintId = doc.blueprintId;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = "已从设计 “" + (design.name ?? "") + "”（" + (design.designId ?? "") + "）捕获蓝图：" + doc.entries.Count + " 条；" + result.report.Summary();
                if (addToLibrary) AppendLibraryMessage(result, doc);
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "从设计捕获蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintCaptureResult CaptureDesignById(string designId, string? name = null, bool addToLibrary = false,
            IBlueprintContentProbe? probe = null, BlueprintCaptureOptions? options = null)
        {
            var result = new BlueprintCaptureResult();
            try
            {
                CraftDesignStore? store = CraftDesignStore.Instance;
                CraftDesign? design = store != null ? store.GetCopy(designId) : null;
                if (design == null) { result.message = "找不到设计：" + (designId ?? ""); return result; }
                return CaptureFromDesign(design, name ?? design.name, addToLibrary, probe, options);
            }
            catch (Exception e) { result.success = false; result.message = "从设计捕获蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintCaptureResult CaptureFromLayout(CraftLayoutSnapshot layout, string? name = null, bool addToLibrary = false,
            IBlueprintContentProbe? probe = null, BlueprintCaptureOptions? options = null)
        {
            var result = new BlueprintCaptureResult();
            try
            {
                if (layout == null) { result.message = "没有可捕获的布局。"; return result; }
                probe ??= ContentProbe;
                options ??= new BlueprintCaptureOptions();
                if (!string.IsNullOrEmpty(name)) options.name = name;
                BlueprintDocument doc = BlueprintCapture.FromLayout(layout, probe, options);
                if (!string.IsNullOrEmpty(name)) doc.name = name!;
                result.document = doc;
                result.blueprintId = doc.blueprintId;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = "已从布局捕获蓝图：" + doc.entries.Count + " 条；" + result.report.Summary();
                if (addToLibrary) AppendLibraryMessage(result, doc);
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "从布局捕获蓝图失败：" + e.Message; return result; }
        }

        private static void AppendLibraryMessage(BlueprintCaptureResult result, BlueprintDocument doc)
        {
            if (TryAddToLibrary(doc, out string addMessage))
            {
                result.addedToLibrary = true;
                result.message += " " + addMessage;
            }
            else
            {
                result.message += " 未加入蓝图库：" + addMessage;
            }
        }

        /// <summary>读取现有航天器并构造共享布局快照（地图归属格/terrain/roof/Building + installedParts/dockingInterfaces）。</summary>
        public static bool TryBuildCraftLayout(CraftRecord craft, Map? map, out CraftLayoutSnapshot? layout, out string message)
        {
            layout = null;
            message = "";
            if (craft == null) { message = "没有航天器记录。"; return false; }
            try
            {
                map ??= craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
                CraftDesign? design = null;
                if (!string.IsNullOrEmpty(craft.designId))
                {
                    try { design = CraftDesignStore.Instance?.GetCopy(craft.designId); } catch { design = null; }
                }
                var snapshot = new CraftLayoutSnapshot
                {
                    sourceDesignId = craft.designId ?? "",
                    sourceName = craft.name ?? "",
                    sourceRevision = design != null ? design.revision : 0,
                    sourceKind = craft.kind
                };
                CraftHullSpec hull = design != null
                    ? BlueprintCloner.CloneHull(design.hull)
                    : new CraftHullSpec { instanceId = ShipGeometry.HullPartId, defName = "", bounds = craft.hullBounds, surfaceMountable = true };
                if (design == null) hull.bounds = craft.hullBounds;
                if (map != null && craft.mapId == map.uniqueID)
                {
                    hull.mapWidth = map.Size.x;
                    hull.mapHeight = map.Size.z;
                    hull.hasMap = true;
                }
                else if (design != null && design.hull != null)
                {
                    hull.hasMap = design.hull.hasMap || craft.mapId >= 0;
                }
                var seenInterfaces = new HashSet<string>(StringComparer.Ordinal);
                foreach (CraftPartInterfaceDef iface in hull.interfaces)
                    if (iface != null) seenInterfaces.Add(iface.id ?? "");
                if (craft.dockingInterfaces != null)
                {
                    foreach (CraftPartInterfaceDef iface in craft.dockingInterfaces)
                    {
                        if (iface == null) continue;
                        if (seenInterfaces.Add(iface.id ?? "")) hull.interfaces.Add(BlueprintCloner.CloneInterface(iface));
                    }
                }
                snapshot.hull = hull;

                if (craft.installedParts != null)
                {
                    foreach (PartPlacement p in craft.installedParts)
                        if (p != null && !p.cancelled) snapshot.parts.Add(BlueprintCloner.ClonePart(p));
                }

                if (map != null && craft.mapId == map.uniqueID)
                {
                    MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
                    if (ownership == null && CraftMapRules.IsTrackedSpaceMap(map)) ownership = CraftOwnershipService.GetOrAdd(map);
                    if (ownership != null && map.terrainGrid != null)
                    {
                        IntVec3[] ownedCells = ownership.GetCells(craft.craftId);
                        var buildingIds = new HashSet<int>();
                        foreach (IntVec3 cell in ownedCells)
                        {
                            (int lx, int lz) = CraftMapMath.MapCellToLocal(craft, cell);
                            TerrainDef? terrain = map.terrainGrid.TerrainAt(cell);
                            RoofDef? roof = map.roofGrid != null ? map.roofGrid.RoofAt(cell) : null;
                            string terrainName = terrain != null && terrain.defName != "Space" ? (terrain.defName ?? "") : "";
                            string roofName = roof != null ? (roof.defName ?? "") : "";
                            if (!string.IsNullOrEmpty(terrainName) || !string.IsNullOrEmpty(roofName))
                                snapshot.cells.Add(new CraftLayoutCell(lx, lz, terrainName, roofName));
                            if (map.thingGrid == null) continue;
                            List<Thing> things = map.thingGrid.ThingsListAt(cell);
                            for (int i = 0; i < things.Count; i++)
                            {
                                Thing thing = things[i];
                                if (thing == null || thing.Destroyed || thing.def == null) continue;
                                if (thing is Blueprint || thing is Frame) continue;
                                if (thing.def.category != ThingCategory.Building || thing.def.building == null) continue;
                                if (!buildingIds.Add(thing.thingIDNumber)) continue;
                                CellRect rect = thing.OccupiedRect();
                                bool allOwned = true;
                                foreach (IntVec3 oc in rect.Cells)
                                {
                                    if (ownership.GetOwnerCraftId(oc) != craft.craftId) { allOwned = false; break; }
                                }
                                if (!allOwned) continue;
                                (int bx, int bz) = CraftMapMath.MapCellToLocal(craft, thing.Position);
                                int minLx = int.MaxValue, minLz = int.MaxValue, maxLx = int.MinValue, maxLz = int.MinValue;
                                foreach (IntVec3 oc in rect.Cells)
                                {
                                    (int ox, int oz) = CraftMapMath.MapCellToLocal(craft, oc);
                                    if (ox < minLx) minLx = ox;
                                    if (oz < minLz) minLz = oz;
                                    if (ox > maxLx) maxLx = ox;
                                    if (oz > maxLz) maxLz = oz;
                                }
                                int bw = Math.Max(1, maxLx - minLx + 1);
                                int bh = Math.Max(1, maxLz - minLz + 1);
                                int localRotation = ((thing.Rotation.AsInt - craft.yawSteps) % 4 + 4) % 4;
                                int quality = -1;
                                try { if (QualityUtility.TryGetQuality(thing, out QualityCategory qc)) quality = (int)qc; } catch { }
                                string config = BlueprintBuildingConfigProviders.Collect(thing);
                                string sourceMod = thing.def.modContentPack != null ? (thing.def.modContentPack.PackageId ?? "") : "";
                                snapshot.buildings.Add(new CraftLayoutBuilding
                                {
                                    x = bx,
                                    z = bz,
                                    width = bw,
                                    height = bh,
                                    defName = thing.def.defName ?? "",
                                    stuffDefName = thing.Stuff != null ? (thing.Stuff.defName ?? "") : "",
                                    rotation = localRotation,
                                    quality = quality,
                                    config = config,
                                    sourceMod = sourceMod
                                });
                            }
                        }
                    }
                }
                snapshot.notes.Add("来源：现有航天器 #" + craft.craftId + "（" + (craft.name ?? "") + "）；只保存布局/材料/连接/变换/结构分级，不复制乘员、库存、实际燃料、损伤或施工进度。");
                layout = snapshot;
                return true;
            }
            catch (Exception e)
            {
                message = "读取现有航天器布局失败：" + e.Message;
                layout = null;
                return false;
            }
        }

        public static BlueprintCaptureResult CaptureFromCraft(CraftRecord craft, Map? map = null, string? name = null, bool addToLibrary = false,
            IBlueprintContentProbe? probe = null, BlueprintCaptureOptions? options = null)
        {
            var result = new BlueprintCaptureResult();
            try
            {
                if (craft == null) { result.message = "没有航天器记录。"; return result; }
                probe ??= ContentProbe;
                if (!TryBuildCraftLayout(craft, map, out CraftLayoutSnapshot? layout, out string layoutMessage) || layout == null)
                {
                    result.message = layoutMessage;
                    return result;
                }
                options ??= new BlueprintCaptureOptions();
                if (!string.IsNullOrEmpty(name)) options.name = name;
                BlueprintDocument doc = BlueprintCapture.FromLayout(layout, probe, options);
                if (string.IsNullOrEmpty(doc.name)) doc.name = string.IsNullOrEmpty(craft.name) ? "未命名蓝图" : craft.name;
                result.document = doc;
                result.blueprintId = doc.blueprintId;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = "已从航天器 #" + craft.craftId + " 捕获蓝图：" + doc.entries.Count + " 条（地图格/建筑/Part）；" + result.report.Summary();
                if (addToLibrary) AppendLibraryMessage(result, doc);
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "从航天器捕获蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintCaptureResult CaptureFromCraftId(int craftId, Map? map = null, string? name = null, bool addToLibrary = false,
            IBlueprintContentProbe? probe = null, BlueprintCaptureOptions? options = null)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null) return new BlueprintCaptureResult { message = "找不到航天器：" + craftId };
            return CaptureFromCraft(craft, map, name, addToLibrary, probe, options);
        }

        // ── 导出/导入 ──────────────────────────────────────────────────────

        public static BlueprintOperationResult ExportToFile(BlueprintDocument document, string filePath)
        {
            var result = new BlueprintOperationResult();
            try
            {
                if (document == null) { result.message = "没有可导出的蓝图。"; return result; }
                if (!BlueprintJson.TryWriteFile(document, filePath, out string message)) { result.message = message; return result; }
                result.success = true;
                result.message = "蓝图已导出到：" + message;
                return result;
            }
            catch (Exception e) { result.message = "导出蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintOperationResult ExportToFile(string blueprintId, string filePath)
        {
            BlueprintDocument? doc = GetBlueprint(blueprintId);
            if (doc == null) return new BlueprintOperationResult { message = "找不到蓝图：" + (blueprintId ?? "") };
            return ExportToFile(doc, filePath);
        }

        public static string SerializeToJson(BlueprintDocument document, bool indented = true)
            => document == null ? "" : BlueprintJson.Serialize(document, indented);

        public static BlueprintImportResult ImportFromFile(string filePath, bool addToLibrary = true, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintImportResult { filePath = filePath ?? "" };
            try
            {
                probe ??= ContentProbe;
                if (!BlueprintJson.TryReadFile(filePath, out BlueprintDocument? doc, out string message) || doc == null)
                {
                    result.message = message;
                    return result;
                }
                result.document = doc;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = "已读取蓝图 “" + doc.name + "”（" + doc.blueprintId + "）；" + result.report.Summary();
                if (addToLibrary) AppendLibraryMessage(result, doc);
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "导入蓝图失败：" + e.Message; return result; }
        }

        public static BlueprintImportResult ImportFromJson(string json, bool addToLibrary = true, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintImportResult();
            try
            {
                probe ??= ContentProbe;
                if (!BlueprintJson.TryDeserialize(json, out BlueprintDocument? doc, out string message) || doc == null)
                {
                    result.message = message;
                    return result;
                }
                result.document = doc;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = "已解析蓝图 “" + doc.name + "”（" + doc.blueprintId + "）；" + result.report.Summary();
                if (addToLibrary) AppendLibraryMessage(result, doc);
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "导入蓝图失败：" + e.Message; return result; }
        }

        private static void AppendLibraryMessage(BlueprintImportResult result, BlueprintDocument doc)
        {
            if (TryAddToLibrary(doc, out string addMessage))
            {
                result.addedToLibrary = true;
                result.message += " " + addMessage;
            }
            else
            {
                result.message += " 未加入蓝图库：" + addMessage;
            }
        }

        // ── 依赖刷新 / 替换 / 移除 / 恢复 ───────────────────────────────────

        public static BlueprintDependencyResult RefreshDependencies(string blueprintId, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintDependencyResult { blueprintId = blueprintId ?? "" };
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { result.message = "找不到蓝图：" + (blueprintId ?? ""); return result; }
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = result.report.Summary();
                return result;
            }
            catch (Exception e) { result.message = "刷新依赖失败：" + e.Message; return result; }
        }

        public static BlueprintEditResult ReplaceEntry(string blueprintId, string entryId, string newDefName, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintEditResult { entryId = entryId ?? "", message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.ApplyEntryDef(entryId, newDefName, probe);
            }
            catch (Exception e) { return new BlueprintEditResult { entryId = entryId ?? "", message = "替换条目失败：" + e.Message }; }
        }

        public static BlueprintEditResult ApplyEntryStuff(string blueprintId, string entryId, string stuffDefName, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintEditResult { entryId = entryId ?? "", message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.ApplyEntryStuff(entryId, stuffDefName, probe);
            }
            catch (Exception e) { return new BlueprintEditResult { entryId = entryId ?? "", message = "修改材料失败：" + e.Message }; }
        }

        public static BlueprintEditResult MarkEntryModified(string blueprintId, string entryId)
        {
            try
            {
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintEditResult { entryId = entryId ?? "", message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.MarkModified(entryId);
            }
            catch (Exception e) { return new BlueprintEditResult { entryId = entryId ?? "", message = "标记修改失败：" + e.Message }; }
        }

        public static BlueprintEditResult RevertEntry(string blueprintId, string entryId, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintEditResult { entryId = entryId ?? "", message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.RevertEntryToOriginal(entryId, probe);
            }
            catch (Exception e) { return new BlueprintEditResult { entryId = entryId ?? "", message = "恢复原始定义失败：" + e.Message }; }
        }

        public static BlueprintEditResult RemoveEntry(string blueprintId, string entryId, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintEditResult { entryId = entryId ?? "", message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.RemoveEntry(entryId, probe);
            }
            catch (Exception e) { return new BlueprintEditResult { entryId = entryId ?? "", message = "移除条目失败：" + e.Message }; }
        }

        public static BlueprintBatchEditResult RemoveEntries(string blueprintId, IEnumerable<string> entryIds, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintBatchEditResult { message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.RemoveEntries(entryIds, probe);
            }
            catch (Exception e) { return new BlueprintBatchEditResult { message = "移除条目失败：" + e.Message }; }
        }

        public static BlueprintBatchEditResult ReplaceMissing(string blueprintId, IEnumerable<string>? entryIds = null, IBlueprintContentProbe? probe = null)
        {
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) return new BlueprintBatchEditResult { message = "找不到蓝图：" + (blueprintId ?? "") };
                return doc.ReplaceMissingWithCandidates(probe, entryIds);
            }
            catch (Exception e) { return new BlueprintBatchEditResult { message = "自动替换缺件失败：" + e.Message }; }
        }

        public static BlueprintRestoreResult RestoreDependencies(string blueprintId, IBlueprintContentProbe? probe = null)
        {
            var failed = new BlueprintRestoreResult { success = false };
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { failed.message = "找不到蓝图：" + (blueprintId ?? ""); return failed; }
                return doc.RestoreDependencies(probe);
            }
            catch (Exception e) { failed.message = "恢复依赖失败：" + e.Message; return failed; }
        }

        // ── 施工计划 / 占位预览 / 设计桥 ────────────────────────────────────

        private static BuildableDef? BuildableDefForEntry(BlueprintEntry? entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.currentDefName)) return null;
            try
            {
                switch (entry.kind)
                {
                    case BlueprintEntryKind.Terrain: return DefDatabase<TerrainDef>.GetNamedSilentFail(entry.currentDefName);
                    case BlueprintEntryKind.Building: return DefDatabase<ThingDef>.GetNamedSilentFail(entry.currentDefName);
                    default: return null;
                }
            }
            catch { return null; }
        }

        private static List<ResearchProjectDef>? ResearchPrereqs(BlueprintEntry? entry)
        {
            BuildableDef? def = BuildableDefForEntry(entry);
            if (def == null || def.researchPrerequisites == null || def.researchPrerequisites.Count == 0) return null;
            return def.researchPrerequisites;
        }

        private static bool ResearchManagerAvailable()
        {
            try { return Current.Game != null && Find.ResearchManager != null; }
            catch { return false; }
        }

        private static bool AddCostList(List<ThingDefCountClass>? list, Dictionary<ThingDef, int> cost)
        {
            if (list == null) return true;
            foreach (ThingDefCountClass row in list)
            {
                if (row == null || row.count <= 0) continue;
                if (row.thingDef == null) return false;
                cost.TryGetValue(row.thingDef, out int cur);
                cost[row.thingDef] = cur + row.count;
            }
            return true;
        }

        /// <summary>计算条目所需材料（真实 Def 成本；Part 无 assemblyCost 时采用 ShipPartDef 注释的兼容报价：钢 60 + 工业部件 2）。</summary>
        private static bool TryEntryCost(BlueprintEntry entry, out Dictionary<ThingDef, int> cost)
        {
            cost = new Dictionary<ThingDef, int>();
            if (entry == null || string.IsNullOrEmpty(entry.currentDefName)) return true;
            try
            {
                switch (entry.kind)
                {
                    case BlueprintEntryKind.Terrain:
                    {
                        TerrainDef? d = DefDatabase<TerrainDef>.GetNamedSilentFail(entry.currentDefName);
                        if (d == null) return false;
                        return AddCostList(d.CostList, cost);
                    }
                    case BlueprintEntryKind.Building:
                    {
                        ThingDef? d = DefDatabase<ThingDef>.GetNamedSilentFail(entry.currentDefName);
                        if (d == null) return false;
                        if (!AddCostList(d.CostList, cost)) return false;
                        if (d.costStuffCount > 0)
                        {
                            ThingDef? stuff = null;
                            if (!string.IsNullOrEmpty(entry.currentStuffDefName)) stuff = DefDatabase<ThingDef>.GetNamedSilentFail(entry.currentStuffDefName);
                            stuff ??= d.defaultStuff;
                            if (stuff == null) return false;
                            cost.TryGetValue(stuff, out int cur);
                            cost[stuff] = cur + d.costStuffCount;
                        }
                        return true;
                    }
                    case BlueprintEntryKind.Part:
                    {
                        ShipPartDef? d = DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.currentDefName);
                        if (d == null) return false;
                        if (d.assemblyCost != null && d.assemblyCost.Count > 0)
                        {
                            foreach (ThingDefCountClass row in d.assemblyCost)
                            {
                                if (row == null || row.count <= 0) continue;
                                if (row.thingDef == null) return false;
                                cost.TryGetValue(row.thingDef, out int cur);
                                cost[row.thingDef] = cur + row.count;
                            }
                            return true;
                        }
                        ThingDef? steel = DefDatabase<ThingDef>.GetNamedSilentFail("Steel");
                        ThingDef? comp = DefDatabase<ThingDef>.GetNamedSilentFail("ComponentIndustrial");
                        if (steel == null || comp == null) return false;
                        cost[steel] = 60;
                        cost[comp] = 2;
                        return true;
                    }
                    default:
                        return true;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 生成运行时计划输入：解锁（真实研究进度；无研究要求的条目视为通过）、材料（地图 ResourceCounter，按计划顺序扣减分配）、
        /// 设施（子模组注册提供者）。无法判定的输入保持 null，让计划显式标记“预测不完整/未校验”。
        /// </summary>
        private static BlueprintPlanContext? BuildPlanContext(BlueprintDocument document, Map? map, IBlueprintContentProbe probe)
        {
            if (map == null) return null;
            BlueprintBuildPlan prelim = BlueprintBuildPlanner.Plan(document, probe, null);
            var candidates = new List<BlueprintBuildStep>();
            foreach (BlueprintBuildStep s in prelim.steps)
                if (s.status == BlueprintEntryStatus.Ready || s.status == BlueprintEntryStatus.Substituted) candidates.Add(s);
            if (candidates.Count == 0) return new BlueprintPlanContext { checkUnlock = _ => null, checkMaterial = _ => null, checkFacility = _ => null };
            var context = new BlueprintPlanContext();

            // 解锁：只有存在研究前置时才需要真实研究进度；无前置 = 已校验通过。
            bool anyPrereq = false;
            foreach (BlueprintBuildStep s in candidates)
            {
                BlueprintEntry? e = document.FindEntry(s.entryId);
                List<ResearchProjectDef>? prereq = ResearchPrereqs(e);
                if (prereq != null && prereq.Count > 0) { anyPrereq = true; break; }
            }
            if (!anyPrereq) context.checkUnlock = _ => null;
            else if (ResearchManagerAvailable())
            {
                context.checkUnlock = entry =>
                {
                    List<ResearchProjectDef>? prereq = ResearchPrereqs(entry);
                    if (prereq == null) return null;
                    foreach (ResearchProjectDef p in prereq)
                    {
                        if (p == null) continue;
                        bool finished;
                        try { finished = p.IsFinished; } catch (Exception e) { return "解锁检查失败：" + e.Message; }
                        if (!finished) return "未完成研究：" + (p.label ?? p.defName);
                    }
                    return null;
                };
            }

            // 材料：真实库存 + 真实 Def 成本；任何一项成本不可算则整体不校验（计划显式不完整）。
            ResourceCounter? resources = map.resourceCounter;
            if (resources != null)
            {
                var remaining = new Dictionary<ThingDef, int>();
                bool costOk = true;
                foreach (BlueprintBuildStep s in candidates)
                {
                    BlueprintEntry? e = document.FindEntry(s.entryId);
                    if (e == null) continue;
                    if (!TryEntryCost(e, out Dictionary<ThingDef, int> c)) { costOk = false; break; }
                    foreach (KeyValuePair<ThingDef, int> kv in c)
                    {
                        if (remaining.ContainsKey(kv.Key)) continue;
                        try { remaining[kv.Key] = resources.GetCount(kv.Key); }
                        catch { costOk = false; break; }
                    }
                    if (!costOk) break;
                }
                if (costOk)
                {
                    context.checkMaterial = entry =>
                    {
                        if (!TryEntryCost(entry, out Dictionary<ThingDef, int> c)) return "材料成本无法计算：" + entry.currentDefName;
                        foreach (KeyValuePair<ThingDef, int> kv in c)
                        {
                            remaining.TryGetValue(kv.Key, out int have);
                            if (have < kv.Value) return "材料不足：" + (kv.Key.label ?? kv.Key.defName) + " 需要 " + kv.Value + "，可用 " + have;
                        }
                        foreach (KeyValuePair<ThingDef, int> kv in c)
                        {
                            remaining.TryGetValue(kv.Key, out int have);
                            remaining[kv.Key] = have - kv.Value;
                        }
                        return null;
                    };
                }
            }

            // 设施：由子模组提供者判定；未注册则保持未校验。
            var providers = BlueprintFacilityProviders.Providers.ToList();
            if (providers.Count > 0)
            {
                context.checkFacility = entry =>
                {
                    for (int i = 0; i < providers.Count; i++)
                    {
                        try
                        {
                            string? reason = providers[i].CheckFacility(entry, map);
                            if (!string.IsNullOrEmpty(reason)) return reason;
                        }
                        catch (Exception e) { return "设施检查失败（" + providers[i].GetType().Name + "）：" + e.Message; }
                    }
                    return null;
                };
            }
            return context;
        }

        /// <summary>施工计划查询（可带地图做真实解锁/材料/设施预测；不带地图时输入未校验、预测不完整）。</summary>
        public static BlueprintPlanResult GetBuildPlan(string blueprintId, Map? map = null, bool checkInputs = true, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintPlanResult();
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { result.message = "找不到蓝图：" + (blueprintId ?? ""); return result; }
                BlueprintPlanContext? context = checkInputs ? BuildPlanContext(doc, map, probe) : null;
                BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe, context);
                result.plan = plan;
                result.report = doc.RefreshDependencies(probe);
                result.success = true;
                result.message = plan.Summary();
                return result;
            }
            catch (Exception e) { result.message = "生成施工计划失败：" + e.Message; return result; }
        }

        /// <summary>占位预览：缺件/依赖阻塞/替代/移除的条目与原因（不生成任何占位实体）。</summary>
        public static BlueprintPreviewResult GetPlaceholderPreview(string blueprintId, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintPreviewResult();
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { result.message = "找不到蓝图：" + (blueprintId ?? ""); return result; }
                BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe, null);
                var preview = new BlueprintPlaceholderPreview
                {
                    blueprintId = doc.blueprintId ?? "",
                    name = doc.name ?? "",
                    placeholders = plan.PlaceholderSteps(),
                    startableCount = plan.canStartCount,
                    predictionIncomplete = plan.predictionIncomplete,
                    missingInputs = new List<string>(plan.missingInputs),
                    summary = plan.Summary(),
                    report = doc.RefreshDependencies(probe)
                };
                result.preview = preview;
                result.success = true;
                result.message = "蓝图 “" + preview.name + "”：可开工 " + preview.startableCount + " 项，占位/受阻 " + preview.placeholders.Count + " 项。" + preview.summary;
                return result;
            }
            catch (Exception e) { result.message = "生成占位预览失败：" + e.Message; return result; }
        }

        /// <summary>由蓝图生成 CraftDesign（只含可开工的真实 Part 与可开工甲板格；占位不进入设计、不授予能力/性能）。</summary>
        public static BlueprintDesignResult CreateDesign(string blueprintId, bool saveToStore = false, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintDesignResult();
            try
            {
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { result.message = "找不到蓝图：" + (blueprintId ?? ""); return result; }
                CraftDesign design = BlueprintDesignBridge.ToDesign(doc, probe, out BlueprintBuildPlan plan);
                result.plan = plan;
                if (saveToStore)
                {
                    CraftDesignStore store = CraftDesignStore.Require();
                    CraftDesign saved = store.SaveDraft(design);
                    result.design = saved;
                    result.message = "已由蓝图生成设计草稿 " + saved.designId + "（" + saved.parts.Count + " 个可开工 Part，" + saved.hullCells.Count + " 个甲板格）；缺件/占位未进入设计。";
                }
                else
                {
                    result.design = design;
                    result.message = "已由蓝图生成设计（" + design.parts.Count + " 个可开工 Part，" + design.hullCells.Count + " 个甲板格）；缺件/占位未进入设计。";
                }
                result.success = true;
                return result;
            }
            catch (Exception e) { result.success = false; result.message = "由蓝图创建设计失败：" + e.Message; return result; }
        }

        // ── 逐步放置内部蓝图（原版 GenConstruct 校验/放置）─────────────────────

        private static IntVec3 ToMapCell(IntVec3 origin, int yawSteps, int localX, int localZ)
        {
            (int x, int z) = CraftMapMath.RotateCell(localX, localZ, yawSteps);
            return new IntVec3(origin.x + x, 0, origin.z + z);
        }

        private static Rot4 MapRotation(int localRotation, int yawSteps)
        {
            return new Rot4(((localRotation + yawSteps) % 4 + 4) % 4);
        }

        private static void FailStep(BlueprintPlacementStepResult step, BlueprintPlacementReport report, string reason)
        {
            step.failed = true;
            step.reason = reason ?? "";
            report.failed++;
        }

        private static void HandleTerrainPlacement(Map map, IntVec3 cell, BlueprintEntry entry, BlueprintPlacementStepResult step, BlueprintPlacementReport report, Faction? faction, bool preview)
        {
            TerrainDef? terrain = null;
            try { terrain = DefDatabase<TerrainDef>.GetNamedSilentFail(entry.currentDefName); } catch { }
            if (terrain == null) { FailStep(step, report, "地形定义缺失：" + entry.currentDefName); return; }
            try
            {
                TerrainDef? current = map.terrainGrid != null ? map.terrainGrid.TerrainAt(cell) : null;
                if (current != null && current.defName == terrain.defName)
                {
                    step.skipped = true;
                    step.reason = "已是目标地形：" + terrain.defName;
                    report.skipped++;
                    return;
                }
                AcceptanceReport check = GenConstruct.CanPlaceBlueprintAt(terrain, cell, Rot4.North, map, false, null, null, null, false, false, false);
                if (!check.Accepted)
                {
                    FailStep(step, report, "原地形校验未通过：" + (string.IsNullOrEmpty(check.Reason) ? "原因未知" : check.Reason));
                    return;
                }
                if (preview)
                {
                    step.wouldPlace = true;
                    step.reason = "原地形校验通过（预览，未放置）";
                    report.wouldPlace++;
                    return;
                }
                if (faction == null) { FailStep(step, report, "没有可用的放置阵营。"); return; }
                Blueprint_Build? bp = GenConstruct.PlaceBlueprintForBuild(terrain, cell, map, Rot4.North, faction, null, null, null, true);
                if (bp == null) { FailStep(step, report, "原版未生成地形蓝图（可能被地表/占用规则拒绝）。"); return; }
                step.placed = true;
                report.placed++;
            }
            catch (Exception e) { FailStep(step, report, "地形放置异常：" + e.Message); }
        }

        private static void HandleBuildingPlacement(Map map, IntVec3 cell, int yawSteps, BlueprintEntry entry, BlueprintPlacementStepResult step, BlueprintPlacementReport report, Faction? faction, bool preview)
        {
            ThingDef? def = null;
            try { def = DefDatabase<ThingDef>.GetNamedSilentFail(entry.currentDefName); } catch { }
            if (def == null || def.building == null || def.category != ThingCategory.Building)
            {
                FailStep(step, report, "建筑定义缺失或类型不符：" + entry.currentDefName);
                return;
            }
            ThingDef? stuff = null;
            if (!string.IsNullOrEmpty(entry.currentStuffDefName))
            {
                try { stuff = DefDatabase<ThingDef>.GetNamedSilentFail(entry.currentStuffDefName); } catch { }
                if (stuff == null || !stuff.IsStuff)
                {
                    FailStep(step, report, "材料定义缺失：" + entry.currentStuffDefName);
                    return;
                }
            }
            Rot4 mapRot = MapRotation(entry.rotation, yawSteps);
            try
            {
                CellRect rect = GenAdj.OccupiedRect(cell, mapRot, def.size);
                foreach (IntVec3 c in rect.Cells)
                {
                    if (!c.InBounds(map)) { FailStep(step, report, "建筑占地超出地图范围（" + c.x + "," + c.z + "）。"); return; }
                }
                bool already = false, blueprintExists = false;
                foreach (IntVec3 c in rect.Cells)
                {
                    List<Thing> things = c.GetThingList(map);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t == null) continue;
                        if (t is Building b && b.def == def && b.Rotation == mapRot) already = true;
                        if (t is Blueprint_Build bp && bp.BuildDef == def && bp.Rotation == mapRot) blueprintExists = true;
                    }
                }
                if (already)
                {
                    step.skipped = true;
                    step.reason = "该位置已建成 " + def.defName + "。";
                    report.skipped++;
                    return;
                }
                if (blueprintExists)
                {
                    step.skipped = true;
                    step.reason = "该位置已有相同蓝图 " + def.defName + "。";
                    report.skipped++;
                    return;
                }
                AcceptanceReport check = GenConstruct.CanPlaceBlueprintAt(def, cell, mapRot, map, false, null, null, stuff, false, false, false);
                if (!check.Accepted)
                {
                    FailStep(step, report, "原版放置校验未通过：" + (string.IsNullOrEmpty(check.Reason) ? "原因未知" : check.Reason));
                    return;
                }
                if (preview)
                {
                    step.wouldPlace = true;
                    step.reason = "原版放置校验通过（预览，未放置）";
                    report.wouldPlace++;
                    return;
                }
                if (faction == null) { FailStep(step, report, "没有可用的放置阵营。"); return; }
                Blueprint_Build? spawned = GenConstruct.PlaceBlueprintForBuild(def, cell, map, mapRot, faction, stuff, null, null, true);
                if (spawned == null) { FailStep(step, report, "原版未生成建筑蓝图：" + def.defName); return; }
                step.placed = true;
                report.placed++;
            }
            catch (Exception e) { FailStep(step, report, "建筑放置异常：" + e.Message); }
        }

        /// <summary>
        /// 放置/预览内部蓝图。按施工计划顺序逐项处理（地形 → 建筑 → 屋顶 → Part；屋顶与 Part 不通过地图蓝图放置并给出原因）。
        /// 地形/建筑先用原版 GenConstruct.CanPlaceBlueprintAt 校验（承重/占地/阻挡等），再 PlaceBlueprintForBuild；
        /// 不直接写地形/屋顶/实体，不绕过原版规则。fromIndex/maxEntries 支持“逐步放置”（每次 maxEntries = 1）。
        /// </summary>
        public static BlueprintPlacementReport Place(string blueprintId, Map map, IntVec3 origin, int yawSteps = 0, int fromIndex = 0,
            int maxEntries = int.MaxValue, bool preview = false, IBlueprintContentProbe? probe = null, Faction? faction = null)
        {
            var report = new BlueprintPlacementReport { preview = preview };
            try
            {
                if (map == null) { report.message = "没有目标地图。"; return report; }
                probe ??= ContentProbe;
                BlueprintDocument? doc = GetBlueprint(blueprintId);
                if (doc == null) { report.message = "找不到蓝图：" + (blueprintId ?? ""); return report; }
                BlueprintPlanResult planResult = GetBuildPlan(blueprintId, map, true, probe);
                if (!planResult.success || planResult.plan == null) { report.message = planResult.message; return report; }
                BlueprintBuildPlan plan = planResult.plan;
                int total = plan.steps.Count;
                int start = Math.Max(0, fromIndex);
                if (start >= total)
                {
                    report.success = true;
                    report.nextIndex = total;
                    report.message = "没有更多可处理条目（共 " + total + " 项）。";
                    return report;
                }
                int limit = maxEntries <= 0 ? 0 : Math.Min(total - start, maxEntries);
                Faction? useFaction = faction;
                if (useFaction == null)
                {
                    try { useFaction = Current.Game != null ? Faction.OfPlayer : null; } catch { useFaction = null; }
                }
                report.notes.Add("屋顶由原版自动屋顶/承重规则在建筑完工时处理，不直接写入 RoofGrid；外部 Part 由船坞/总装安装，不通过地图蓝图放置。");
                for (int i = start; i < start + limit; i++)
                {
                    BlueprintBuildStep step = plan.steps[i];
                    BlueprintEntry? entry = doc.FindEntry(step.entryId);
                    var stepResult = new BlueprintPlacementStepResult
                    {
                        entryId = step.entryId,
                        kind = step.kind,
                        status = step.status,
                        order = step.order,
                        defName = step.currentDefName,
                        rotation = step.rotation
                    };
                    report.steps.Add(stepResult);
                    if (entry == null) { FailStep(stepResult, report, "条目不存在。"); continue; }
                    if (step.kind == BlueprintEntryKind.Hull)
                    {
                        stepResult.skipped = true;
                        stepResult.reason = "船体仅为参考，不放置。";
                        report.skipped++;
                        continue;
                    }
                    if (step.kind == BlueprintEntryKind.Roof)
                    {
                        stepResult.skipped = true;
                        stepResult.reason = "屋顶按原版自动屋顶/承重规则处理，不直接放置。";
                        report.skipped++;
                        continue;
                    }
                    if (step.kind == BlueprintEntryKind.Part)
                    {
                        stepResult.skipped = true;
                        stepResult.reason = "外部 Part 由船坞/总装安装，不通过地图蓝图放置。";
                        report.skipped++;
                        continue;
                    }
                    IntVec3 cell = ToMapCell(origin, yawSteps, entry.x, entry.z);
                    stepResult.hasCell = true;
                    stepResult.cell = cell;
                    if (!cell.InBounds(map))
                    {
                        FailStep(stepResult, report, "目标格 (" + cell.x + "," + cell.z + ") 超出地图范围。");
                        continue;
                    }
                    if (!step.canStart)
                    {
                        stepResult.skipped = true;
                        string why = !string.IsNullOrEmpty(step.inputBlockReason) ? "输入不足：" + step.inputBlockReason : (!string.IsNullOrEmpty(step.reason) ? step.reason : "条目不可开工。");
                        stepResult.reason = why;
                        report.skipped++;
                        continue;
                    }
                    if (entry.kind == BlueprintEntryKind.Terrain)
                        HandleTerrainPlacement(map, cell, entry, stepResult, report, useFaction, preview);
                    else if (entry.kind == BlueprintEntryKind.Building)
                        HandleBuildingPlacement(map, cell, yawSteps, entry, stepResult, report, useFaction, preview);
                    else
                    {
                        stepResult.skipped = true;
                        stepResult.reason = "不支持的条目类别：" + entry.kind;
                        report.skipped++;
                    }
                }
                report.nextIndex = start + limit;
                report.success = report.failed == 0;
                string head = preview ? "预览放置：" : "放置蓝图：";
                if (preview) report.message = head + "处理 " + report.steps.Count + " 项，可放 " + report.wouldPlace + "，跳过 " + report.skipped + "，失败 " + report.failed + "。";
                else report.message = head + "处理 " + report.steps.Count + " 项，已放置 " + report.placed + "，跳过 " + report.skipped + "，失败 " + report.failed + "。";
                if (report.failed > 0)
                {
                    for (int i = 0; i < report.steps.Count; i++)
                    {
                        if (report.steps[i].failed) { report.message += " 首个失败：" + report.steps[i].entryId + " — " + report.steps[i].reason; break; }
                    }
                }
                return report;
            }
            catch (Exception e) { report.success = false; report.message = "放置蓝图失败：" + e.Message; return report; }
        }

        /// <summary>预览放置（只调用原版 CanPlaceBlueprintAt 校验，不生成任何 Thing/蓝图）。</summary>
        public static BlueprintPlacementReport PreviewPlacement(string blueprintId, Map map, IntVec3 origin, int yawSteps = 0, int fromIndex = 0,
            int maxEntries = int.MaxValue, IBlueprintContentProbe? probe = null, Faction? faction = null)
            => Place(blueprintId, map, origin, yawSteps, fromIndex, maxEntries, true, probe, faction);

        /// <summary>逐步放置：处理下一项（一项/次），返回 nextIndex 供下一次继续。</summary>
        public static BlueprintPlacementReport PlaceNext(string blueprintId, Map map, IntVec3 origin, int yawSteps = 0, int fromIndex = 0,
            IBlueprintContentProbe? probe = null, Faction? faction = null)
            => Place(blueprintId, map, origin, yawSteps, fromIndex, 1, false, probe, faction);

        public static BlueprintPlacementReport PlaceAll(string blueprintId, Map map, IntVec3 origin, int yawSteps = 0,
            IBlueprintContentProbe? probe = null, Faction? faction = null)
            => Place(blueprintId, map, origin, yawSteps, 0, int.MaxValue, false, probe, faction);
    }
}
