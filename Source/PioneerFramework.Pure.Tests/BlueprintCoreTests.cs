using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 阶段二 §2 蓝图纯核测试（S03）：版本化 JSON 往返/不泄漏运行时状态、缺模组 vs 定义不匹配、
    /// 按接口/尺寸/占地替代、批量替换/移除、恢复不覆盖替换/修改、依赖阻塞与无关可开工、四张床不阻断整船、结构分级、
    /// 占位不进入设计/可开工布局。
    /// </summary>
    public sealed class BlueprintCoreTests
    {
        private sealed class FakeProbe : IBlueprintContentProbe
        {
            public readonly HashSet<string> LoadedMods = new(StringComparer.Ordinal);
            public readonly Dictionary<string, BlueprintDefInfo> Defs = new(StringComparer.Ordinal);
            public readonly Dictionary<string, string> WrongTypes = new(StringComparer.Ordinal);

            private static string Key(BlueprintDefKind kind, string defName) => (int)kind + "|" + defName;

            public FakeProbe Put(BlueprintDefInfo info)
            {
                info.exists = true;
                info.typeMatches = true;
                Defs[Key(info.kind, info.defName)] = info;
                return this;
            }

            public FakeProbe Drop(BlueprintDefKind kind, string defName)
            {
                Defs.Remove(Key(kind, defName));
                return this;
            }

            public FakeProbe PutWrongType(BlueprintDefKind kind, string defName, string actualType = "ThingDef")
            {
                Defs.Remove(Key(kind, defName));
                WrongTypes[defName] = actualType;
                return this;
            }

            public FakeProbe WithMods(params string[] mods)
            {
                foreach (string mod in mods) LoadedMods.Add(mod);
                return this;
            }

            public bool IsSourceModLoaded(string sourceMod)
                => string.IsNullOrEmpty(sourceMod) || LoadedMods.Contains(sourceMod);

            public bool DefExists(BlueprintDefKind kind, string defName)
                => Defs.ContainsKey(Key(kind, defName)) || (defName != null && WrongTypes.ContainsKey(defName));

            public bool DefTypeMatches(BlueprintDefKind kind, string defName)
                => defName != null && Defs.ContainsKey(Key(kind, defName));

            private static BlueprintDefInfo Copy(BlueprintDefInfo info)
            {
                return new BlueprintDefInfo
                {
                    defName = info.defName,
                    kind = info.kind,
                    exists = info.exists,
                    typeMatches = info.typeMatches,
                    actualTypeName = info.actualTypeName,
                    sourceMod = info.sourceMod,
                    sourceModName = info.sourceModName,
                    displayName = info.displayName,
                    category = info.category,
                    tags = new List<string>(info.tags),
                    width = info.width,
                    height = info.height,
                    sizeX = info.sizeX,
                    sizeY = info.sizeY,
                    sizeZ = info.sizeZ,
                    interfaceIds = new List<string>(info.interfaceIds),
                    interfaceKinds = new List<string>(info.interfaceKinds),
                    rotatable = info.rotatable
                };
            }

            public BlueprintDefInfo Describe(BlueprintDefKind kind, string defName)
            {
                if (defName != null && Defs.TryGetValue(Key(kind, defName), out BlueprintDefInfo? info))
                {
                    BlueprintDefInfo copy = Copy(info);
                    copy.exists = true;
                    copy.typeMatches = true;
                    return copy;
                }
                var missing = new BlueprintDefInfo { defName = defName ?? "", kind = kind };
                if (defName != null && WrongTypes.TryGetValue(defName, out string? actual))
                {
                    missing.exists = true;
                    missing.actualTypeName = actual;
                }
                return missing;
            }

            public IReadOnlyList<BlueprintDefInfo> Enumerate(BlueprintDefKind kind)
            {
                var list = new List<BlueprintDefInfo>();
                foreach (BlueprintDefInfo info in Defs.Values)
                    if (info.kind == kind && info.typeMatches) list.Add(Copy(info));
                return list;
            }
        }

        private static BlueprintDefInfo PartDef(string name, string category, float x, float y, float z, params string[] interfaces)
        {
            var info = new BlueprintDefInfo
            {
                defName = name, kind = BlueprintDefKind.ShipPart, category = category, displayName = name, sourceMod = "mod.ships",
                sourceModName = "Ship Mod", sizeX = x, sizeY = y, sizeZ = z,
                width = Math.Max(1, (int)MathF.Ceiling(x)), height = Math.Max(1, (int)MathF.Ceiling(z))
            };
            info.interfaceIds.AddRange(interfaces);
            foreach (string id in interfaces) info.interfaceKinds.Add(id + ":1");
            return info;
        }

        private static BlueprintDefInfo BuildingDef(string name, int w, int h, string category, string sourceMod, params string[] tags)
        {
            var info = new BlueprintDefInfo
            {
                defName = name, kind = BlueprintDefKind.Building, category = category, displayName = name, sourceMod = sourceMod,
                width = w, height = h, rotatable = true
            };
            info.tags.AddRange(tags);
            return info;
        }

        private static BlueprintDefInfo TerrainDef(string name)
            => new BlueprintDefInfo { defName = name, kind = BlueprintDefKind.Terrain, displayName = name, sourceMod = "core" };

        private static BlueprintDefInfo RoofDef(string name)
            => new BlueprintDefInfo { defName = name, kind = BlueprintDefKind.Roof, displayName = name, sourceMod = "core" };

        private static BlueprintDefInfo StuffDef(string name)
            => new BlueprintDefInfo { defName = name, kind = BlueprintDefKind.Stuff, displayName = name, sourceMod = "core", category = "stuff", rotatable = true };

        private static FakeProbe BaseProbe()
        {
            var probe = new FakeProbe().WithMods("core", "mod.ships");
            probe.Put(PartDef("HullFrame", "hull", 8f, 4f, 6f));
            probe.Put(PartDef("Engine", "thruster", 2f, 2f, 3f, "mount"));
            probe.Put(PartDef("Tank", "tank", 2f, 1f, 2f));
            probe.Put(PartDef("Nozzle", "thruster", 1f, 1f, 1f));
            probe.Put(BuildingDef("Bed", 1, 2, "Furniture", "core", "Bed"));
            probe.Put(BuildingDef("Wall", 1, 1, "Structure", "core", "Wall"));
            probe.Put(TerrainDef("Concrete"));
            probe.Put(TerrainDef("MetalTile"));
            probe.Put(RoofDef("RoofConstructed"));
            probe.Put(StuffDef("Steel"));
            return probe;
        }

        private static BlueprintEntry HullEntry(string defName = "HullFrame")
            => new() { entryId = "hull", kind = BlueprintEntryKind.Hull, originalDefName = defName, currentDefName = defName, sourceMod = "mod.ships", displayName = "船体" };

        private static BlueprintEntry TerrainEntry(int x, int z, string defName = "Concrete")
            => new() { entryId = "terrain:" + x + ":" + z, kind = BlueprintEntryKind.Terrain, originalDefName = defName, currentDefName = defName, sourceMod = "core", x = x, z = z, width = 1, height = 1, originalWidth = 1, originalHeight = 1 };

        private static BlueprintEntry RoofEntry(int x, int z, string defName = "RoofConstructed")
            => new() { entryId = "roof:" + x + ":" + z, kind = BlueprintEntryKind.Roof, originalDefName = defName, currentDefName = defName, sourceMod = "core", x = x, z = z, width = 1, height = 1, originalWidth = 1, originalHeight = 1 };

        private static BlueprintEntry PartEntry(string id, string defName, string sourceMod = "mod.ships", string category = "thruster",
            float sx = 2f, float sy = 2f, float sz = 3f, string parent = "", string iface = "", int stageId = 0, int blockId = -1, params string[] interfaces)
        {
            var entry = new BlueprintEntry
            {
                entryId = id, kind = BlueprintEntryKind.Part, originalDefName = defName, currentDefName = defName,
                sourceMod = sourceMod, originalCategory = category, originalSizeX = sx, originalSizeY = sy, originalSizeZ = sz,
                originalWidth = Math.Max(1, (int)MathF.Ceiling(sx)), originalHeight = Math.Max(1, (int)MathF.Ceiling(sz)),
                width = Math.Max(1, (int)MathF.Ceiling(sx)), height = Math.Max(1, (int)MathF.Ceiling(sz)),
                stageId = stageId, blockId = blockId,
                connection = parent + (string.IsNullOrEmpty(iface) ? "" : "/" + iface),
                part = new PartPlacement { instanceId = id, defName = defName, parentPartId = parent, parentInterfaceId = iface, stageId = stageId, blockId = blockId }
            };
            entry.originalInterfaceIds.AddRange(interfaces);
            foreach (string i in interfaces) entry.originalInterfaceKinds.Add(i + ":1");
            return entry;
        }

        private static BlueprintEntry BuildingEntry(string id, string defName, string sourceMod = "core", string stuff = "",
            int w = 1, int h = 1, string category = "Furniture", string[]? tags = null, int x = 0, int z = 0, int rotation = 0, string config = "")
        {
            var entry = new BlueprintEntry
            {
                entryId = id, kind = BlueprintEntryKind.Building, originalDefName = defName, currentDefName = defName,
                sourceMod = sourceMod, originalStuffDefName = stuff, currentStuffDefName = stuff,
                originalConfig = config, currentConfig = config, originalCategory = category,
                originalWidth = w, originalHeight = h, width = w, height = h, x = x, z = z, rotation = rotation,
                building = new CraftLayoutBuilding { x = x, z = z, width = w, height = h, defName = defName, stuffDefName = stuff, config = config, rotation = rotation, quality = -1, sourceMod = sourceMod }
            };
            if (tags != null) entry.originalTags.AddRange(tags);
            return entry;
        }

        private static BlueprintDocument MakeDoc(params BlueprintEntry[] entries)
        {
            var doc = new BlueprintDocument
            {
                blueprintId = "bp-manual", name = "手工蓝图",
                hull = new CraftHullSpec { instanceId = "hull", defName = "HullFrame", bounds = new Vector3(8f, 4f, 6f) }
            };
            doc.entries.AddRange(entries);
            doc.RecomputeExtent();
            return doc;
        }

        [Fact]
        public void JsonRoundTrip_PreservesLayoutMaterialsConnectionsStages_AndDoesNotLeakRuntimeState()
        {
            FakeProbe probe = BaseProbe();
            var layout = new CraftLayoutSnapshot
            {
                width = 4, height = 4,
                sourceDesignId = "design-1", sourceName = "测试船", sourceRevision = 7, sourceKind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", defName = "HullFrame", bounds = new Vector3(8f, 4f, 6f), hasMap = true, mapWidth = 8, mapHeight = 6 }
            };
            layout.hull.interfaces.Add(new CraftPartInterfaceDef
            {
                id = "dock", kind = CraftMountKind.Docking, x = 4f, y = 0f, z = 0f,
                normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true, sharePower = true, shareCargo = true
            });
            layout.cells.Add(new CraftLayoutCell(-1, 0, "Concrete", "RoofConstructed"));
            layout.cells.Add(new CraftLayoutCell(0, 0, "Concrete", "RoofConstructed"));
            layout.cells.Add(new CraftLayoutCell(0, 1, "MetalTile", "RoofConstructed"));
            layout.buildings.Add(new CraftLayoutBuilding
            {
                x = 0, z = 0, width = 1, height = 2, defName = "Bed", stuffDefName = "Steel",
                rotation = 1, quality = 2, config = "{\"beds\":1}", sourceMod = "core"
            });
            layout.buildings.Add(new CraftLayoutBuilding { x = 1, z = 0, width = 1, height = 1, defName = "Wall", stuffDefName = "Steel", rotation = 0, quality = -1, sourceMod = "core" });
            var engine = new PartPlacement
            {
                instanceId = "engine", defName = "Engine", parentPartId = "", parentInterfaceId = "",
                localPosition = new Vector3(0f, 0f, 2f),
                localRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f),
                fineOffset = new Vector3(0.1f, 0f, 0.2f), rollDegrees = 15f, fineRotationDegrees = 5f,
                foldState = CraftFoldState.Deployed, stageId = 0, blockId = 0
            };
            var tank = new PartPlacement
            {
                instanceId = "tank", defName = "Tank", parentPartId = "engine", parentInterfaceId = "mount",
                localPosition = new Vector3(0f, 1f, 0f), localRotation = Quaternion.Identity,
                foldState = CraftFoldState.Folded, stageId = 1, blockId = 2
            };
            layout.parts.Add(engine);
            layout.parts.Add(tank);

            BlueprintDocument doc = BlueprintCapture.FromLayout(layout, probe, new BlueprintCaptureOptions { name = "测试蓝图", blueprintId = "bp-test", author = "tester" });
            Assert.Equal(BlueprintDocument.CurrentFormatVersion, doc.formatVersion);
            Assert.Equal("bp-test", doc.blueprintId);
            Assert.Equal("测试蓝图", doc.name);
            Assert.Equal("design-1", doc.sourceDesignId);
            Assert.Equal(7, doc.sourceRevision);
            Assert.Equal(CraftKind.Ship, doc.sourceKind);
            // 船体与接口保留（对接通道长度/朝向等配置不丢）。
            Assert.Equal("HullFrame", doc.hull.defName);
            Assert.Equal(new Vector3(8f, 4f, 6f), doc.hull.bounds);
            CraftPartInterfaceDef dock = Assert.Single(doc.hull.interfaces);
            Assert.Equal("dock", dock.id);
            Assert.Equal(CraftMountKind.Docking, dock.kind);
            Assert.Equal(4f, dock.channelMaxLength);
            Assert.True(dock.supportsTraversable);
            // 地形/屋顶归一化为 0 基，材料/材质/朝向/品质/配置保留。
            Assert.Contains(doc.entries, e => e.kind == BlueprintEntryKind.Terrain && e.x == 0 && e.z == 0 && e.currentDefName == "Concrete");
            Assert.Contains(doc.entries, e => e.kind == BlueprintEntryKind.Terrain && e.x == 1 && e.z == 1 && e.currentDefName == "MetalTile");
            Assert.Contains(doc.entries, e => e.kind == BlueprintEntryKind.Roof && e.x == 1 && e.z == 1 && e.currentDefName == "RoofConstructed");
            BlueprintEntry bed = doc.entries.Single(e => e.kind == BlueprintEntryKind.Building && e.currentDefName == "Bed");
            Assert.Equal("Steel", bed.currentStuffDefName);
            Assert.Equal(1, bed.rotation);
            Assert.Equal(2, bed.building!.quality);
            Assert.Equal("{\"beds\":1}", bed.currentConfig);
            Assert.Equal(1, bed.x);
            Assert.Equal(2, bed.originalHeight);
            // Part 连接/变换/折叠/结构分级保留。
            BlueprintEntry engineEntry = doc.FindEntry("engine")!;
            Assert.NotNull(engineEntry);
            Assert.Equal(new Vector3(0f, 0f, 2f), engineEntry.part!.localPosition);
            Assert.Equal(0.1f, engineEntry.part.fineOffset.X, 4);
            Assert.Equal(15f, engineEntry.part.rollDegrees, 4);
            Assert.Equal(5f, engineEntry.part.fineRotationDegrees, 4);
            Quaternion expectedRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
            Assert.Equal(expectedRotation.X, engineEntry.part.localRotation.X, 4);
            Assert.Equal(expectedRotation.Y, engineEntry.part.localRotation.Y, 4);
            Assert.Equal(expectedRotation.Z, engineEntry.part.localRotation.Z, 4);
            Assert.Equal(expectedRotation.W, engineEntry.part.localRotation.W, 4);
            Assert.Equal(0, engineEntry.stageId);
            Assert.Equal(0, engineEntry.blockId);
            BlueprintEntry tankEntry = doc.FindEntry("tank")!;
            Assert.Equal("engine/mount", tankEntry.connection);
            Assert.Equal("engine", tankEntry.part!.parentPartId);
            Assert.Equal("mount", tankEntry.part.parentInterfaceId);
            Assert.Equal(CraftFoldState.Folded, tankEntry.part.foldState);
            Assert.Equal(1, tankEntry.stageId);
            Assert.Equal(2, tankEntry.blockId);
            // 结构分级：stage 0 = engine；stage 1 = tank。
            Assert.Equal(2, doc.stages.Count);
            CraftStructureStage stage0 = doc.stages.Single(s => s.stageId == 0);
            CraftStructureStage stage1 = doc.stages.Single(s => s.stageId == 1);
            Assert.Equal(new[] { "engine" }, stage0.partIds.ToArray());
            Assert.Equal(new[] { "tank" }, stage1.partIds.ToArray());
            // BuildLayout 往返保真（归一化后 0 基）。
            CraftLayoutSnapshot rebuilt = doc.BuildLayout();
            Assert.Equal(3, rebuilt.cells.Count);
            Assert.Equal(2, rebuilt.buildings.Count);
            Assert.Equal(2, rebuilt.parts.Count);
            Assert.Equal("engine", rebuilt.parts[0].instanceId);
            Assert.Equal("mount", rebuilt.parts[1].parentInterfaceId);
            // JSON 往返：字段完整 + 二次序列化逐字节相同。
            string json = BlueprintJson.Serialize(doc);
            Assert.True(BlueprintJson.TryDeserialize(json, out BlueprintDocument? copy, out string message), message);
            Assert.NotNull(copy);
            Assert.Equal(json, BlueprintJson.Serialize(copy!));
            Assert.Equal(BlueprintDocument.CurrentFormatVersion, copy!.formatVersion);
            Assert.Equal("bp-test", copy.blueprintId);
            Assert.Equal("测试蓝图", copy.name);
            Assert.Equal("HullFrame", copy.hull.defName);
            Assert.Equal("dock", copy.hull.interfaces[0].id);
            Assert.Equal(4f, copy.hull.interfaces[0].channelMaxLength);
            BlueprintEntry copyTank = copy.FindEntry("tank")!;
            Assert.Equal("engine/mount", copyTank.connection);
            Assert.Equal("mount", copyTank.part!.parentInterfaceId);
            Assert.Equal(new Vector3(0f, 1f, 0f), copyTank.part.localPosition);
            Assert.Equal(2, copyTank.blockId);
            Assert.Equal(2, copy.stages.Count);
            Assert.Equal("{\"beds\":1}", copy.FindEntry(bed.entryId)!.currentConfig);
            // 不泄漏运行时状态：乘员/库存/实际燃料/损伤(HP)/施工进度/堆叠等字段不得出现。
            // 注：接口配置里的 shareFuel/channel... 是几何/对接参数，不是“实际燃料”；这里按 JSON 键名检查运行时状态字段。
            string[] forbiddenKeys =
            {
                "\"hitPoints\"", "\"hitPointsInt\"", "\"health\"", "\"inventory\"", "\"fuel\"", "\"fuelAmount\"",
                "\"progress\"", "\"stackCount\"", "\"pawn\"", "\"crew\"", "\"damage\"", "\"workDone\"",
                "\"constructionProgress\"", "\"stuffCount\""
            };
            foreach (string key in forbiddenKeys)
                Assert.DoesNotContain(key, json, StringComparison.OrdinalIgnoreCase);
            // 也不允许把地图/存档运行态（地图 ID、攻击者、冷却等）写进蓝图。
            Assert.DoesNotContain("mapId", json, StringComparison.Ordinal);
            Assert.DoesNotContain("thingIDNumber", json, StringComparison.Ordinal);
        }

        [Fact]
        public void Classifier_DistinguishesMissingMod_DefMissing_And_TypeMismatch()
        {
            var classifier = new BlueprintDefClassifier
            {
                sourceModLoaded = mod => mod == "core" || mod == "modA",
                defExists = (_, name) => name == "Good" || name == "WrongType",
                typeMatches = (_, name) => name == "Good"
            };
            Assert.Equal(BlueprintDependencyIssue.None, classifier.Classify("core", BlueprintDefKind.ShipPart, "Good"));
            // 模组在但定义缺失。
            Assert.Equal(BlueprintDependencyIssue.DefMissing, classifier.Classify("modA", BlueprintDefKind.ShipPart, "GoneDef"));
            // 模组不在。
            Assert.Equal(BlueprintDependencyIssue.MissingMod, classifier.Classify("modGone", BlueprintDefKind.ShipPart, "MissingDef"));
            // 定义存在但类型/类别不符。
            Assert.Equal(BlueprintDependencyIssue.DefTypeMismatch, classifier.Classify("modA", BlueprintDefKind.ShipPart, "WrongType"));
            // 别的模组提供了同名可用定义：原来源模组不在也算解析成功。
            Assert.Equal(BlueprintDependencyIssue.None, classifier.Classify("modGone", BlueprintDefKind.ShipPart, "Good"));
            Assert.Equal(BlueprintDependencyIssue.None, classifier.Classify("", BlueprintDefKind.ShipPart, ""));
            Assert.Equal(BlueprintDependencyIssue.None, classifier.Classify("modA", BlueprintDefKind.ShipPart, null));

            // 文档级：缺模组 vs 已装模组内缺定义 vs 类型不符 三类同时出现。
            FakeProbe probe = BaseProbe();
            probe.PutWrongType(BlueprintDefKind.Building, "Steel");
            BlueprintDocument doc = MakeDoc(
                HullEntry(),
                PartEntry("modEngine", "OldEngine", sourceMod: "mod.gone"),
                BuildingEntry("goneBed", "GoneBed", sourceMod: "core", w: 1, h: 2),
                BuildingEntry("typeMismatch", "Steel", sourceMod: "core", w: 1, h: 1, category: "Structure"),
                PartEntry("tank", "Tank", sourceMod: "mod.ships", category: "tank", sx: 2f, sy: 1f, sz: 2f));
            BlueprintDependencyReport report = doc.RefreshDependencies(probe);
            Assert.Equal(3, report.unresolvedEntryCount);
            Assert.Equal(1, report.missingModCount);
            Assert.Equal(1, report.missingDefCount);
            Assert.Equal(1, report.typeMismatchCount);
            Assert.Equal(BlueprintDependencyIssue.MissingMod, report.entries.Single(e => e.entryId == "modEngine").issue);
            Assert.Equal(BlueprintDependencyIssue.DefMissing, report.entries.Single(e => e.entryId == "goneBed").issue);
            Assert.Equal(BlueprintDependencyIssue.DefTypeMismatch, report.entries.Single(e => e.entryId == "typeMismatch").issue);
            Assert.Equal(BlueprintDependencyIssue.None, report.entries.Single(e => e.entryId == "tank").issue);
            // 依赖清单保留来源模组、定义标识、名称、占用、朝向、连接、原配置。
            BlueprintDependency modDep = report.MissingModDependencies().Single();
            Assert.Equal("OldEngine", modDep.defName);
            Assert.Equal("mod.gone", modDep.sourceMod);
            Assert.Equal(2, modDep.width);
            Assert.Equal(3, modDep.height);
            Assert.Contains("thruster", BlueprintSubstitutionRules.DescribeRequirement(doc.FindEntry("modEngine")!));
            Assert.Equal(BlueprintDependencyIssue.None, doc.FindEntry("tank")!.currentIssue);
            // 类型不符的依赖也在 MissingDefDependencies 中，并保留类型名线索。
            Assert.Contains(report.MissingDefDependencies(), d => d.defName == "Steel" && d.issue == BlueprintDependencyIssue.DefTypeMismatch);
        }

        [Fact]
        public void Substitution_FindsCompatiblePartsByInterfaceAndSize_AndBuildingsByFootprintAndCategory()
        {
            FakeProbe probe = BaseProbe();
            probe.Drop(BlueprintDefKind.ShipPart, "Engine"); // 避免 BaseProbe 的 Engine 与 BigEngine 同为候选
            probe.Put(PartDef("BigEngine", "thruster", 2f, 2f, 3f, "mount"));
            probe.Put(PartDef("WrongSizeEngine", "thruster", 9f, 9f, 9f, "mount"));
            probe.Put(PartDef("NoSocketEngine", "thruster", 2f, 2f, 3f));
            probe.Put(PartDef("CargoPod", "cargo", 2f, 2f, 3f, "mount"));
            probe.Put(BuildingDef("BigBed", 2, 2, "Furniture", "core", "Bed"));
            probe.Put(BuildingDef("Chair", 1, 1, "Furniture", "core", "Chair"));
            BlueprintDocument doc = MakeDoc(
                HullEntry(),
                PartEntry("engine", "OldEngine", sourceMod: "mod.beds", category: "thruster", sx: 2f, sy: 2f, sz: 3f, interfaces: new[] { "mount" }),
                PartEntry("nozzle", "Nozzle", parent: "engine", iface: "mount", category: "thruster", sx: 1f, sy: 1f, sz: 1f, stageId: 1),
                BuildingEntry("bed", "OldBed", sourceMod: "mod.beds", w: 1, h: 2, category: "Furniture", tags: new[] { "Bed" }, x: 2, z: 0),
                PartEntry("tank", "Tank", category: "tank", sx: 2f, sy: 1f, sz: 2f));
            doc.RefreshDependencies(probe);
            List<BlueprintSubstitutionCandidate> partCandidates = doc.FindSubstitutes("engine", probe);
            BlueprintSubstitutionCandidate onlyPart = Assert.Single(partCandidates);
            Assert.Equal("BigEngine", onlyPart.defName);
            Assert.Contains("thruster", onlyPart.reason);
            // 接口缺失/尺寸不符/类别不符的候选都被排除；建筑按占地/类别/标签匹配。
            BlueprintSubstitutionCandidate onlyBed = Assert.Single(doc.FindSubstitutes("bed", probe));
            Assert.Equal("Bed", onlyBed.defName);
            Assert.Contains("1×2", onlyBed.reason);
            Assert.Contains("Furniture", onlyBed.reason);
            // 批量替换：engine→BigEngine、bed→Bed；tank/nozzle 不动。
            BlueprintBatchEditResult replace = doc.ReplaceMissingWithCandidates(probe);
            Assert.True(replace.success, replace.message);
            Assert.Equal(2, replace.changed.Count);
            Assert.Empty(replace.skipped);
            Assert.Contains(replace.changed, c => c.entryId == "engine" && c.fromDefName == "OldEngine" && c.toDefName == "BigEngine");
            Assert.Contains(replace.changed, c => c.entryId == "bed" && c.fromDefName == "OldBed" && c.toDefName == "Bed");
            BlueprintEntry engine = doc.FindEntry("engine")!;
            Assert.True(engine.substituted);
            Assert.False(engine.modified);
            Assert.False(engine.restore);
            Assert.Equal("BigEngine", engine.currentDefName);
            Assert.Equal("OldEngine", engine.originalDefName);
            Assert.Equal("BigEngine", engine.part!.defName);
            Assert.Equal(BlueprintDependencyIssue.None, engine.currentIssue);
            // 计划：替换件为 Substituted 可开工；依赖替代父件接口的子件 Ready 可开工。
            BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe);
            Assert.Equal(BlueprintEntryStatus.Substituted, plan.steps.Single(s => s.entryId == "engine").status);
            Assert.Equal(BlueprintEntryStatus.Substituted, plan.steps.Single(s => s.entryId == "bed").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "nozzle").status);
            Assert.True(plan.steps.Single(s => s.entryId == "nozzle").canStart);
            // 显式替换成不提供接口的替代件 → 依赖接口的子件被依赖阻塞。
            BlueprintEditResult bad = doc.ApplyEntryDef("engine", "NoSocketEngine", probe);
            Assert.True(bad.success, bad.message);
            BlueprintBuildStep nozzleBlocked = BlueprintBuildPlanner.Plan(doc, probe).steps.Single(s => s.entryId == "nozzle");
            Assert.Equal(BlueprintEntryStatus.BlockedByDependency, nozzleBlocked.status);
            Assert.False(nozzleBlocked.canStart);
            Assert.Contains("mount", nozzleBlocked.reason);
            // 改回提供接口的替代件后批量移除 bed；船体不可移除；被移除条目不参与布局/计划。
            doc.ApplyEntryDef("engine", "BigEngine", probe);
            BlueprintBatchEditResult removed = doc.RemoveEntries(new[] { "bed", "hull" }, probe);
            Assert.True(removed.success, removed.message);
            BlueprintEditRecord removedBed = Assert.Single(removed.changed);
            Assert.Equal("bed", removedBed.entryId);
            BlueprintEditRecord skippedHull = Assert.Single(removed.skipped);
            Assert.Equal("hull", skippedHull.entryId);
            Assert.Contains("不可移除", skippedHull.reason);
            Assert.True(doc.FindEntry("bed")!.removed);
            Assert.Equal(BlueprintEntryStatus.Removed, BlueprintBuildPlanner.Plan(doc, probe).steps.Single(s => s.entryId == "bed").status);
            Assert.DoesNotContain(doc.BuildLayout().buildings, b => b.defName == "Bed");
            // 移除后仍保留原始数据供预览/手动恢复。
            Assert.Equal("Bed", doc.FindEntry("bed")!.building!.defName);
            BlueprintEditResult revert = doc.RevertEntryToOriginal("bed", probe);
            Assert.True(revert.success, revert.message);
            Assert.False(doc.FindEntry("bed")!.removed);
            Assert.Equal("OldBed", doc.FindEntry("bed")!.currentDefName);
            Assert.Equal(BlueprintDependencyIssue.MissingMod, doc.FindEntry("bed")!.currentIssue);
        }

        [Fact]
        public void BuildPlan_UnrelatedEntriesCanStart_MissingBedsDoNotBlockShip_AndDependenciesWait()
        {
            FakeProbe probe = BaseProbe();
            probe.Put(PartDef("BigEngine", "thruster", 2f, 2f, 3f, "mount"));
            probe.Put(PartDef("NoSocketEngine", "thruster", 2f, 2f, 3f));
            BlueprintDocument doc = MakeDoc(
                HullEntry(),
                TerrainEntry(0, 0),
                TerrainEntry(1, 0),
                BuildingEntry("wall", "Wall", stuff: "Steel", w: 1, h: 1, category: "Structure", tags: new[] { "Wall" }, x: 0, z: 1),
                BuildingEntry("bed1", "OldBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 0, z: 0),
                BuildingEntry("bed2", "OldBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 1, z: 0),
                BuildingEntry("bed3", "OldBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 2, z: 0),
                BuildingEntry("bed4", "OldBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 3, z: 0),
                PartEntry("engine", "OldEngine", sourceMod: "mod.gone", category: "thruster", sx: 2f, sy: 2f, sz: 3f, interfaces: new[] { "mount" }),
                PartEntry("engineChild", "Nozzle", parent: "engine", iface: "mount", category: "thruster", sx: 1f, sy: 1f, sz: 1f, stageId: 1),
                PartEntry("tank", "Tank", category: "tank", sx: 2f, sy: 1f, sz: 2f),
                PartEntry("tankChild", "Nozzle", parent: "tank", category: "thruster", sx: 1f, sy: 1f, sz: 1f, stageId: 1));
            BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe);
            foreach (string id in new[] { "bed1", "bed2", "bed3", "bed4", "engine" })
                Assert.Equal(BlueprintEntryStatus.BlockedMissing, plan.steps.Single(s => s.entryId == id).status);
            Assert.Equal(BlueprintEntryStatus.BlockedByDependency, plan.steps.Single(s => s.entryId == "engineChild").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "tankChild").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "wall").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "tank").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "terrain:0:0").status);
            // 可开工：2 地形 + 墙 + tank + tankChild = 5（不含船体参考件与占位）；缺四张床不阻止整船。
            Assert.Equal(5, plan.canStartCount);
            Assert.True(plan.anyCanStart);
            Assert.DoesNotContain(plan.StartableSteps(), s => s.entryId == "bed1" || s.entryId == "engine" || s.entryId == "engineChild");
            Assert.DoesNotContain(plan.StartableSteps(), s => s.kind == BlueprintEntryKind.Hull);
            Assert.Equal(5, plan.blockedMissingCount);
            Assert.Equal(1, plan.blockedByDependencyCount);
            Assert.Equal(6, plan.readyCount);
            Assert.Equal(0, plan.removedCount);
            // 未提供输入检查 → 预测不完整并明确列出缺少输入。
            Assert.True(plan.predictionIncomplete);
            Assert.Contains(plan.missingInputs, m => m.Contains("解锁"));
            Assert.Contains(plan.missingInputs, m => m.Contains("材料"));
            Assert.Contains(plan.missingInputs, m => m.Contains("设施"));
            var allOk = new BlueprintPlanContext { checkUnlock = _ => null, checkMaterial = _ => null, checkFacility = _ => null };
            BlueprintBuildPlan complete = BlueprintBuildPlanner.Plan(doc, probe, allOk);
            Assert.False(complete.predictionIncomplete);
            Assert.Empty(complete.missingInputs);
            Assert.Equal(5, complete.canStartCount);
            // 只阻塞墙的材料 → 其它无关项仍可开工。
            var materialOnlyWall = new BlueprintPlanContext
            {
                checkUnlock = _ => null,
                checkMaterial = e => e.entryId == "wall" ? "材料不足：Steel" : null,
                checkFacility = _ => null
            };
            BlueprintBuildPlan partial = BlueprintBuildPlanner.Plan(doc, probe, materialOnlyWall);
            Assert.False(partial.predictionIncomplete);
            Assert.False(partial.steps.Single(s => s.entryId == "wall").canStart);
            Assert.Contains("材料不足", partial.steps.Single(s => s.entryId == "wall").inputBlockReason);
            Assert.Equal(4, partial.canStartCount);
            Assert.Equal(1, partial.inputBlockedCount);
            // 替换发动机为提供 mount 的替代件：子件可开工；换成无接口替代件：子件被依赖阻塞。
            doc.ApplyEntryDef("engine", "BigEngine", probe);
            BlueprintBuildPlan withSub = BlueprintBuildPlanner.Plan(doc, probe, allOk);
            Assert.Equal(BlueprintEntryStatus.Substituted, withSub.steps.Single(s => s.entryId == "engine").status);
            Assert.Equal(BlueprintEntryStatus.Ready, withSub.steps.Single(s => s.entryId == "engineChild").status);
            Assert.Equal(7, withSub.canStartCount);
            doc.ApplyEntryDef("engine", "NoSocketEngine", probe);
            BlueprintBuildStep child = BlueprintBuildPlanner.Plan(doc, probe, allOk).steps.Single(s => s.entryId == "engineChild");
            Assert.Equal(BlueprintEntryStatus.BlockedByDependency, child.status);
            Assert.Contains("mount", child.reason);
            // BuildStartableLayout 只含可开工项：占位（4 床、无接口替代父件下的子件）不进入。
            CraftLayoutSnapshot startable = doc.BuildStartableLayout(probe, allOk);
            Assert.DoesNotContain(startable.buildings, b => b.defName == "OldBed");
            Assert.DoesNotContain(startable.parts, p => p.instanceId == "engineChild");
            Assert.Contains(startable.parts, p => p.instanceId == "tank");
            Assert.Contains(startable.buildings, b => b.defName == "Wall");
            // 占位不进入设计（不伪造 Part/能力/性能）。
            CraftDesign design = BlueprintDesignBridge.ToDesign(doc, probe);
            Assert.DoesNotContain(design.parts, p => p.defName == "OldEngine");
            Assert.DoesNotContain(design.parts, p => p.instanceId == "engineChild");
            Assert.Contains(design.parts, p => p.instanceId == "tank" && p.defName == "Tank");
            Assert.Contains(design.parts, p => p.instanceId == "tankChild");
            Assert.Equal(2, design.hullCells.Count);
        }

        [Fact]
        public void RestoreDependencies_DoesNotOverwriteReplacementOrModification_AndRestoresUntouchedBeds()
        {
            FakeProbe probe = BaseProbe();
            probe.Drop(BlueprintDefKind.Building, "Bed"); // 本测试要验证“床没有兼容替代时仍为占位”
            probe.Put(PartDef("CoreEngine", "thruster", 2f, 2f, 3f, "mount"));
            BlueprintDocument doc = MakeDoc(
                HullEntry(),
                BuildingEntry("bed:1", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 0, z: 0),
                BuildingEntry("bed:2", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 1, z: 0),
                BuildingEntry("bed:3", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 2, z: 0),
                BuildingEntry("bed:4", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 3, z: 0),
                PartEntry("engine", "ModEngine", sourceMod: "mod.engine", category: "thruster", sx: 2f, sy: 2f, sz: 3f, interfaces: new[] { "mount" }));
            BlueprintDependencyReport before = doc.RefreshDependencies(probe);
            Assert.Equal(2, before.missingModCount); // ModBed + ModEngine
            Assert.All(before.entries.Where(e => e.entryId == "engine" || e.entryId.StartsWith("bed:")), e => Assert.Equal(BlueprintDependencyIssue.MissingMod, e.issue));
            Assert.All(before.entries.Where(e => e.entryId == "engine" || e.entryId.StartsWith("bed:")), e => Assert.True(e.restore));
            // 自动替换：只有发动机找到兼容替代（CoreEngine）；4 张床没有兼容替代。
            BlueprintBatchEditResult replaced = doc.ReplaceMissingWithCandidates(probe);
            Assert.True(replaced.success, replaced.message);
            BlueprintEditRecord engineChange = Assert.Single(replaced.changed);
            Assert.Equal("engine", engineChange.entryId);
            Assert.Equal("CoreEngine", engineChange.toDefName);
            Assert.Equal(4, replaced.skipped.Count);
            Assert.Equal("CoreEngine", doc.FindEntry("engine")!.currentDefName);
            Assert.True(doc.FindEntry("engine")!.substituted);
            Assert.False(doc.FindEntry("engine")!.restore);
            // 玩家修改其中一张床（移动 → modified=true）。
            BlueprintEditResult modified = doc.MoveEntry("bed:2", 5, 5);
            Assert.True(modified.success, modified.message);
            Assert.True(doc.FindEntry("bed:2")!.modified);
            Assert.False(doc.FindEntry("bed:2")!.restore);
            // 恢复缺失模组：ModBed/ModEngine 定义回归。
            probe.WithMods("mod.beds", "mod.engine");
            probe.Put(BuildingDef("ModBed", 1, 2, "Furniture", "mod.beds", "Bed"));
            probe.Put(PartDef("ModEngine", "thruster", 2f, 2f, 3f, "mount"));
            BlueprintRestoreResult restore = doc.RestoreDependencies(probe);
            Assert.True(restore.success, restore.message);
            Assert.Equal(3, restore.restored.Count); // bed:1 / bed:3 / bed:4 未被替换或修改
            Assert.Contains(restore.restored, r => r.entryId == "bed:1" && r.currentDefName == "ModBed");
            Assert.DoesNotContain(restore.restored, r => r.entryId == "bed:2");
            Assert.DoesNotContain(restore.restored, r => r.entryId == "engine");
            Assert.Contains(restore.skipped, r => r.entryId == "engine" && r.reason.Contains("已替换") && r.reason.Contains("CoreEngine"));
            Assert.Contains(restore.skipped, r => r.entryId == "bed:2" && r.reason.Contains("修改"));
            Assert.Empty(restore.stillMissing);
            // S03：替换结果必须保留；未替换的床恢复后可用；修改过的床保留玩家改动。
            Assert.Equal("CoreEngine", doc.FindEntry("engine")!.currentDefName);
            Assert.True(doc.FindEntry("engine")!.substituted);
            Assert.Equal("ModBed", doc.FindEntry("bed:1")!.currentDefName);
            Assert.Equal("ModBed", doc.FindEntry("bed:3")!.currentDefName);
            Assert.True(doc.FindEntry("bed:2")!.modified);
            Assert.Equal(5, doc.FindEntry("bed:2")!.x);
            Assert.Equal("ModBed", doc.FindEntry("bed:2")!.currentDefName);
            BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe);
            Assert.Equal(BlueprintEntryStatus.Substituted, plan.steps.Single(s => s.entryId == "engine").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "bed:1").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "bed:2").status);
            Assert.True(plan.steps.Single(s => s.entryId == "bed:1").canStart);

            // 只刷新（不调用恢复）时：模组回归后未替换床自动可用，替换结果不受影响。
            BlueprintDocument doc2 = MakeDoc(
                HullEntry(),
                BuildingEntry("bed:1", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 0, z: 0),
                BuildingEntry("bed:2", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 1, z: 0));
            doc2.RefreshDependencies(probe); // ModBed 现在存在 → 直接可用
            Assert.Equal(BlueprintEntryStatus.Ready, BlueprintBuildPlanner.Plan(doc2, probe).steps.Single(s => s.entryId == "bed:1").status);
            // 仍缺依赖时：仍缺列表可读，且未解决占位不会变成可开工。
            FakeProbe stillMissingProbe = BaseProbe();
            BlueprintDocument doc3 = MakeDoc(
                HullEntry(),
                BuildingEntry("bed:1", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 0, z: 0),
                PartEntry("engine", "ModEngine", sourceMod: "mod.engine", category: "thruster", sx: 2f, sy: 2f, sz: 3f, interfaces: new[] { "mount" }));
            doc3.RefreshDependencies(stillMissingProbe);
            BlueprintRestoreResult still = doc3.RestoreDependencies(stillMissingProbe);
            Assert.Empty(still.restored);
            Assert.Equal(2, still.stillMissing.Count);
            Assert.Contains(still.stillMissing, r => r.entryId == "bed:1" && r.reason.Contains("ModBed"));
            Assert.Contains(still.stillMissing, r => r.entryId == "engine" && r.reason.Contains("ModEngine"));
            Assert.Equal(0, BlueprintBuildPlanner.Plan(doc3, stillMissingProbe).canStartCount);

            // 当前定义被清空（未回填占位）：恢复依赖时按原始定义回填并报告。
            BlueprintDocument doc4 = MakeDoc(
                HullEntry(),
                BuildingEntry("bed:1", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }, x: 0, z: 0));
            doc4.RefreshDependencies(probe); // ModBed 可用
            BlueprintEntry cleared = doc4.FindEntry("bed:1")!;
            cleared.currentDefName = "";
            cleared.building!.defName = "";
            doc4.RefreshDependencies(probe);
            Assert.Equal(BlueprintDependencyIssue.DefMissing, cleared.currentIssue);
            Assert.True(cleared.restore);
            BlueprintRestoreResult backfilled = doc4.RestoreDependencies(probe);
            Assert.Equal("ModBed", cleared.currentDefName);
            Assert.Contains(backfilled.restored, r => r.entryId == "bed:1");
            Assert.Equal(BlueprintEntryStatus.Ready, BlueprintBuildPlanner.Plan(doc4, probe).steps.Single(s => s.entryId == "bed:1").status);
        }

        [Fact]
        public void CaptureFromDesign_AndDesignBridge_ExcludePlaceholders_AndKeepStages()
        {
            FakeProbe probe = BaseProbe();
            var design = new CraftDesign
            {
                designId = "design-9", name = "设计九号", kind = CraftKind.Ship, revision = 3,
                hull = new CraftHullSpec { instanceId = "hull", defName = "HullFrame", bounds = new Vector3(6f, 4f, 6f), hasMap = true, mapWidth = 4, mapHeight = 4 }
            };
            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                    design.hullCells.Add(new CraftHullCell(x, z));
            design.parts.Add(new PartPlacement { instanceId = "tank", defName = "Tank", stageId = 2, blockId = 1, localPosition = new Vector3(1f, 0f, 0f) });
            design.parts.Add(new PartPlacement { instanceId = "old", defName = "OldEngine", stageId = 2, blockId = 2 });
            design.parts.Add(new PartPlacement { instanceId = "cancelled", defName = "Tank", cancelled = true });
            BlueprintDocument doc = BlueprintCapture.FromDesign(design, probe, new BlueprintCaptureOptions { defaultDeckTerrainDefName = "Concrete" });
            Assert.Equal("设计九号", doc.name);
            Assert.Equal("design-9", doc.sourceDesignId);
            Assert.Equal(3, doc.sourceRevision);
            Assert.Equal(CraftKind.Ship, doc.sourceKind);
            Assert.Equal("HullFrame", doc.hull.defName);
            Assert.Equal(9, doc.entries.Count(e => e.kind == BlueprintEntryKind.Terrain));
            Assert.Equal(0, doc.entries.Count(e => e.kind == BlueprintEntryKind.Roof));
            Assert.DoesNotContain(doc.entries, e => e.entryId == "cancelled");
            // 地形归一化为 0 基；Part 的 stageId/blockId 与父件连接保留。
            Assert.Equal(0, doc.FindEntry("tank")!.x);
            Assert.Equal(2, doc.FindEntry("tank")!.stageId);
            Assert.Equal(1, doc.FindEntry("tank")!.blockId);
            Assert.Contains(doc.stages, s => s.stageId == 2 && s.partIds.Contains("tank") && s.partIds.Contains("old"));
            Assert.Equal(BlueprintDependencyIssue.DefMissing, doc.FindEntry("old")!.currentIssue);
            // 缺件在计划中阻塞；ToDesign 只包含可开工真实件与可开工甲板格（占位不进入设计）。
            BlueprintBuildPlan plan = BlueprintBuildPlanner.Plan(doc, probe);
            Assert.Equal(BlueprintEntryStatus.BlockedMissing, plan.steps.Single(s => s.entryId == "old").status);
            Assert.Equal(BlueprintEntryStatus.Ready, plan.steps.Single(s => s.entryId == "tank").status);
            CraftDesign toDesign = BlueprintDesignBridge.ToDesign(doc, probe);
            Assert.Equal("HullFrame", toDesign.hull.defName);
            Assert.Contains(toDesign.parts, p => p.instanceId == "tank" && p.defName == "Tank" && p.stageId == 2 && p.blockId == 1);
            Assert.DoesNotContain(toDesign.parts, p => p.instanceId == "old");
            Assert.Equal(9, toDesign.hullCells.Count);
            Assert.Equal(0, toDesign.revision);
            Assert.False(toDesign.isCommitted);
            // BuildStartableLayout 同样排除缺件 Part。
            CraftLayoutSnapshot startable = doc.BuildStartableLayout(probe);
            Assert.Contains(startable.parts, p => p.instanceId == "tank");
            Assert.DoesNotContain(startable.parts, p => p.instanceId == "old");
            // 缺失地形：对应甲板格不进入可开工布局/设计。
            FakeProbe noTerrain = BaseProbe().Drop(BlueprintDefKind.Terrain, "Concrete");
            BlueprintDocument docNoTerrain = BlueprintCapture.FromDesign(design, noTerrain, new BlueprintCaptureOptions { defaultDeckTerrainDefName = "Concrete" });
            Assert.Equal(9, docNoTerrain.entries.Count(e => e.kind == BlueprintEntryKind.Terrain && e.currentIssue == BlueprintDependencyIssue.DefMissing));
            Assert.Empty(BlueprintDesignBridge.ToDesign(docNoTerrain, noTerrain).hullCells);
            // 移除 Part 后结构分级更新，被移除成员不再出现。
            BlueprintEditResult removedOld = doc.RemoveEntry("old", probe);
            Assert.True(removedOld.success, removedOld.message);
            doc.SyncStages();
            Assert.DoesNotContain(doc.stages.SelectMany(s => s.partIds), id => id == "old");
            Assert.Contains(doc.stages.SelectMany(s => s.partIds), id => id == "tank");
        }

        [Fact]
        public void JsonVersioning_RejectsFutureOrMalformedInput_AndFileRoundTripUsesUtf8WithoutBom()
        {
            FakeProbe probe = BaseProbe();
            BlueprintDocument doc = MakeDoc(HullEntry(), TerrainEntry(0, 0), PartEntry("tank", "Tank", category: "tank", sx: 2f, sy: 1f, sz: 2f));
            doc.RefreshDependencies(probe);
            string json = BlueprintJson.Serialize(doc);
            Assert.Contains("\"formatVersion\": 1", json);
            // 未来版本明确拒绝并给出可读原因（不静默降级）。
            string future = json.Replace("\"formatVersion\": 1", "\"formatVersion\": 999");
            Assert.False(BlueprintJson.TryDeserialize(future, out _, out string futureMessage));
            Assert.Contains("999", futureMessage);
            Assert.Contains("升级", futureMessage);
            Assert.False(BlueprintJson.TryDeserialize("{ not json", out _, out string malformedMessage));
            Assert.Contains("解析失败", malformedMessage);
            Assert.False(BlueprintJson.TryDeserialize("", out _, out string emptyMessage));
            Assert.Contains("为空", emptyMessage);
            // 缺件信息（来源模组/元数据/占位状态）经 JSON 往返仍保留。
            FakeProbe missingProbe = BaseProbe();
            BlueprintDocument missingDoc = MakeDoc(HullEntry(), BuildingEntry("bed", "ModBed", sourceMod: "mod.beds", w: 1, h: 2, tags: new[] { "Bed" }));
            missingDoc.RefreshDependencies(missingProbe);
            string missingJson = BlueprintJson.Serialize(missingDoc);
            Assert.True(BlueprintJson.TryDeserialize(missingJson, out BlueprintDocument? reloaded, out string reloadMessage), reloadMessage);
            BlueprintEntry reloadedBed = reloaded!.FindEntry("bed")!;
            Assert.Equal("ModBed", reloadedBed.originalDefName);
            Assert.Equal("mod.beds", reloadedBed.sourceMod);
            Assert.Equal(new[] { "Bed" }, reloadedBed.originalTags.ToArray());
            Assert.Equal(1, reloadedBed.originalWidth);
            Assert.Equal(2, reloadedBed.originalHeight);
            Assert.Equal(BlueprintDependencyIssue.MissingMod, reloadedBed.originalIssue);
            // UTF-8 文件导出/导入（无 BOM，嵌套目录自动创建）。
            string dir = Path.Combine(Path.GetTempPath(), "pfl-blueprint-tests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "nested", "blueprint.json");
            try
            {
                Assert.True(BlueprintJson.TryWriteFile(doc, path, out string written), written);
                Assert.True(File.Exists(path));
                byte[] bytes = File.ReadAllBytes(path);
                Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
                Assert.Equal(json, Encoding.UTF8.GetString(bytes));
                Assert.True(BlueprintJson.TryReadFile(path, out BlueprintDocument? fromFile, out string readMessage), readMessage);
                Assert.Equal(json, BlueprintJson.Serialize(fromFile!));
                Assert.False(BlueprintJson.TryReadFile(Path.Combine(dir, "missing.json"), out _, out string missingFileMessage));
                Assert.Contains("不存在", missingFileMessage);
                Assert.False(BlueprintJson.TryWriteFile(doc, "", out string emptyPathMessage));
                Assert.Contains("为空", emptyPathMessage);
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
