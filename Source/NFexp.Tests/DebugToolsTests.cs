using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NFexp.Debugging;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// NFexp 调试工具静态契约（不启动游戏）：菜单类型/Def/本地化键成对、TestScene 布局与清理纯核、
    /// FlightTrace 有界缓冲/格式/限频、诊断报告文件名清洗。不依赖真实游戏地图/UI（不能跑的列 UNCHECKED 在汇报中）。
    /// </summary>
    public sealed class DebugToolsTests
    {
        private static readonly Assembly Nf = Assembly.Load("NFexp");
        private static readonly Assembly Game = Assembly.Load("Assembly-CSharp");
        private static readonly string RepoRoot = FindRepoRoot();

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到 PFL 仓库根（global.json + NFexp/）：" + AppContext.BaseDirectory);
        }

        private static XDocument LoadXml(string path)
        {
            Assert.True(File.Exists(path), "缺少 XML：" + path);
            return XDocument.Load(path);
        }

        private static HashSet<string> KeyedKeys(string lang)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Languages", lang, "Keyed", "NFexp_Debug.xml");
            XDocument doc = LoadXml(path);
            Assert.Equal("LanguageData", doc.Root!.Name.LocalName);
            return doc.Root.Elements().Select(e => e.Name.LocalName).ToHashSet(StringComparer.Ordinal);
        }

        [Fact]
        public void DebugTabMenu_NFexp_IsConstructible_AndSubclassOfDebugTabMenu()
        {
            Type menuType = Nf.GetType("NFexp.Debugging.DebugTabMenu_NFexp", true)!;
            Assert.True(menuType.IsPublic, "DebugTabMenu_NFexp 必须是 public");
            Type baseType = Game.GetType("LudeonTK.DebugTabMenu", true)!;
            Assert.True(baseType.IsAssignableFrom(menuType), "DebugTabMenu_NFexp 必须继承 LudeonTK.DebugTabMenu");
            Type defType = Game.GetType("RimWorld.DebugTabMenuDef", true)!;
            Type dialogType = Game.GetType("LudeonTK.Dialog_Debug", true)!;
            Type nodeType = Game.GetType("LudeonTK.DebugActionNode", true)!;
            Type actionType = Game.GetType("LudeonTK.DebugActionType", true)!;
            ConstructorInfo? ctor = menuType.GetConstructor(new[] { defType, dialogType, nodeType });
            Assert.True(ctor != null, "DebugTabMenu_NFexp 缺少 (DebugTabMenuDef, Dialog_Debug, DebugActionNode) 构造器（DebugTabMenu.CreateMenu 需要）");
            object? root = Activator.CreateInstance(nodeType, new object?[] { "root", Enum.Parse(actionType, "Action"), null, null });
            Assert.NotNull(root);
            object? menu = ctor!.Invoke(new object?[] { null, null, root });
            Assert.IsType(menuType, menu);
            MethodInfo? init = menuType.GetMethod("InitActions", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(init);
            Assert.Equal(nodeType, init!.ReturnType);
        }

        [Fact]
        public void DebugTabMenuDef_Xml_HasRequiredFields_AndPointsToRealType()
        {
            string path = Path.Combine(RepoRoot, "NFexp", "1.7", "Defs", "DebugTabMenuDefs", "NFexp.xml");
            XDocument doc = LoadXml(path);
            XElement def = doc.Root!.Elements("DebugTabMenuDef").Single();
            Assert.Equal("NF_DebugTab", (string?)def.Element("defName"));
            string label = ((string?)def.Element("label") ?? "").Trim();
            Assert.False(string.IsNullOrEmpty(label), "DebugTabMenuDef.label 必填（Dialog_Debug 排序第二关键字）");
            Assert.Equal("1235", ((string?)def.Element("displayOrder") ?? "").Trim());
            string menuClass = ((string?)def.Element("menuClass") ?? "").Trim();
            Assert.Equal("NFexp.Debugging.DebugTabMenu_NFexp", menuClass);
            Type? menuType = Nf.GetType(menuClass, false);
            Assert.True(menuType != null, "menuClass 未指向真实 NFexp 类型：" + menuClass);
            Assert.True(Game.GetType("LudeonTK.DebugTabMenu", true)!.IsAssignableFrom(menuType!), "menuClass 必须派生自 DebugTabMenu");
            // DefInjected 中英：label 成对
            foreach (string lang in new[] { "ChineseSimplified", "English" })
            {
                string inj = Path.Combine(AppContext.BaseDirectory, "Languages", lang, "DefInjected", "DebugTabMenuDef", "NFexp_Debug.xml");
                XDocument idoc = LoadXml(inj);
                Assert.NotNull(idoc.Root!.Element("NF_DebugTab.label"));
            }
        }

        [Fact]
        public void MenuActions_ReferenceRealMethods_AndHavePairedKeyedLabels()
        {
            string src = Path.Combine(RepoRoot, "Source", "NFexp", "Debugging", "DebugTabMenu_NFexp.cs");
            Assert.True(File.Exists(src), "缺少 DebugTabMenu_NFexp.cs：" + src);
            string text = File.ReadAllText(src);
            var rx = new Regex("AddAction\\(\"(NFexp_Debug_Act_[A-Za-z0-9_]+)\",\\s*\"(NFexp_Debug_Cat_[A-Za-z0-9]+)\",\\s*(\\d+),\\s*NFexpDebugActions\\.([A-Za-z0-9_]+)\\);");
            MatchCollection matches = rx.Matches(text);
            Assert.True(matches.Count >= 100, "菜单动作节点过少：" + matches.Count);

            HashSet<string> zh = KeyedKeys("ChineseSimplified");
            HashSet<string> en = KeyedKeys("English");
            Assert.Equal(zh.OrderBy(x => x, StringComparer.Ordinal), en.OrderBy(x => x, StringComparer.Ordinal));
            Assert.Contains("NFexp_Debug_TabLabel", zh);
            Assert.DoesNotContain("NFexp_Debug_TabLabel", new[] { "" });

            Type actionsType = Nf.GetType("NFexp.Debugging.NFexpDebugActions", true)!;
            var groups = new Dictionary<string, int>(StringComparer.Ordinal);
            var usedKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in matches)
            {
                string labelKey = m.Groups[1].Value;
                string catKey = m.Groups[2].Value;
                string method = m.Groups[4].Value;
                string group = catKey.Replace("NFexp_Debug_Cat_", "");
                groups[group] = groups.TryGetValue(group, out int n) ? n + 1 : 1;
                Assert.True(zh.Contains(labelKey), "Keyed 缺中文动作标签：" + labelKey);
                Assert.True(en.Contains(labelKey), "Keyed 缺英文动作标签：" + labelKey);
                Assert.True(zh.Contains(catKey), "Keyed 缺中文分组：" + catKey);
                Assert.True(en.Contains(catKey), "Keyed 缺英文分组：" + catKey);
                Assert.True(usedKeys.Add(labelKey), "动作标签键重复：" + labelKey);
                Assert.True(actionsType.GetMethod(method, BindingFlags.Public | BindingFlags.Static) != null, "菜单引用了不存在的动作方法：NFexpDebugActions." + method);
            }
            string[] requiredGroups = { "00", "10", "20", "30", "40", "50", "60", "70", "80", "90" };
            foreach (string g in requiredGroups)
                Assert.True(groups.TryGetValue(g, out int count) && count >= 2, "分组 " + g + " 至少要有检查 + 操作两个动作；实际 " + (groups.TryGetValue(g, out int c) ? c : 0));
            Assert.True(groups.TryGetValue("DEV", out int dev) && dev >= 1, "DEV 检查分组至少一个动作");
            // Keyed 中没有菜单未使用的孤儿动作键（避免漏接/错键）
            foreach (string key in zh.Where(k => k.StartsWith("NFexp_Debug_Act_", StringComparison.Ordinal)))
                Assert.True(usedKeys.Contains(key), "Keyed 动作键未被菜单引用：" + key);
            foreach (string key in zh.Where(k => k.StartsWith("NFexp_Debug_Cat_", StringComparison.Ordinal)))
                Assert.True(groups.Keys.Any(g => key == "NFexp_Debug_Cat_" + g), "Keyed 分组键未被菜单引用：" + key);
        }

        [Fact]
        public void TestScenePlanner_Layout_TwoPads_NoOverlap_PowerCoverage()
        {
            Assert.Equal(7, TestScenePlanner.RequiredFacilityKinds);
            Assert.Equal(2, TestScenePlanner.RequiredOrbitalPads);
            Assert.Equal(11, TestScenePlanner.RequiredFacilityCount);
            var sizes = new Dictionary<string, (int w, int h)>
            {
                { "stand", (3, 3) }, { "console", (3, 2) }, { "center", (5, 5) }, { "launchConsole", (3, 2) }, { "generator", (2, 2) }, { "generator2", (2, 2) }, { "generator3", (2, 2) },
                { "simplePad", (5, 5) }, { "pad1", (7, 7) }, { "pad2", (7, 7) }, { "store", (2, 2) }, { "conduit", (1, 1) }
            };
            const int ox = 10, oz = 20;
            TestSceneLayout layout = TestScenePlanner.Plan(ox, oz, k => sizes[k]);
            Assert.Equal(TestSceneDefs.OrbitalLaunchPad, TestSceneDefs.OrbitalLaunchPad);
            Assert.Equal(11, layout.Facilities.Count);
            Assert.Equal(2, layout.Facilities.Count(i => i.key == "pad1" || i.key == "pad2"));
            Assert.Equal(7, layout.Facilities.Where(i => i.defName != TestSceneDefs.Generator).Select(i => i.defName).Distinct().Count());
            Assert.Equal(1, layout.Facilities.Count(i => i.key == "generator"));
            Assert.Equal(3, layout.Facilities.Count(i => i.defName == TestSceneDefs.Generator));
            Assert.True(layout.ConduitCount > 0, "必须为需电设施与发电机规划输电线");
            Assert.Equal(7, TestSceneDefs.AllFacilityDefNames.Distinct().Count());
            foreach (TestSceneLayoutItem item in layout.all)
            {
                Assert.True(item.left >= ox && item.top >= oz, "布局项越出左上边界：" + item.key);
                Assert.True(item.Right < ox + layout.width && item.Bottom < oz + layout.height, "布局项越出右下边界：" + item.key);
            }
            for (int i = 0; i < layout.all.Count; i++)
                for (int j = i + 1; j < layout.all.Count; j++)
                    Assert.False(layout.all[i].Overlaps(layout.all[j]), "布局重叠：" + layout.all[i].key + "(" + layout.all[i].left + "," + layout.all[i].top + ") 与 " + layout.all[j].key + "(" + layout.all[j].left + "," + layout.all[j].top + ")");
            var conduits = layout.all.Where(i => i.isConduit).Select(i => (i.left, i.top)).ToHashSet();
            // 每个需电设施中心距某输电线 ≤ 6（PowerConnectionMaker.BestTransmitterForConnector 搜索半径）
            foreach (string key in new[] { "console", "launchConsole", "pad1", "pad2", "generator", "generator2", "generator3" })
            {
                TestSceneLayoutItem item = layout.Find(key)!;
                double best = conduits.Min(c => Math.Sqrt(Math.Pow(item.CenterX - c.Item1, 2) + Math.Pow(item.CenterZ - c.Item2, 2)));
                Assert.True(best <= 6.0, key + " 中心距最近输电线 " + best.ToString("0.##") + " > 6，无法接电");
            }
            // 发电机必须与输电线正交相邻（发射机只能与相邻发射机成网）
            TestSceneLayoutItem gen = layout.Find("generator")!;
            bool adjacent = false;
            for (int x = gen.left; x <= gen.Right && !adjacent; x++)
                for (int z = gen.top; z <= gen.Bottom && !adjacent; z++)
                    foreach ((int cx, int cz) in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                        if (conduits.Contains((cx, cz))) { adjacent = true; break; }
            Assert.True(adjacent, "发电机未与输电线正交相邻，将无法并网");
            // 简易台操作位（无供电）不能被母线输电线占住（InteractionCell offset (0,0,-3)，North）
            TestSceneLayoutItem simple = layout.Find("simplePad")!;
            var station = (simple.CenterX, simple.CenterZ - 3);
            Assert.False(conduits.Contains(station), "简易台操作位被输电线占用：" + station);
            // 发动机试车控制台操作位（offset (0,0,2)）也不应被占
            TestSceneLayoutItem console = layout.Find("console")!;
            Assert.False(conduits.Contains((console.CenterX, console.CenterZ + 2)), "试车控制台操作位被输电线占用");
        }

        [Fact]
        public void TestSceneCleanupPlanner_KeepsReferenced_AndNeverRemovesPawns()
        {
            var records = new List<NFexpTestSceneRecord>
            {
                new NFexpTestSceneRecord { kind = "facility", defName = TestSceneDefs.OrbitalLaunchPad, thingId = 1 },
                new NFexpTestSceneRecord { kind = "facility", defName = TestSceneDefs.EngineTestStand, thingId = 2 },
                new NFexpTestSceneRecord { kind = "conduit", defName = TestSceneDefs.Conduit, thingId = 3 },
                new NFexpTestSceneRecord { kind = "pawn", defName = "Human", thingId = 4 },
                new NFexpTestSceneRecord { kind = "resource", defName = "Steel", thingId = 5 },
            };
            var keep = new Dictionary<int, string> { { 1, "被进行中订单 #7 引用" } };
            var present = new Dictionary<int, bool> { { 1, true }, { 2, true }, { 3, false }, { 4, true }, { 5, true } };
            List<TestSceneCleanupDecision> d = TestSceneCleanupPlanner.Decide(records, keep, present);
            Assert.Equal(5, d.Count);
            Assert.False(d[0].removable); Assert.Contains("订单 #7", d[0].reason);
            Assert.True(d[1].removable);
            Assert.False(d[2].removable); Assert.False(d[2].present);
            Assert.False(d[3].removable); Assert.Contains("殖民者", d[3].reason);
            Assert.True(d[4].removable);
            // 不在清单中的东西不参与清理：纯函数只接收清单记录
            Assert.Equal(5, d.Count(x => x.record != null));
        }

        [Fact]
        public void FlightTraceBuffer_IsBounded_Formats_TracksFirstFailure_Throttles()
        {
            var buf = new FlightTraceBuffer(3);
            for (int i = 1; i <= 5; i++)
                buf.Add(new FlightTraceEntry { source = "test", occurrence = "e" + i, orderId = i, firstFailure = i == 4 ? "boom" : "" });
            Assert.Equal(3, buf.Count);
            Assert.Equal(5, buf.TotalRecorded);
            Assert.Equal(2, buf.DroppedCount);
            List<FlightTraceEntry> snap = buf.Snapshot();
            Assert.Equal(new long[] { 3, 4, 5 }, snap.Select(e => e.seq).ToArray());
            Assert.Equal(new[] { 3, 4, 5 }, snap.Select(e => e.orderId).ToArray());
            Assert.True(buf.TryFirstFailure(out FlightTraceEntry? fail));
            Assert.Equal(4, fail!.orderId);
            Assert.Contains("首失败", FlightTraceFormat.FormatEntry(fail));
            Assert.Contains("O#4", FlightTraceFormat.FormatEntry(fail));
            // 较早的失败若仍在缓冲内，应选最早一条
            var buf2 = new FlightTraceBuffer(8);
            for (int i = 1; i <= 3; i++) buf2.Add(new FlightTraceEntry { occurrence = "x", orderId = i, firstFailure = i >= 2 ? "boom" : "" });
            Assert.True(buf2.TryFirstFailure(out FlightTraceEntry? fail2));
            Assert.Equal(2, fail2!.orderId);
            List<FlightTraceEntry> recent = buf.Recent(2);
            Assert.Equal(new[] { 4, 5 }, recent.Select(e => e.orderId).ToArray());
            string fmt = FlightTraceFormat.FormatEntry(snap[0]);
            Assert.Contains("O#3", fmt);
            Assert.Contains("test", fmt);
            Assert.Contains("NF 关联号", FlightTraceFormat.FormatEntry(new FlightTraceEntry { seq = 9 }));
            Assert.Equal(2, buf.Where(e => e.orderId >= 4).Count);
            buf.Clear();
            Assert.Equal(0, buf.Count);
            Assert.Equal(0, buf.TotalRecorded);

            var th = new FlightTraceThrottle();
            Assert.True(th.Allow("k", 100, 30));
            Assert.False(th.Allow("k", 110, 30));
            Assert.True(th.Allow("k", 130, 30));
            Assert.True(th.Allow("other", 100, 30));
            th.Reset();
            Assert.True(th.Allow("k", 101, 30));
        }

        [Fact]
        public void DiagnosticsAndExporter_PureHelpers()
        {
            Assert.False(NFexpDiagnostics.IsNfInspectable(null));
            Assert.Equal("（无）", NFexpDiagnostics.SafeLabel(null));
            string name = DebugReportExporter.SanitizeFileName("NFexp/诊断: v1?*");
            Assert.False(string.IsNullOrEmpty(name));
            Assert.DoesNotContain('/', name);
            Assert.DoesNotContain(':', name);
            Assert.DoesNotContain('?', name);
            Assert.DoesNotContain('*', name);
            Assert.True(name.Length <= 64);
            Assert.Equal("NFexpReport", DebugReportExporter.SanitizeFileName(""));
            foreach (TestSceneStop stop in Enum.GetValues(typeof(TestSceneStop)))
                Assert.False(string.IsNullOrEmpty(TestScene.DescribeStop(stop)));
            Assert.Equal(6, Enum.GetValues(typeof(TestSceneStop)).Length);
        }
    }
}
