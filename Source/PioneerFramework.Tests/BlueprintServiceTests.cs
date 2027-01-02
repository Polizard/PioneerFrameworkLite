using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 阶段二 §2 蓝图服务层测试（S03）：库/文件 IO（导出导入）/依赖刷新/替换/恢复/计划/占位预览/
    /// 现有航天器捕获/设计桥/受限放置路径/游戏 DefDatabase 探针。真实游戏内放置、承重与存档读档列 UNCHECKED。
    /// </summary>
    public sealed class BlueprintServiceTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game previous;
            public readonly Game Game;
            public readonly CraftBlueprintLibrary Library;
            public readonly CraftDesignStore Designs;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Library = new CraftBlueprintLibrary(Game);
                Designs = new CraftDesignStore(Game);
                Game.components = new List<GameComponent> { Library, Designs };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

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
                    defName = info.defName, kind = info.kind, exists = info.exists, typeMatches = info.typeMatches,
                    actualTypeName = info.actualTypeName, sourceMod = info.sourceMod, sourceModName = info.sourceModName,
                    displayName = info.displayName, category = info.category, tags = new List<string>(info.tags),
                    width = info.width, height = info.height, sizeX = info.sizeX, sizeY = info.sizeY, sizeZ = info.sizeZ,
                    interfaceIds = new List<string>(info.interfaceIds), interfaceKinds = new List<string>(info.interfaceKinds),
                    rotatable = info.rotatable
                };
            }

            public BlueprintDefInfo Describe(BlueprintDefKind kind, string defName)
            {
                if (defName != null && Defs.TryGetValue(Key(kind, defName), out BlueprintDefInfo info))
                {
                    BlueprintDefInfo copy = Copy(info);
                    copy.exists = true;
                    copy.typeMatches = true;
                    return copy;
                }
                var missing = new BlueprintDefInfo { defName = defName ?? "", kind = kind };
                if (defName != null && WrongTypes.TryGetValue(defName, out string actual))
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

        private static BlueprintDefInfo PartDef(string name, string category, float x, float y, float z, string sourceMod = "mod.ships", params string[] interfaces)
        {
            var info = new BlueprintDefInfo
            {
                defName = name, kind = BlueprintDefKind.ShipPart, category = category, displayName = name, sourceMod = sourceMod,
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

        private static FakeProbe BaseProbe()
        {
            var probe = new FakeProbe().WithMods("core", "mod.ships");
            probe.Put(PartDef("HullFrame", "hull", 8f, 4f, 6f));
            probe.Put(PartDef("Tank", "tank", 2f, 1f, 2f));
            probe.Put(PartDef("Nozzle", "thruster", 1f, 1f, 1f));
            probe.Put(BuildingDef("Bed", 1, 2, "Furniture", "core", "Bed"));
            probe.Put(BuildingDef("Wall", 1, 1, "Structure", "core", "Wall"));
            probe.Put(new BlueprintDefInfo { defName = "Concrete", kind = BlueprintDefKind.Terrain, displayName = "Concrete", sourceMod = "core" });
            probe.Put(new BlueprintDefInfo { defName = "Steel", kind = BlueprintDefKind.Stuff, displayName = "Steel", sourceMod = "core", category = "stuff", rotatable = true });
            return probe;
        }

        private static CraftDesign SampleDesign()
        {
            var design = new CraftDesign
            {
                designId = "svc-design-1", name = "服务测试船", kind = CraftKind.Ship, revision = 2,
                hull = new CraftHullSpec { instanceId = "hull", defName = "HullFrame", bounds = new Vector3(6f, 4f, 6f), hasMap = true, mapWidth = 4, mapHeight = 4 }
            };
            design.hull.interfaces.Add(new CraftPartInterfaceDef
            {
                id = "dock", kind = CraftMountKind.Docking, x = 3f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f,
                upX = 0f, upY = 0f, upZ = 1f, channelMaxLength = 3f, supportsTraversable = true, supportsMechanical = true
            });
            design.hullCells.Add(new CraftHullCell(-1, 0));
            design.hullCells.Add(new CraftHullCell(0, 0));
            design.parts.Add(new PartPlacement { instanceId = "tank", defName = "Tank", stageId = 1, blockId = 2, localPosition = new Vector3(1f, 0f, 0f) });
            design.parts.Add(new PartPlacement { instanceId = "missing", defName = "GonePart", stageId = 1, blockId = 3 });
            return design;
        }

        [Fact]
        public void CaptureFromDesign_ExportImport_ListDelete_AndReadableErrors()
        {
            using var world = new FakeGame();
            FakeProbe probe = BaseProbe();
            BlueprintCaptureResult captured = BlueprintService.CaptureFromDesign(SampleDesign(), "蓝图甲", addToLibrary: true, probe: probe);
            Assert.True(captured.success, captured.message);
            Assert.True(captured.addedToLibrary);
            Assert.NotNull(captured.document);
            BlueprintDocument doc = captured.document!;
            Assert.Equal("蓝图甲", doc.name);
            Assert.Equal(1, BlueprintService.ListBlueprints().Count);
            Assert.Same(doc, BlueprintService.GetBlueprint(doc.blueprintId));
            Assert.Equal(2, doc.entries.Count(e => e.kind == BlueprintEntryKind.Terrain));
            Assert.Equal(BlueprintDependencyIssue.DefMissing, doc.FindEntry("missing")!.currentIssue);
            Assert.Equal(2, doc.stages.Single(s => s.stageId == 1).partIds.Count);
            Assert.Contains(doc.hull.interfaces, i => i.id == "dock" && i.channelMaxLength == 3f);

            string dir = Path.Combine(Path.GetTempPath(), "pfl-blueprint-svc-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "blueprint.json");
            try
            {
                BlueprintOperationResult exported = BlueprintService.ExportToFile(doc.blueprintId, file);
                Assert.True(exported.success, exported.message);
                Assert.True(File.Exists(file));
                Assert.True(BlueprintService.DeleteBlueprint(doc.blueprintId).success);
                Assert.Empty(BlueprintService.ListBlueprints());
                BlueprintOperationResult deleteAgain = BlueprintService.DeleteBlueprint(doc.blueprintId);
                Assert.False(deleteAgain.success);
                Assert.Contains("找不到蓝图", deleteAgain.message);

                BlueprintImportResult imported = BlueprintService.ImportFromFile(file, addToLibrary: true, probe: probe);
                Assert.True(imported.success, imported.message);
                Assert.True(imported.addedToLibrary);
                Assert.Equal("蓝图甲", imported.document!.name);
                Assert.Equal(1, BlueprintService.ListBlueprints().Count);
                BlueprintDocument loaded = BlueprintService.GetBlueprint(imported.document.blueprintId)!;
                Assert.Equal(2, loaded.stages.Single(s => s.stageId == 1).partIds.Count);
                Assert.Equal(BlueprintDependencyIssue.DefMissing, loaded.FindEntry("missing")!.currentIssue);
                Assert.Equal(new Vector3(6f, 4f, 6f), loaded.hull.bounds);

                // 占位预览 / 施工计划（无地图 → 输入未校验、预测不完整）。
                BlueprintPreviewResult preview = BlueprintService.GetPlaceholderPreview(loaded.blueprintId, probe);
                Assert.True(preview.success, preview.message);
                Assert.Contains(preview.preview!.placeholders, s => s.entryId == "missing" && s.status == BlueprintEntryStatus.BlockedMissing);
                Assert.True(preview.preview.startableCount > 0);
                BlueprintPlanResult plan = BlueprintService.GetBuildPlan(loaded.blueprintId, map: null, probe: probe);
                Assert.True(plan.success, plan.message);
                Assert.True(plan.plan!.predictionIncomplete);
                Assert.Contains(plan.plan.missingInputs, m => m.Contains("材料"));
                Assert.Equal(BlueprintEntryStatus.BlockedMissing, plan.plan.steps.Single(s => s.entryId == "missing").status);
                Assert.True(plan.plan.steps.Single(s => s.entryId == "tank").canStart);

                // 失败结果可读（不抛给玩家）。
                BlueprintImportResult missingFile = BlueprintService.ImportFromFile(Path.Combine(dir, "nope.json"), false, probe);
                Assert.False(missingFile.success);
                Assert.Contains("不存在", missingFile.message);
                File.WriteAllText(Path.Combine(dir, "bad.json"), "{ bad json");
                BlueprintImportResult badFile = BlueprintService.ImportFromFile(Path.Combine(dir, "bad.json"), false, probe);
                Assert.False(badFile.success);
                Assert.Contains("解析失败", badFile.message);
                BlueprintOperationResult badExport = BlueprintService.ExportToFile("no-such-id", file);
                Assert.False(badExport.success);
                Assert.Contains("找不到蓝图", badExport.message);
                Assert.False(BlueprintService.ExportToFile((BlueprintDocument)null, file).success);
                BlueprintPlanResult noPlan = BlueprintService.GetBuildPlan("no-such-id", null, probe: probe);
                Assert.False(noPlan.success);
                Assert.Contains("找不到蓝图", noPlan.message);
                Assert.False(BlueprintService.RefreshDependencies("no-such-id", probe).success);
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void S03_ImportMissingDependency_ReplaceRestore_ThroughService()
        {
            using var world = new FakeGame();
            FakeProbe probe = BaseProbe();
            probe.Drop(BlueprintDefKind.Building, "Bed"); // 缺床没有兼容替代 → 保持占位
            probe.Put(PartDef("CoreEngine", "thruster", 2f, 2f, 3f, "mod.ships", "mount"));
            // 捕获时来源模组/定义元数据齐全（模拟社区蓝图生成于原环境）；之后隐藏模组与定义。
            probe.Put(BuildingDef("ModBed", 1, 2, "Furniture", "mod.beds", "Bed"));
            probe.Put(PartDef("ModEngine", "thruster", 2f, 2f, 3f, "mod.engine", "mount"));
            var layout = new CraftLayoutSnapshot { sourceName = "S03 场景", sourceKind = CraftKind.Ship };
            layout.cells.Add(new CraftLayoutCell(0, 0, "Concrete", ""));
            layout.cells.Add(new CraftLayoutCell(1, 0, "Concrete", ""));
            for (int i = 0; i < 4; i++)
                layout.buildings.Add(new CraftLayoutBuilding { x = i, z = 1, width = 1, height = 2, defName = "ModBed", sourceMod = "mod.beds" });
            layout.buildings.Add(new CraftLayoutBuilding { x = 0, z = 0, width = 1, height = 1, defName = "Wall", stuffDefName = "Steel", sourceMod = "core" });
            layout.parts.Add(new PartPlacement { instanceId = "engine", defName = "ModEngine" });
            layout.parts.Add(new PartPlacement { instanceId = "tank", defName = "Tank", localPosition = new Vector3(1f, 0f, 0f) });
            BlueprintCaptureResult captured = BlueprintService.CaptureFromLayout(layout, "S03 场景", addToLibrary: true, probe: probe);
            Assert.True(captured.success, captured.message);
            string id = captured.blueprintId;
            BlueprintDocument doc = captured.document!;
            string[] bedIds = doc.entries.Where(e => e.kind == BlueprintEntryKind.Building && e.currentDefName == "ModBed").Select(e => e.entryId).ToArray();
            Assert.Equal(4, bedIds.Length);
            Assert.Equal("mod.engine", doc.FindEntry("engine")!.sourceMod);
            Assert.Equal("mod.beds", doc.FindEntry(bedIds[0])!.sourceMod);
            // 隐藏定义与来源模组：引擎为缺模组，床为缺模组。
            probe.Drop(BlueprintDefKind.Building, "ModBed");
            probe.Drop(BlueprintDefKind.ShipPart, "ModEngine");
            BlueprintDependencyResult refreshed = BlueprintService.RefreshDependencies(id, probe);
            Assert.True(refreshed.success, refreshed.message);
            Assert.Equal(2, refreshed.report!.missingModCount);
            Assert.Equal(5, refreshed.report.unresolvedEntryCount);
            Assert.Equal(BlueprintDependencyIssue.MissingMod, doc.FindEntry("engine")!.currentIssue);
            // 施工计划：缺件（4 床 + 发动机）阻塞自己；墙/地形/真实 tank 可开工。
            BlueprintPlanResult plan = BlueprintService.GetBuildPlan(id, null, probe: probe);
            Assert.True(plan.success, plan.message);
            Assert.True(plan.plan!.predictionIncomplete);
            Assert.Equal(BlueprintEntryStatus.BlockedMissing, plan.plan.steps.Single(s => s.entryId == "engine").status);
            Assert.Equal(5, plan.plan.blockedMissingCount); // 4 张床 + 发动机
            Assert.True(plan.plan.steps.Single(s => s.entryId == "tank").canStart);
            Assert.True(plan.plan.steps.Single(s => s.entryId == "terrain:0:0").canStart);
            Assert.True(plan.plan.steps.First(s => s.currentDefName == "Wall").canStart);
            Assert.All(plan.plan.steps.Where(s => s.currentDefName == "ModBed"), s => Assert.Equal(BlueprintEntryStatus.BlockedMissing, s.status));
            Assert.True(plan.plan.anyCanStart);
            // 自动替换缺件：发动机 → CoreEngine；4 张床无兼容替代。
            BlueprintBatchEditResult replaced = BlueprintService.ReplaceMissing(id, null, probe);
            Assert.True(replaced.success, replaced.message);
            BlueprintEditRecord engineChange = Assert.Single(replaced.changed);
            Assert.Equal("engine", engineChange.entryId);
            Assert.Equal("CoreEngine", engineChange.toDefName);
            Assert.Equal(4, replaced.skipped.Count);
            Assert.Equal("CoreEngine", doc.FindEntry("engine")!.currentDefName);
            Assert.True(doc.FindEntry("engine")!.substituted);
            // 玩家修改其中一张床（标记 modified）。
            BlueprintEditResult marked = BlueprintService.MarkEntryModified(id, bedIds[1]);
            Assert.True(marked.success, marked.message);
            // 恢复缺失模组（定义 + 来源模组回归）。
            probe.WithMods("mod.beds", "mod.engine");
            probe.Put(BuildingDef("ModBed", 1, 2, "Furniture", "mod.beds", "Bed"));
            probe.Put(PartDef("ModEngine", "thruster", 2f, 2f, 3f, "mod.engine", "mount"));
            BlueprintRestoreResult restored = BlueprintService.RestoreDependencies(id, probe);
            Assert.True(restored.success, restored.message);
            Assert.Equal(3, restored.restored.Count);
            Assert.Contains(restored.restored, r => r.entryId == bedIds[0] && r.currentDefName == "ModBed");
            Assert.DoesNotContain(restored.restored, r => r.entryId == bedIds[1]);
            Assert.DoesNotContain(restored.restored, r => r.entryId == "engine");
            Assert.Contains(restored.skipped, r => r.entryId == "engine" && r.reason.Contains("已替换") && r.reason.Contains("CoreEngine"));
            Assert.Contains(restored.skipped, r => r.entryId == bedIds[1] && r.reason.Contains("修改"));
            Assert.Empty(restored.stillMissing);
            // S03 期望：替换结果必须保留；未替换的床恢复后可用。
            Assert.Equal("CoreEngine", doc.FindEntry("engine")!.currentDefName);
            Assert.True(doc.FindEntry("engine")!.substituted);
            Assert.Equal("ModBed", doc.FindEntry(bedIds[0])!.currentDefName);
            BlueprintPlanResult after = BlueprintService.GetBuildPlan(id, null, probe: probe);
            Assert.Equal(BlueprintEntryStatus.Substituted, after.plan!.steps.Single(s => s.entryId == "engine").status);
            Assert.Equal(BlueprintEntryStatus.Ready, after.plan.steps.Single(s => s.entryId == bedIds[0]).status);
            Assert.Equal(BlueprintEntryStatus.Ready, after.plan.steps.Single(s => s.entryId == bedIds[1]).status);
            // 占位预览：engine 仍为替代（非 Ready）；已恢复床不再是占位。
            BlueprintPreviewResult preview = BlueprintService.GetPlaceholderPreview(id, probe);
            Assert.True(preview.success, preview.message);
            Assert.Contains(preview.preview!.placeholders, s => s.entryId == "engine" && s.status == BlueprintEntryStatus.Substituted);
            Assert.DoesNotContain(preview.preview.placeholders, s => s.entryId == bedIds[0]);
            // 批量移除一张床 → 计划 Removed；占位预览可见；不进入布局/设计。
            BlueprintBatchEditResult removed = BlueprintService.RemoveEntries(id, new[] { bedIds[2] }, probe);
            Assert.True(removed.success, removed.message);
            Assert.Equal(BlueprintEntryStatus.Removed, BlueprintService.GetBuildPlan(id, null, probe: probe).plan!.steps.Single(s => s.entryId == bedIds[2]).status);
            CraftDesign design = BlueprintDesignBridge.ToDesign(doc, probe);
            Assert.DoesNotContain(design.parts, p => p.defName == "ModEngine");
            Assert.Contains(design.parts, p => p.instanceId == "tank");
            Assert.Equal(2, design.parts.Count); // 替代后的发动机（真实替代件）+ 储罐
            Assert.Contains(design.parts, p => p.instanceId == "engine" && p.defName == "CoreEngine");
        }

        [Fact]
        public void CaptureFromCraft_WithoutMap_UsesInstalledPartsAndDockingInterfaces()
        {
            using var world = new FakeGame();
            FakeProbe probe = BaseProbe();
            var craft = new CraftRecord
            {
                craftId = 7, name = "现役船", kind = CraftKind.Ship, mapId = -1, hullBounds = new Vector3(10f, 4f, 8f), designId = "",
                installedParts =
                {
                    new PartPlacement { instanceId = "tank", defName = "Tank", stageId = 0, blockId = 1, localPosition = new Vector3(1f, 0f, 0f) },
                    new PartPlacement { instanceId = "child", defName = "Nozzle", parentPartId = "tank", parentInterfaceId = "port", stageId = 1, blockId = 2 },
                    new PartPlacement { instanceId = "cancelled", defName = "Tank", cancelled = true }
                },
                dockingInterfaces =
                {
                    new CraftPartInterfaceDef
                    {
                        id = "dock", kind = CraftMountKind.Docking, x = 5f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f,
                        upX = 0f, upY = 0f, upZ = 1f, channelMinLength = 1f, channelMaxLength = 4f, supportsTraversable = true
                    }
                }
            };
            BlueprintCaptureResult cap = BlueprintService.CaptureFromCraft(craft, map: null, addToLibrary: true, probe: probe);
            Assert.True(cap.success, cap.message);
            Assert.True(cap.addedToLibrary);
            BlueprintDocument doc = cap.document!;
            Assert.Equal("现役船", doc.name);
            Assert.Equal("hull", doc.hull.instanceId);
            Assert.Equal(new Vector3(10f, 4f, 8f), doc.hull.bounds);
            Assert.Contains(doc.hull.interfaces, i => i.id == "dock" && i.channelMaxLength == 4f && i.supportsTraversable);
            Assert.Equal(2, doc.entries.Count(e => e.kind == BlueprintEntryKind.Part));
            BlueprintEntry tank = doc.FindEntry("tank")!;
            Assert.Equal(0, tank.stageId);
            Assert.Equal(1, tank.blockId);
            BlueprintEntry child = doc.FindEntry("child")!;
            Assert.Equal("tank/port", child.connection);
            Assert.Equal(1, child.stageId);
            Assert.Equal(2, child.blockId);
            Assert.Contains(doc.stages, s => s.stageId == 1 && s.partIds.Contains("child"));
            Assert.Contains(doc.notes, n => n.Contains("不复制乘员"));
            // 无地图 → 不读取地形/建筑。
            Assert.Equal(0, doc.entries.Count(e => e.kind == BlueprintEntryKind.Terrain || e.kind == BlueprintEntryKind.Building || e.kind == BlueprintEntryKind.Roof));
            Assert.Equal(BlueprintDependencyIssue.None, doc.FindEntry("tank")!.currentIssue);
            // 共享布局提取辅助（纯数据，方便预制舱段复用）。
            Assert.True(BlueprintService.TryBuildCraftLayout(craft, null, out CraftLayoutSnapshot layout, out string layoutMessage), layoutMessage);
            Assert.NotNull(layout);
            Assert.Equal(2, layout!.parts.Count);
            Assert.Equal("dock", layout.hull.interfaces[0].id);
            Assert.Equal(new Vector3(10f, 4f, 8f), layout.hull.bounds);
            // 不存在的航天器 id 返回可读失败。
            BlueprintCaptureResult missing = BlueprintService.CaptureFromCraftId(999, null, null, false, probe);
            Assert.False(missing.success);
            Assert.Contains("找不到航天器", missing.message);
            // 空 craft 记录防御。
            Assert.False(BlueprintService.CaptureFromCraft(null!, null, null, false, probe).success);
        }

        [Fact]
        public void CreateDesign_FromBlueprint_OnlyStartableParts_AndSavesToStore()
        {
            using var world = new FakeGame();
            FakeProbe probe = BaseProbe();
            BlueprintCaptureResult cap = BlueprintService.CaptureFromDesign(SampleDesign(), "设计桥", addToLibrary: true, probe: probe);
            Assert.True(cap.success, cap.message);
            string id = cap.blueprintId;
            BlueprintDesignResult result = BlueprintService.CreateDesign(id, saveToStore: true, probe);
            Assert.True(result.success, result.message);
            Assert.NotNull(result.design);
            Assert.NotEqual(string.Empty, result.design!.designId);
            Assert.Same(result.design, world.Designs.Peek(result.design.designId));
            Assert.Contains(result.design.parts, p => p.instanceId == "tank" && p.defName == "Tank" && p.stageId == 1 && p.blockId == 2);
            Assert.DoesNotContain(result.design.parts, p => p.defName == "GonePart"); // 占位不进入设计
            Assert.Equal(2, result.design.hullCells.Count);
            Assert.Contains("占位", result.message);
            // 不落库时只返回草稿对象。
            int before = world.Designs.AllDesigns.Count;
            BlueprintDesignResult draft = BlueprintService.CreateDesign(id, saveToStore: false, probe);
            Assert.True(draft.success, draft.message);
            Assert.Equal(before, world.Designs.AllDesigns.Count);
            Assert.Equal(string.Empty, draft.design!.designId);
            Assert.False(BlueprintService.CreateDesign("no-such-id", false, probe).success);
        }

        [Fact]
        public void PlaceOnBlockedBlueprint_SkipsWithoutCallingVanillaPlacement_AndRejectsBadInput()
        {
            using var world = new FakeGame();
            FakeProbe probe = BaseProbe();
            var design = new CraftDesign
            {
                designId = "svc-blocked", name = "阻塞船", kind = CraftKind.Ship, revision = 1,
                hull = new CraftHullSpec { instanceId = "hull", defName = "HullFrame", bounds = new Vector3(4f, 4f, 4f) }
            };
            design.hullCells.Add(new CraftHullCell(0, 0));
            design.parts.Add(new PartPlacement { instanceId = "missing", defName = "GonePart" });
            BlueprintDocument doc = BlueprintService.CaptureFromDesign(design, null, addToLibrary: true, probe: probe).document!;
            // 把地块地形改成不存在的定义 → 计划阻塞，避免本测试触碰原版 GenConstruct 的完整地图状态。
            BlueprintEntry terrain = doc.FindEntry("terrain:0:0")!;
            terrain.currentDefName = "NoSuchTerrain";
            doc.RefreshDependencies(probe);
            var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
            map.uniqueID = 55;
            map.info = new MapInfo { Size = new IntVec3(10, 1, 10) };
            BlueprintPlacementReport next = BlueprintService.PlaceNext(doc.blueprintId, map, new IntVec3(0, 0, 0), 0, 0, probe);
            Assert.True(next.success, next.message);
            Assert.False(next.preview);
            Assert.Equal(0, next.placed);
            Assert.Equal(0, next.failed);
            Assert.Equal(1, next.steps.Count);
            Assert.Equal(1, next.nextIndex);
            BlueprintPlacementStepResult step = next.steps[0];
            Assert.Equal("terrain:0:0", step.entryId);
            Assert.True(step.skipped);
            Assert.True(step.hasCell);
            Assert.Contains("NoSuchTerrain", step.reason);
            Assert.Contains("缺少定义", step.reason);
            // 预览路径同样只走状态判定，不触发放置。
            BlueprintPlacementReport preview = BlueprintService.PreviewPlacement(doc.blueprintId, map, new IntVec3(0, 0, 0), 0, 0, 1, probe);
            Assert.True(preview.success, preview.message);
            Assert.True(preview.preview);
            Assert.Equal(0, preview.placed);
            Assert.True(preview.steps[0].skipped);
            // 越界目标格给出可读失败原因。
            BlueprintPlacementReport outOfBounds = BlueprintService.PlaceNext(doc.blueprintId, map, new IntVec3(100, 0, 100), 0, 0, probe);
            Assert.False(outOfBounds.success);
            Assert.Equal(1, outOfBounds.failed);
            Assert.Contains("超出地图范围", outOfBounds.steps[0].reason);
            // 末尾/非法输入。
            BlueprintPlacementReport end = BlueprintService.PlaceNext(doc.blueprintId, map, new IntVec3(0, 0, 0), 0, 3, probe);
            Assert.True(end.success);
            Assert.Empty(end.steps);
            Assert.Equal(3, end.nextIndex);
            BlueprintPlacementReport noMap = BlueprintService.PlaceNext(doc.blueprintId, null!, new IntVec3(0, 0, 0), 0, 0, probe);
            Assert.False(noMap.success);
            Assert.Contains("没有目标地图", noMap.message);
            BlueprintPlacementReport noBlueprint = BlueprintService.PlaceNext("no-such-id", map, new IntVec3(0, 0, 0), 0, 0, probe);
            Assert.False(noBlueprint.success);
            Assert.Contains("找不到蓝图", noBlueprint.message);
        }

        [Fact]
        public void GameContentProbe_ReadsDefDatabase_ForPartsBuildingsAndTypeMismatch()
        {
            ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            ThingDef[] previousThings = DefDatabase<ThingDef>.AllDefsListForReading.ToArray();
            try
            {
                var part = new ShipPartDef { defName = "BP_ProbePart", label = "探针引擎", category = "thruster", boundsX = 2f, boundsY = 2f, boundsZ = 3f, massKg = 10f };
                part.interfaces.Add(new CraftPartInterfaceDef { id = "mount", kind = CraftMountKind.Socket });
                DefDatabase<ShipPartDef>.Add(part);
                var wall = new ThingDef
                {
                    defName = "BP_ProbeWall", label = "探针墙", category = ThingCategory.Building, size = new IntVec2(2, 1), rotatable = true,
                    building = new BuildingProperties { buildingTags = new List<string> { "Wall" } }
                };
                DefDatabase<ThingDef>.Add(wall);
                var item = new ThingDef { defName = "BP_ProbeItem", category = ThingCategory.Item };
                DefDatabase<ThingDef>.Add(item);

                var probe = new BlueprintGameContentProbe();
                BlueprintDefInfo partInfo = probe.Describe(BlueprintDefKind.ShipPart, "BP_ProbePart");
                Assert.True(partInfo.exists);
                Assert.True(partInfo.typeMatches);
                Assert.Equal("thruster", partInfo.category);
                Assert.Equal(2f, partInfo.sizeX);
                Assert.Equal(3f, partInfo.sizeZ);
                Assert.Contains("mount", partInfo.interfaceIds);
                Assert.Equal(nameof(ShipPartDef), partInfo.actualTypeName);
                Assert.True(probe.DefTypeMatches(BlueprintDefKind.ShipPart, "BP_ProbePart"));
                BlueprintDefInfo wallInfo = probe.Describe(BlueprintDefKind.Building, "BP_ProbeWall");
                Assert.True(wallInfo.typeMatches);
                Assert.Equal(2, wallInfo.width);
                Assert.Equal(1, wallInfo.height);
                Assert.True(wallInfo.rotatable);
                Assert.Contains("Wall", wallInfo.tags);
                // 同名存在但不是建筑 → 类型不符（不是缺模组/缺定义）。
                BlueprintDefInfo itemAsBuilding = probe.Describe(BlueprintDefKind.Building, "BP_ProbeItem");
                Assert.True(itemAsBuilding.exists);
                Assert.False(itemAsBuilding.typeMatches);
                Assert.True(probe.DefExists(BlueprintDefKind.Building, "BP_ProbeItem"));
                Assert.False(probe.DefTypeMatches(BlueprintDefKind.Building, "BP_ProbeItem"));
                var classifier = BlueprintDefClassifier.FromProbe(probe);
                Assert.Equal(BlueprintDependencyIssue.DefTypeMismatch, classifier.Classify("", BlueprintDefKind.Building, "BP_ProbeItem"));
                Assert.Equal(BlueprintDependencyIssue.DefMissing, classifier.Classify("", BlueprintDefKind.Building, "BP_ProbeNothing"));
                Assert.Equal(BlueprintDependencyIssue.None, classifier.Classify("", BlueprintDefKind.ShipPart, "BP_ProbePart"));
                // 候选枚举：建筑需要可建造（blueprintDef 非空），探针墙没有 blueprintDef → 不进入候选。
                Assert.DoesNotContain(probe.Enumerate(BlueprintDefKind.Building), i => i.defName == "BP_ProbeWall");
                Assert.Contains(probe.Enumerate(BlueprintDefKind.ShipPart), i => i.defName == "BP_ProbePart");
            }
            finally
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<ThingDef>.Clear();
                DefDatabase<ThingDef>.Add(previousThings);
            }
        }
    }
}
