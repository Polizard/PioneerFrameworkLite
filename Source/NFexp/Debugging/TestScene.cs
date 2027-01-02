using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.Testing;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Debugging
{
    /// <summary>「建立首飞测试场」的停靠点（§4.1）：默认停在下单前；后一项尽量用真实流程并在到达时暂停。</summary>
    public enum TestSceneStop
    {
        BeforeOrder = 0,
        BeforeHotFire = 1,
        BeforeSounding = 2,
        HalfTank = 3,
        BeforeCountdown = 4,
        BeforeCircularization = 5
    }

    /// <summary>测试场布局项（纯数据；可托管测试）。left/top 是建筑左上角格（建筑中心 = left+(w-1)/2, top+(h-1)/2）。</summary>
    public sealed class TestSceneLayoutItem
    {
        public string key = "";
        public string defName = "";
        public string label = "";
        public int left;
        public int top;
        public int width;
        public int height;
        public bool isConduit;
        public int CenterX => left + (width - 1) / 2;
        public int CenterZ => top + (height - 1) / 2;
        public int Right => left + width - 1;
        public int Bottom => top + height - 1;
        public bool Overlaps(TestSceneLayoutItem other)
            => other != null && left <= other.Right && Right >= other.left && top <= other.Bottom && Bottom >= other.top;
    }

    public sealed class TestSceneLayout
    {
        public int originX;
        public int originZ;
        public int width;
        public int height;
        public List<TestSceneLayoutItem> all = new();
        public List<TestSceneLayoutItem> Facilities => all.Where(i => !i.isConduit).ToList();
        public int ConduitCount => all.Count(i => i.isConduit);
        public TestSceneLayoutItem? Find(string key) => all.FirstOrDefault(i => i.key == key && !i.isConduit);
    }

    /// <summary>测试场布局纯核：两排设施 + 供电母线/引下线；不依赖 Def/地图，便于单测（放置冲突/数量/供电覆盖）。</summary>
    public static class TestScenePlanner
    {
        public const int Gap = 4;
        public const int Margin = 6;
        public static readonly string[] Row1Keys = { "stand", "console", "center", "launchConsole", "generator", "generator2", "generator3" };
        public static readonly string[] Row2Keys = { "simplePad", "pad1", "pad2", "store" };
        public static readonly string[] PoweredRow1Keys = { "console", "launchConsole", "generator", "generator2", "generator3" };

        public static string DefNameFor(string key)
        {
            switch (key)
            {
                case "stand": return TestSceneDefs.EngineTestStand;
                case "console": return TestSceneDefs.EngineTestConsole;
                case "center": return TestSceneDefs.AssemblyCenter;
                case "launchConsole": return TestSceneDefs.LaunchConsole;
                case "generator2":
                case "generator3":
                case "generator": return TestSceneDefs.Generator;
                case "simplePad": return TestSceneDefs.SimpleLaunchPad;
                case "pad1": return TestSceneDefs.OrbitalLaunchPad;
                case "pad2": return TestSceneDefs.OrbitalLaunchPad;
                case "store": return TestSceneDefs.PropellantStore;
                case "conduit": return TestSceneDefs.Conduit;
                default: return "";
            }
        }

        public static string LabelFor(string key)
        {
            switch (key)
            {
                case "stand": return "发动机试车台";
                case "console": return "试车测控控制台";
                case "center": return "航天器装配中心";
                case "launchConsole": return "发射控制台";
                case "generator2":
                case "generator3":
                case "generator": return "化合燃料发电机";
                case "simplePad": return "简易火箭组装发射台";
                case "pad1": return "运载火箭发射工位 #1";
                case "pad2": return "运载火箭发射工位 #2";
                case "store": return "推进剂储罐";
                case "conduit": return "输电线";
                default: return key;
            }
        }

        public static string[] AllFacilityKeys => Row1Keys.Concat(Row2Keys).ToArray();
        public const int RequiredOrbitalPads = 2;
        public const int RequiredFacilityKinds = 7;
        public const int RequiredFacilityCount = 11;
        public static readonly string[] GeneratorKeys = { "generator", "generator2", "generator3" };

        /// <summary>计算布局。sizeOf 返回每个设施 key 的 (w,h)（试车台 3x3、控制台 3x2、工位 7x7 等由 Def 决定）。</summary>
        public static TestSceneLayout Plan(int originX, int originZ, Func<string, (int w, int h)> sizeOf)
        {
            if (sizeOf == null) throw new ArgumentNullException(nameof(sizeOf));
            var layout = new TestSceneLayout { originX = originX, originZ = originZ };
            int x = originX;
            int row1Top = originZ;
            int row1H = 0;
            foreach (string key in Row1Keys)
            {
                (int w, int h) = sizeOf(key);
                if (w <= 0 || h <= 0) throw new InvalidOperationException("测试场布局：设施 " + key + " 尺寸无效。");
                var item = new TestSceneLayoutItem
                {
                    key = key, defName = DefNameFor(key), label = LabelFor(key),
                    left = x, top = row1Top, width = w, height = h
                };
                layout.all.Add(item);
                x += w + Gap;
                if (h > row1H) row1H = h;
            }
            int row2Top = row1Top + row1H + Gap;
            x = originX;
            int row2H = 0;
            foreach (string key in Row2Keys)
            {
                (int w, int h) = sizeOf(key);
                if (w <= 0 || h <= 0) throw new InvalidOperationException("测试场布局：设施 " + key + " 尺寸无效。");
                var item = new TestSceneLayoutItem
                {
                    key = key, defName = DefNameFor(key), label = LabelFor(key),
                    left = x, top = row2Top, width = w, height = h
                };
                layout.all.Add(item);
                x += w + Gap;
                if (h > row2H) row2H = h;
            }

            // 供电：母线在第二排上方一行；第一排需电设施（试车控制台/发射控制台/发电机）用垂直引下线接母线。
            // 发电机引下线紧贴发电机底边（发射机只能与相邻发射机成网）；其余在设施底边下方 2 格起（避免压在操作位）。
            int busY = row2Top - 1;
            var conduitCells = new HashSet<(int x, int z)>();
            foreach (TestSceneLayoutItem item in layout.all.Where(i => !i.isConduit && PoweredRow1Keys.Contains(i.key)).ToList())
            {
                int startY = item.top + item.height + (GeneratorKeys.Contains(item.key) ? 0 : 1);
                for (int y = startY; y <= busY; y++)
                    if (conduitCells.Add((item.CenterX, y)))
                        layout.all.Add(new TestSceneLayoutItem { key = "conduit", defName = DefNameFor("conduit"), label = LabelFor("conduit"), left = item.CenterX, top = y, width = 1, height = 1, isConduit = true });
            }
            int busStart = originX + 6;
            int busEnd = layout.all.Where(i => GeneratorKeys.Contains(i.key)).Max(i => i.CenterX);
            foreach (TestSceneLayoutItem item in layout.all.Where(i => !i.isConduit && (i.key == "pad1" || i.key == "pad2")))
                if (item.Right > busEnd) busEnd = item.Right;
            foreach (TestSceneLayoutItem item in layout.all.Where(i => !i.isConduit && Row2Keys.Contains(i.key)))
                if (item.Right > busEnd) busEnd = item.Right;
            for (int bx = busStart; bx <= busEnd; bx++)
                if (conduitCells.Add((bx, busY)))
                    layout.all.Add(new TestSceneLayoutItem { key = "conduit", defName = DefNameFor("conduit"), label = LabelFor("conduit"), left = bx, top = busY, width = 1, height = 1, isConduit = true });

            int maxRight = layout.all.Max(i => i.Right);
            int maxBottom = layout.all.Max(i => i.Bottom);
            layout.width = maxRight - originX + 1;
            layout.height = maxBottom - originZ + 1;
            return layout;
        }
    }

    public static class TestSceneDefs
    {
        public const string EngineTestStand = "DMSNF_EngineTestStand";
        public const string EngineTestConsole = "DMSNF_EngineTestConsole";
        public const string SimpleLaunchPad = "DMSNF_SimpleLaunchPad";
        public const string AssemblyCenter = "DMSNF_AssemblyCenter";
        public const string OrbitalLaunchPad = "DMSNF_LaunchPad";
        public const string PropellantStore = "DMSNF_PropellantStore";
        public const string LaunchConsole = "DMSNF_LaunchConsole";
        public const string Generator = "ChemfuelPoweredGenerator";
        public const string Conduit = "PowerConduit";
        public const string SciencePayload = "DMSNF_ScienceExperimentPayload";
        public static readonly string[] AllFacilityDefNames =
        {
            EngineTestStand, EngineTestConsole, SimpleLaunchPad, AssemblyCenter, OrbitalLaunchPad, PropellantStore, LaunchConsole
        };
    }

    /// <summary>清理决策（纯逻辑）：清单内对象 → 可移除 / 保留（含原因）/ 已不在场。</summary>
    public sealed class TestSceneCleanupDecision
    {
        public NFexpTestSceneRecord record = new();
        public bool removable;
        public bool present;
        public string reason = "";
    }

    public static class TestSceneCleanupPlanner
    {
        /// <summary>
        /// 纯函数：按引用原因决定每个清单项的处置。keepReasons 为运行时求出的“被正常任务/供电/测试人员引用”的原因；
        /// 有原因 → 保留；无原因且 present → 可移除；不在场 → 已消失（不清理）。测试人员（kind=pawn）永不自动销毁。
        /// </summary>
        public static List<TestSceneCleanupDecision> Decide(IReadOnlyList<NFexpTestSceneRecord> records, IReadOnlyDictionary<int, string> keepReasons, IReadOnlyDictionary<int, bool> present)
        {
            var list = new List<TestSceneCleanupDecision>();
            if (records == null) return list;
            for (int i = 0; i < records.Count; i++)
            {
                NFexpTestSceneRecord r = records[i];
                if (r == null) continue;
                bool isPresent = present == null || !present.TryGetValue(r.thingId, out bool p) || p;
                string? reason = null;
                if (keepReasons != null) keepReasons.TryGetValue(r.thingId, out reason);
                var d = new TestSceneCleanupDecision { record = r, present = isPresent };
                if (!isPresent)
                {
                    d.removable = false;
                    d.reason = "已不在场（已消耗/装入清单/被移除），无需清理";
                }
                else if (r.kind == "pawn")
                {
                    d.removable = false;
                    d.reason = string.IsNullOrEmpty(reason) ? "测试人员（殖民者）保留，不随测试场清理销毁" : reason;
                }
                else if (!string.IsNullOrEmpty(reason))
                {
                    d.removable = false;
                    d.reason = reason!;
                }
                else
                {
                    d.removable = true;
                    d.reason = "本场创建且无活动任务引用";
                }
                list.Add(d);
            }
            return list;
        }
    }

    /// <summary>
    /// 测试场（NFexp 调试菜单 00 / 90）：预览、建场、只补缺项、列出创建物、按停靠点准备、清理。
    /// 所有会改世界的入口要求 Prefs.DevMode + Current.Game + 有效地图；首次写入持久化 testMarker。
    /// 设施/供电/人员/资源/预设的定位全部走 Def/Comp 的真实 API；缺 Def 或区域不足时明确失败，不静默兜底。
    /// </summary>
    public static class TestScene
    {
        public const string SceneName = "NFexp 首飞测试场";
        public const int SceneMargin = TestScenePlanner.Margin;

        // ── 公共定位辅助 ─────────────────────────────────────────────

        public static bool RequireDevAndMap(out Map map, out string reason)
        {
            map = null!;
            if (!Prefs.DevMode) { reason = "需要开发者模式（Prefs.DevMode）。"; return false; }
            if (Current.Game == null) { reason = "没有当前游戏。"; return false; }
            map = Find.CurrentMap ?? Find.AnyPlayerHomeMap!;
            if (map == null || !map.IsPlayerHome) { reason = "当前没有可用的玩家地图。"; return false; }
            reason = "";
            return true;
        }

        private static bool TryDef(string defName, out ThingDef def, out string reason)
        {
            def = null!;
            reason = "";
            if (string.IsNullOrEmpty(defName)) { reason = "缺少 defName。"; return false; }
            ThingDef? found = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (found == null) { reason = "缺少 ThingDef：" + defName; return false; }
            def = found;
            return true;
        }

        public static bool TryGetFacilitySizes(out Dictionary<string, (int w, int h)> sizes, out string missing)
        {
            sizes = new Dictionary<string, (int w, int h)>();
            var missingList = new List<string>();
            foreach (string key in TestScenePlanner.AllFacilityKeys)
            {
                string defName = TestScenePlanner.DefNameFor(key);
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (def == null) { missingList.Add(key + "=" + defName); continue; }
                sizes[key] = (def.Size.x, def.Size.z);
            }
            ThingDef? conduit = DefDatabase<ThingDef>.GetNamedSilentFail(TestSceneDefs.Conduit);
            if (conduit == null) missingList.Add("conduit=" + TestSceneDefs.Conduit);
            else sizes["conduit"] = (conduit.Size.x, conduit.Size.z);
            missing = missingList.Count == 0 ? "" : "缺少设施 ThingDef：" + string.Join("、", missingList);
            return missingList.Count == 0;
        }

        public static bool IsCellFreePublic(Map map, IntVec3 c) => IsCellFree(map, c);

        public static bool TryFindFreeCellPublic(Map map, IntVec3 near, int radius, out IntVec3 cell)
            => TryFindSpawnCell(map, near, radius, null, out cell);

        public static void RefreshPowerNow(Map map, IEnumerable<Thing> consumers)
            => RefreshPower(map, consumers == null ? new List<Thing>() : consumers.ToList());

        public static bool IsCellFree(Map map, IntVec3 c)
        {
            if (!c.InBounds(map)) return false;
            if (map.roofGrid.Roofed(c)) return false;
            if (map.thingGrid.ThingsListAt(c).Count > 0) return false;
            TerrainDef t = c.GetTerrain(map);
            if (t == null || t.IsWater || t.passability == Traversability.Impassable) return false;
            if (c.Fogged(map)) return false;
            return true;
        }

        private static bool AreaFree(Map map, int left, int top, int w, int h)
        {
            if (left < 0 || top < 0 || left + w > map.Size.x || top + h > map.Size.z) return false;
            for (int z = top; z < top + h; z++)
                for (int x = left; x < left + w; x++)
                    if (!IsCellFree(map, new IntVec3(x, 0, z))) return false;
            return true;
        }

        /// <summary>寻找一块能放下整个测试场（含边距）的空地；先从地图中心找，再扫描全图。返回布局左上角（含 margin 内缩前）。</summary>
        public static bool TryFindArea(Map map, int layoutW, int layoutH, out int originX, out int originZ, out string reason)
        {
            originX = -1;
            originZ = -1;
            reason = "";
            int needW = layoutW + SceneMargin * 2;
            int needH = layoutH + SceneMargin * 2;
            if (needW > map.Size.x || needH > map.Size.z)
            {
                reason = "地图太小：测试场需要 " + needW + "×" + needH + " 格，地图 " + map.Size.x + "×" + map.Size.z + "。";
                return false;
            }
            var candidates = new List<(int x, int z)>();
            int cx = map.Center.x - needW / 2;
            int cz = map.Center.z - needH / 2;
            candidates.Add((cx, cz));
            for (int z = 4; z <= map.Size.z - needH - 4; z += 2)
                for (int x = 4; x <= map.Size.x - needW - 4; x += 2)
                    candidates.Add((x, z));
            foreach ((int x, int z) in candidates)
            {
                if (!AreaFree(map, x, z, needW, needH)) continue;
                originX = x + SceneMargin;
                originZ = z + SceneMargin;
                return true;
            }
            reason = "本图找不到 " + needW + "×" + needH + " 的空地（需无建筑、无屋顶、非水面/不可通行）；请换一块开阔地或地图。";
            return false;
        }

        private static bool TryFindSpawnCell(Map map, IntVec3 near, int radius, Func<IntVec3, bool>? filter, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            for (int r = 0; r <= radius; r++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        var c = new IntVec3(near.x + dx, 0, near.z + dz);
                        if (!IsCellFree(map, c)) continue;
                        if (filter != null && !filter(c)) continue;
                        cell = c;
                        return true;
                    }
                }
            }
            return false;
        }

        // ── 清单查询 ────────────────────────────────────────────────

        public static List<NFexpTestSceneRecord> Records => NFexpDebugDirector.Require().sceneRecords;

        public static Thing? ThingOf(Map map, NFexpTestSceneRecord rec)
        {
            if (rec == null || map == null || rec.mapId != map.uniqueID) return null;
            return MapCompCache.FindThingById(map, rec.thingId);
        }

        public static List<Thing> SceneThings(Map map, string defName)
        {
            var list = new List<Thing>();
            foreach (NFexpTestSceneRecord rec in Records)
            {
                if (rec == null || rec.defName != defName) continue;
                Thing? t = ThingOf(map, rec);
                if (t != null && !t.Destroyed) list.Add(t);
            }
            list.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
            return list;
        }

        public static List<Thing> SceneThings(Map map, string defName, string kind)
        {
            var list = new List<Thing>();
            foreach (NFexpTestSceneRecord rec in Records)
            {
                if (rec == null || rec.defName != defName || rec.kind != kind) continue;
                Thing? t = ThingOf(map, rec);
                if (t != null && !t.Destroyed) list.Add(t);
            }
            list.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
            return list;
        }

        public static List<CompLaunchPad> ScenePads(Map map, bool orbitalOnly = true)
        {
            var list = new List<CompLaunchPad>();
            foreach (NFexpTestSceneRecord rec in Records)
            {
                if (rec == null || rec.defName != (orbitalOnly ? TestSceneDefs.OrbitalLaunchPad : TestSceneDefs.SimpleLaunchPad)) continue;
                Thing? t = ThingOf(map, rec);
                CompLaunchPad? pad = t?.TryGetComp<CompLaunchPad>();
                if (pad != null) list.Add(pad);
            }
            list.Sort((a, b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
            return list;
        }

        public static CompLaunchPad? ScenePad(Map map, int index)
        {
            List<CompLaunchPad> pads = ScenePads(map, true);
            return index >= 0 && index < pads.Count ? pads[index] : null;
        }

        public static CompLaunchConsole? SceneLaunchConsole(Map map)
        {
            Thing? t = SceneThings(map, TestSceneDefs.LaunchConsole).FirstOrDefault();
            return t?.TryGetComp<CompLaunchConsole>();
        }

        public static CompAssemblyCenter? SceneCenter(Map map)
        {
            Thing? t = SceneThings(map, TestSceneDefs.AssemblyCenter).FirstOrDefault();
            return t?.TryGetComp<CompAssemblyCenter>();
        }

        public static CompPropellantStore? SceneStore(Map map, int index = 0)
        {
            List<Thing> stores = SceneThings(map, TestSceneDefs.PropellantStore);
            return index >= 0 && index < stores.Count ? stores[index].TryGetComp<CompPropellantStore>() : null;
        }

        public static CompEngineStand? SceneStand(Map map)
        {
            Thing? t = SceneThings(map, TestSceneDefs.EngineTestStand).FirstOrDefault();
            return t?.TryGetComp<CompEngineStand>();
        }

        // ── 预览 ────────────────────────────────────────────────────

        public static string PreviewText(Map? map)
        {
            var sb = new StringBuilder();
            sb.AppendLine("【NFexp 测试场预览】（只读，不改世界）");
            sb.AppendLine("场景：" + SceneName + " · 需要 7 类设施（其中轨道工位 2 座）+ 输电线 + 3 台发电机");
            sb.AppendLine("额定供电 3000 W，四座用电设施合计 2500 W。");
            sb.AppendLine("将配置研究工作、训练研究技能，必要时生成人员。清理场地不会还原人员。");
            if (map == null) { sb.AppendLine("当前没有玩家地图。"); return sb.ToString(); }
            if (!TryGetFacilitySizes(out Dictionary<string, (int w, int h)> sizes, out string missing))
            {
                sb.AppendLine("缺失：" + missing);
                return sb.ToString();
            }
            TestSceneLayout layout = TestScenePlanner.Plan(0, 0, k => sizes[k]);
            sb.AppendLine("规划：设施 " + layout.Facilities.Count + " 座 / 输电线 " + layout.ConduitCount + " 格 / 占地 " + layout.width + "×" + layout.height + "（含边距 " + (layout.width + SceneMargin * 2) + "×" + (layout.height + SceneMargin * 2) + "）");
            foreach (TestSceneLayoutItem item in layout.Facilities)
                sb.AppendLine("  · " + item.label + "（" + item.defName + "）@" + item.left + "," + item.top + " 尺寸 " + item.width + "×" + item.height + " " + (item.key == "pad1" || item.key == "pad2" ? "[轨道工位]" : ""));
            bool hasArea = TryFindArea(map, layout.width, layout.height, out int ox, out int oz, out string areaReason);
            sb.AppendLine("放置位置：" + (hasArea ? "可放下（左上角 " + ox + "," + oz + "）" : "冲突：" + areaReason));
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            int alive = 0;
            if (d != null) foreach (NFexpTestSceneRecord r in d.sceneRecords) if (ThingOf(map, r) != null) alive++;
            sb.AppendLine("本场已创建物清单：" + (d == null ? "（无导演组件）" : d.sceneRecords.Count + " 条记录 / " + alive + " 件在场") + "；建场次数 " + (d?.sceneBuildCount ?? 0));
            sb.AppendLine("测试标记 testMarker=" + (AerospaceProgram.Instance?.testMarker == true ? "true" : "false"));
            sb.AppendLine("停靠点：" + DescribeStops());
            return sb.ToString();
        }

        public static string DescribeStops()
            => "默认停在下单前；可选 热试车前 / 探空前 / 半罐 / 倒计时前 / 圆化前（后两者用真实起飞并在到达阶段时暂停）。";

        // ── 建场 ────────────────────────────────────────────────────

        private static void MarkTest(string source)
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program != null) program.testMarker = true;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (d.sceneRunId <= 0) d.sceneRunId = FlightTrace.BeginRun("test-scene");
        }

        private static void AddRecord(NFexpDebugDirector d, string kind, string defName, Thing thing, string note = "")
        {
            if (d == null || thing == null) return;
            d.sceneRecords.RemoveAll(r => r != null && r.thingId == thing.thingIDNumber);
            d.sceneRecords.Add(new NFexpTestSceneRecord
            {
                kind = kind, defName = defName, thingId = thing.thingIDNumber,
                mapId = thing.Map?.uniqueID ?? -1, x = thing.Position.x, z = thing.Position.z, note = note ?? ""
            });
        }

        private static Thing SpawnBuilding(Map map, ThingDef def, IntVec3 center, Rot4 rot)
        {
            Thing thing = ThingMaker.MakeThing(def);
            if (def.CanHaveFaction) thing.SetFaction(Faction.OfPlayer);
            return GenSpawn.Spawn(thing, center, map, rot);
        }

        private static void RefreshPower(Map map, List<Thing> consumers)
        {
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    map.powerNetManager.UpdatePowerNetsAndConnections_First();
                    map.powerNetManager.PowerNetsTick();
                }
                foreach (Thing t in consumers)
                {
                    CompPower? power = t?.TryGetComp<CompPower>();
                    if (power != null && power.PowerNet == null)
                    {
                        PowerConnectionMaker.TryConnectToAnyPowerNet(power);
                    }
                }
                map.powerNetManager.UpdatePowerNetsAndConnections_First();
                map.powerNetManager.PowerNetsTick();
            }
            catch (Exception e)
            {
                Log.Warning("[NFexp·测试场] 供电刷新异常（将等待游戏 tick 自动处理）：" + e.Message);
            }
        }

        /// <summary>确保现有殖民者研究工作启用、研究技能可用；没有自由殖民者时生成一名（仅测试）。返回报告文本。</summary>
        public static string EnsureTestStaff(Map map, bool trainSkills, out int eligibleBefore, out int eligibleAfter)
        {
            var sb = new StringBuilder();
            eligibleBefore = 0;
            eligibleAfter = 0;
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned.ToList();
            if (colonists.Count == 0)
            {
                IntVec3 spawnCell = map.Center;
                if (!TryFindSpawnCell(map, map.Center, 30, c => c.Standable(map), out spawnCell))
                    throw new InvalidOperationException("地图上没有可生成测试殖民者的空地。");
                Pawn pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                GenSpawn.Spawn(pawn, spawnCell, map, Rot4.North);
                AddRecord(NFexpDebugDirector.Require(), "pawn", pawn.def.defName, pawn, "测试场生成的测试人员（清理时保留）");
                colonists.Add(pawn);
                sb.AppendLine("本图没有自由殖民者：已生成 1 名测试殖民者 #" + pawn.thingIDNumber + "（仅测试；清理时保留）。");
            }
            foreach (Pawn pawn in colonists)
            {
                if (pawn == null || pawn.Dead || pawn.Downed) continue;
                bool before = IsTestOperatorCandidate(pawn);
                if (before) eligibleBefore++;
                if (pawn.workSettings == null) { sb.AppendLine("殖民者 #" + pawn.thingIDNumber + " 没有工作设置，跳过。"); continue; }
                pawn.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
                bool disabled = pawn.WorkTypeIsDisabled(WorkTypeDefOf.Research);
                if (!disabled && !pawn.workSettings.WorkIsActive(WorkTypeDefOf.Research))
                {
                    pawn.workSettings.SetPriority(WorkTypeDefOf.Research, 1);
                    sb.AppendLine("已为殖民者 #" + pawn.thingIDNumber + " 启用研究工作（优先级 1）。");
                }
                if (disabled) sb.AppendLine("殖民者 #" + pawn.thingIDNumber + " 无法从事研究工作（WorkTypeIsDisabled），不能作为测试操作员。");
                if (trainSkills && pawn.skills != null && !disabled)
                {
                    SkillRecord? skill = pawn.skills.GetSkill(SkillDefOf.Intellectual);
                    if (skill != null && skill.Level < 8)
                    {
                        pawn.skills.Learn(SkillDefOf.Intellectual, 6000f, true);
                        sb.AppendLine("已提升殖民者 #" + pawn.thingIDNumber + " 的研究技能（测试用）。");
                    }
                }
                if (IsTestOperatorCandidate(pawn)) eligibleAfter++;
            }
            sb.AppendLine("可值守/可试车候选：" + eligibleBefore + " → " + eligibleAfter + " 名（自由、未失能、可操作、研究工作启用）。");
            return sb.ToString();
        }

        public static bool IsTestOperatorCandidate(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Downed || !pawn.IsFreeColonist) return false;
            if (pawn.workSettings == null) return false;
            if (!pawn.workSettings.WorkIsActive(WorkTypeDefOf.Research)) return false;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return false;
            return true;
        }

        /// <summary>建场主入口：新场或补缺；返回可读结果。抛出仅用于不可恢复配置错误，菜单层会捕获。</summary>
        public static string Build(TestSceneStop stop, out string detail)
        {
            if (!RequireDevAndMap(out Map map, out string devReason)) { detail = devReason; return "无法建场：" + devReason; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (!TryGetFacilitySizes(out Dictionary<string, (int w, int h)> sizes, out string missing))
            {
                detail = missing;
                return "无法建场：" + missing;
            }
            // 已有完整测试场：不重复放置，只应用停靠点。
            if (d.sceneRecords.Count > 0 && d.sceneAnchorX >= 0)
            {
                int aliveFacilities = CountAliveSceneFacilities(map);
                if (aliveFacilities >= TestScenePlanner.RequiredFacilityCount)
                {
                    MarkTest("build-scene-existing");
                    string stopMsg = ApplyStop(stop, out string stopDetail);
                    detail = "测试场已存在（" + aliveFacilities + " 座设施），未重复放置。" + stopDetail;
                    FlightTrace.Record(new FlightTraceEntry { source = "test-scene", occurrence = "build-existing", facility = "test-scene", after = stop.ToString(), note = detail });
                    return "测试场已存在，未重复放置。" + (stop == TestSceneStop.BeforeOrder ? "" : " " + stopMsg);
                }
            }
            MarkTest("build-scene");
            bool anySpawned = false;
            var sb = new StringBuilder();
            if (d.sceneAnchorX < 0 || d.sceneRecords.Count == 0)
            {
                TestSceneLayout probe = TestScenePlanner.Plan(0, 0, k => sizes[k]);
                if (!TryFindArea(map, probe.width, probe.height, out int ox, out int oz, out string areaReason))
                {
                    detail = areaReason;
                    return "无法建场：" + areaReason;
                }
                d.sceneAnchorX = ox;
                d.sceneAnchorZ = oz;
            }
            TestSceneLayout layout = TestScenePlanner.Plan(d.sceneAnchorX, d.sceneAnchorZ, k => sizes[k]);
            // 如果锚点是旧场的，且设施已清理但记录残留，检查区域是否为空。
            var consumers = new List<Thing>();
            foreach (TestSceneLayoutItem item in layout.Facilities)
            {
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(item.defName);
                if (def == null) { detail = "缺少 ThingDef：" + item.defName; return "无法建场：缺少 ThingDef " + item.defName; }
                var center = new IntVec3(item.CenterX, 0, item.CenterZ);
                // 已有该设施（按清单记录定位）则跳过。
                if (FindAliveByKey(map, item.key) != null) continue;
                if (map.thingGrid.ThingsListAt(center).Count > 0)
                {
                    sb.AppendLine("放置冲突：跳过 " + item.label + " @" + center + "（该格已有物体）。");
                    continue;
                }
                Thing thing = SpawnBuilding(map, def, center, Rot4.North);
                if (thing == null) { sb.AppendLine("放置失败：" + item.label); continue; }
                AddRecord(d, "facility", item.defName, thing, item.key);
                anySpawned = true;
                if (item.key == "pad1" || item.key == "pad2" || item.key == "launchConsole" || item.key == "console") consumers.Add(thing);
            }
            // 输电线
            foreach (TestSceneLayoutItem c in layout.all.Where(i => i.isConduit))
            {
                var cell = new IntVec3(c.left, 0, c.top);
                if (!IsCellFree(map, cell)) { sb.AppendLine("输电线位置被占用，跳过 " + cell + "。"); continue; }
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(TestSceneDefs.Conduit);
                if (def == null) { sb.AppendLine("缺少输电线 Def。"); break; }
                Thing wire = SpawnBuilding(map, def, cell, Rot4.North);
                if (wire != null) { AddRecord(d, "conduit", def.defName, wire, "power"); anySpawned = true; }
            }
            // 发电机燃料
            foreach (string key in TestScenePlanner.GeneratorKeys)
                FindAliveByKey(map, key)?.TryGetComp<CompRefuelable>()?.Refuel(99999f);
            RefreshPower(map, consumers);
            // 预设 / 关联
            LoadPresets(map, out string presetReport);
            sb.Append(presetReport);
            // 资源与载荷
            EnsureResources(map, d, out string resReport);
            sb.Append(resReport);
            // 测试人员
            string staffReport = EnsureTestStaff(map, true, out _, out _);
            sb.Append(staffReport);
            // 仓储默认满罐（可在 40/00 再置 0/500/1000 单位）
            CompPropellantStore? store = SceneStore(map);
            if (store != null)
            {
                store.intakeEnabled = true;
                store.DebugSetStoredKg(store.CapacityKg);
                sb.AppendLine("推进剂储罐初始：" + store.StoredKg.ToString("0.#") + " kg（" + store.Units.ToString("0.##") + " 单位；满罐 " + store.CapacityKg.ToString("0.#") + " kg）。");
            }
            // 操作位可达性
            sb.AppendLine(CheckReachability(map));
            d.sceneBuildCount++;
            // 停靠点
            string stopReport = ApplyStop(stop, out string stopDetail2);
            sb.AppendLine(stopReport);
            detail = sb.ToString().Trim();
            FlightTrace.Record(new FlightTraceEntry
            {
                source = "test-scene", occurrence = "build", facility = "test-scene", mapId = map.uniqueID,
                after = stop.ToString() + " ; anchor=" + d.sceneAnchorX + "," + d.sceneAnchorZ + " ; built=" + d.sceneBuildCount + " ; spawned=" + anySpawned,
                note = "测试标记 testMarker=true；停靠点=" + stop + "；" + (string.IsNullOrEmpty(stopDetail2) ? "" : stopDetail2)
            });
            return "测试场已" + (anySpawned ? "建立" : "就绪") + "（" + layout.Facilities.Count + " 座设施 / " + layout.ConduitCount + " 格输电线）。" + (string.IsNullOrEmpty(stopDetail2) ? "" : " " + stopDetail2);
        }

        private static int CountAliveSceneFacilities(Map map)
        {
            int n = 0;
            foreach (NFexpTestSceneRecord r in Records)
            {
                if (r == null || r.kind != "facility") continue;
                Thing? t = ThingOf(map, r);
                if (t != null && !t.Destroyed) n++;
            }
            return n;
        }

        private static Thing? FindAliveByKey(Map map, string key)
        {
            foreach (NFexpTestSceneRecord r in Records)
            {
                if (r == null || r.kind != "facility" || r.note != key) continue;
                Thing? t = ThingOf(map, r);
                if (t != null && !t.Destroyed) return t;
            }
            return null;
        }

        private static void LoadPresets(Map map, out string report)
        {
            var sb = new StringBuilder();
            CompAssemblyCenter? center = SceneCenter(map);
            if (center?.Assembler != null)
            {
                if (center.Assembler.CanEditDesign)
                {
                    FirstFlightPreset.ApplyInto(center.Assembler.Design, FirstFlightPreset.BuildFirstFlight());
                    sb.AppendLine("装配中心已载入首飞预设：" + FirstFlightPreset.DescribeDesign(center.Assembler.Design, out _));
                }
                else sb.AppendLine("装配中心当前状态不能改设计（" + center.Assembler.StateText + "）。");
            }
            else sb.AppendLine("装配中心缺失或缺少 PFL 组装器组件。");
            List<CompLaunchPad> pads = ScenePads(map, true);
            if (pads.Count > 0 && pads[0].Assembler != null && pads[0].Assembler.CanEditDesign)
            {
                FirstFlightPreset.ApplyInto(pads[0].Assembler.Design, FirstFlightPreset.BuildFirstFlight());
                sb.AppendLine("工位 #1 已放入首飞设计（未下单）。");
            }
            CompLaunchConsole? console = SceneLaunchConsole(map);
            if (console != null && pads.Count > 0)
            {
                console.SetLinkedPad(pads[0].parent.thingIDNumber);
                sb.AppendLine("发射控制台已关联工位 #1（#" + pads[0].parent.thingIDNumber + "）。");
            }
            else if (console == null) sb.AppendLine("发射控制台缺失。");
            report = sb.ToString();
        }

        private static void EnsureResources(Map map, NFexpDebugDirector d, out string report)
        {
            var sb = new StringBuilder();
            Thing? gen = FindAliveByKey(map, "generator");
            CompPropellantStore? store = SceneStore(map);
            // 已有资源就不重复补（只补缺项）
            int steelHave = CountSceneResource(map, "resource", ThingDefOf.Steel.defName);
            int compHave = CountSceneResource(map, "resource", ThingDefOf.ComponentIndustrial.defName);
            int fuelHave = CountSceneResource(map, "resource", ThingDefOf.Chemfuel.defName);
            int payloadHave = CountSceneResource(map, "payload", TestSceneDefs.SciencePayload);
            int maxFuel = 400;
            if (steelHave < 2000) SpawnResource(map, d, ThingDefOf.Steel, 2000 - steelHave, new IntVec3(d.sceneAnchorX - 2, 0, d.sceneAnchorZ + 1), null, "resource");
            if (compHave < 200) SpawnResource(map, d, ThingDefOf.ComponentIndustrial, 200 - compHave, new IntVec3(d.sceneAnchorX - 2, 0, d.sceneAnchorZ + 4), null, "resource");
            if (fuelHave < maxFuel)
            {
                // 化合燃料放在储罐覆盖半径外，避免自动收货把“置供料”读数搅乱；原料变动由菜单 40 单独演示。
                SpawnResource(map, d, ThingDefOf.Chemfuel, maxFuel - fuelHave, new IntVec3(d.sceneAnchorX - 4, 0, d.sceneAnchorZ + 8),
                    c => store == null || !store.InRange(c), "resource");
            }
            if (payloadHave < 1)
            {
                ThingDef? payloadDef = DefDatabase<ThingDef>.GetNamedSilentFail(TestSceneDefs.SciencePayload);
                if (payloadDef == null) sb.AppendLine("缺少科学载荷 Def：" + TestSceneDefs.SciencePayload);
                else if (SpawnResource(map, d, payloadDef, 1, new IntVec3(d.sceneAnchorX + 4, 0, d.sceneAnchorZ + 6), null, "payload")) sb.AppendLine("已放置 1 件科学实验载荷实物（未装载）。");
            }
            report = sb.ToString();
        }

        private static int CountSceneResource(Map map, string kind, string defName)
        {
            int n = 0;
            foreach (NFexpTestSceneRecord r in Records)
            {
                if (r == null || r.kind != kind || r.defName != defName) continue;
                Thing? t = ThingOf(map, r);
                if (t != null && !t.Destroyed) n += t.stackCount;
            }
            return n;
        }

        private static bool SpawnResource(Map map, NFexpDebugDirector d, ThingDef def, int count, IntVec3 near, Func<IntVec3, bool>? filter, string kind)
        {
            if (count <= 0) return false;
            if (!TryFindSpawnCell(map, near, 12, filter, out IntVec3 cell))
            {
                Log.Warning("[NFexp·测试场] 找不到放置 " + def.defName + " 的空地（near=" + near + "）。");
                return false;
            }
            Thing thing = ThingMaker.MakeThing(def);
            thing.stackCount = Math.Min(count, def.stackLimit);
            if (def.CanHaveFaction) thing.SetFaction(Faction.OfPlayer);
            if (!GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near))
            {
                Log.Warning("[NFexp·测试场] 放置 " + def.defName + " 失败（cell=" + cell + "）。");
                return false;
            }
            thing.SetForbidden(false);
            AddRecord(d, kind, def.defName, thing, "");
            return true;
        }

        private static string CheckReachability(Map map)
        {
            var sb = new StringBuilder();
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
            {
                if (!IsTestOperatorCandidate(pawn)) continue;
                sb.Append("操作位可达性（殖民者 #" + pawn.thingIDNumber + "）：");
                CompEngineTestConsole? testConsole = SceneThings(map, TestSceneDefs.EngineTestConsole).FirstOrDefault()?.TryGetComp<CompEngineTestConsole>();
                if (testConsole?.parent != null) sb.Append(" 试车台=" + (pawn.CanReach(testConsole.parent.InteractionCell, PathEndMode.OnCell, Danger.Deadly) ? "可达" : "不可达"));
                CompLaunchConsole? lc = SceneLaunchConsole(map);
                if (lc?.parent != null) sb.Append(" 发射控制台=" + (pawn.CanReach(lc.parent.InteractionCell, PathEndMode.OnCell, Danger.Deadly) ? "可达" : "不可达"));
                List<CompLaunchPad> pads = ScenePads(map, true);
                if (pads.Count > 0 && pads[0].Assembler?.ConstructionSite != null)
                    sb.Append(" 施工点=" + (pawn.CanReach(pads[0].Assembler!.ConstructionSite!.Position, PathEndMode.Touch, Danger.Deadly) ? "可达" : "不可达"));
                sb.AppendLine();
                break;
            }
            return sb.ToString();
        }

        // ── 停靠点 ──────────────────────────────────────────────────

        /// <summary>对已建/新建测试场应用停靠点；返回可读结果，detail 为补充。</summary>
        public static string ApplyStop(TestSceneStop stop, out string detail)
        {
            detail = "";
            if (!RequireDevAndMap(out Map map, out string devReason)) { detail = devReason; return "无法应用停靠点：" + devReason; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            try
            {
                switch (stop)
                {
                    case TestSceneStop.BeforeOrder:
                    {
                        LoadPresets(map, out string r);
                        detail = r.Trim();
                        return "停在下单前：已载入预设、关联控制台，未下单。";
                    }
                    case TestSceneStop.BeforeHotFire:
                    {
                        CompEngineStand? stand = SceneStand(map);
                        if (stand == null) { detail = "本场没有发动机试车台。"; return "无法停在热试车前：" + detail; }
                        if (stand.Phase != EngineStandPhase.Idle) { detail = "试车台已有项目/运行中。"; return "无法停在热试车前：" + detail; }
                        if (!stand.SelectProject(EngineTestProjectKind.Chemical, out EngineStandBlocker blocker))
                        {
                            detail = EngineStandText.BlockerText(blocker);
                            return "无法选择化学试车项目：" + detail;
                        }
                        EngineTestRecipe recipe = EngineStandRules.Recipe(EngineTestProjectKind.Chemical);
                        EngineStandCost cost = EngineStandRules.Cost(EngineTestProjectKind.Chemical, stand.Multiplier);
                        int f = stand.AddToStock(EngineTestMaterialKind.Chemfuel, cost.fuelUnits, out string r1);
                        int s = stand.AddToStock(EngineTestMaterialKind.Steel, cost.steel, out string r2);
                        int c = stand.AddToStock(EngineTestMaterialKind.Components, cost.components, out string r3);
                        bool open = AerospaceProgram.Instance?.IsActivityOpen(AerospaceProgram.RuleFor(recipe.activityDefName)?.defName ?? recipe.activityDefName) == true;
                        detail = "化学试车已选项目、材料 " + f + "/" + s + "/" + c + "（燃料/钢/零部件）；研究 R1 开放=" + (open ? "是" : "否");
                        if (Find.TickManager != null) Find.TickManager.Pause();
                        string extra = open ? "已暂停；解除暂停后研究员开始试车（可先在菜单 20 预览/切倍率/指定结果）。" : "研究 R1 未完成，试车会被阻塞（先完成研究或仅查看预览）。";
                        return "已停在热试车前：" + detail + "。" + extra;
                    }
                    case TestSceneStop.BeforeSounding:
                    {
                        Thing? padThing = SceneThings(map, TestSceneDefs.SimpleLaunchPad).FirstOrDefault();
                        CompLaunchPad? pad = padThing?.TryGetComp<CompLaunchPad>();
                        if (pad == null) { detail = "本场没有简易火箭组装发射台。"; return "无法停在探空前：" + detail; }
                        if (pad.Assembler == null) { detail = "简易台缺少组装器组件。"; return "无法停在探空前：" + detail; }
                        if (pad.Assembler.CanEditDesign) FirstFlightPreset.ApplyInto(pad.Assembler.Design, FirstFlightPreset.BuildSounding());
                        GroundOrderRecord? existing = pad.CurrentOrder;
                        if (existing != null) { detail = "已有订单 #" + existing.orderId + "（" + existing.phase + "）：" + existing.lastReason; }
                        else
                        {
                            AerospaceProgram? program = AerospaceProgram.Instance;
                            bool r2 = program != null && program.IsResearchOpen(AerospaceConstants.ResearchSuborbitalSounding);
                            if (!r2)
                            {
                                detail = "探空设计已载入，但研究 R2（" + AerospaceConstants.ResearchSuborbitalSounding + "）未完成，尚未下单。";
                            }
                            else
                            {
                                GroundOrderRecord? order = AerospaceGroundService.Require().PlaceOrder(map, pad, -1, pad.Assembler.Design,
                                    FirstFlightPreset.SoundingDesignId, FirstFlightPreset.SoundingDesignName, FirstFlightPreset.MissionSounding, out string oReason);
                                detail = order != null ? "探空订单 #" + order.orderId + " 已开工：" + oReason : "探空下单失败：" + oReason;
                            }
                        }
                        if (Find.TickManager != null) Find.TickManager.Pause();
                        return "已停在探空前：" + detail + "（探空由 NFexp 探空适配器按 PFL 物理真实出大气层→弹道返回→安全落地回收并结算 A2；见菜单 70 证据与飞行视图）";
                    }
                    case TestSceneStop.HalfTank:
                    {
                        var sb = new StringBuilder();
                        foreach (NFexpTestSceneRecord rec in Records.ToList())
                        {
                            if (rec == null || rec.defName != TestSceneDefs.PropellantStore) continue;
                            Thing? t = ThingOf(map, rec);
                            CompPropellantStore? store = t?.TryGetComp<CompPropellantStore>();
                            if (store == null) continue;
                            float before = store.StoredKg;
                            float target = store.CapacityKg * 0.5f;
                            store.DebugSetStoredKg(target);
                            sb.Append("储罐 #" + store.parent.thingIDNumber + "：" + before.ToString("0.#") + " → " + store.StoredKg.ToString("0.#") + " kg（半罐=" + (store.CapacityKg * 0.5f).ToString("0.#") + " kg）。");
                        }
                        CompLaunchPad? pad = ScenePad(map, 0);
                        GroundOrderRecord? order = pad?.CurrentOrder;
                        if (order != null && order.phase == GroundOrderPhase.Built && order.craftId >= 0)
                        {
                            AerospaceGroundService service = AerospaceGroundService.Require();
                            float fuel = FuelingBridge.FuelKgOf(order);
                            sb.Append(" 箭内燃料 " + fuel.ToString("0.#") + " kg → ");
                            if (fuel < 50000f) service.PumpNow(order.orderId, 50000f - fuel);
                            else if (fuel > 50000f) service.DrainNow(order.orderId, fuel - 50000f);
                            sb.Append(FuelingBridge.FuelKgOf(order).ToString("0.#") + " kg。");
                        }
                        else sb.Append(" 工位尚无完工订单，仅把储罐置为半罐。");
                        detail = sb.ToString();
                        return "已置半罐（500 单位 = 50,000 kg）：" + detail;
                    }
                    case TestSceneStop.BeforeCountdown:
                    {
                        CompLaunchPad? pad = ScenePad(map, 0);
                        if (pad == null) { detail = "本场没有运载火箭发射工位。"; return "无法推进到倒计时前：" + detail; }
                        GroundOrderRecord? order = pad.CurrentOrder;
                        if (order == null)
                        {
                            AerospaceProgram? program = AerospaceProgram.Instance;
                            if (program == null || !program.IsResearchOpen(AerospaceConstants.ResearchOrbitalLaunch))
                            {
                                detail = "研究 R3（" + AerospaceConstants.ResearchOrbitalLaunch + "）未完成，无法下轨道订单。";
                                return "无法推进到倒计时前：" + detail;
                            }
                            CompRocketAssembler? assembler = pad.Assembler;
                            if (assembler == null || !assembler.CanEditDesign) { detail = "工位当前不能开工（" + (assembler?.StateText ?? "缺组装器") + "）。"; return "无法推进到倒计时前：" + detail; }
                            if (assembler.Design.parts.Count == 0) FirstFlightPreset.ApplyInto(assembler.Design, FirstFlightPreset.BuildFirstFlight());
                            GroundOrderRecord? placed = AerospaceGroundService.Require().PlaceOrder(map, pad, -1, assembler.Design,
                                FirstFlightPreset.DesignId, FirstFlightPreset.DesignName, FirstFlightPreset.MissionOrbital, out string pReason);
                            if (placed == null) { detail = "下单失败：" + pReason; return "无法推进到倒计时前：" + detail; }
                            order = placed;
                        }
                        if (order.phase == GroundOrderPhase.Building || order.phase == GroundOrderPhase.Ordered)
                        {
                            d.pendingKind = NFexpPendingKind.BeforeCountdown;
                            d.pendingOrderId = order.orderId;
                            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
                            d.pendingAttempts = 0;
                            detail = "订单 #" + order.orderId + " 正在施工；完工后自动装载/加注并在检查通过时暂停（停到倒计时前）。";
                            return "已安排：施工完成后停在倒计时前。";
                        }
                        bool ready = PrepareForCountdown(order, out string prepReport);
                        detail = prepReport;
                        if (!ready) return "未能停在倒计时前：" + detail;
                        if (Find.TickManager != null) Find.TickManager.Pause();
                        return "已停在倒计时前：检查全部通过，游戏已暂停（可点击「准备并发射」）。";
                    }
                    case TestSceneStop.BeforeCircularization:
                    {
                        CompLaunchPad? pad = ScenePad(map, 0);
                        if (pad == null) { detail = "本场没有运载火箭发射工位。"; return "无法推进到圆化前：" + detail; }
                        GroundOrderRecord? order = pad.CurrentOrder;
                        if (order == null) { detail = "工位没有订单；先执行「推进到倒计时前」或在 30 下单并让殖民者施工。"; return "无法推进到圆化前：" + detail; }
                        if (order.phase == GroundOrderPhase.Building || order.phase == GroundOrderPhase.Ordered)
                        {
                            d.pendingKind = NFexpPendingKind.BeforeCircularization;
                            d.pendingOrderId = order.orderId;
                            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
                            d.pendingAttempts = 0;
                            detail = "订单 #" + order.orderId + " 施工中；完工后自动准备、真实起飞并在圆化前暂停。";
                            return "已安排：施工完成后真实起飞并在圆化前暂停。";
                        }
                        if (order.phase == GroundOrderPhase.Built)
                        {
                            if (!PrepareForCountdown(order, out string prepReport)) { detail = prepReport; return "无法推进到圆化前：" + detail; }
                            d.pendingKind = NFexpPendingKind.BeforeCircularization;
                            d.pendingOrderId = order.orderId;
                            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
                            d.pendingAttempts = 0;
                            if (!LaunchCoordinator.TryBeginCountdown(order.orderId, out string beginReason)) { detail = beginReason; return "无法开始倒计时：" + detail; }
                            if (Find.TickManager != null && Find.TickManager.CurTimeSpeed == TimeSpeed.Paused) Find.TickManager.TogglePaused();
                            detail = "倒计时已开始：" + beginReason;
                            return "正在真实起飞：操作员到岗后交接，到达目标高度约 90% 且尚未圆化时自动暂停。";
                        }
                        if (order.phase == GroundOrderPhase.Countdown)
                        {
                            d.pendingKind = NFexpPendingKind.BeforeCircularization;
                            d.pendingOrderId = order.orderId;
                            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
                            d.pendingAttempts = 0;
                            detail = "倒计时中；操作员到岗后交接并跟踪到圆化前。";
                            return "正在跟踪倒计时/飞行：到达圆化前自动暂停。";
                        }
                        detail = "订单状态 " + order.phase + "，无法推进到圆化前。";
                        return "无法推进到圆化前：" + detail;
                    }
                }
                detail = "未知停靠点。";
                return "未知停靠点。";
            }
            catch (Exception e)
            {
                detail = e.Message;
                Log.Warning("[NFexp·测试场] 应用停靠点异常：" + e);
                return "应用停靠点异常：" + e.Message;
            }
        }

        /// <summary>为倒计时准备订单：装载科学载荷（从附近），从范围储罐加注，补控制台关联，确保测试人员，最后跑 Validate。只做真实 API 调用。</summary>
        public static bool PrepareForCountdown(GroundOrderRecord order, out string report)
        {
            var sb = new StringBuilder();
            Map? map = order?.mapId >= 0 ? CraftRegistry.FindMap(order.mapId) : null;
            CompLaunchPad? pad = null;
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (map == null || service == null || order == null) { report = "地图/订单/地面服务缺失。"; return false; }
            pad = service.PadOf(order);
            if (pad?.parent == null) { report = "发射工位不存在。"; return false; }
            // 控制台关联
            if (!pad.IsSimple)
            {
                CompLaunchConsole? console = LaunchCoordinator.FindConsoleForPad(pad);
                if (console == null)
                {
                    CompLaunchConsole? sceneConsole = SceneLaunchConsole(map);
                    if (sceneConsole?.parent != null && (sceneConsole.parent.Position - pad.parent.Position).LengthHorizontal <= sceneConsole.Props.linkRadius + 0.001f)
                    {
                        sceneConsole.SetLinkedPad(pad.parent.thingIDNumber);
                        console = sceneConsole;
                        sb.Append("已把发射控制台关联到工位 #" + pad.parent.thingIDNumber + "。 ");
                    }
                }
                if (console == null) sb.Append("未找到可关联的发射控制台。 ");
            }
            // 载荷
            CompPayloadManifest? manifest = pad.Manifest;
            if (manifest != null && manifest.Count == 0)
            {
                if (manifest.TryLoadFromNearby(map, pad.parent.Position, 45f, TestSceneDefs.SciencePayload, out string loadReason))
                    sb.Append("已从附近装入科学实验载荷。 ");
                else sb.Append("载荷未装载（" + loadReason + "）。 ");
            }
            else if (manifest == null) sb.Append("工位缺少载荷清单组件。 ");
            // 加注（真实 API：PumpNow → FuelingBridge → CraftFuelingService）
            float before = FuelingBridge.FuelKgOf(order);
            order.StopFuel();
            order.StopCargo();
            float added = service.PumpNow(order.orderId, 1_000_000f);
            if (added > 0.001f) sb.Append("加注 " + added.ToString("0.#") + " kg（" + before.ToString("0.#") + " → " + FuelingBridge.FuelKgOf(order).ToString("0.#") + " kg）。 ");
            // 测试人员
            string staff = EnsureTestStaff(map, false, out _, out _);
            if (staff.Contains("启用研究工作")) sb.Append("已启用测试人员研究工作。 ");
            LaunchCheckResult check = LaunchCoordinator.Validate(service, order, forCountdown: true, requireOperatorOnStation: false);
            sb.Append(check.ok ? "倒计时前检查：全部通过。" : "倒计时前检查未通过：" + check.Summary);
            report = sb.ToString().Trim();
            return check.ok;
        }

        // ── 只补缺项 ────────────────────────────────────────────────

        public static string FillMissing(out string detail)
        {
            if (!RequireDevAndMap(out Map map, out string devReason)) { detail = devReason; return "无法补缺：" + devReason; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (!TryGetFacilitySizes(out Dictionary<string, (int w, int h)> sizes, out string missing))
            {
                detail = missing;
                return "无法补缺：" + detail;
            }
            if (d.sceneAnchorX < 0)
            {
                detail = "尚未建立测试场锚点；请先建立首飞测试场。";
                return "无法补缺：" + detail;
            }
            MarkTest("fill-missing");
            var sb = new StringBuilder();
            TestSceneLayout layout = TestScenePlanner.Plan(d.sceneAnchorX, d.sceneAnchorZ, k => sizes[k]);
            var consumers = new List<Thing>();
            int addedFacilities = 0;
            foreach (TestSceneLayoutItem item in layout.Facilities)
            {
                if (FindAliveByKey(map, item.key) != null) continue;
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(item.defName);
                if (def == null) { sb.AppendLine("缺 Def：" + item.defName + "（无法补 " + item.label + "）。"); continue; }
                var centerCell = new IntVec3(item.CenterX, 0, item.CenterZ);
                if (map.thingGrid.ThingsListAt(centerCell).Count > 0) { sb.AppendLine("位置被占用：" + item.label + " @" + centerCell + "（未补）。"); continue; }
                Thing thing = SpawnBuilding(map, def, centerCell, Rot4.North);
                if (thing == null) { sb.AppendLine("补放失败：" + item.label); continue; }
                AddRecord(d, "facility", item.defName, thing, item.key);
                addedFacilities++;
                if (item.key == "pad1" || item.key == "pad2" || item.key == "launchConsole" || item.key == "console") consumers.Add(thing);
            }
            int addedWires = 0;
            ThingDef? wireDef = DefDatabase<ThingDef>.GetNamedSilentFail(TestSceneDefs.Conduit);
            if (wireDef != null)
            {
                foreach (TestSceneLayoutItem c in layout.all.Where(i => i.isConduit))
                {
                    var cell = new IntVec3(c.left, 0, c.top);
                    if (!IsCellClean(map, cell)) continue;
                    Thing wire = SpawnBuilding(map, wireDef, cell, Rot4.North);
                    if (wire != null) { AddRecord(d, "conduit", wireDef.defName, wire, "power"); addedWires++; }
                }
            }
            foreach (string key in TestScenePlanner.GeneratorKeys)
                FindAliveByKey(map, key)?.TryGetComp<CompRefuelable>()?.Refuel(99999f);
            RefreshPower(map, consumers);
            // 设施补齐后重新载入预设/关联（仅空设计时）
            CompAssemblyCenter? center = SceneCenter(map);
            if (center?.Assembler != null && center.Assembler.CanEditDesign && (center.Assembler.Design?.parts == null || center.Assembler.Design.parts.Count == 0))
                FirstFlightPreset.ApplyInto(center.Assembler.Design, FirstFlightPreset.BuildFirstFlight());
            List<CompLaunchPad> pads = ScenePads(map, true);
            CompLaunchConsole? lc = SceneLaunchConsole(map);
            if (lc != null && pads.Count > 0 && lc.LinkedPad == null) lc.SetLinkedPad(pads[0].parent.thingIDNumber);
            EnsureResources(map, d, out string resReport);
            if (resReport.Length > 0) sb.Append(resReport);
            string staff = EnsureTestStaff(map, true, out _, out _);
            if (addedFacilities > 0 || addedWires > 0) sb.AppendLine("补放设施 " + addedFacilities + " 座 / 输电线 " + addedWires + " 格；预设与供电已刷新。");
            if (addedFacilities == 0 && addedWires == 0 && resReport.Length == 0 && !staff.Contains("启用研究工作")) sb.AppendLine("未发现缺项。");
            detail = sb.ToString().Trim();
            FlightTrace.Record(new FlightTraceEntry { source = "test-scene", occurrence = "fill-missing", facility = "test-scene", mapId = map.uniqueID, after = "facilities+" + addedFacilities + ", wires+" + addedWires, note = detail });
            return "只补缺项完成：" + detail;
        }

        private static bool IsCellClean(Map map, IntVec3 c)
            => c.InBounds(map) && map.thingGrid.ThingsListAt(c).Count == 0;

        // ── 清单/清理 ───────────────────────────────────────────────

        public static string ListCreatedText()
        {
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d == null) return "没有调试导演组件（尚未进入游戏？）。";
            var sb = new StringBuilder();
            sb.AppendLine("【本场创建物清单】场景=" + SceneName + " · 锚点=" + d.sceneAnchorX + "," + d.sceneAnchorZ + " · 建场次数=" + d.sceneBuildCount + " · runId=" + d.sceneRunId);
            sb.AppendLine("测试标记 testMarker=" + (AerospaceProgram.Instance?.testMarker == true ? "true（已持久化）" : "false"));
            if (d.sceneRecords.Count == 0) { sb.AppendLine("（清单为空）"); return sb.ToString(); }
            var groups = d.sceneRecords.GroupBy(r => r.kind + "|" + r.defName).OrderBy(g => g.Key);
            foreach (var g in groups)
            {
                var alive = g.Count(r => r != null && r.mapId >= 0 && CraftRegistry.FindMap(r.mapId) is Map m && MapCompCache.FindThingById(m, r.thingId) != null);
                sb.AppendLine("· [" + g.Key + "] " + g.Count() + " 条记录 / " + alive + " 件在场");
            }
            sb.AppendLine("设施明细：");
            foreach (NFexpTestSceneRecord r in d.sceneRecords.Where(r => r != null && r.kind == "facility"))
            {
                Map? m = r.mapId >= 0 ? CraftRegistry.FindMap(r.mapId) : null;
                Thing? t = m != null ? MapCompCache.FindThingById(m, r.thingId) : null;
                sb.AppendLine("  " + r.note + " | " + r.defName + " | #" + r.thingId + " @ " + r.x + "," + r.z + " | " + (t == null ? "已不存在" : "在场"));
            }
            sb.AppendLine("障碍物：" + d.obstacleThingIds.Count + " 个记录。");
            return sb.ToString();
        }

        private static Dictionary<int, string> BuildKeepReasons(Map map, out Dictionary<int, bool> present)
        {
            var keep = new Dictionary<int, string>();
            present = new Dictionary<int, bool>();
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            var records = d.sceneRecords.ToList();
            foreach (NFexpTestSceneRecord r in records)
            {
                if (r == null) continue;
                present[r.thingId] = ThingOf(map, r) != null;
            }
            bool anyActiveOrder = false;
            bool anyActiveLaunch = false;
            var activeOrderPads = new HashSet<int>();
            var activeOrderCenters = new HashSet<int>();
            if (service != null)
            {
                foreach (GroundOrderRecord o in service.Orders)
                {
                    if (o == null || o.IsTerminal) continue;
                    anyActiveOrder = true;
                    activeOrderPads.Add(o.padThingId);
                    activeOrderCenters.Add(o.centerThingId);
                    keep[o.padThingId] = "被进行中订单 #" + o.orderId + "（" + o.phase + "）引用";
                    if (o.centerThingId >= 0) keep[o.centerThingId] = "被进行中订单 #" + o.orderId + " 引用（中心）";
                }
                foreach (LaunchRecord l in service.Launches)
                {
                    if (l == null || l.settled) continue;
                    anyActiveLaunch = true;
                    GroundOrderRecord? o = service.GetOrder(l.orderId);
                    if (o != null)
                    {
                        keep[o.padThingId] = "被飞行中/未结算发射 L" + l.launchId + " 引用";
                        if (o.centerThingId >= 0) keep[o.centerThingId] = "被飞行中/未结算发射 L" + l.launchId + " 引用（中心）";
                    }
                }
            }
            bool needPower = anyActiveOrder || anyActiveLaunch;
            foreach (NFexpTestSceneRecord r in records)
            {
                if (r == null || !present[r.thingId]) continue;
                if (r.kind == "facility")
                {
                    Thing? t = ThingOf(map, r);
                    if (r.defName == TestSceneDefs.EngineTestStand && t?.TryGetComp<CompEngineStand>() is { } stand)
                    {
                        if (stand.HasProject || stand.HasStock || stand.IsBurning)
                            keep[r.thingId] = "试车台仍有项目/材料/燃烧中，保留";
                    }
                    if (r.defName == TestSceneDefs.LaunchConsole && needPower)
                        keep[r.thingId] = "为进行中订单/发射提供控制台，保留";
                    if ((r.defName == TestSceneDefs.OrbitalLaunchPad || r.defName == TestSceneDefs.SimpleLaunchPad) && anyActiveOrder)
                        keep[r.thingId] = keep.TryGetValue(r.thingId, out string? existing) ? existing : "为进行中订单供电/关联，保留";
                }
                else if (r.kind == "conduit" || (r.kind == "facility" && TestScenePlanner.GeneratorKeys.Contains(r.note)))
                {
                    if (needPower && r.kind == "conduit") keep[r.thingId] = "为保留的设施供电，保留";
                    if (r.kind == "facility" && TestScenePlanner.GeneratorKeys.Contains(r.note) && needPower) keep[r.thingId] = "为保留的设施供电，保留";
                }
                else if (r.kind == "obstacle")
                {
                    // 障碍始终可清（测试用墙）；若挡住的是保留设施的操作位，用户可清。
                }
            }
            if (anyActiveOrder || anyActiveLaunch)
            {
                foreach (NFexpTestSceneRecord r in records)
                    if (r != null && r.defName == TestSceneDefs.PropellantStore && present[r.thingId])
                        keep[r.thingId] = keep.TryGetValue(r.thingId, out string? e2) ? e2 : "工位有活动订单/发射，储罐保留（避免丢失推进剂）";
            }
            return keep;
        }

        public static string CleanupPreviewText()
        {
            if (!RequireDevAndMap(out Map map, out string devReason)) return "无法预览清理：" + devReason;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (d.sceneRecords.Count == 0) return "本场清单为空：没有可清理对象。";
            Dictionary<int, string> keep = BuildKeepReasons(map, out Dictionary<int, bool> present);
            List<TestSceneCleanupDecision> decisions = TestSceneCleanupPlanner.Decide(d.sceneRecords, keep, present);
            var sb = new StringBuilder();
            sb.AppendLine("【测试场清理预览】（只读）仅处理 TestScene 清单内对象；不动全图、其它订单、正式研究/收据。");
            var removable = decisions.Where(x => x.removable).ToList();
            var kept = decisions.Where(x => !x.removable && x.present).ToList();
            var gone = decisions.Where(x => !x.present).ToList();
            sb.AppendLine("可移除：" + removable.Count + " 条；保留：" + kept.Count + " 条；已不在场：" + gone.Count + " 条。");
            foreach (var g in removable.GroupBy(x => x.record.kind + "|" + x.record.defName))
                sb.AppendLine("  移除 · " + g.Key + " × " + g.Count());
            foreach (TestSceneCleanupDecision x in kept)
                sb.AppendLine("  保留 · " + x.record.kind + " " + x.record.defName + " #" + x.record.thingId + "：" + x.reason);
            foreach (TestSceneCleanupDecision x in gone)
                sb.AppendLine("  未清 · " + x.record.kind + " " + x.record.defName + " #" + x.record.thingId + "：" + x.reason);
            return sb.ToString();
        }

        /// <summary>未清项（保留 + 已不在场）：只读。</summary>
        public static string UnclearedText()
        {
            if (!RequireDevAndMap(out Map map, out string devReason)) return "无法列出未清项：" + devReason;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (d.sceneRecords.Count == 0) return "本场清单为空：没有未清项。";
            Dictionary<int, string> keep = BuildKeepReasons(map, out Dictionary<int, bool> present);
            List<TestSceneCleanupDecision> decisions = TestSceneCleanupPlanner.Decide(d.sceneRecords, keep, present);
            var sb = new StringBuilder();
            sb.AppendLine("【测试场未清项】（只读；保留被正常任务引用的对象，已不在场的仅记录）");
            foreach (TestSceneCleanupDecision x in decisions.Where(x => !x.removable))
                sb.AppendLine((x.present ? "保留" : "已不在场") + " · " + x.record.kind + " " + x.record.defName + " #" + x.record.thingId + "：" + x.reason);
            if (decisions.All(x => x.removable)) sb.AppendLine("（无未清项：清单内对象都可安全移除）");
            return sb.ToString();
        }

        public static string Cleanup(out string detail)
        {
            if (!RequireDevAndMap(out Map map, out string devReason)) { detail = devReason; return "无法清理：" + devReason; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            if (d.sceneRecords.Count == 0) { detail = "本场清单为空。"; return "无需清理：本场清单为空。"; }
            MarkTest("cleanup-scene");
            Dictionary<int, string> keep = BuildKeepReasons(map, out Dictionary<int, bool> present);
            List<TestSceneCleanupDecision> decisions = TestSceneCleanupPlanner.Decide(d.sceneRecords, keep, present);
            var removed = new List<NFexpTestSceneRecord>();
            var failed = new List<string>();
            foreach (TestSceneCleanupDecision x in decisions)
            {
                if (!x.removable) continue;
                Thing? t = ThingOf(map, x.record);
                if (t == null) continue;
                if (t is Pawn) { failed.Add("#" + t.thingIDNumber + " 是殖民者，未清理"); continue; }
                try
                {
                    t.Destroy(DestroyMode.Vanish);
                    removed.Add(x.record);
                }
                catch (Exception e)
                {
                    failed.Add(x.record.defName + " #" + x.record.thingId + "：" + e.Message);
                    Log.Warning("[NFexp·清理] 移除 " + x.record.defName + " #" + x.record.thingId + " 失败：" + e.Message);
                }
            }
            foreach (NFexpTestSceneRecord r in removed) d.sceneRecords.Remove(r);
            // 障碍记录同步清理
            d.obstacleThingIds.RemoveAll(id =>
            {
                Thing? t = MapCompCache.FindThingById(map, id);
                if (t == null || t.Destroyed) return true;
                return false;
            });
            // 取消一次性注入/断点（清理后不该继续触发）
            d.ClearPending("测试场清理");
            CancelOneShotInjections(map);
            // 若清单里已无设施/输电线，重置锚点；保留项仍存在时保持锚点。
            int remainingFacilities = d.sceneRecords.Count(r => r != null && r.kind == "facility");
            if (remainingFacilities == 0) { d.sceneAnchorX = -1; d.sceneAnchorZ = -1; }
            var keptNow = decisions.Where(x => !x.removable && x.present).ToList();
            var goneNow = decisions.Where(x => !x.present).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("已清理 " + removed.Count + " 条；保留 " + keptNow.Count + " 条；已不在场 " + goneNow.Count + " 条。");
            foreach (TestSceneCleanupDecision x in keptNow)
                sb.AppendLine("  未清（保留）· " + x.record.kind + " " + x.record.defName + " #" + x.record.thingId + "：" + x.reason);
            foreach (TestSceneCleanupDecision x in goneNow)
                sb.AppendLine("  未清（已不在场）· " + x.record.kind + " " + x.record.defName + " #" + x.record.thingId + "：" + x.reason);
            foreach (string f in failed) sb.AppendLine("  清理失败：" + f);
            detail = sb.ToString().Trim();
            FlightTrace.Record(new FlightTraceEntry { source = "test-scene", occurrence = "cleanup", facility = "test-scene", mapId = map.uniqueID, after = "removed=" + removed.Count + ", kept=" + keptNow.Count + ", gone=" + goneNow.Count, note = "只清清单内可安全撤销项；未清项见正文" });
            return "测试场清理完成：已清理 " + removed.Count + " 条，保留/未清 " + (keptNow.Count + goneNow.Count) + " 条。";
        }

        /// <summary>清除所有一次性注入：发射强制拒绝/强制飞行失败、试车台强制结果、挂起断点与障碍? 障碍不在清理范围（由 50 清除障碍处理）。</summary>
        public static void CancelOneShotInjections(Map? map)
        {
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service != null)
            {
                service.forcedLaunchRejectReason = "";
                service.forcedFlightFailure = false;
                service.forcedFlightFailureReason = "";
            }
            if (map != null)
            {
                foreach (Thing t in map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand))
                    t?.TryGetComp<CompEngineStand>()?.ClearForcedOutcome();
            }
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d != null) d.ClearPending("取消单次注入");
        }

        // ── 状态辅助（供菜单/诊断复用） ────────────────────────────

        public static string DescribeStop(TestSceneStop stop)
        {
            switch (stop)
            {
                case TestSceneStop.BeforeOrder: return "下单前";
                case TestSceneStop.BeforeHotFire: return "热试车前";
                case TestSceneStop.BeforeSounding: return "探空前";
                case TestSceneStop.HalfTank: return "半罐";
                case TestSceneStop.BeforeCountdown: return "倒计时前";
                case TestSceneStop.BeforeCircularization: return "圆化前";
                default: return stop.ToString();
            }
        }
    }
}
