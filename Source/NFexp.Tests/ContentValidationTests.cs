using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// 内容静态校验（不启动游戏）：NFexp XML 良构、defName 唯一/命名、ThingDef 贴图与 graphicClass、
    /// NF 自定义 CompProperties XML 字段 ↔ C# public 字段、研究坐标唯一、语言键中英同步、关键 Def 存在。
    /// </summary>
    public sealed class ContentValidationTests
    {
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

        private static string DefsDir => Path.Combine(AppContext.BaseDirectory, "Defs");
        private static string LangDir => Path.Combine(AppContext.BaseDirectory, "Languages");
        private static string RepoDefsDir => Path.Combine(RepoRoot, "NFexp", "1.7", "Defs");

        private static IEnumerable<string> XmlFiles(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories) : Array.Empty<string>();

        private const string Whitelist = "Things/Building/Misc/TempControl/Cooler|Things/Building/Production/FermentingBarrel|Things/Building/Misc/CommsConsole|Things/Building/Misc/CaveExit/CaveExit|Things/Projectile/Bullet_Big|Things/Building/Security/TurretSniper_Top|Things/Building/Security/TurretHeavy_Base|Things/Building/Ship/ShipSensorCluster";

        private static bool TextureExists(string texPath)
        {
            string rel = Path.Combine(texPath.Replace('/', Path.DirectorySeparatorChar) + ".png");
            if (File.Exists(Path.Combine(RepoRoot, "NFexp", "1.7", "Textures", rel))) return true;
            if (File.Exists(Path.Combine(RepoRoot, "1.7", "Textures", rel))) return true;
            if (File.Exists(Path.Combine(RepoRoot, "1.6", "Textures", rel))) return true;
            return Whitelist.Split('|').Contains(texPath);
        }

        private static List<XElement> AllDefElements()
        {
            var defs = new List<XElement>();
            foreach (string file in XmlFiles(DefsDir))
            {
                XDocument doc = XDocument.Load(file);
                if (doc.Root == null || doc.Root.Name.LocalName != "Defs") continue;
                foreach (XElement child in doc.Root.Elements()) defs.Add(child);
            }
            return defs;
        }

        [Fact]
        public void AllNfexpXml_IsWellFormed_AndDefNamesUnique_NoTrailingDigits()
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in XmlFiles(DefsDir))
            {
                XDocument doc = XDocument.Load(file);
                if (doc.Root == null || doc.Root.Name.LocalName != "Defs") continue;
                foreach (XElement child in doc.Root.Elements())
                {
                    string? defName = (string?)child.Element("defName");
                    if (string.IsNullOrEmpty(defName)) continue;
                    string rel = Path.GetRelativePath(DefsDir, file);
                    // RimWorld 的 DefDatabase 按 Def 类型分表：JobDef 与 WorkGiverDef 可以同名（PFL 的 PF_RebuildRocket 即如此）；
                    // 同一 Def 类型内必须唯一。
                    string key = child.Name.LocalName + "|" + defName;
                    Assert.True(seen.TryAdd(key, rel + ":" + child.Name.LocalName), $"defName 在同一 Def 类型内重复：{child.Name.LocalName} / {defName}（{seen.GetValueOrDefault(key)} 与 {rel}）");
                    if (child.Name.LocalName.EndsWith("ThingDef", StringComparison.Ordinal))
                        Assert.False(char.IsDigit(defName[^1]), $"ThingDef defName 不能以数字结尾：{defName}");
                }
            }
        }

        [Fact]
        public void ThingDefs_HaveGraphicClass_AndResolvableTextures()
        {
            foreach (var def in AllDefElements().Where(d => d.Name.LocalName == "ThingDef"))
            {
                string? defName = (string?)def.Element("defName");
                XElement? graphicData = def.Element("graphicData");
                if (graphicData == null) continue;
                string? texPath = ((string?)graphicData.Element("texPath"))?.Trim();
                string? graphicClass = ((string?)graphicData.Element("graphicClass"))?.Trim();
                Assert.False(string.IsNullOrEmpty(texPath), $"{defName} 缺少 graphicData/texPath");
                Assert.False(string.IsNullOrEmpty(graphicClass), $"{defName} 缺少 graphicData/graphicClass");
                Assert.True(TextureExists(texPath!), $"{defName} 贴图不可用：{texPath}（检查 NFexp、PFL 贴图目录与原版白名单）");
            }
        }

        [Fact]
        public void AerospaceArtwork_MatchesFootprintsAndShipsInsideNfexp()
        {
            string[] sprites =
            {
                "EngineTestStand", "EngineTestConsole", "SimpleLaunchPad", "LaunchPad",
                "AssemblyCenter", "PropellantStore", "LaunchConsole",
                "ScienceExperimentPayload", "CommsNavPayload", "RemoteSensingPayload"
            };
            var defs = AllDefElements().Where(d => d.Name.LocalName == "ThingDef").ToList();
            foreach (string name in sprites)
            {
                XElement def = Assert.Single(defs, d => (string?)d.Element("defName") == "DMSNF_" + name);
                XElement graphic = def.Element("graphicData")!;
                Assert.Equal("NFexp/Aerospace/" + name, (string?)graphic.Element("texPath"));
                Assert.Equal((string?)def.Element("size") ?? "(1,1)", (string?)graphic.Element("drawSize"));
                Assert.Equal(name.EndsWith("Console", StringComparison.Ordinal), (bool)graphic.Element("drawRotated")!);
                string png = Path.Combine(RepoRoot, "NFexp", "1.7", "Textures", "NFexp", "Aerospace", name + ".png");
                Assert.True(File.Exists(png), png);
                using var file = File.OpenRead(png);
                using var reader = new BinaryReader(file);
                Assert.Equal(0x0A1A0A0D474E5089UL, reader.ReadUInt64());
            }
        }

        [Fact]
        public void NfexpCompProperties_XmlFields_MatchCSharpPublicFields()
        {
            Assembly nf = Assembly.Load("NFexp");
            foreach (var def in AllDefElements())
            {
                XElement? comps = def.Element("comps");
                if (comps == null) continue;
                string owner = (string?)def.Element("defName") ?? def.Name.LocalName;
                foreach (XElement comp in comps.Elements("li"))
                {
                    string? cls = (string?)comp.Attribute("Class");
                    if (string.IsNullOrEmpty(cls) || !cls!.StartsWith("NFexp.", StringComparison.Ordinal)) continue;
                    Type? type = nf.GetType(cls, throwOnError: false);
                    Assert.True(type != null, $"{owner} 引用了不存在的 NFexp CompProperties：{cls}");
                    var fields = type!.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name).ToHashSet();
                    foreach (XElement field in comp.Elements())
                    {
                        string name = field.Name.LocalName;
                        if (name == "compClass") continue;
                        Assert.True(fields.Contains(name), $"{owner} 的 {cls} XML 字段 {name} 不是 public 字段（会静默取默认值）；可用字段：{string.Join(",", fields)}");
                    }
                }
            }
        }

        [Fact]
        public void ResearchLayout_AndPrerequisites_AreConsistent()
        {
            var research = TestDefs.Research();
            var byTab = research.GroupBy(r => r.Tab).ToList();
            Assert.Single(byTab);
            var seenCoords = new HashSet<(string, string)>();
            foreach (var file in XmlFiles(Path.Combine(DefsDir, "ResearchProjectDefs")))
            {
                XDocument doc = XDocument.Load(file);
                foreach (XElement e in doc.Root!.Elements("ResearchProjectDef"))
                {
                    string defName = (string)e.Element("defName")!;
                    string x = ((string?)e.Element("researchViewX") ?? "").Trim();
                    string y = ((string?)e.Element("researchViewY") ?? "").Trim();
                    string key = x + "," + y;
                    Assert.True(seenCoords.Add((key, ((string?)e.Element("tab") ?? ""))), $"研究坐标重复：{defName} @ ({key})");
                    Assert.True(double.Parse(x) >= 0 && double.Parse(y) >= 0, $"{defName} 研究坐标必须 ≥0");
                }
            }
            var known = research.Select(r => r.DefName).ToHashSet();
            var external = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in research)
                foreach (string p in r.Prereqs.Concat(r.HiddenPrereqs))
                {
                    if (known.Contains(p)) continue;
                    external.Add(p);
                }
            foreach (string ext in external)
                Assert.True(new[] { "Electricity", "Machining", "TransportPod", "Batteries", "MicroelectronicsBasics", "HeavyTurrets", "MultibarrelWeapons" }.Contains(ext),
                    "未知外部前置：" + ext);
        }


        [Fact]
        public void ShipyardResearchGate_TargetsExistAndAreCurrentlyUngated()
        {
            // 1) NFexp 新增研究项目与页签（独立页签，不并入 12 节点航天计划）
            List<XElement> defs = AllDefElements();
            XElement? research = defs.FirstOrDefault(d => d.Name.LocalName == "ResearchProjectDef"
                && (string?)d.Element("defName") == "DMSNF_ShipyardEngineering");
            Assert.True(research != null, "缺少船坞研究项目 DMSNF_ShipyardEngineering");
            Assert.Equal("DMSNF_ShipyardProgramTab", (string?)research!.Element("tab"));
            Assert.Equal("Industrial", (string?)research.Element("techLevel"));
            Assert.True(float.Parse((string)research.Element("baseCost")!, System.Globalization.CultureInfo.InvariantCulture) > 0f);
            var pre = research.Element("prerequisites")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>();
            Assert.Contains("Electricity", pre);
            Assert.Contains("Machining", pre);
            Assert.Contains("MicroelectronicsBasics", pre);
            Assert.True(defs.Any(d => d.Name.LocalName == "ResearchTabDef" && (string?)d.Element("defName") == "DMSNF_ShipyardProgramTab"), "缺少船坞工程研究页签");
            // 不把船坞研究塞进航天计划 12 节点（以 DMSNF_ASP_ 前缀/节点文件为准）
            Assert.DoesNotContain("DMSNF_ShipyardEngineering", TestDefs.Research().Select(r => r.DefName));
            Assert.Equal(12, TestDefs.Research().Count);

            // 2) 补丁目标：必须全部真实存在于 PFL 1.7/Defs，且当前没有研究前置（否则 PatchOperationAdd 会重复）
            string patchPath = Path.Combine(AppContext.BaseDirectory, "Patches", "DMSNF_ShipyardResearchGate.xml");
            Assert.True(File.Exists(patchPath), "缺少 NFexp/1.7/Patches/DMSNF_ShipyardResearchGate.xml（测试输出未拷贝？）");
            XDocument patch = XDocument.Load(patchPath);
            var targetDefs = patch.Descendants("xpath")
                .Select(x => x.Value)
                .Where(x => x.Contains("ThingDef[defName=", StringComparison.Ordinal))
                .Select(x => System.Text.RegularExpressions.Regex.Match(x, "defName=\"([^\"]+)\"")).Where(m => m.Success)
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(targetDefs.Count >= 20, "补丁目标过少：" + targetDefs.Count);
            Assert.Contains("DMSNF_ShipyardEngineering", patch.Descendants("value").SelectMany(v => v.Descendants("li")).Select(v => v.Value.Trim()));
            var pflThingResearch = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot, "1.7", "Defs"), "*.xml", SearchOption.AllDirectories))
            {
                XDocument doc;
                try { doc = XDocument.Load(file); } catch { continue; }
                if (doc.Root == null || doc.Root.Name.LocalName != "Defs") continue;
                foreach (XElement td in doc.Root.Elements("ThingDef"))
                {
                    string? dn = (string?)td.Element("defName");
                    if (string.IsNullOrEmpty(dn)) continue;
                    var rp = td.Element("researchPrerequisites")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>();
                    if (!string.IsNullOrEmpty((string?)td.Element("researchPrerequisite"))) rp.Add((string)td.Element("researchPrerequisite")!);
                    if (pflThingResearch.TryGetValue(dn!, out List<string>? existing)) existing.AddRange(rp);
                    else pflThingResearch[dn!] = rp;
                }
            }
            foreach (string target in targetDefs)
            {
                Assert.True(pflThingResearch.ContainsKey(target), "补丁目标在 PFL 1.7/Defs 中不存在：" + target);
                List<string> existing = pflThingResearch[target];
                Assert.False(existing.Count > 0, $"补丁目标 {target} 在 PFL 已有研究前置 [{string.Join(",", existing)}]；直接 PatchOperationAdd 会重复，需改为向列表追加");
            }
            // 3) 选定的船坞/装配/总装设施必须全覆盖
            foreach (string must in new[]
            {
                "PF_Shipyard_Prefab", "PF_Shipyard_Core", "PF_Shipyard_Arm", "PF_Shipyard_Automation", "PF_Shipyard_Access",
                "PF_GroundCraft_Shipyard", "PF_GroundCraft_Foundry", "PF_GroundCraft_FinalAssembly", "PF_GroundCraft_LaunchPad",
                "PF_Building_RocketAssembler", "PF_Building_Rocket_Basic", "PF_Building_Rocket_Recoverable_Basic",
                "PF_Building_Booster_Returned_Basic", "PF_Building_Launchpad_Small", "PF_FinishedAssemblyRocket",
                "PF_Building_Control_Terminal", "PF_CraftModule_CommandConsole", "PF_CraftModule_ExpansionDock",
                "PF_CraftModule_LifeSupport", "PF_CraftModule_ShipyardCradle"
            })
                Assert.Contains(must, targetDefs);
        }

        [Fact]
        public void KeyContentDefs_Exist()
        {
            var defs = AllDefElements().Select(d => ((string?)d.Element("defName") ?? "", d.Name.LocalName)).ToList();
            var set = defs.Select(x => x.Item1).ToHashSet();
            string[] required =
            {
                "DMSNF_EngineTestStand", "DMSNF_EngineTestConsole", "DMSNF_SimpleLaunchPad", "DMSNF_AssemblyCenter",
                "DMSNF_LaunchPad", "DMSNF_PropellantStore", "DMSNF_LaunchConsole",
                "DMSNF_ScienceExperimentPayload", "DMSNF_CommsNavPayload", "DMSNF_RemoteSensingPayload",
                "DMSNF_Make_ScienceExperimentPayload", "DMSNF_Make_CommsNavPayload", "DMSNF_Make_RemoteSensingPayload",
                "DMSNF_LaunchControl", "DMSNF_AerospaceProgramTab",
                "DMSNF_ShipyardEngineering", "DMSNF_ShipyardProgramTab"
            };
            foreach (string name in required)
                Assert.True(set.Contains(name), "缺少关键 Def：" + name);
            // 研究 12 节点（TestDefs.Research 已断言 12）
            Assert.Equal(12, TestDefs.Research().Count);
            // 设施 7 类：研究解锁映射
            var research = TestDefs.Research().ToDictionary(r => r.DefName, r => r);
            Assert.Contains("DMSNF_ASP_SuborbitalSounding", research[AerospaceConstantsString.ResearchOrbitalLaunch].Prereqs);
        }

        [Fact]
        public void KeyedFiles_HaveNoDuplicateKeys_WithinOrAcrossNfexpFiles()
        {
            // 2027-01-02 实机日志："Translation data for language Simplified Chinese has 1 errors" —— 根因是 NFexp_UI_Transfer.xml
            // 把同一键 NFexp_UI_Transfer 定义了两次（页面标题 + 转移按钮）；RimWorld 对 Keyed 重复键记 loadError。
            // 既检查同文件重复，也检查 NFexp_*.xml 跨文件重复（中英各自独立）。
            foreach (string lang in new[] { "ChineseSimplified", "English" })
            {
                string keyed = Path.Combine(LangDir, lang, "Keyed");
                var seen = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string f in XmlFiles(keyed).Where(f => Path.GetFileName(f).StartsWith("NFexp_", StringComparison.Ordinal)))
                {
                    var inFile = new HashSet<string>(StringComparer.Ordinal);
                    foreach (XElement e in XDocument.Load(f).Root!.Elements())
                    {
                        string key = e.Name.LocalName;
                        string file = Path.GetFileName(f);
                        Assert.True(inFile.Add(key), $"Keyed 同文件重复键（{lang}）：{key} @ {file}");
                        Assert.False(seen.TryGetValue(key, out string? previous),
                            $"Keyed 跨文件重复键（{lang}）：{key}（{previous} 与 {file}）");
                        seen[key] = file;
                    }
                }
                Assert.NotEmpty(seen);
            }
        }

        [Fact]
        public void BuildableImpassableNfexpThingDefs_DoNotTriggerShotOverConfigError()
        {
            // 2027-01-02 实机日志：DMSNF_UniversalDockingPort / DMSNF_StationReactor / DMSNF_StationHabitat 报
            // "impassable, player-buildable building that can be shot/seen over."（RimWorld ThingDef.ConfigErrors）。
            // 判据（反编译 RimWorld Assembly-CSharp）：Fillage != FillCategory.Full && passability == Impassable && !IsDoor
            // && BuildableByPlayer && !disableImpassableShotOverConfigError。可建不可通行建筑必须 fillPercent=1 或显式豁免。
            foreach (var def in AllDefElements().Where(d => d.Name.LocalName == "ThingDef"))
            {
                string? defName = (string?)def.Element("defName");
                if (string.IsNullOrEmpty(defName)) continue;
                string? design = ((string?)def.Element("designationCategory"))?.Trim();
                if (string.IsNullOrEmpty(design)) continue; // 不可建
                if (((string?)def.Element("passability"))?.Trim() != "Impassable") continue;
                if (((string?)def.Element("disableImpassableShotOverConfigError"))?.Trim() == "true") continue;
                string? thingClass = ((string?)def.Element("thingClass"))?.Trim() ?? "";
                if (thingClass.Contains("Door", StringComparison.Ordinal)) continue; // 门豁免
                float fill = 1f;
                string? raw = ((string?)def.Element("fillPercent"))?.Trim();
                if (!string.IsNullOrEmpty(raw) && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)) fill = parsed;
                Assert.True(fill >= 1f,
                    $"{defName}: passability=Impassable + designationCategory={design} + fillPercent={fill:0.##} < 1 会触发 RimWorld 配置错误「impassable, player-buildable building that can be shot/seen over」；请设 fillPercent=1（或显式 disableImpassableShotOverConfigError=true 并说明理由）。");
            }
        }
        [Fact]
        public void Languages_ChineseAndEnglish_AreSynchronizedForNfexpDefs()
        {
            // DefInjected：每个 NFexp ThingDef/RecipeDef/ResearchProjectDef/ActivityDef 的 label 在英文中应有对应键（基础中文已在 Def）；
            // Keyed：中英键集合一致（只比较 NFexp 自己的 Keyed 文件：NFexp_*.xml）。
            string zhKeyed = Path.Combine(LangDir, "ChineseSimplified", "Keyed");
            string enKeyed = Path.Combine(LangDir, "English", "Keyed");
            var zhKeys = new HashSet<string>(StringComparer.Ordinal);
            var enKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in XmlFiles(zhKeyed).Where(f => Path.GetFileName(f).StartsWith("NFexp_", StringComparison.Ordinal)))
                foreach (XElement e in XDocument.Load(f).Root!.Elements()) zhKeys.Add(e.Name.LocalName);
            foreach (string f in XmlFiles(enKeyed).Where(f => Path.GetFileName(f).StartsWith("NFexp_", StringComparison.Ordinal)))
                foreach (XElement e in XDocument.Load(f).Root!.Elements()) enKeys.Add(e.Name.LocalName);
            var missingEn = zhKeys.Except(enKeys).OrderBy(x => x).ToList();
            var missingZh = enKeys.Except(zhKeys).OrderBy(x => x).ToList();
            Assert.True(missingEn.Count == 0 && missingZh.Count == 0,
                $"Keyed 中英不同步：缺英文 [{string.Join(",", missingEn)}]；缺中文 [{string.Join(",", missingZh)}]");

            // 英文 DefInjected 覆盖：研究/活动/节点/设施/载荷/配方
            var enInjected = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in XmlFiles(Path.Combine(LangDir, "English", "DefInjected")))
                foreach (XElement e in XDocument.Load(f).Root!.Elements()) enInjected.Add(e.Name.LocalName);
            foreach (var def in AllDefElements())
            {
                string? defName = (string?)def.Element("defName");
                if (string.IsNullOrEmpty(defName)) continue;
                if (def.Name.LocalName == "ResearchTabDef")
                {
                    Assert.True(enInjected.Contains(defName + ".label"), "英文 DefInjected 缺 label：" + defName);
                    Assert.True(enInjected.Contains(defName + ".generalTitle"), "英文 DefInjected 缺 generalTitle：" + defName);
                    Assert.True(enInjected.Contains(defName + ".generalDescription"), "英文 DefInjected 缺 generalDescription：" + defName);
                }
                else if (def.Name.LocalName == "ResearchProjectDef" || def.Name.LocalName == "AerospaceActivityDef")
                {
                    Assert.True(enInjected.Contains(defName + ".label"), "英文 DefInjected 缺 label：" + defName);
                    Assert.True(enInjected.Contains(defName + ".description"), "英文 DefInjected 缺 description：" + defName);
                }
                else if (def.Name.LocalName == "AerospaceNodeDef")
                {
                    Assert.True(enInjected.Contains(defName + ".label"), "英文 DefInjected 缺 label：" + defName);
                }
            }
        }
    }

    internal static class AerospaceConstantsString
    {
        public const string ResearchOrbitalLaunch = "DMSNF_ASP_OrbitalLaunch";
    }
}