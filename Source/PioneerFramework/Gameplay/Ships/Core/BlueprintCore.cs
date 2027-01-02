using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 阶段二 §2 设计图（S03）纯核：布局捕获/版本化 JSON/依赖分类/占位替换与恢复/施工计划。
    /// 只保存布局、材料、建筑、Part 连接、变换与结构分级；不保存乘员、库存、实际燃料、损伤（HP）或施工进度。
    /// 运行时读地图/DefDatabase/Mod 列表由 Runtime/BlueprintService.cs 适配；本文件不引用 Verse/Unity。
    /// </summary>
    public enum BlueprintEntryKind
    {
        Hull = 0,
        Terrain = 1,
        Roof = 2,
        Building = 3,
        Part = 4
    }

    /// <summary>依赖判定的 Def 类别（与共享 CraftLayoutCore 的依赖 Def 收集口对应）。</summary>
    public enum BlueprintDefKind
    {
        ShipPart = 0,
        Building = 1,
        Terrain = 2,
        Roof = 3,
        Stuff = 4
    }

    /// <summary>依赖问题分类：区分“缺模组”（ModContentPack 不存在）与“已装模组内定义缺失/类型不符”。</summary>
    public enum BlueprintDependencyIssue
    {
        None = 0,
        MissingMod = 1,
        DefMissing = 2,
        DefTypeMismatch = 3
    }

    /// <summary>施工计划条目状态（S03）：与任务书枚举一致。</summary>
    public enum BlueprintEntryStatus
    {
        Ready = 0,
        BlockedMissing = 1,
        BlockedByDependency = 2,
        Substituted = 3,
        Removed = 4
    }

    /// <summary>
    /// Def 描述（运行时从 DefDatabase 读取，测试可注入）。缺件时仍应尽量保留 exists/typeMatches/actualTypeName；
    /// 尺寸与接口元数据会随蓝图条目保存，保证原模组缺失时仍能按接口/尺寸寻找替代。
    /// </summary>
    public sealed class BlueprintDefInfo
    {
        public string defName = "";
        public BlueprintDefKind kind;
        public bool exists;
        public bool typeMatches;
        public string actualTypeName = "";
        public string sourceMod = "";
        public string sourceModName = "";
        public string displayName = "";
        /// <summary>粗类别：Part = ShipPartDef.category；建筑 = designationCategory.defName（退化为 ThingCategory）；材料 = stuff。</summary>
        public string category = "";
        public List<string> tags = new();
        public int width = 1;
        public int height = 1;
        public float sizeX;
        public float sizeY;
        public float sizeZ;
        public List<string> interfaceIds = new();
        public List<string> interfaceKinds = new();
        public bool rotatable;
    }

    /// <summary>
    /// 可注入的内容探针：运行时 = 已加载 Mod 列表 + DefDatabase；纯测试 = 内存假数据。
    /// 判定语义：DefExists 表示“任意 Def 库里存在该 defName”（含类型不符）；DefTypeMatches 表示“期望 Def 库里存在且子类型/类别正确”。
    /// </summary>
    public interface IBlueprintContentProbe
    {
        bool IsSourceModLoaded(string sourceMod);
        bool DefExists(BlueprintDefKind kind, string defName);
        bool DefTypeMatches(BlueprintDefKind kind, string defName);
        BlueprintDefInfo Describe(BlueprintDefKind kind, string defName);
        IReadOnlyList<BlueprintDefInfo> Enumerate(BlueprintDefKind kind);
    }

    /// <summary>依赖分类器：三个判定均可注入，纯核测试直接构造委托即可覆盖缺模组/缺定义/类型不符。</summary>
    public sealed class BlueprintDefClassifier
    {
        public Func<string, bool> sourceModLoaded = _ => true;
        public Func<BlueprintDefKind, string, bool> defExists = (_, _) => true;
        public Func<BlueprintDefKind, string, bool> typeMatches = (_, _) => true;

        /// <summary>
        /// 分类顺序：先看期望类型是否可用（可用即解析成功，即使原来源模组未加载但别的模组提供了同名定义）；
        /// 再按来源模组是否加载区分 MissingMod；最后若任意类型存在同名定义则为 DefTypeMismatch，否则 DefMissing。
        /// </summary>
        public BlueprintDependencyIssue Classify(string? sourceMod, BlueprintDefKind kind, string? defName)
        {
            if (string.IsNullOrEmpty(defName)) return BlueprintDependencyIssue.None;
            string name = defName!;
            if (typeMatches(kind, name)) return BlueprintDependencyIssue.None;
            if (!string.IsNullOrEmpty(sourceMod) && !sourceModLoaded(sourceMod!)) return BlueprintDependencyIssue.MissingMod;
            if (defExists(kind, name)) return BlueprintDependencyIssue.DefTypeMismatch;
            return BlueprintDependencyIssue.DefMissing;
        }

        public static BlueprintDefClassifier FromProbe(IBlueprintContentProbe probe)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            return new BlueprintDefClassifier
            {
                sourceModLoaded = probe.IsSourceModLoaded,
                defExists = probe.DefExists,
                typeMatches = probe.DefTypeMatches
            };
        }

        public static BlueprintDefClassifier AllPresent => new BlueprintDefClassifier();
    }

    public static class BlueprintDependencyRules
    {
        public static BlueprintDefKind DefKindOf(BlueprintEntryKind kind)
        {
            switch (kind)
            {
                case BlueprintEntryKind.Hull: return BlueprintDefKind.ShipPart;
                case BlueprintEntryKind.Terrain: return BlueprintDefKind.Terrain;
                case BlueprintEntryKind.Roof: return BlueprintDefKind.Roof;
                case BlueprintEntryKind.Building: return BlueprintDefKind.Building;
                default: return BlueprintDefKind.ShipPart;
            }
        }

        public static string DescribeIssue(BlueprintDependencyIssue issue)
        {
            switch (issue)
            {
                case BlueprintDependencyIssue.MissingMod: return "缺少来源模组";
                case BlueprintDependencyIssue.DefMissing: return "已装模组内缺少定义";
                case BlueprintDependencyIssue.DefTypeMismatch: return "定义存在但类型不匹配";
                default: return "可用";
            }
        }

        public static string KindLabel(BlueprintEntryKind kind)
        {
            switch (kind)
            {
                case BlueprintEntryKind.Hull: return "船体";
                case BlueprintEntryKind.Terrain: return "地形";
                case BlueprintEntryKind.Roof: return "屋顶";
                case BlueprintEntryKind.Building: return "建筑";
                default: return "Part";
            }
        }
    }

    /// <summary>蓝图纯核用的深拷贝辅助：不依赖运行时 ShipsPersistence 的 Clone()（纯测试工程不链接该文件）。</summary>
    public static class BlueprintCloner
    {
        public static PartPlacement ClonePart(PartPlacement p)
        {
            return new PartPlacement
            {
                instanceId = p.instanceId ?? "",
                defName = p.defName ?? "",
                parentPartId = p.parentPartId ?? "",
                parentInterfaceId = p.parentInterfaceId ?? "",
                localPosition = p.localPosition,
                localRotation = p.localRotation,
                fineOffset = p.fineOffset,
                rollDegrees = p.rollDegrees,
                fineRotationDegrees = p.fineRotationDegrees,
                foldState = p.foldState,
                cancelled = p.cancelled,
                stageId = p.stageId,
                blockId = p.blockId
            };
        }

        public static CraftPartInterfaceDef CloneInterface(CraftPartInterfaceDef i)
        {
            return new CraftPartInterfaceDef
            {
                id = i.id ?? "",
                kind = i.kind,
                x = i.x, y = i.y, z = i.z,
                normalX = i.normalX, normalY = i.normalY, normalZ = i.normalZ,
                upX = i.upX, upY = i.upY, upZ = i.upZ,
                width = i.width, height = i.height,
                allowRotation = i.allowRotation,
                allowedRollDegrees = i.allowedRollDegrees != null ? (float[])i.allowedRollDegrees.Clone() : Array.Empty<float>(),
                allowContinuousRotation = i.allowContinuousRotation,
                fineOffsetMeters = i.fineOffsetMeters,
                fineRotationDegrees = i.fineRotationDegrees,
                allowFolded = i.allowFolded,
                channelMinLength = i.channelMinLength,
                channelMaxLength = i.channelMaxLength,
                supportsTraversable = i.supportsTraversable,
                supportsMechanical = i.supportsMechanical,
                sharePower = i.sharePower,
                shareFuel = i.shareFuel,
                shareCargo = i.shareCargo
            };
        }

        public static CraftHullSpec CloneHull(CraftHullSpec? h)
        {
            var copy = new CraftHullSpec();
            if (h == null) return copy;
            copy.instanceId = h.instanceId ?? "hull";
            copy.defName = h.defName ?? "";
            copy.bounds = h.bounds;
            copy.mapWidth = h.mapWidth;
            copy.mapHeight = h.mapHeight;
            copy.hasMap = h.hasMap;
            copy.surfaceMountable = h.surfaceMountable;
            if (h.interfaces != null)
                foreach (CraftPartInterfaceDef iface in h.interfaces)
                    if (iface != null) copy.interfaces.Add(CloneInterface(iface));
            return copy;
        }

        public static CraftLayoutBuilding CloneBuilding(CraftLayoutBuilding b)
        {
            return new CraftLayoutBuilding
            {
                x = b.x, z = b.z, width = b.width, height = b.height,
                defName = b.defName ?? "",
                stuffDefName = b.stuffDefName ?? "",
                rotation = b.rotation,
                quality = b.quality,
                config = b.config ?? "",
                sourceMod = b.sourceMod ?? ""
            };
        }

        public static CraftLayoutCell CloneCell(CraftLayoutCell c)
        {
            return new CraftLayoutCell(c.x, c.z, c.terrainDefName ?? "", c.roofDefName ?? "");
        }
    }

    /// <summary>
    /// 蓝图条目（权威数据）：一个布局物件对应一条，保存当前定义/位置/配置与来源 provenance。
    /// · 占用/朝向/连接/原配置在捕获时保留，即使原模组缺失也能预览和寻找替代；
    /// · 不保存乘员、库存、实际燃料、损伤或施工进度。
    /// </summary>
    public sealed class BlueprintEntry
    {
        public string entryId = "";
        public BlueprintEntryKind kind = BlueprintEntryKind.Building;

        // ── 来源模组/定义元数据（缺件时保留）──
        public string sourceMod = "";
        public string sourceModName = "";
        public string displayName = "";
        public string originalTypeName = "";
        public string originalCategory = "";
        public List<string> originalTags = new();
        public List<string> originalInterfaceIds = new();
        public List<string> originalInterfaceKinds = new();
        public float originalSizeX;
        public float originalSizeY;
        public float originalSizeZ;
        public bool originalRotatable;

        // ── provenance ──
        public string originalDefName = "";
        public string currentDefName = "";
        public string originalStuffDefName = "";
        public string currentStuffDefName = "";
        public string originalConfig = "";
        public string currentConfig = "";

        // ── 布局：占用/朝向/连接/结构分级 ──
        public int x;
        public int z;
        public int width = 1;
        public int height = 1;
        public int originalWidth = 1;
        public int originalHeight = 1;
        public int rotation;
        /// <summary>Part = "parentPartId/parentInterfaceId"；建筑/地形 = ""。仅用于依赖清单与预览。</summary>
        public string connection = "";
        public int stageId;
        public int blockId = -1;

        /// <summary>已被替换为 currentDefName（玩家替换/自动替换）。</summary>
        public bool substituted;
        /// <summary>玩家改动过布局/配置/材料（除定义替换外）；恢复依赖时不覆盖。</summary>
        public bool modified;
        /// <summary>玩家移除；保留原始数据供预览/手动恢复，不参与施工。</summary>
        public bool removed;
        /// <summary>仍是原始占位（未替换/修改/移除），恢复依赖时可自动回填。</summary>
        public bool restore;
        public string note = "";

        // ── 最近一次依赖刷新缓存（仅 UI/导出；判定始终按当前探针重算）──
        public BlueprintDependencyIssue currentIssue = BlueprintDependencyIssue.None;
        public BlueprintDependencyIssue currentStuffIssue = BlueprintDependencyIssue.None;
        public BlueprintDependencyIssue originalIssue = BlueprintDependencyIssue.None;
        public BlueprintDependencyIssue originalStuffIssue = BlueprintDependencyIssue.None;

        // ── 当前物件载荷（地形/屋顶仅用 x,z,currentDefName）──
        public PartPlacement? part;
        public CraftLayoutBuilding? building;

        public bool IsAvailable => currentIssue == BlueprintDependencyIssue.None && currentStuffIssue == BlueprintDependencyIssue.None;
    }

    /// <summary>依赖清单条目：保留来源模组、定义标识、名称、占用、朝向、连接与原配置。</summary>
    public sealed class BlueprintDependency
    {
        public string defName = "";
        public BlueprintDefKind defKind;
        public string sourceMod = "";
        public string sourceModName = "";
        public string displayName = "";
        public string typeName = "";
        public int width = 1;
        public int height = 1;
        public int rotation;
        public string connection = "";
        public string config = "";
        public BlueprintDependencyIssue issue;
        public List<string> entryIds = new();
    }

    public sealed class BlueprintEntryCheck
    {
        public string entryId = "";
        public BlueprintEntryKind kind;
        public string originalDefName = "";
        public string currentDefName = "";
        public string currentStuffDefName = "";
        public BlueprintDependencyIssue originalIssue;
        public BlueprintDependencyIssue originalStuffIssue;
        public BlueprintDependencyIssue issue;
        public BlueprintDependencyIssue stuffIssue;
        public bool substituted;
        public bool modified;
        public bool removed;
        public bool restore;
        public bool available;
    }

    public sealed class BlueprintDependencyReport
    {
        public List<BlueprintDependency> dependencies = new();
        public List<BlueprintEntryCheck> entries = new();
        public int missingModCount;
        public int missingDefCount;
        public int typeMismatchCount;
        public int unresolvedEntryCount;

        public bool allResolved => unresolvedEntryCount == 0;

        public List<BlueprintDependency> MissingModDependencies()
            => dependencies.Where(d => d != null && d.issue == BlueprintDependencyIssue.MissingMod).ToList();

        public List<BlueprintDependency> MissingDefDependencies()
            => dependencies.Where(d => d != null && d.issue != BlueprintDependencyIssue.None && d.issue != BlueprintDependencyIssue.MissingMod).ToList();

        public string Summary()
        {
            int resolved = dependencies.Count(d => d != null && d.issue == BlueprintDependencyIssue.None);
            return "依赖 " + dependencies.Count + " 项：可用 " + resolved + "，缺模组 " + missingModCount + "，缺定义 " + missingDefCount
                + "，类型不匹配 " + typeMismatchCount + "；未解决条目 " + unresolvedEntryCount + "。";
        }
    }

    /// <summary>从布局派生蓝图的选项（运行时填默认甲板地形等）。</summary>
    public sealed class BlueprintCaptureOptions
    {
        public string? name;
        public string? blueprintId;
        public string? author;
        public string? description;
        /// <summary>从 CraftDesign 捕获时给 hullCells 指定的甲板地形 DefName（设计本身不存地形）。</summary>
        public string defaultDeckTerrainDefName = "Concrete";
        public string defaultRoofDefName = "";
        public string moduleConfig = "";
    }

    /// <summary>
    /// 版本化蓝图文档（权威数据在 entries；BuildLayout 派生标准 CraftLayoutSnapshot 供部署/预览/施工共用）。
    /// </summary>
    public sealed class BlueprintDocument
    {
        public const int CurrentFormatVersion = 1;

        public int formatVersion = CurrentFormatVersion;
        public string blueprintId = "";
        public string name = "";
        public string author = "";
        public string description = "";
        public string createdUtc = "";
        public int revision = 1;

        public int width;
        public int height;

        public string sourceDesignId = "";
        public string sourceName = "";
        public int sourceRevision;
        public CraftKind sourceKind = CraftKind.Ship;

        public CraftHullSpec hull = new();
        public string moduleConfig = "";
        public List<string> notes = new();
        /// <summary>结构分级：stageId → 成员 Part 实例；由 Part.stageId/blockId 派生，label 可保留。</summary>
        public List<CraftStructureStage> stages = new();
        public List<BlueprintEntry> entries = new();
        /// <summary>最近一次 RefreshDependencies 生成的依赖清单（导出时随文件保存）。</summary>
        public List<BlueprintDependency> dependencies = new();

        public BlueprintEntry? FindEntry(string? entryId)
        {
            if (string.IsNullOrEmpty(entryId) || entries == null) return null;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null && entries[i].entryId == entryId) return entries[i];
            return null;
        }

        public IEnumerable<BlueprintEntry> ActiveEntries
        {
            get
            {
                if (entries == null) yield break;
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i] != null && !entries[i].removed) yield return entries[i];
            }
        }

        /// <summary>
        /// 按探针重算全部条目/依赖清单，并更新 provenance 的 restore 标志（可恢复占位）。
        /// 判定顺序：期望类型可用 ⇒ 解析；否则来源模组未加载 ⇒ 缺模组；否则同名任意 Def 存在 ⇒ 类型不符；否则缺定义。
        /// </summary>
        public BlueprintDependencyReport RefreshDependencies(IBlueprintContentProbe probe)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            BlueprintDefClassifier classifier = BlueprintDefClassifier.FromProbe(probe);
            entries ??= new List<BlueprintEntry>();
            notes ??= new List<string>();
            stages ??= new List<CraftStructureStage>();
            hull ??= new CraftHullSpec();
            var report = new BlueprintDependencyReport();

            foreach (BlueprintEntry e in entries)
            {
                if (e == null) continue;
                e.originalTags ??= new List<string>();
                e.originalInterfaceIds ??= new List<string>();
                e.originalInterfaceKinds ??= new List<string>();
                BlueprintDefKind kind = BlueprintDependencyRules.DefKindOf(e.kind);
                e.originalIssue = BlueprintDependencyIssue.None;
                e.originalStuffIssue = BlueprintDependencyIssue.None;
                e.currentIssue = BlueprintDependencyIssue.None;
                e.currentStuffIssue = BlueprintDependencyIssue.None;

                if (!string.IsNullOrEmpty(e.originalDefName))
                {
                    e.originalIssue = classifier.Classify(e.sourceMod, kind, e.originalDefName);
                    if (e.kind == BlueprintEntryKind.Building && !string.IsNullOrEmpty(e.originalStuffDefName))
                        e.originalStuffIssue = classifier.Classify("", BlueprintDefKind.Stuff, e.originalStuffDefName);
                    if (e.originalIssue == BlueprintDependencyIssue.None)
                        FillEntryMetadataFromInfo(e, probe.Describe(kind, e.originalDefName));
                }

                if (string.IsNullOrEmpty(e.currentDefName))
                {
                    // 船体可以没有 Def（纯几何根件）；其余条目当前定义为空 = 尚未回填的占位。
                    e.currentIssue = e.kind == BlueprintEntryKind.Hull || string.IsNullOrEmpty(e.originalDefName)
                        ? BlueprintDependencyIssue.None
                        : BlueprintDependencyIssue.DefMissing;
                }
                else
                {
                    e.currentIssue = classifier.Classify(e.sourceMod, kind, e.currentDefName);
                    if (e.kind == BlueprintEntryKind.Building && !string.IsNullOrEmpty(e.currentStuffDefName))
                        e.currentStuffIssue = classifier.Classify("", BlueprintDefKind.Stuff, e.currentStuffDefName);
                }

                bool sameDef = string.Equals(e.currentDefName ?? "", e.originalDefName ?? "", StringComparison.Ordinal)
                    || (string.IsNullOrEmpty(e.currentDefName) && !string.IsNullOrEmpty(e.originalDefName));
                bool sameStuff = string.Equals(e.currentStuffDefName ?? "", e.originalStuffDefName ?? "", StringComparison.Ordinal);
                e.restore = !e.substituted && !e.modified && !e.removed && sameDef && sameStuff;

                report.entries.Add(new BlueprintEntryCheck
                {
                    entryId = e.entryId,
                    kind = e.kind,
                    originalDefName = e.originalDefName ?? "",
                    currentDefName = e.currentDefName ?? "",
                    currentStuffDefName = e.currentStuffDefName ?? "",
                    originalIssue = e.originalIssue,
                    originalStuffIssue = e.originalStuffIssue,
                    issue = e.currentIssue,
                    stuffIssue = e.currentStuffIssue,
                    substituted = e.substituted,
                    modified = e.modified,
                    removed = e.removed,
                    restore = e.restore,
                    available = e.IsAvailable
                });
            }

            // ── 依赖清单（非移除条目的当前定义；建筑另含 stuff 材料定义）──
            var deps = new List<BlueprintDependency>();
            var depMap = new Dictionary<string, BlueprintDependency>(StringComparer.Ordinal);
            foreach (BlueprintEntry e in entries)
            {
                if (e == null || e.removed) continue;
                AddDependency(e, e.currentDefName, BlueprintDependencyRules.DefKindOf(e.kind), e.currentIssue, e.currentConfig, probe, deps, depMap);
                if (e.kind == BlueprintEntryKind.Building && !string.IsNullOrEmpty(e.currentStuffDefName))
                    AddDependency(e, e.currentStuffDefName, BlueprintDefKind.Stuff, e.currentStuffIssue, "", probe, deps, depMap);
            }
            dependencies = deps;
            report.dependencies = deps;

            foreach (BlueprintDependency d in deps)
            {
                if (d == null) continue;
                if (d.issue == BlueprintDependencyIssue.MissingMod) report.missingModCount++;
                else if (d.issue == BlueprintDependencyIssue.DefMissing) report.missingDefCount++;
                else if (d.issue == BlueprintDependencyIssue.DefTypeMismatch) report.typeMismatchCount++;
            }
            report.unresolvedEntryCount = entries.Count(e => e != null && !e.removed && !e.IsAvailable);
            return report;
        }

        private static void FillEntryMetadataFromInfo(BlueprintEntry e, BlueprintDefInfo? info)
        {
            if (info == null || !info.typeMatches) return;
            if (string.IsNullOrEmpty(e.displayName)) e.displayName = info.displayName;
            if (string.IsNullOrEmpty(e.sourceMod)) e.sourceMod = info.sourceMod;
            if (string.IsNullOrEmpty(e.sourceModName)) e.sourceModName = info.sourceModName;
            if (string.IsNullOrEmpty(e.originalTypeName)) e.originalTypeName = info.actualTypeName;
            if (string.IsNullOrEmpty(e.originalCategory)) e.originalCategory = info.category;
            if (e.originalTags.Count == 0 && info.tags != null && info.tags.Count > 0) e.originalTags.AddRange(info.tags);
            if (e.kind == BlueprintEntryKind.Part)
            {
                if (e.originalInterfaceIds.Count == 0 && info.interfaceIds != null && info.interfaceIds.Count > 0) e.originalInterfaceIds.AddRange(info.interfaceIds);
                if (e.originalInterfaceKinds.Count == 0 && info.interfaceKinds != null && info.interfaceKinds.Count > 0) e.originalInterfaceKinds.AddRange(info.interfaceKinds);
                if (e.originalSizeX <= 0f && info.sizeX > 0f) e.originalSizeX = info.sizeX;
                if (e.originalSizeY <= 0f && info.sizeY > 0f) e.originalSizeY = info.sizeY;
                if (e.originalSizeZ <= 0f && info.sizeZ > 0f) e.originalSizeZ = info.sizeZ;
            }
            if (e.kind == BlueprintEntryKind.Building && info.width > 0 && info.height > 0 && e.originalWidth <= 1 && e.originalHeight <= 1)
            {
                e.originalWidth = info.width;
                e.originalHeight = info.height;
            }
            if (info.rotatable) e.originalRotatable = true;
        }

        private static void AddDependency(BlueprintEntry e, string defName, BlueprintDefKind defKind,
            BlueprintDependencyIssue issue, string config, IBlueprintContentProbe probe,
            List<BlueprintDependency> deps, Dictionary<string, BlueprintDependency> depMap)
        {
            if (string.IsNullOrEmpty(defName)) return;
            string key = (int)defKind + "|" + defName;
            if (!depMap.TryGetValue(key, out BlueprintDependency? dep))
            {
                BlueprintDefInfo info = probe.Describe(defKind, defName);
                dep = new BlueprintDependency
                {
                    defName = defName,
                    defKind = defKind,
                    issue = issue,
                    typeName = info.actualTypeName,
                    width = e.width,
                    height = e.height,
                    rotation = e.rotation,
                    connection = e.connection,
                    config = config ?? "",
                    sourceMod = !string.IsNullOrEmpty(info.sourceMod) ? info.sourceMod : e.sourceMod,
                    sourceModName = !string.IsNullOrEmpty(info.sourceModName) ? info.sourceModName : e.sourceModName,
                    displayName = !string.IsNullOrEmpty(info.displayName) ? info.displayName : (!string.IsNullOrEmpty(e.displayName) ? e.displayName : defName)
                };
                depMap[key] = dep;
                deps.Add(dep);
            }
            else if (dep.issue == BlueprintDependencyIssue.None && issue != BlueprintDependencyIssue.None)
            {
                dep.issue = issue;
            }
            dep.entryIds.Add(e.entryId);
        }

        /// <summary>由条目派生共享布局快照（0 基坐标；移除条目不参与；Part 的 stageId/blockId 原样保留）。保留缺件条目的当前定义供预览/恢复。</summary>
        public CraftLayoutSnapshot BuildLayout() => BuildLayoutFiltered(null);

        /// <summary>
        /// 只包含施工计划中可开工条目的派生布局：缺件/依赖阻塞/已移除/输入阻塞的条目都不进入，
        /// 供部署/施工消费，保证占位项不会变成虚假实体或能力。
        /// </summary>
        public CraftLayoutSnapshot BuildStartableLayout(IBlueprintContentProbe probe, BlueprintPlanContext? context = null)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(this, probe, context);
            var include = new HashSet<string>(StringComparer.Ordinal);
            foreach (BlueprintBuildStep step in plan.steps)
                if (step != null && step.canStart) include.Add(step.entryId);
            CraftLayoutSnapshot layout = BuildLayoutFiltered(include);
            BlueprintEntry? hullEntry = entries?.FirstOrDefault(e => e != null && e.kind == BlueprintEntryKind.Hull);
            if (hullEntry != null && !hullEntry.removed && hullEntry.IsAvailable) layout.hull.defName = hullEntry.currentDefName ?? "";
            else layout.hull.defName = "";
            return layout;
        }

        private CraftLayoutSnapshot BuildLayoutFiltered(HashSet<string>? include)
        {
            entries ??= new List<BlueprintEntry>();
            notes ??= new List<string>();
            hull ??= new CraftHullSpec();
            var layout = new CraftLayoutSnapshot
            {
                width = width,
                height = height,
                sourceDesignId = sourceDesignId ?? "",
                sourceName = sourceName ?? "",
                sourceRevision = sourceRevision,
                sourceKind = sourceKind,
                hull = BlueprintCloner.CloneHull(hull),
                moduleConfig = moduleConfig ?? "",
                notes = new List<string>(notes)
            };
            var cells = new SortedDictionary<(int x, int z), CraftLayoutCell>();
            CraftLayoutCell CellAt(int x, int z)
            {
                if (!cells.TryGetValue((x, z), out CraftLayoutCell? cell))
                {
                    cell = new CraftLayoutCell(x, z, "", "");
                    cells[(x, z)] = cell;
                }
                return cell;
            }
            foreach (BlueprintEntry e in entries)
            {
                if (e == null || e.removed) continue;
                if (include != null && !include.Contains(e.entryId)) continue;
                switch (e.kind)
                {
                    case BlueprintEntryKind.Hull:
                        layout.hull.defName = e.currentDefName ?? "";
                        break;
                    case BlueprintEntryKind.Terrain:
                        CellAt(e.x, e.z).terrainDefName = e.currentDefName ?? "";
                        break;
                    case BlueprintEntryKind.Roof:
                        CellAt(e.x, e.z).roofDefName = e.currentDefName ?? "";
                        break;
                    case BlueprintEntryKind.Building:
                    {
                        CraftLayoutBuilding b = e.building != null
                            ? BlueprintCloner.CloneBuilding(e.building)
                            : new CraftLayoutBuilding { x = e.x, z = e.z, width = Math.Max(1, e.width), height = Math.Max(1, e.height), rotation = e.rotation, quality = -1 };
                        b.defName = e.currentDefName ?? b.defName;
                        b.stuffDefName = e.currentStuffDefName ?? b.stuffDefName;
                        b.config = e.currentConfig ?? b.config;
                        b.sourceMod = !string.IsNullOrEmpty(e.sourceMod) ? e.sourceMod : b.sourceMod;
                        if (b.width <= 0) b.width = Math.Max(1, e.width);
                        if (b.height <= 0) b.height = Math.Max(1, e.height);
                        layout.buildings.Add(b);
                        break;
                    }
                    case BlueprintEntryKind.Part:
                    {
                        PartPlacement p = e.part != null ? BlueprintCloner.ClonePart(e.part) : new PartPlacement { instanceId = e.entryId };
                        p.defName = e.currentDefName ?? p.defName;
                        if (string.IsNullOrEmpty(p.instanceId)) p.instanceId = e.entryId;
                        p.cancelled = false;
                        layout.parts.Add(p);
                        break;
                    }
                }
            }
            layout.cells.AddRange(cells.Values);
            layout.width = Math.Max(Math.Max(1, width), layout.EffectiveWidth);
            layout.height = Math.Max(Math.Max(1, height), layout.EffectiveHeight);
            return layout;
        }

        /// <summary>按 Part.stageId 重新导出结构分级（保留已有 stage label；移除件不参与）。</summary>
        public void SyncStages()
        {
            var labels = new Dictionary<int, string>();
            if (stages != null)
                foreach (CraftStructureStage s in stages)
                    if (s != null) labels[s.stageId] = s.label ?? "";
            CraftLayoutSnapshot layout = BuildLayout();
            var active = new List<PartPlacement>();
            foreach (PartPlacement p in layout.parts) if (p != null && !p.cancelled) active.Add(p);
            List<CraftStructureStage> computed = CraftLayoutRules.StagesOf(active);
            foreach (CraftStructureStage s in computed)
                if (labels.TryGetValue(s.stageId, out string? label)) s.label = label;
            stages = computed;
        }

        /// <summary>按条目重算宽高（不缩小已有显式尺寸）。</summary>
        public void RecomputeExtent()
        {
            entries ??= new List<BlueprintEntry>();
            int maxX = -1, maxZ = -1;
            foreach (BlueprintEntry e in entries)
            {
                if (e == null || e.removed) continue;
                if (e.kind == BlueprintEntryKind.Hull) continue;
                if (e.kind == BlueprintEntryKind.Part)
                {
                    if (e.part != null)
                    {
                        maxX = Math.Max(maxX, (int)MathF.Ceiling(e.part.localPosition.X));
                        maxZ = Math.Max(maxZ, (int)MathF.Ceiling(e.part.localPosition.Z));
                    }
                    continue;
                }
                maxX = Math.Max(maxX, e.x + Math.Max(1, e.width) - 1);
                maxZ = Math.Max(maxZ, e.z + Math.Max(1, e.height) - 1);
            }
            width = Math.Max(Math.Max(1, width), maxX + 1);
            height = Math.Max(Math.Max(1, height), maxZ + 1);
        }

        // ── 编辑/替换/移除/恢复 ─────────────────────────────────────────────

        /// <summary>替换/回退某条目的当前定义（不标记 modified；substituted 由是否等于 originalDefName 决定）。</summary>
        public BlueprintEditResult ApplyEntryDef(string entryId, string? newDefName, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.removed) { result.message = "条目已移除，不能替换定义：" + e.entryId; return result; }
            if (string.IsNullOrWhiteSpace(newDefName)) { result.message = "新定义标识为空。"; return result; }
            string next = newDefName!;
            result.fromDefName = e.currentDefName ?? "";
            result.toDefName = next;
            e.currentDefName = next;
            if (e.kind == BlueprintEntryKind.Hull)
            {
                hull ??= new CraftHullSpec();
                hull.defName = next;
            }
            if (e.building != null) e.building.defName = next;
            if (e.part != null) e.part.defName = next;
            e.substituted = !string.Equals(next, e.originalDefName ?? "", StringComparison.Ordinal);
            e.restore = !e.substituted && !e.modified && !e.removed;
            e.note = e.substituted ? "已替换为 " + next + "（原 " + e.originalDefName + "）" : "";
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = e.substituted
                ? "已将条目 " + e.entryId + " 替换为 " + next + "（原 " + e.originalDefName + "）。"
                : "条目 " + e.entryId + " 已使用原始定义 " + next + "。";
            return result;
        }

        /// <summary>修改建筑的材料（stuff）；属于玩家修改，恢复依赖时不覆盖。</summary>
        public BlueprintEditResult ApplyEntryStuff(string entryId, string? stuffDefName, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.kind != BlueprintEntryKind.Building) { result.message = "只有建筑条目支持修改材料。"; return result; }
            if (e.removed) { result.message = "条目已移除：" + e.entryId; return result; }
            result.fromDefName = e.currentStuffDefName ?? "";
            result.toDefName = stuffDefName ?? "";
            e.currentStuffDefName = stuffDefName ?? "";
            if (e.building != null) e.building.stuffDefName = e.currentStuffDefName;
            e.modified = true;
            e.restore = false;
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "条目 " + e.entryId + " 材料改为 " + (string.IsNullOrEmpty(e.currentStuffDefName) ? "（无）" : e.currentStuffDefName) + "。";
            return result;
        }

        /// <summary>移动建筑/地形/屋顶条目；属于玩家修改。</summary>
        public BlueprintEditResult MoveEntry(string entryId, int newX, int newZ, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.kind == BlueprintEntryKind.Hull || e.kind == BlueprintEntryKind.Part)
            {
                result.message = "只有建筑/地形/屋顶条目支持移动：" + e.kind;
                return result;
            }
            if (e.removed) { result.message = "条目已移除：" + e.entryId; return result; }
            e.x = newX;
            e.z = newZ;
            if (e.building != null) { e.building.x = newX; e.building.z = newZ; }
            e.modified = true;
            e.restore = false;
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "条目 " + e.entryId + " 移动到 (" + newX + ", " + newZ + ")。";
            return result;
        }

        /// <summary>旋转建筑（0..3，Rot4.AsInt 语义）；属于玩家修改。</summary>
        public BlueprintEditResult RotateEntry(string entryId, int rotation, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.kind != BlueprintEntryKind.Building) { result.message = "只有建筑条目支持旋转。"; return result; }
            if (e.removed) { result.message = "条目已移除：" + e.entryId; return result; }
            int old = ((e.rotation % 4) + 4) % 4;
            int next = ((rotation % 4) + 4) % 4;
            bool swap = (old & 1) != (next & 1);
            e.rotation = next;
            if (swap)
            {
                int w = e.width; e.width = e.height; e.height = w;
            }
            if (e.building != null)
            {
                e.building.rotation = next;
                e.building.width = Math.Max(1, e.width);
                e.building.height = Math.Max(1, e.height);
            }
            e.modified = true;
            e.restore = false;
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "条目 " + e.entryId + " 朝向改为 " + next + "。";
            return result;
        }

        /// <summary>修改建筑子模组配置（JSON；基础玩法不解释）；属于玩家修改。</summary>
        public BlueprintEditResult SetEntryConfig(string entryId, string? config, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.kind != BlueprintEntryKind.Building) { result.message = "只有建筑条目支持配置。"; return result; }
            if (e.removed) { result.message = "条目已移除：" + e.entryId; return result; }
            e.currentConfig = config ?? "";
            if (e.building != null) e.building.config = e.currentConfig;
            e.modified = true;
            e.restore = false;
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "条目 " + e.entryId + " 配置已更新。";
            return result;
        }

        /// <summary>显式标记某条目被玩家修改（恢复依赖时不覆盖）。</summary>
        public BlueprintEditResult MarkModified(string entryId)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            e.modified = true;
            e.restore = false;
            result.success = true;
            result.message = "条目 " + e.entryId + " 已标记为玩家修改。";
            return result;
        }

        /// <summary>移除单个条目（保留原始数据，不参与施工/施工计划；船体不可移除）。</summary>
        public BlueprintEditResult RemoveEntry(string entryId, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (e.kind == BlueprintEntryKind.Hull) { result.message = "船体条目不可移除。"; return result; }
            if (e.removed) { result.message = "条目已移除：" + e.entryId; return result; }
            e.removed = true;
            e.restore = false;
            if (e.part != null) e.part.cancelled = true;
            SyncStages();
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "已移除条目 " + e.entryId + "（原始数据保留供预览）。";
            return result;
        }

        /// <summary>批量移除条目（部分失败逐项给出可读原因）。</summary>
        public BlueprintBatchEditResult RemoveEntries(IEnumerable<string> entryIds, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintBatchEditResult();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (entryIds != null)
            {
                foreach (string id in entryIds)
                {
                    if (!seen.Add(id ?? "")) continue;
                    BlueprintEntry? e = FindEntry(id);
                    if (e == null)
                    {
                        result.skipped.Add(new BlueprintEditRecord { entryId = id ?? "", reason = "找不到条目" });
                        continue;
                    }
                    if (e.kind == BlueprintEntryKind.Hull)
                    {
                        result.skipped.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = e.currentDefName, reason = "船体条目不可移除" });
                        continue;
                    }
                    if (e.removed)
                    {
                        result.skipped.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = e.currentDefName, reason = "条目已移除" });
                        continue;
                    }
                    e.removed = true;
                    e.restore = false;
                    if (e.part != null) e.part.cancelled = true;
                    result.changed.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = e.currentDefName, reason = "已移除（原始数据保留）" });
                }
            }
            SyncStages();
            if (probe != null) RefreshDependencies(probe);
            result.success = result.changed.Count > 0;
            result.message = "移除条目：成功 " + result.changed.Count + " 项，跳过 " + result.skipped.Count + " 项。";
            return result;
        }

        /// <summary>玩家手动把某条目恢复为原始定义/材料/配置（与依赖恢复不同，会清掉 substituted/modified/removed）。</summary>
        public BlueprintEditResult RevertEntryToOriginal(string entryId, IBlueprintContentProbe? probe = null)
        {
            var result = new BlueprintEditResult { entryId = entryId ?? "" };
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) { result.message = "找不到蓝图条目：" + (entryId ?? ""); return result; }
            if (string.IsNullOrEmpty(e.originalDefName) && e.kind != BlueprintEntryKind.Hull)
            {
                result.message = "条目没有可恢复的原始定义：" + e.entryId;
                return result;
            }
            result.fromDefName = e.currentDefName ?? "";
            result.toDefName = e.originalDefName ?? "";
            e.currentDefName = e.originalDefName ?? "";
            e.currentStuffDefName = e.originalStuffDefName ?? "";
            e.currentConfig = e.originalConfig ?? "";
            if (e.kind == BlueprintEntryKind.Hull) { hull ??= new CraftHullSpec(); hull.defName = e.currentDefName; }
            if (e.building != null)
            {
                e.building.defName = e.currentDefName;
                e.building.stuffDefName = e.currentStuffDefName;
                e.building.config = e.currentConfig;
            }
            if (e.part != null) { e.part.defName = e.currentDefName; e.part.cancelled = false; }
            e.substituted = false;
            e.modified = false;
            e.removed = false;
            e.restore = true;
            e.note = "已按原始定义恢复";
            SyncStages();
            if (probe != null) RefreshDependencies(probe);
            result.success = true;
            result.message = "条目 " + e.entryId + " 已恢复为原始定义 " + e.originalDefName + "。";
            return result;
        }

        /// <summary>
        /// 恢复依赖（S03）：只回填仍未解决且未被玩家替换/修改/移除的占位；
        /// 已替换/修改/移除的条目保持不变（报告在 skipped），仍未解决的列在 stillMissing。
        /// </summary>
        public BlueprintRestoreResult RestoreDependencies(IBlueprintContentProbe probe)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            var result = new BlueprintRestoreResult();
            BlueprintDefClassifier classifier = BlueprintDefClassifier.FromProbe(probe);
            entries ??= new List<BlueprintEntry>();
            // 上一次 Refresh 的缓存状态就是“恢复前”的占位状态：即使调用本方法前没有再次 Refresh，
            // 也能报告哪些未替换占位因模组回归而恢复、哪些替换/修改保持不覆盖。
            var before = new Dictionary<string, (BlueprintDependencyIssue def, BlueprintDependencyIssue stuff, BlueprintDependencyIssue originalDef, BlueprintDependencyIssue originalStuff)>(StringComparer.Ordinal);
            foreach (BlueprintEntry e in entries)
            {
                if (e == null) continue;
                before[e.entryId] = (e.currentIssue, e.currentStuffIssue, e.originalIssue, e.originalStuffIssue);
            }

            // 1) 回填：当前定义被清空、原始定义现已可用的占位（仅未替换/未修改/未移除）。
            foreach (BlueprintEntry e in entries)
            {
                if (e == null || e.removed || e.substituted || e.modified) continue;
                if (!string.IsNullOrEmpty(e.currentDefName) || string.IsNullOrEmpty(e.originalDefName)) continue;
                BlueprintDefKind kind = BlueprintDependencyRules.DefKindOf(e.kind);
                if (classifier.Classify(e.sourceMod, kind, e.originalDefName) != BlueprintDependencyIssue.None) continue;
                if (e.kind == BlueprintEntryKind.Building && !string.IsNullOrEmpty(e.originalStuffDefName)
                    && classifier.Classify("", BlueprintDefKind.Stuff, e.originalStuffDefName) != BlueprintDependencyIssue.None) continue;
                e.currentDefName = e.originalDefName;
                if (e.building != null) e.building.defName = e.originalDefName;
                if (e.part != null) e.part.defName = e.originalDefName;
                if (e.kind == BlueprintEntryKind.Hull) { hull ??= new CraftHullSpec(); hull.defName = e.originalDefName; }
            }

            // 2) 重新判定。
            BlueprintDependencyReport report = RefreshDependencies(probe);
            SyncStages();
            result.report = report;

            foreach (BlueprintEntry e in entries)
            {
                if (e == null) continue;
                (BlueprintDependencyIssue beforeDef, BlueprintDependencyIssue beforeStuff, BlueprintDependencyIssue beforeOrigDef, BlueprintDependencyIssue beforeOrigStuff) = before.TryGetValue(e.entryId, out var v) ? v : (BlueprintDependencyIssue.None, BlueprintDependencyIssue.None, BlueprintDependencyIssue.None, BlueprintDependencyIssue.None);
                bool wasResolved = beforeDef == BlueprintDependencyIssue.None && beforeStuff == BlueprintDependencyIssue.None;
                bool wasOriginalMissing = beforeOrigDef != BlueprintDependencyIssue.None || beforeOrigStuff != BlueprintDependencyIssue.None;
                bool nowResolved = e.IsAvailable;
                bool originalAvailable = e.originalIssue == BlueprintDependencyIssue.None && e.originalStuffIssue == BlueprintDependencyIssue.None;
                var item = new BlueprintRestoreItem
                {
                    entryId = e.entryId,
                    kind = e.kind,
                    originalDefName = e.originalDefName,
                    currentDefName = e.currentDefName
                };
                if (e.removed)
                {
                    if (originalAvailable && wasOriginalMissing)
                    {
                        item.reason = "已移除，不覆盖";
                        result.skipped.Add(item);
                    }
                    continue;
                }
                if (e.substituted || e.modified)
                {
                    // 即使调用前已经 Refresh（占位缓存已被清掉），只要玩家做过替换/修改且原定义现在可用，
                    // 也要在报告里明确“保留替换/修改结果、不覆盖”，方便 UI 与验收核对。
                    if (originalAvailable && (wasOriginalMissing || e.substituted || e.modified))
                    {
                        item.reason = e.substituted
                            ? "已替换为 " + e.currentDefName + "，保留替换结果（原 " + e.originalDefName + " 已可用）"
                            : "已被玩家修改，保留修改结果（原 " + e.originalDefName + " 已可用）";
                        result.skipped.Add(item);
                    }
                    continue;
                }
                if (e.restore && !wasResolved && nowResolved)
                {
                    item.reason = "已恢复依赖：" + e.currentDefName;
                    result.restored.Add(item);
                }
                else if (!nowResolved && (e.restore || !wasResolved))
                {
                    string defIssue = BlueprintDependencyRules.DescribeIssue(e.currentIssue);
                    string stuffIssue = BlueprintDependencyRules.DescribeIssue(e.currentStuffIssue);
                    item.reason = e.currentIssue != BlueprintDependencyIssue.None
                        ? "仍缺少定义：" + (string.IsNullOrEmpty(e.currentDefName) ? e.originalDefName : e.currentDefName) + "（" + defIssue + "）"
                        : "仍缺少材料定义：" + e.currentStuffDefName + "（" + stuffIssue + "）";
                    result.stillMissing.Add(item);
                }
            }
            result.success = true;
            result.message = "恢复依赖：已恢复 " + result.restored.Count + " 项，保留替换/修改/移除 " + result.skipped.Count + " 项，仍缺 " + result.stillMissing.Count + " 项。";
            return result;
        }

        /// <summary>为指定条目寻找兼容替代（Part 按接口/尺寸；建筑按占地/类别）。</summary>
        public List<BlueprintSubstitutionCandidate> FindSubstitutes(string entryId, IBlueprintContentProbe probe)
        {
            BlueprintEntry? e = FindEntry(entryId);
            if (e == null) return new List<BlueprintSubstitutionCandidate>();
            return BlueprintSubstitutionRules.FindCandidates(this, e, probe);
        }

        /// <summary>批量自动替换缺定义条目（只替换当前定义缺失的条目；缺材料/材质不自动替换）。</summary>
        public BlueprintBatchEditResult ReplaceMissingWithCandidates(IBlueprintContentProbe probe, IEnumerable<string>? entryIds = null)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            var result = new BlueprintBatchEditResult();
            RefreshDependencies(probe);
            HashSet<string>? filter = entryIds == null ? null : new HashSet<string>(entryIds.Where(id => id != null), StringComparer.Ordinal);
            bool anyMissingTarget = false;
            foreach (BlueprintEntry e in entries)
            {
                if (e == null || e.removed) continue;
                if (filter != null && !filter.Contains(e.entryId)) continue;
                bool missingOwnDef = e.currentIssue != BlueprintDependencyIssue.None;
                if (!missingOwnDef)
                {
                    if (filter != null)
                        result.skipped.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = e.currentDefName, reason = "定义可用，无需替换" });
                    continue;
                }
                anyMissingTarget = true;
                List<BlueprintSubstitutionCandidate> candidates = BlueprintSubstitutionRules.FindCandidates(this, e, probe);
                if (candidates.Count == 0)
                {
                    result.skipped.Add(new BlueprintEditRecord
                    {
                        entryId = e.entryId,
                        fromDefName = e.currentDefName,
                        reason = "没有兼容替代：" + BlueprintSubstitutionRules.DescribeRequirement(e)
                    });
                    continue;
                }
                BlueprintSubstitutionCandidate best = candidates[0];
                BlueprintEditResult applied = ApplyEntryDef(e.entryId, best.defName);
                if (applied.success)
                    result.changed.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = applied.fromDefName, toDefName = applied.toDefName, reason = best.reason });
                else
                    result.skipped.Add(new BlueprintEditRecord { entryId = e.entryId, fromDefName = e.currentDefName, reason = applied.message });
            }
            if (!anyMissingTarget)
            {
                result.success = false;
                result.message = "没有缺定义的可替换条目。";
                return result;
            }
            RefreshDependencies(probe);
            SyncStages();
            result.success = result.changed.Count > 0;
            result.message = "自动替换缺件：替换 " + result.changed.Count + " 项，未替换 " + result.skipped.Count + " 项。";
            return result;
        }
    }

    public sealed class BlueprintEditRecord
    {
        public string entryId = "";
        public string fromDefName = "";
        public string toDefName = "";
        public string reason = "";
    }

    public sealed class BlueprintEditResult
    {
        public bool success;
        public string message = "";
        public string entryId = "";
        public string fromDefName = "";
        public string toDefName = "";
    }

    public sealed class BlueprintBatchEditResult
    {
        public bool success;
        public string message = "";
        public List<BlueprintEditRecord> changed = new();
        public List<BlueprintEditRecord> skipped = new();
    }

    public sealed class BlueprintRestoreItem
    {
        public string entryId = "";
        public BlueprintEntryKind kind;
        public string originalDefName = "";
        public string currentDefName = "";
        public string reason = "";
    }

    public sealed class BlueprintRestoreResult
    {
        public bool success;
        public string message = "";
        public List<BlueprintRestoreItem> restored = new();
        public List<BlueprintRestoreItem> skipped = new();
        public List<BlueprintRestoreItem> stillMissing = new();
        public BlueprintDependencyReport? report;
    }

    public sealed class BlueprintSubstitutionCandidate
    {
        public string defName = "";
        public double score;
        public string reason = "";
        public BlueprintDefInfo? info;
    }

    /// <summary>
    /// 替代候选（§2）：Part 按 ShipPartDef 类别/接口/尺寸；建筑按占地（可旋转则允许长宽互换）/类别/标签。
    /// 只返回真实存在的候选；占位项不会凭空获得原定义能力，替代后按替代件的真实定义生效。
    /// </summary>
    public static class BlueprintSubstitutionRules
    {
        public const float DefaultMaxSizeRatio = 2f;
        public const float DefaultMinSizeRatio = 0.5f;

        public static List<BlueprintSubstitutionCandidate> FindCandidates(BlueprintDocument? document, BlueprintEntry entry, IBlueprintContentProbe probe,
            float maxSizeRatio = DefaultMaxSizeRatio, float minSizeRatio = DefaultMinSizeRatio)
        {
            var result = new List<BlueprintSubstitutionCandidate>();
            if (entry == null || probe == null) return result;
            if (entry.kind == BlueprintEntryKind.Part)
            {
                // 没有任何类别/接口/尺寸元数据的缺件不盲配替代，避免把来历不明的定义换成随机件。
                bool hasMetadata = !string.IsNullOrEmpty(entry.originalCategory) || (entry.originalInterfaceIds != null && entry.originalInterfaceIds.Count > 0)
                    || entry.originalSizeX > 0f || entry.originalSizeZ > 0f;
                if (hasMetadata) FindPartCandidates(document, entry, probe, result, maxSizeRatio, minSizeRatio);
            }
            else if (entry.kind == BlueprintEntryKind.Building)
            {
                bool hasMetadata = !string.IsNullOrEmpty(entry.originalCategory) || (entry.originalTags != null && entry.originalTags.Count > 0);
                if (hasMetadata) FindBuildingCandidates(entry, probe, result);
            }
            result.Sort((a, b) =>
            {
                int byScore = b.score.CompareTo(a.score);
                return byScore != 0 ? byScore : string.CompareOrdinal(a.defName, b.defName);
            });
            return result;
        }

        private static void FindPartCandidates(BlueprintDocument? document, BlueprintEntry entry, IBlueprintContentProbe probe,
            List<BlueprintSubstitutionCandidate> result, float maxSizeRatio, float minSizeRatio)
        {
            string requiredCategory = entry.originalCategory ?? "";
            var requiredInterfaces = new HashSet<string>(StringComparer.Ordinal);
            if (document?.entries != null)
            {
                foreach (BlueprintEntry other in document.entries)
                {
                    if (other == null || other.kind != BlueprintEntryKind.Part || other.removed) continue;
                    if (other.part == null) continue;
                    if (other.part.parentPartId == entry.entryId && !string.IsNullOrEmpty(other.part.parentInterfaceId))
                        requiredInterfaces.Add(other.part.parentInterfaceId);
                }
            }
            float ox = entry.originalSizeX > 0f ? entry.originalSizeX : Math.Max(1, entry.width);
            float oy = entry.originalSizeY > 0f ? entry.originalSizeY : 1f;
            float oz = entry.originalSizeZ > 0f ? entry.originalSizeZ : Math.Max(1, entry.height);
            foreach (BlueprintDefInfo info in probe.Enumerate(BlueprintDefKind.ShipPart))
            {
                if (info == null || !info.typeMatches || string.IsNullOrEmpty(info.defName)) continue;
                if (string.Equals(info.defName, entry.currentDefName, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(requiredCategory) && !string.Equals(info.category, requiredCategory, StringComparison.OrdinalIgnoreCase)) continue;
                if (info.sizeX <= 0f || info.sizeY <= 0f || info.sizeZ <= 0f) continue;
                if (!WithinRatio(info.sizeX, ox, minSizeRatio, maxSizeRatio) || !WithinRatio(info.sizeY, oy, minSizeRatio, maxSizeRatio) || !WithinRatio(info.sizeZ, oz, minSizeRatio, maxSizeRatio)) continue;
                bool interfacesOk = requiredInterfaces.Count == 0;
                if (!interfacesOk && info.interfaceIds != null)
                {
                    interfacesOk = true;
                    foreach (string required in requiredInterfaces)
                        if (!info.interfaceIds.Contains(required)) { interfacesOk = false; break; }
                }
                if (!interfacesOk) continue;
                double sizeDiff = Math.Abs(Math.Log(Math.Max(info.sizeX, 1e-4f) / Math.Max(ox, 1e-4f)))
                    + Math.Abs(Math.Log(Math.Max(info.sizeY, 1e-4f) / Math.Max(oy, 1e-4f)))
                    + Math.Abs(Math.Log(Math.Max(info.sizeZ, 1e-4f) / Math.Max(oz, 1e-4f)));
                double score = 100.0 - sizeDiff * 10.0 + requiredInterfaces.Count * 5.0;
                result.Add(new BlueprintSubstitutionCandidate
                {
                    defName = info.defName,
                    score = score,
                    info = info,
                    reason = "Part 接口 " + requiredInterfaces.Count + " 项兼容；类别 " + info.category + "；尺寸 " + info.sizeX.ToString("0.##") + "×" + info.sizeY.ToString("0.##") + "×" + info.sizeZ.ToString("0.##")
                        + "（原 " + ox.ToString("0.##") + "×" + oy.ToString("0.##") + "×" + oz.ToString("0.##") + "）"
                });
            }
        }

        private static void FindBuildingCandidates(BlueprintEntry entry, IBlueprintContentProbe probe, List<BlueprintSubstitutionCandidate> result)
        {
            int ow = entry.originalWidth > 0 ? entry.originalWidth : entry.width;
            int oh = entry.originalHeight > 0 ? entry.originalHeight : entry.height;
            if (ow <= 0) ow = Math.Max(1, entry.width);
            if (oh <= 0) oh = Math.Max(1, entry.height);
            string requiredCategory = entry.originalCategory ?? "";
            List<string> origTags = entry.originalTags ?? new List<string>();
            foreach (BlueprintDefInfo info in probe.Enumerate(BlueprintDefKind.Building))
            {
                if (info == null || !info.typeMatches || string.IsNullOrEmpty(info.defName)) continue;
                if (string.Equals(info.defName, entry.currentDefName, StringComparison.Ordinal)) continue;
                if (info.width <= 0 || info.height <= 0) continue;
                bool sameDims = info.width == ow && info.height == oh;
                bool swappedDims = info.width == oh && info.height == ow && (info.rotatable || entry.originalRotatable || (entry.rotation % 2) == 0);
                if (!sameDims && !swappedDims) continue;
                if (!string.IsNullOrEmpty(requiredCategory) && !string.Equals(info.category, requiredCategory, StringComparison.OrdinalIgnoreCase)) continue;
                int overlap = 0;
                bool candidateHasTags = info.tags != null && info.tags.Count > 0;
                if (origTags.Count > 0 && candidateHasTags)
                {
                    foreach (string tag in origTags)
                        if (info.tags!.Contains(tag)) overlap++;
                    if (overlap == 0) continue;
                }
                double score = 100.0 + overlap * 10.0 + (sameDims ? 5.0 : 0.0);
                result.Add(new BlueprintSubstitutionCandidate
                {
                    defName = info.defName,
                    score = score,
                    info = info,
                    reason = "建筑占地 " + info.width + "×" + info.height + "（原 " + ow + "×" + oh + "）；类别 " + info.category + "；标签重合 " + overlap
                });
            }
        }

        private static bool WithinRatio(float candidate, float original, float minRatio, float maxRatio)
        {
            if (original <= 0f) return true;
            return candidate >= original * minRatio && candidate <= original * maxRatio;
        }

        public static string DescribeRequirement(BlueprintEntry entry)
        {
            if (entry == null) return "";
            if (entry.kind == BlueprintEntryKind.Part)
            {
                float ox = entry.originalSizeX > 0f ? entry.originalSizeX : entry.width;
                float oy = entry.originalSizeY > 0f ? entry.originalSizeY : 1f;
                float oz = entry.originalSizeZ > 0f ? entry.originalSizeZ : entry.height;
                return "Part 类别 " + (string.IsNullOrEmpty(entry.originalCategory) ? "（未记录）" : entry.originalCategory)
                    + "、尺寸 " + ox.ToString("0.##") + "×" + oy.ToString("0.##") + "×" + oz.ToString("0.##");
            }
            if (entry.kind == BlueprintEntryKind.Building)
                return "建筑占地 " + entry.originalWidth + "×" + entry.originalHeight + "、类别 " + (string.IsNullOrEmpty(entry.originalCategory) ? "（未记录）" : entry.originalCategory);
            return BlueprintDependencyRules.KindLabel(entry.kind) + "不支持自动替代（仅支持 Part 与建筑）";
        }
    }

    /// <summary>从共享 CraftLayoutSnapshot / CraftDesign 捕获蓝图（纯核）。</summary>
    public static class BlueprintCapture
    {
        public static BlueprintDocument FromDesign(CraftDesign design, IBlueprintContentProbe probe, BlueprintCaptureOptions? options = null)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            options ??= new BlueprintCaptureOptions();
            string terrain = string.IsNullOrWhiteSpace(options.defaultDeckTerrainDefName) ? "Concrete" : options.defaultDeckTerrainDefName;
            string roof = options.defaultRoofDefName ?? "";
            var layout = new CraftLayoutSnapshot
            {
                sourceDesignId = design.designId ?? "",
                sourceName = design.name ?? "",
                sourceRevision = design.revision,
                sourceKind = design.kind,
                hull = BlueprintCloner.CloneHull(design.hull ?? new CraftHullSpec()),
                moduleConfig = options.moduleConfig ?? ""
            };
            if (design.hullCells != null)
            {
                var seenCells = new HashSet<(int x, int z)>();
                foreach (CraftHullCell c in design.hullCells)
                {
                    if (c == null) continue;
                    if (seenCells.Add((c.x, c.z))) layout.cells.Add(new CraftLayoutCell(c.x, c.z, terrain, roof));
                }
                if (layout.cells.Count > 0)
                    layout.notes.Add("甲板地形由设计轮廓与默认甲板地形 " + terrain + " 推导；CraftDesign 本身不保存地图地形/建筑。");
            }
            if (design.parts != null)
                foreach (PartPlacement p in design.parts)
                    if (p != null && !p.cancelled) layout.parts.Add(BlueprintCloner.ClonePart(p));
            BlueprintDocument doc = FromLayout(layout, probe, options);
            if (string.IsNullOrEmpty(doc.name)) doc.name = string.IsNullOrEmpty(design.name) ? "未命名蓝图" : design.name;
            return doc;
        }

        public static BlueprintDocument FromLayout(CraftLayoutSnapshot layout, IBlueprintContentProbe probe, BlueprintCaptureOptions? options = null)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            options ??= new BlueprintCaptureOptions();
            var doc = new BlueprintDocument
            {
                formatVersion = BlueprintDocument.CurrentFormatVersion,
                blueprintId = string.IsNullOrEmpty(options.blueprintId) ? "blueprint-" + Guid.NewGuid().ToString("N") : options.blueprintId!,
                name = !string.IsNullOrEmpty(options.name) ? options.name! : (!string.IsNullOrEmpty(layout.sourceName) ? layout.sourceName : "未命名蓝图"),
                author = options.author ?? "",
                description = options.description ?? "",
                createdUtc = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                revision = Math.Max(1, layout.sourceRevision),
                sourceDesignId = layout.sourceDesignId ?? "",
                sourceName = layout.sourceName ?? "",
                sourceRevision = layout.sourceRevision,
                sourceKind = layout.sourceKind,
                hull = BlueprintCloner.CloneHull(layout.hull),
                moduleConfig = !string.IsNullOrEmpty(layout.moduleConfig) ? layout.moduleConfig : (options.moduleConfig ?? ""),
                notes = layout.notes != null ? new List<string>(layout.notes) : new List<string>()
            };
            // 归一化：地形/建筑平移为 0 基，使 CraftLayoutSnapshot.EffectiveWidth/Height 可用。
            int minX = 0, minZ = 0;
            bool anyCellOrBuilding = false;
            if (layout.cells != null)
                foreach (CraftLayoutCell c in layout.cells)
                    if (c != null) { if (!anyCellOrBuilding) { minX = c.x; minZ = c.z; anyCellOrBuilding = true; } else { minX = Math.Min(minX, c.x); minZ = Math.Min(minZ, c.z); } }
            if (layout.buildings != null)
                foreach (CraftLayoutBuilding b in layout.buildings)
                    if (b != null) { if (!anyCellOrBuilding) { minX = b.x; minZ = b.z; anyCellOrBuilding = true; } else { minX = Math.Min(minX, b.x); minZ = Math.Min(minZ, b.z); } }
            if (!anyCellOrBuilding) { minX = 0; minZ = 0; }
            int ShiftX = anyCellOrBuilding ? -minX : 0;
            int ShiftZ = anyCellOrBuilding ? -minZ : 0;

            // ── 船体条目 ──
            {
                CraftHullSpec h = layout.hull ?? new CraftHullSpec();
                BlueprintDefInfo hinfo = string.IsNullOrEmpty(h.defName) ? new BlueprintDefInfo { kind = BlueprintDefKind.ShipPart } : probe.Describe(BlueprintDefKind.ShipPart, h.defName);
                var he = new BlueprintEntry
                {
                    entryId = "hull",
                    kind = BlueprintEntryKind.Hull,
                    originalDefName = h.defName ?? "",
                    currentDefName = h.defName ?? "",
                    displayName = !string.IsNullOrEmpty(hinfo.displayName) ? hinfo.displayName : "船体",
                    sourceMod = hinfo.sourceMod ?? "",
                    sourceModName = hinfo.sourceModName ?? "",
                    originalTypeName = hinfo.actualTypeName ?? "",
                    connection = ""
                };
                FillMetadataFromInfo(he, hinfo, h.defName ?? "");
                doc.entries.Add(he);
            }

            // ── 地形/屋顶（同坐标可分别成条，便于缺件时独立占位/替换/恢复）──
            var cellSeen = new HashSet<(string kind, int x, int z)>();
            if (layout.cells != null)
            {
                var orderedCells = new List<CraftLayoutCell>();
                foreach (CraftLayoutCell c in layout.cells) if (c != null) orderedCells.Add(c);
                orderedCells.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
                foreach (CraftLayoutCell c in orderedCells)
                {
                    int x = c.x + ShiftX;
                    int z = c.z + ShiftZ;
                    if (!string.IsNullOrEmpty(c.terrainDefName) && cellSeen.Add(("terrain", x, z)))
                    {
                        BlueprintDefInfo info = probe.Describe(BlueprintDefKind.Terrain, c.terrainDefName);
                        var e = new BlueprintEntry
                        {
                            entryId = "terrain:" + x + ":" + z,
                            kind = BlueprintEntryKind.Terrain,
                            originalDefName = c.terrainDefName,
                            currentDefName = c.terrainDefName,
                            displayName = !string.IsNullOrEmpty(info.displayName) ? info.displayName : c.terrainDefName,
                            sourceMod = info.sourceMod ?? "",
                            sourceModName = info.sourceModName ?? "",
                            originalTypeName = info.actualTypeName ?? "",
                            x = x, z = z, width = 1, height = 1, originalWidth = 1, originalHeight = 1
                        };
                        FillMetadataFromInfo(e, info, c.terrainDefName);
                        doc.entries.Add(e);
                    }
                    if (!string.IsNullOrEmpty(c.roofDefName) && cellSeen.Add(("roof", x, z)))
                    {
                        BlueprintDefInfo info = probe.Describe(BlueprintDefKind.Roof, c.roofDefName);
                        var e = new BlueprintEntry
                        {
                            entryId = "roof:" + x + ":" + z,
                            kind = BlueprintEntryKind.Roof,
                            originalDefName = c.roofDefName,
                            currentDefName = c.roofDefName,
                            displayName = !string.IsNullOrEmpty(info.displayName) ? info.displayName : c.roofDefName,
                            sourceMod = info.sourceMod ?? "",
                            sourceModName = info.sourceModName ?? "",
                            originalTypeName = info.actualTypeName ?? "",
                            x = x, z = z, width = 1, height = 1, originalWidth = 1, originalHeight = 1
                        };
                        FillMetadataFromInfo(e, info, c.roofDefName);
                        doc.entries.Add(e);
                    }
                }
            }

            // ── 建筑 ──
            if (layout.buildings != null)
            {
                var orderedBuildings = new List<CraftLayoutBuilding>();
                foreach (CraftLayoutBuilding b in layout.buildings) if (b != null) orderedBuildings.Add(b);
                orderedBuildings.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : (a.x != b.x ? a.x.CompareTo(b.x) : string.CompareOrdinal(a.defName, b.defName)));
                int bi = 0;
                foreach (CraftLayoutBuilding b in orderedBuildings)
                {
                    CraftLayoutBuilding clone = BlueprintCloner.CloneBuilding(b);
                    int x = clone.x + ShiftX;
                    int z = clone.z + ShiftZ;
                    int bw = Math.Max(1, clone.width);
                    int bh = Math.Max(1, clone.height);
                    BlueprintDefInfo info = probe.Describe(BlueprintDefKind.Building, clone.defName);
                    string sourceMod = !string.IsNullOrEmpty(clone.sourceMod) ? clone.sourceMod : (info.sourceMod ?? "");
                    var e = new BlueprintEntry
                    {
                        entryId = "building:" + bi++,
                        kind = BlueprintEntryKind.Building,
                        sourceMod = sourceMod,
                        sourceModName = info.sourceModName ?? "",
                        displayName = !string.IsNullOrEmpty(info.displayName) ? info.displayName : clone.defName,
                        originalTypeName = info.actualTypeName ?? "",
                        originalCategory = info.category ?? "",
                        originalTags = info.tags != null ? new List<string>(info.tags) : new List<string>(),
                        originalDefName = clone.defName ?? "",
                        currentDefName = clone.defName ?? "",
                        originalStuffDefName = clone.stuffDefName ?? "",
                        currentStuffDefName = clone.stuffDefName ?? "",
                        originalConfig = clone.config ?? "",
                        currentConfig = clone.config ?? "",
                        x = x, z = z, width = bw, height = bh, originalWidth = bw, originalHeight = bh,
                        rotation = clone.rotation,
                        originalRotatable = info.rotatable,
                        building = clone
                    };
                    clone.x = x; clone.z = z; clone.width = bw; clone.height = bh;
                    if (!string.IsNullOrEmpty(sourceMod)) clone.sourceMod = sourceMod;
                    FillMetadataFromInfo(e, info, clone.defName);
                    if (string.IsNullOrEmpty(e.originalCategory) && info.typeMatches) e.originalCategory = info.category ?? "";
                    doc.entries.Add(e);
                }
            }

            // ── 外部 Part（连接/变换/stageId/blockId 原样保留）──
            if (layout.parts != null)
            {
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                int pi = 0;
                foreach (PartPlacement p in layout.parts)
                {
                    if (p == null || p.cancelled) continue;
                    PartPlacement clone = BlueprintCloner.ClonePart(p);
                    string id = string.IsNullOrEmpty(clone.instanceId) ? "part:" + pi : clone.instanceId;
                    while (!seenIds.Add(id)) id = id + "#" + pi;
                    clone.instanceId = id;
                    pi++;
                    BlueprintDefInfo info = probe.Describe(BlueprintDefKind.ShipPart, clone.defName);
                    int w = info.typeMatches && info.sizeX > 0f ? Math.Max(1, (int)MathF.Ceiling(info.sizeX)) : 1;
                    int hh = info.typeMatches && info.sizeZ > 0f ? Math.Max(1, (int)MathF.Ceiling(info.sizeZ)) : 1;
                    string connection = clone.parentPartId ?? "";
                    if (!string.IsNullOrEmpty(clone.parentInterfaceId)) connection = connection + "/" + clone.parentInterfaceId;
                    var e = new BlueprintEntry
                    {
                        entryId = id,
                        kind = BlueprintEntryKind.Part,
                        sourceMod = info.sourceMod ?? "",
                        sourceModName = info.sourceModName ?? "",
                        displayName = !string.IsNullOrEmpty(info.displayName) ? info.displayName : clone.defName,
                        originalTypeName = info.actualTypeName ?? "",
                        originalCategory = info.category ?? "",
                        originalTags = info.tags != null ? new List<string>(info.tags) : new List<string>(),
                        originalInterfaceIds = info.interfaceIds != null ? new List<string>(info.interfaceIds) : new List<string>(),
                        originalInterfaceKinds = info.interfaceKinds != null ? new List<string>(info.interfaceKinds) : new List<string>(),
                        originalSizeX = info.sizeX, originalSizeY = info.sizeY, originalSizeZ = info.sizeZ,
                        originalRotatable = info.rotatable,
                        originalDefName = clone.defName ?? "",
                        currentDefName = clone.defName ?? "",
                        x = 0, z = 0, width = w, height = hh, originalWidth = w, originalHeight = hh,
                        rotation = 0,
                        connection = connection,
                        stageId = clone.stageId,
                        blockId = clone.blockId,
                        part = clone
                    };
                    FillMetadataFromInfo(e, info, clone.defName);
                    if (string.IsNullOrEmpty(e.originalCategory) && info.typeMatches) e.originalCategory = info.category ?? "";
                    doc.entries.Add(e);
                }
            }

            doc.width = Math.Max(0, layout.width);
            doc.height = Math.Max(0, layout.height);
            doc.RecomputeExtent();
            doc.SyncStages();
            doc.RefreshDependencies(probe);
            return doc;
        }

        private static void FillMetadataFromInfo(BlueprintEntry e, BlueprintDefInfo info, string defName)
        {
            if (info == null) return;
            if (string.IsNullOrEmpty(e.displayName)) e.displayName = info.displayName ?? defName;
            if (string.IsNullOrEmpty(e.sourceMod)) e.sourceMod = info.sourceMod ?? "";
            if (string.IsNullOrEmpty(e.sourceModName)) e.sourceModName = info.sourceModName ?? "";
            if (string.IsNullOrEmpty(e.originalTypeName)) e.originalTypeName = info.actualTypeName ?? "";
            if (string.IsNullOrEmpty(e.originalCategory)) e.originalCategory = info.category ?? "";
            if (e.originalTags.Count == 0 && info.tags != null && info.tags.Count > 0) e.originalTags.AddRange(info.tags);
            if (e.kind == BlueprintEntryKind.Part)
            {
                if (e.originalInterfaceIds.Count == 0 && info.interfaceIds != null && info.interfaceIds.Count > 0) e.originalInterfaceIds.AddRange(info.interfaceIds);
                if (e.originalInterfaceKinds.Count == 0 && info.interfaceKinds != null && info.interfaceKinds.Count > 0) e.originalInterfaceKinds.AddRange(info.interfaceKinds);
                if (e.originalSizeX <= 0f && info.sizeX > 0f) e.originalSizeX = info.sizeX;
                if (e.originalSizeY <= 0f && info.sizeY > 0f) e.originalSizeY = info.sizeY;
                if (e.originalSizeZ <= 0f && info.sizeZ > 0f) e.originalSizeZ = info.sizeZ;
            }
            if (info.rotatable) e.originalRotatable = true;
        }
    }

    /// <summary>施工计划输入检查（可选）：委托返回 null = 通过，返回字符串 = 阻塞原因；未提供的检查会标记预测不完整。</summary>
    public sealed class BlueprintPlanContext
    {
        /// <summary>解锁/研究检查（运行时 = 真实研究进度；纯测试可注入）。</summary>
        public Func<BlueprintEntry, string?>? checkUnlock;
        /// <summary>材料检查（运行时 = 地图实际库存，按计划顺序扣减；纯测试可注入）。</summary>
        public Func<BlueprintEntry, string?>? checkMaterial;
        /// <summary>设施检查（运行时 = 子模组注册的设施提供者；未注册则预测不完整）。</summary>
        public Func<BlueprintEntry, string?>? checkFacility;
    }

    public sealed class BlueprintBuildStep
    {
        public string entryId = "";
        public BlueprintEntryKind kind;
        public BlueprintEntryStatus status;
        public int order;
        public string originalDefName = "";
        public string currentDefName = "";
        public string displayName = "";
        public string sourceMod = "";
        public string sourceModName = "";
        public int x;
        public int z;
        public int width = 1;
        public int height = 1;
        public int rotation;
        public string connection = "";
        public int stageId;
        public int blockId = -1;
        public string config = "";
        public bool substituted;
        public bool modified;
        public bool removed;
        public bool restore;
        /// <summary>状态为 Ready/Substituted 且输入检查未被阻塞：可开始施工。</summary>
        public bool canStart;
        /// <summary>状态阻塞原因（缺件/依赖/移除/替代说明）；可开工时为空。</summary>
        public string reason = "";
        /// <summary>输入检查阻塞原因（解锁/材料/设施）；未阻塞为空。</summary>
        public string inputBlockReason = "";
    }

    public sealed class BlueprintBuildPlan
    {
        public string blueprintId = "";
        public string name = "";
        public List<BlueprintBuildStep> steps = new();
        public bool predictionIncomplete;
        public List<string> missingInputs = new();
        public int readyCount;
        public int substitutedCount;
        public int blockedMissingCount;
        public int blockedByDependencyCount;
        public int removedCount;
        public int canStartCount;
        public int inputBlockedCount;

        public bool anyCanStart => canStartCount > 0;

        public List<BlueprintBuildStep> StartableSteps()
        {
            var list = new List<BlueprintBuildStep>();
            foreach (BlueprintBuildStep s in steps) if (s != null && s.canStart) list.Add(s);
            return list;
        }

        /// <summary>占位/受阻/替代/移除（非纯 Ready）的条目，供占位预览与 UI 说明。</summary>
        public List<BlueprintBuildStep> PlaceholderSteps()
        {
            var list = new List<BlueprintBuildStep>();
            foreach (BlueprintBuildStep s in steps)
                if (s != null && s.status != BlueprintEntryStatus.Ready) list.Add(s);
            return list;
        }

        public string Summary()
        {
            string text = "可开工 " + canStartCount + " 项";
            if (substitutedCount > 0) text += "（含替代 " + substitutedCount + "）";
            text += "；缺件 " + blockedMissingCount + "；依赖阻塞 " + blockedByDependencyCount + "；已移除 " + removedCount + "。";
            if (inputBlockedCount > 0) text += "输入阻塞 " + inputBlockedCount + " 项。";
            if (predictionIncomplete) text += "预测不完整：" + string.Join("、", missingInputs) + "。";
            return text;
        }
    }

    /// <summary>
    /// 施工计划（纯核）：为每条目生成 Ready/BlockedMissing/BlockedByDependency/Substituted/Removed。
    /// · 无关条目可开工；缺件及其依赖者等待；缺四张床不会阻止整船；
    /// · 占位（缺件/依赖阻塞/移除）不进入可开工集合，不产生实体；
    /// · 输入检查（解锁/材料/设施）未提供的项会标记 predictionIncomplete + missingInputs。
    /// </summary>
    public static class BlueprintBuildPlanner
    {
        public static BlueprintBuildPlan Plan(BlueprintDocument document, IBlueprintContentProbe probe, BlueprintPlanContext? context = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            document.RefreshDependencies(probe);
            var plan = new BlueprintBuildPlan { blueprintId = document.blueprintId ?? "", name = document.name ?? "" };

            BlueprintEntry? hullEntry = null;
            var byId = new Dictionary<string, BlueprintEntry>(StringComparer.Ordinal);
            foreach (BlueprintEntry e in document.entries ?? new List<BlueprintEntry>())
            {
                if (e == null) continue;
                if (e.kind == BlueprintEntryKind.Hull && !e.removed && hullEntry == null) hullEntry = e;
                if (!string.IsNullOrEmpty(e.entryId) && !byId.ContainsKey(e.entryId)) byId[e.entryId] = e;
            }
            var memo = new Dictionary<BlueprintEntry, (BlueprintEntryStatus status, string reason)>();
            var visiting = new HashSet<BlueprintEntry>();
            string hullId = string.IsNullOrEmpty(document.hull?.instanceId) ? ShipGeometry.HullPartId : document.hull!.instanceId;

            (BlueprintEntryStatus status, string reason) Resolve(BlueprintEntry e)
            {
                if (memo.TryGetValue(e, out (BlueprintEntryStatus status, string reason) cached)) return cached;
                if (!visiting.Add(e)) return (BlueprintEntryStatus.BlockedByDependency, "父件链存在循环");
                (BlueprintEntryStatus status, string reason) result;
                string subReason = "使用替代定义：" + e.currentDefName + "（原 " + e.originalDefName + "）";
                if (e.removed)
                {
                    result = (BlueprintEntryStatus.Removed, "已被玩家移除");
                }
                else if (e.currentIssue != BlueprintDependencyIssue.None)
                {
                    string name = string.IsNullOrEmpty(e.currentDefName) ? e.originalDefName : e.currentDefName;
                    result = (BlueprintEntryStatus.BlockedMissing, "缺少定义：" + name + "（" + BlueprintDependencyRules.DescribeIssue(e.currentIssue) + "）");
                }
                else if (e.kind == BlueprintEntryKind.Building && e.currentStuffIssue != BlueprintDependencyIssue.None)
                {
                    result = (BlueprintEntryStatus.BlockedByDependency, "材料定义缺失：" + e.currentStuffDefName + "（" + BlueprintDependencyRules.DescribeIssue(e.currentStuffIssue) + "）");
                }
                else if (e.kind == BlueprintEntryKind.Part)
                {
                    string parentId = e.part?.parentPartId ?? "";
                    string iface = e.part?.parentInterfaceId ?? "";
                    bool root = string.IsNullOrEmpty(parentId) || parentId == hullId || parentId == ShipGeometry.HullPartId || (hullEntry != null && parentId == hullEntry.entryId);
                    if (root)
                    {
                        if (hullEntry != null && !ReferenceEquals(hullEntry, e))
                        {
                            (BlueprintEntryStatus hs, string hr) = Resolve(hullEntry);
                            if (hs == BlueprintEntryStatus.BlockedMissing || hs == BlueprintEntryStatus.BlockedByDependency || hs == BlueprintEntryStatus.Removed)
                                result = (BlueprintEntryStatus.BlockedByDependency, "船体依赖未满足：" + hr);
                            else
                                result = e.substituted ? (BlueprintEntryStatus.Substituted, subReason) : (BlueprintEntryStatus.Ready, "");
                        }
                        else
                        {
                            result = e.substituted ? (BlueprintEntryStatus.Substituted, subReason) : (BlueprintEntryStatus.Ready, "");
                        }
                    }
                    else if (!byId.TryGetValue(parentId, out BlueprintEntry? parent))
                    {
                        result = (BlueprintEntryStatus.BlockedByDependency, "父件不在布局中：" + parentId);
                    }
                    else
                    {
                        (BlueprintEntryStatus ps, string pr) = Resolve(parent);
                        if (ps == BlueprintEntryStatus.BlockedMissing || ps == BlueprintEntryStatus.BlockedByDependency || ps == BlueprintEntryStatus.Removed)
                        {
                            result = (BlueprintEntryStatus.BlockedByDependency, "父件 " + parentId + " 未就绪：" + pr);
                        }
                        else if (ps == BlueprintEntryStatus.Substituted && !string.IsNullOrEmpty(iface))
                        {
                            BlueprintDefInfo pinfo = probe.Describe(BlueprintDefKind.ShipPart, parent.currentDefName);
                            if (!pinfo.typeMatches || pinfo.interfaceIds == null || !pinfo.interfaceIds.Contains(iface))
                                result = (BlueprintEntryStatus.BlockedByDependency, "替代父件 " + parent.currentDefName + " 不提供接口 " + iface);
                            else
                                result = e.substituted ? (BlueprintEntryStatus.Substituted, subReason) : (BlueprintEntryStatus.Ready, "");
                        }
                        else
                        {
                            result = e.substituted ? (BlueprintEntryStatus.Substituted, subReason) : (BlueprintEntryStatus.Ready, "");
                        }
                    }
                }
                else
                {
                    result = e.substituted ? (BlueprintEntryStatus.Substituted, subReason) : (BlueprintEntryStatus.Ready, "");
                }
                visiting.Remove(e);
                memo[e] = result;
                return result;
            }

            // 排序：地形 → 建筑 → 屋顶 → Part（按 stageId/blockId/原顺序）→ 船体（仅参考，放最后，避免“放置下一项”先空耗一次）。
            List<BlueprintEntry> allEntries = document.entries ?? new List<BlueprintEntry>();
            var indexed = new List<(BlueprintEntry entry, int index)>();
            for (int i = 0; i < allEntries.Count; i++)
                if (allEntries[i] != null) indexed.Add((allEntries[i], i));
            indexed.Sort((a, b) =>
            {
                int ra = RankOf(a.entry.kind), rb = RankOf(b.entry.kind);
                if (ra != rb) return ra.CompareTo(rb);
                if (a.entry.kind == BlueprintEntryKind.Part)
                {
                    int byStage = a.entry.stageId.CompareTo(b.entry.stageId);
                    if (byStage != 0) return byStage;
                    int byBlock = a.entry.blockId.CompareTo(b.entry.blockId);
                    if (byBlock != 0) return byBlock;
                    return a.index.CompareTo(b.index);
                }
                int byZ = a.entry.z.CompareTo(b.entry.z);
                if (byZ != 0) return byZ;
                int byX = a.entry.x.CompareTo(b.entry.x);
                if (byX != 0) return byX;
                return a.index.CompareTo(b.index);
            });

            int order = 0;
            foreach ((BlueprintEntry e, int _) in indexed)
            {
                (BlueprintEntryStatus status, string reason) state = Resolve(e);
                bool hullReference = e.kind == BlueprintEntryKind.Hull;
                var step = new BlueprintBuildStep
                {
                    entryId = e.entryId ?? "",
                    kind = e.kind,
                    status = state.status,
                    order = order++,
                    originalDefName = e.originalDefName ?? "",
                    currentDefName = e.currentDefName ?? "",
                    displayName = e.displayName ?? "",
                    sourceMod = e.sourceMod ?? "",
                    sourceModName = e.sourceModName ?? "",
                    x = e.x, z = e.z, width = e.width, height = e.height, rotation = e.rotation,
                    connection = e.connection ?? "",
                    stageId = e.stageId,
                    blockId = e.blockId,
                    config = e.currentConfig ?? "",
                    substituted = e.substituted,
                    modified = e.modified,
                    removed = e.removed,
                    restore = e.restore,
                    reason = state.reason ?? "",
                    canStart = !hullReference && (state.status == BlueprintEntryStatus.Ready || state.status == BlueprintEntryStatus.Substituted)
                };
                if (hullReference && string.IsNullOrEmpty(step.reason)) step.reason = "船体仅作为参考与接口来源，不单独施工。";
                plan.steps.Add(step);
                switch (step.status)
                {
                    case BlueprintEntryStatus.Ready: plan.readyCount++; break;
                    case BlueprintEntryStatus.Substituted: plan.substitutedCount++; break;
                    case BlueprintEntryStatus.BlockedMissing: plan.blockedMissingCount++; break;
                    case BlueprintEntryStatus.BlockedByDependency: plan.blockedByDependencyCount++; break;
                    case BlueprintEntryStatus.Removed: plan.removedCount++; break;
                }
            }

            // 输入检查：只对可开工候选执行；未提供的检查标记预测不完整。
            bool hasCandidate = plan.steps.Any(s => s.canStart);
            if (hasCandidate)
            {
                var missing = new List<string>();
                if (context == null || context.checkUnlock == null) missing.Add("解锁（未校验）");
                if (context == null || context.checkMaterial == null) missing.Add("材料（未校验）");
                if (context == null || context.checkFacility == null) missing.Add("设施（未校验）");
                plan.missingInputs = missing;
                plan.predictionIncomplete = missing.Count > 0;
                foreach (BlueprintBuildStep step in plan.steps)
                {
                    if (!step.canStart) continue;
                    BlueprintEntry? entry = document.FindEntry(step.entryId);
                    if (entry == null) { step.canStart = false; step.inputBlockReason = "条目不存在"; plan.inputBlockedCount++; continue; }
                    if (context != null)
                    {
                        if (context.checkUnlock != null)
                        {
                            string? r = SafeCheck(context.checkUnlock, entry, "解锁");
                            if (!string.IsNullOrEmpty(r)) { step.canStart = false; step.inputBlockReason = r!; }
                        }
                        if (step.canStart && context.checkMaterial != null)
                        {
                            string? r = SafeCheck(context.checkMaterial, entry, "材料");
                            if (!string.IsNullOrEmpty(r)) { step.canStart = false; step.inputBlockReason = r!; }
                        }
                        if (step.canStart && context.checkFacility != null)
                        {
                            string? r = SafeCheck(context.checkFacility, entry, "设施");
                            if (!string.IsNullOrEmpty(r)) { step.canStart = false; step.inputBlockReason = r!; }
                        }
                    }
                    if (!step.canStart) plan.inputBlockedCount++;
                }
            }
            plan.canStartCount = plan.steps.Count(s => s.canStart);
            return plan;
        }

        private static string? SafeCheck(Func<BlueprintEntry, string?> check, BlueprintEntry entry, string label)
        {
            try { return check(entry); }
            catch (Exception e) { return label + "检查异常：" + e.Message; }
        }

        private static int RankOf(BlueprintEntryKind kind)
        {
            switch (kind)
            {
                case BlueprintEntryKind.Terrain: return 0;
                case BlueprintEntryKind.Building: return 1;
                case BlueprintEntryKind.Roof: return 2;
                case BlueprintEntryKind.Part: return 3;
                default: return 4;
            }
        }
    }

    /// <summary>由蓝图条目派生 CraftDesign（供船坞/制造入口）：只包含可开工的真实 Part 与可开工的甲板格；占位不进入设计。</summary>
    public static class BlueprintDesignBridge
    {
        public static CraftDesign ToDesign(BlueprintDocument document, IBlueprintContentProbe probe)
        {
            return ToDesign(document, probe, out _);
        }

        public static CraftDesign ToDesign(BlueprintDocument document, IBlueprintContentProbe probe, out BlueprintBuildPlan plan)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            plan = BlueprintBuildPlanner.Plan(document, probe, null);
            var startable = new HashSet<string>(StringComparer.Ordinal);
            foreach (BlueprintBuildStep s in plan.steps)
                if (s != null && s.canStart) startable.Add(s.entryId);
            var design = new CraftDesign
            {
                designId = "",
                name = string.IsNullOrEmpty(document.name) ? "未命名蓝图" : document.name,
                kind = document.sourceKind,
                hull = BlueprintCloner.CloneHull(document.hull),
                revision = 0,
                isCommitted = false
            };
            design.hull.defName = document.hull?.defName ?? "";
            var cells = new SortedDictionary<(int x, int z), CraftHullCell>();
            foreach (BlueprintEntry e in document.entries ?? new List<BlueprintEntry>())
            {
                if (e == null || e.removed) continue;
                if (e.kind == BlueprintEntryKind.Hull)
                {
                    design.hull.defName = e.currentDefName ?? design.hull.defName;
                    continue;
                }
                if (!startable.Contains(e.entryId)) continue;
                if (e.kind == BlueprintEntryKind.Terrain)
                {
                    if (!cells.ContainsKey((e.x, e.z))) cells[(e.x, e.z)] = new CraftHullCell(e.x, e.z);
                }
                else if (e.kind == BlueprintEntryKind.Part)
                {
                    PartPlacement p = e.part != null ? BlueprintCloner.ClonePart(e.part) : new PartPlacement { instanceId = e.entryId };
                    p.defName = e.currentDefName ?? p.defName;
                    if (string.IsNullOrEmpty(p.instanceId)) p.instanceId = e.entryId;
                    p.cancelled = false;
                    design.parts.Add(p);
                }
            }
            design.hullCells.AddRange(cells.Values);
            return design;
        }
    }

    /// <summary>版本化蓝图 JSON（System.Text.Json，IncludeFields）与 UTF-8 文件读写；无 Verse/Unity 依赖。</summary>
    public static class BlueprintJson
    {
        public const int CurrentFormatVersion = BlueprintDocument.CurrentFormatVersion;

        public static readonly JsonSerializerOptions Options = CreateOptions(true);
        public static readonly JsonSerializerOptions CompactOptions = CreateOptions(false);

        private static JsonSerializerOptions CreateOptions(bool indented)
        {
            var options = new JsonSerializerOptions
            {
                IncludeFields = true,
                WriteIndented = indented,
                IgnoreReadOnlyProperties = true,
                IgnoreReadOnlyFields = true,
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };
            options.Converters.Add(new BlueprintVector3Converter());
            options.Converters.Add(new BlueprintQuaternionConverter());
            return options;
        }

        public static string Serialize(BlueprintDocument document, bool indented = true)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.formatVersion = CurrentFormatVersion;
            return JsonSerializer.Serialize(document, indented ? Options : CompactOptions);
        }

        public static bool TryDeserialize(string? json, out BlueprintDocument? document, out string message)
        {
            document = null;
            message = "";
            if (string.IsNullOrWhiteSpace(json)) { message = "蓝图 JSON 为空。"; return false; }
            try
            {
                BlueprintDocument? doc = JsonSerializer.Deserialize<BlueprintDocument>(json!, Options);
                if (doc == null) { message = "蓝图 JSON 内容为空。"; return false; }
                if (doc.formatVersion > CurrentFormatVersion)
                {
                    message = "蓝图格式版本 " + doc.formatVersion + " 高于当前支持的 " + CurrentFormatVersion + "，请升级框架后再导入。";
                    return false;
                }
                if (doc.formatVersion <= 0) doc.formatVersion = CurrentFormatVersion;
                NormalizeDocument(doc);
                document = doc;
                return true;
            }
            catch (JsonException e)
            {
                message = "蓝图 JSON 解析失败：" + e.Message;
                return false;
            }
            catch (Exception e)
            {
                message = "蓝图读取失败：" + e.Message;
                return false;
            }
        }

        public static BlueprintDocument Deserialize(string json)
        {
            if (!TryDeserialize(json, out BlueprintDocument? doc, out string message)) throw new InvalidDataException(message);
            return doc!;
        }

        public static bool TryWriteFile(BlueprintDocument document, string filePath, out string message)
        {
            message = "";
            if (document == null) { message = "没有可导出的蓝图。"; return false; }
            if (string.IsNullOrWhiteSpace(filePath)) { message = "蓝图导出路径为空。"; return false; }
            try
            {
                string full = Path.GetFullPath(filePath);
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(full, Serialize(document), new UTF8Encoding(false));
                message = full;
                return true;
            }
            catch (Exception e)
            {
                message = "蓝图导出失败：" + e.Message;
                return false;
            }
        }

        public static bool TryReadFile(string filePath, out BlueprintDocument? document, out string message)
        {
            document = null;
            message = "";
            if (string.IsNullOrWhiteSpace(filePath)) { message = "蓝图导入路径为空。"; return false; }
            try
            {
                string full = Path.GetFullPath(filePath);
                if (!File.Exists(full)) { message = "蓝图文件不存在：" + full; return false; }
                string json = File.ReadAllText(full, Encoding.UTF8);
                return TryDeserialize(json, out document, out message);
            }
            catch (Exception e)
            {
                message = "蓝图文件读取失败：" + e.Message;
                return false;
            }
        }

        /// <summary>反序列化后的非抛出规范化（空集合/空载荷/重复 entryId/载荷与入口字段同步）。</summary>
        public static void NormalizeDocument(BlueprintDocument doc)
        {
            if (doc == null) return;
            doc.name ??= "";
            if (doc.name.Length == 0) doc.name = "未命名蓝图";
            doc.author ??= "";
            doc.description ??= "";
            doc.createdUtc ??= "";
            doc.blueprintId ??= "";
            if (doc.blueprintId.Length == 0) doc.blueprintId = "blueprint-" + Guid.NewGuid().ToString("N");
            doc.sourceDesignId ??= "";
            doc.sourceName ??= "";
            doc.moduleConfig ??= "";
            doc.hull ??= new CraftHullSpec();
            doc.hull.instanceId = string.IsNullOrEmpty(doc.hull.instanceId) ? ShipGeometry.HullPartId : doc.hull.instanceId;
            doc.hull.defName ??= "";
            doc.hull.interfaces ??= new List<CraftPartInterfaceDef>();
            doc.notes ??= new List<string>();
            doc.notes.RemoveAll(n => n == null);
            doc.stages ??= new List<CraftStructureStage>();
            doc.entries ??= new List<BlueprintEntry>();
            doc.dependencies ??= new List<BlueprintDependency>();
            for (int i = doc.entries.Count - 1; i >= 0; i--)
                if (doc.entries[i] == null) doc.entries.RemoveAt(i);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int generated = 0;
            foreach (BlueprintEntry e in doc.entries)
            {
                e.kind = (BlueprintEntryKind)((int)e.kind);
                if (string.IsNullOrEmpty(e.entryId))
                {
                    e.entryId = BlueprintDependencyRules.KindLabel(e.kind) + ":" + generated;
                    generated++;
                }
                if (!seenIds.Add(e.entryId))
                {
                    string baseId = e.entryId;
                    int n = 1;
                    while (!seenIds.Add(baseId + "#" + n)) n++;
                    e.entryId = baseId + "#" + n;
                }
                e.sourceMod ??= "";
                e.sourceModName ??= "";
                e.displayName ??= "";
                e.originalTypeName ??= "";
                e.originalCategory ??= "";
                e.originalTags ??= new List<string>();
                e.originalInterfaceIds ??= new List<string>();
                e.originalInterfaceKinds ??= new List<string>();
                e.originalDefName ??= "";
                e.currentDefName ??= "";
                e.originalStuffDefName ??= "";
                e.currentStuffDefName ??= "";
                e.originalConfig ??= "";
                e.currentConfig ??= "";
                e.connection ??= "";
                e.note ??= "";
                e.width = Math.Max(1, e.width);
                e.height = Math.Max(1, e.height);
                e.originalWidth = Math.Max(1, e.originalWidth);
                e.originalHeight = Math.Max(1, e.originalHeight);
                if (e.building != null)
                {
                    if (string.IsNullOrEmpty(e.currentDefName) && string.IsNullOrEmpty(e.originalDefName)) e.currentDefName = e.building.defName ?? "";
                    if (string.IsNullOrEmpty(e.originalDefName)) e.originalDefName = e.currentDefName;
                    e.building.defName = e.currentDefName;
                    e.building.stuffDefName = e.currentStuffDefName;
                    e.building.config = e.currentConfig;
                    e.building.x = e.x;
                    e.building.z = e.z;
                    e.building.width = e.width;
                    e.building.height = e.height;
                    e.building.rotation = e.rotation;
                    e.building.sourceMod ??= "";
                    if (string.IsNullOrEmpty(e.building.sourceMod)) e.building.sourceMod = e.sourceMod;
                }
                else if (e.kind == BlueprintEntryKind.Building && e.currentDefName.Length > 0)
                {
                    e.building = new CraftLayoutBuilding
                    {
                        x = e.x, z = e.z, width = e.width, height = e.height, rotation = e.rotation,
                        defName = e.currentDefName, stuffDefName = e.currentStuffDefName, config = e.currentConfig,
                        quality = -1, sourceMod = e.sourceMod
                    };
                }
                if (e.part != null)
                {
                    if (string.IsNullOrEmpty(e.currentDefName) && string.IsNullOrEmpty(e.originalDefName)) e.currentDefName = e.part.defName ?? "";
                    if (string.IsNullOrEmpty(e.originalDefName)) e.originalDefName = e.currentDefName;
                    e.part.defName = e.currentDefName;
                    if (string.IsNullOrEmpty(e.part.instanceId)) e.part.instanceId = e.entryId;
                    e.part.cancelled = e.removed;
                    if (string.IsNullOrEmpty(e.connection))
                    {
                        e.connection = e.part.parentPartId ?? "";
                        if (!string.IsNullOrEmpty(e.part.parentInterfaceId)) e.connection = e.connection + "/" + e.part.parentInterfaceId;
                    }
                }
                else if (e.kind == BlueprintEntryKind.Part)
                {
                    e.part = new PartPlacement { instanceId = e.entryId, defName = e.currentDefName, cancelled = e.removed };
                }
                if (e.kind == BlueprintEntryKind.Hull)
                {
                    if (string.IsNullOrEmpty(e.originalDefName)) e.originalDefName = doc.hull.defName ?? "";
                    if (string.IsNullOrEmpty(e.currentDefName)) e.currentDefName = e.originalDefName;
                    e.displayName = string.IsNullOrEmpty(e.displayName) ? "船体" : e.displayName;
                }
            }
            bool hasHullEntry = doc.entries.Any(e => e.kind == BlueprintEntryKind.Hull);
            if (!hasHullEntry)
            {
                doc.entries.Insert(0, new BlueprintEntry
                {
                    entryId = "hull",
                    kind = BlueprintEntryKind.Hull,
                    originalDefName = doc.hull.defName ?? "",
                    currentDefName = doc.hull.defName ?? "",
                    displayName = "船体"
                });
            }
            else
            {
                BlueprintEntry hullEntry = doc.entries.First(e => e.kind == BlueprintEntryKind.Hull);
                if (!string.IsNullOrEmpty(hullEntry.currentDefName)) doc.hull.defName = hullEntry.currentDefName;
            }
        }

        internal sealed class BlueprintVector3Converter : JsonConverter<Vector3>
        {
            public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    reader.Read(); float x = reader.GetSingle();
                    reader.Read(); float y = reader.GetSingle();
                    reader.Read(); float z = reader.GetSingle();
                    reader.Read();
                    return new Vector3(x, y, z);
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    float x = 0f, y = 0f, z = 0f;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        string name = reader.GetString() ?? "";
                        reader.Read();
                        if (name.Equals("x", StringComparison.OrdinalIgnoreCase)) x = reader.GetSingle();
                        else if (name.Equals("y", StringComparison.OrdinalIgnoreCase)) y = reader.GetSingle();
                        else if (name.Equals("z", StringComparison.OrdinalIgnoreCase)) z = reader.GetSingle();
                        else reader.Skip();
                    }
                    return new Vector3(x, y, z);
                }
                throw new JsonException("Vector3 需要 [x,y,z] 数组或 {x,y,z} 对象。");
            }

            public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteNumberValue(value.Z);
                writer.WriteEndArray();
            }
        }

        internal sealed class BlueprintQuaternionConverter : JsonConverter<Quaternion>
        {
            public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    reader.Read(); float x = reader.GetSingle();
                    reader.Read(); float y = reader.GetSingle();
                    reader.Read(); float z = reader.GetSingle();
                    reader.Read(); float w = reader.GetSingle();
                    reader.Read();
                    return new Quaternion(x, y, z, w);
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    float x = 0f, y = 0f, z = 0f, w = 1f;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        string name = reader.GetString() ?? "";
                        reader.Read();
                        if (name.Equals("x", StringComparison.OrdinalIgnoreCase)) x = reader.GetSingle();
                        else if (name.Equals("y", StringComparison.OrdinalIgnoreCase)) y = reader.GetSingle();
                        else if (name.Equals("z", StringComparison.OrdinalIgnoreCase)) z = reader.GetSingle();
                        else if (name.Equals("w", StringComparison.OrdinalIgnoreCase)) w = reader.GetSingle();
                        else reader.Skip();
                    }
                    return new Quaternion(x, y, z, w);
                }
                throw new JsonException("Quaternion 需要 [x,y,z,w] 数组或 {x,y,z,w} 对象。");
            }

            public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteNumberValue(value.Z);
                writer.WriteNumberValue(value.W);
                writer.WriteEndArray();
            }
        }
    }
}
