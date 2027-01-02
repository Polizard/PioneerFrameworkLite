using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// T4 运输船预设验收（不启动游戏）：四套可编辑预设（小型载人/客货混合/无人货运/返回货运）与科学 Entries 分表；
    /// 化学推进/化学罐/控制核心/报价/质量合法；席位、货舱 kg、干重/满罐总质量、能力与不足原因汇总；
    /// ShipPartDef 内容与中英 Keyed/DefInjected 同步。
    /// </summary>
    public sealed class TransportPresetTests
    {
        private static readonly string[] NewPartDefNames =
        {
            TransportPreset.PartServiceModule, TransportPreset.PartCrewCabin, TransportPreset.PartCargoBay, TransportPreset.PartReturnModule
        };

        private static Dictionary<string, ShipPartDef> ReadFullCatalog()
        {
            var catalog = new Dictionary<string, ShipPartDef>(StringComparer.Ordinal);
            foreach (string rel in new[] { "Defs/ShipParts", "PFLDefs/ShipParts" })
            {
                string dir = Path.Combine(AppContext.BaseDirectory, rel);
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.GetFiles(dir, "*.xml"))
                {
                    XDocument doc = XDocument.Load(path);
                    foreach (XElement e in doc.Root!.Elements("ShipPartDef"))
                    {
                        var def = new ShipPartDef
                        {
                            defName = (string?)e.Element("defName") ?? "",
                            category = (string?)e.Element("category") ?? "",
                            massKg = (float?)e.Element("massKg") ?? 0f,
                            exhaustVelocity = (float?)e.Element("exhaustVelocity") ?? 0f,
                            massFlowRate = (float?)e.Element("massFlowRate") ?? 0f,
                            tankCapacityKg = (float?)e.Element("tankCapacityKg") ?? 0f,
                            propellantDefName = (string?)e.Element("propellantDefName") ?? "",
                            crewCapacity = (float?)e.Element("crewCapacity") ?? 0f,
                            capabilityTags = e.Element("capabilityTags")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>()
                        };
                        foreach (XElement preset in e.Elements("presets").Elements("li"))
                        {
                            def.presets.Add(new PartComponentPreset
                            {
                                typeId = (string?)preset.Element("typeId") ?? "",
                                parameters = preset.Elements("parameters").Elements("li").Select(p => new PartComponentPresetParam
                                {
                                    key = (string?)p.Element("key") ?? "",
                                    value = (string?)p.Element("value") ?? ""
                                }).ToList()
                            });
                        }
                        catalog[def.defName] = def;
                    }
                }
            }
            return catalog;
        }

        private static XElement LoadPartXml(string defName)
        {
            foreach (string rel in new[] { "Defs/ShipParts", "PFLDefs/ShipParts" })
            {
                string dir = Path.Combine(AppContext.BaseDirectory, rel);
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.GetFiles(dir, "*.xml"))
                {
                    XDocument doc = XDocument.Load(path);
                    XElement? hit = doc.Root!.Elements("ShipPartDef").FirstOrDefault(e => (string?)e.Element("defName") == defName);
                    if (hit != null) return hit;
                }
            }
            throw new FileNotFoundException("找不到 ShipPartDef：" + defName);
        }

        private static (double dry, double steel, double comps) AuditMaterials(RocketDesignSpec design)
        {
            double dry = 0, steel = 0, comps = 0;
            foreach (DesignPartSpec entry in design.parts)
            {
                XElement def = LoadPartXml(entry.defName);
                int count = Math.Max(1, RocketDesignRules.PartCountOf(entry));
                dry += (double)((float?)def.Element("massKg") ?? 0f) * count;
                XElement cost = def.Element("assemblyCost") ?? throw new InvalidOperationException("缺少 assemblyCost：" + entry.defName);
                steel += double.Parse((string?)cost.Element("Steel") ?? "0", CultureInfo.InvariantCulture) * count;
                comps += double.Parse((string?)cost.Element("ComponentIndustrial") ?? "0", CultureInfo.InvariantCulture) * count;
            }
            return (dry, steel, comps);
        }

        [Fact]
        public void TransportEntries_AreSeparateFromScienceEntries_AndMatchTheirDesigns()
        {
            Assert.Equal(4, FlightPreset.Entries.Count);
            Assert.Equal(4, FlightPreset.TransportEntries.Count);
            var oldIds = FlightPreset.Entries.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var expectedIds = new[]
            {
                TransportPreset.SmallCrewedDesignId, TransportPreset.MixedCargoDesignId,
                TransportPreset.UncrewedCargoDesignId, TransportPreset.ReturnCargoDesignId
            };
            Assert.Equal(expectedIds, FlightPreset.TransportEntries.Select(p => p.Id).ToArray());
            Assert.All(FlightPreset.TransportEntries, p => Assert.DoesNotContain(p.Id, oldIds));

            foreach (FlightPreset preset in FlightPreset.TransportEntries)
            {
                Assert.False(string.IsNullOrWhiteSpace(preset.Id));
                Assert.False(string.IsNullOrWhiteSpace(preset.LabelKey));
                RocketDesignSpec built = preset.Build();
                Assert.True(preset.Matches(built), preset.Id + " 应匹配自身构型");
                Assert.True(TransportPreset.Matches(preset.Id, built));
                Assert.Equal(preset.Id, TransportPreset.FindId(built));
                Assert.Equal(preset.Id, FlightPreset.FindTransport(built)?.Id);
                // 科学路径未把运输预设纳入 Entries：FlightPreset.Find 不应命中。
                Assert.Null(FlightPreset.Find(built));
                // 设计按构型匹配，不受运行时燃料量/可编辑字段影响；改掉一件即不再匹配。
                built.fuelAmount = 1234.5f;
                Assert.True(preset.Matches(built));
                built.parts[0].defName = "DMSNF_Not_A_Real_TransportPart";
                Assert.False(preset.Matches(built));
                Assert.Null(TransportPreset.FindId(built));
                // 通用接口径（HasDock）对四套预设成立（都含 DMSNF_DockingModule）。
                Assert.True(FlightPreset.HasDock(preset.Build()), preset.Id + " 应含通用口");
                Assert.False(string.IsNullOrWhiteSpace(TransportPreset.DesignNameOf(preset.Id)));
                Assert.Equal(preset.LabelKey, TransportPreset.LabelKeyOf(preset.Id));
            }
            Assert.Throws<ArgumentException>(() => TransportPreset.Build("DMSNF_Not_A_Transport"));
            Assert.Throws<ArgumentException>(() => TransportPreset.Matches("DMSNF_Not_A_Transport", null));
            Assert.Throws<ArgumentException>(() => TransportPreset.DesignNameOf("DMSNF_Not_A_Transport"));
            Assert.Throws<ArgumentException>(() => TransportPreset.LabelKeyOf("DMSNF_Not_A_Transport"));
        }

        [Fact]
        public void TransportDesigns_AreLegalChemicalDesigns_WithExpectedSeatsCargoMassAndCapabilities()
        {
            Dictionary<string, ShipPartDef> catalog = ReadFullCatalog();
            ShipPartDef? Lookup(string name) => catalog.GetValueOrDefault(name);
            var rows = new (string id, float seats, float cargo, float dry, float fuel, float wet)[]
            {
                (TransportPreset.SmallCrewedDesignId, 2f, 0f, 6200f, 40000f, 46200f),
                (TransportPreset.MixedCargoDesignId, 2f, 30000f, 6900f, 40000f, 46900f),
                (TransportPreset.UncrewedCargoDesignId, 0f, 30000f, 4800f, 40000f, 44800f),
                (TransportPreset.ReturnCargoDesignId, 0f, 30000f, 6000f, 40000f, 46000f)
            };
            foreach (var row in rows)
            {
                RocketDesignSpec design = TransportPreset.Build(row.id);
                Assert.Null(FlightDesignCheck.Issue(design, false, Lookup, requirePayloadBay: false));
                // 科学任务默认检查仍要求载荷舱：运输预设不会被科学路径误收。
                Assert.Equal("NeedBay", FlightDesignCheck.Issue(design, false, Lookup));
                Assert.True(design.IsValid(out string reason, Lookup), reason);
                Assert.Empty(RocketDesignRules.EnginePlacementError(design));
                Assert.Empty(RocketDesignRules.StageContiguityError(design));
                foreach (DesignPartSpec entry in design.parts)
                {
                    ShipPartDef def = catalog[entry.defName];
                    Assert.Equal(def.category, entry.category);
                    Assert.True(def.massKg > 0f, entry.defName + " 质量必须 > 0");
                }

                TransportPresetSummary summary = TransportPreset.Summarize(design, Lookup);
                Assert.Equal(row.id, summary.designId);
                Assert.Equal(TransportPreset.DesignNameOf(row.id), summary.designName);
                Assert.True(summary.ok, "运输预设应合法：" + summary.issue);
                Assert.Equal(row.seats, summary.crewSeats, 3);
                Assert.Equal(row.cargo, summary.cargoCapacityKg, 3);
                Assert.Equal(row.dry, summary.dryMassKg, 3);
                Assert.Equal(row.fuel, summary.fuelCapacityKg, 3);
                Assert.Equal(row.wet, summary.wetMassKg, 3);
                Assert.Equal(660000f, summary.thrustNewtons, 3); // ve 3000 × ṁ 220
                Assert.True(summary.wetMassKg == summary.dryMassKg + summary.fuelCapacityKg);

                Assert.True((summary.capabilities & CraftCapabilities.Mobility) != 0);
                Assert.True((summary.capabilities & CraftCapabilities.Autonomous) != 0);
                Assert.True((summary.capabilities & CraftCapabilities.RemoteControl) != 0);
                Assert.True((summary.capabilities & CraftCapabilities.Communication) != 0);
                bool crewed = row.seats > 0f;
                bool hasCargo = row.cargo > 0f;
                Assert.Equal(crewed, (summary.capabilities & CraftCapabilities.Crew) != 0);
                Assert.Equal(hasCargo, (summary.capabilities & CraftCapabilities.Cargo) != 0);
                bool returnable = row.id != TransportPreset.UncrewedCargoDesignId; // 除无人货运外均带返场设备舱
                Assert.Equal(returnable, (summary.capabilities & CraftCapabilities.Recovery) != 0);
                // 零席位预设不得虚构座位（无人货运/返回货运）。
                if (!crewed) Assert.Equal(0f, summary.crewSeats, 3);

                var (dry, steel, comps) = AuditMaterials(design);
                Assert.Equal(row.dry, dry, 6);
                if (row.id == TransportPreset.SmallCrewedDesignId) { Assert.Equal(780.0, steel, 6); Assert.Equal(38.0, comps, 6); }
                if (row.id == TransportPreset.MixedCargoDesignId) { Assert.Equal(920.0, steel, 6); Assert.Equal(44.0, comps, 6); }
                if (row.id == TransportPreset.UncrewedCargoDesignId) { Assert.Equal(640.0, steel, 6); Assert.Equal(26.0, comps, 6); }
                if (row.id == TransportPreset.ReturnCargoDesignId) { Assert.Equal(800.0, steel, 6); Assert.Equal(36.0, comps, 6); }
            }
        }

        [Fact]
        public void TransportPresetParts_HaveValidCostsMassChemicalPropulsionAndControlCore()
        {
            Dictionary<string, ShipPartDef> catalog = ReadFullCatalog();
            foreach (string name in NewPartDefNames)
            {
                Assert.True(catalog.ContainsKey(name), "缺少 ShipPartDef：" + name);
                XElement xml = LoadPartXml(name);
                XElement cost = xml.Element("assemblyCost") ?? throw new InvalidOperationException("缺少 assemblyCost：" + name);
                Assert.True(int.Parse((string?)cost.Element("Steel") ?? "0", CultureInfo.InvariantCulture) > 0, name + " 缺钢铁报价");
                Assert.True(int.Parse((string?)cost.Element("ComponentIndustrial") ?? "0", CultureInfo.InvariantCulture) > 0, name + " 缺工业部件报价");
                Assert.True(((float?)xml.Element("massKg") ?? 0f) > 0f, name + " 缺质量");
                Assert.False(string.IsNullOrWhiteSpace((string?)xml.Element("label")), name + " 缺 label");
                Assert.False(string.IsNullOrWhiteSpace((string?)xml.Element("description")), name + " 缺 description");
                Assert.NotNull(xml.Element("armorMaterial"));
            }

            ShipPartDef service = catalog[TransportPreset.PartServiceModule];
            Assert.Equal("thruster", service.category);
            Assert.Equal("PF_Propellant_Chemical", service.propellantDefName);
            Assert.Equal(3000f, service.exhaustVelocity, 3);
            Assert.Equal(220f, service.massFlowRate, 3);
            Assert.Equal(40000f, service.tankCapacityKg, 3);
            Assert.Equal(40000f, FuelingBridge.ChemicalTankCapacityKgOf(service), 3);
            Assert.True(PartCatalogTraits.ProvidesTank(service));
            Assert.True(PartCatalogTraits.ProvidesControlCore(service));
            Assert.Contains("Mobility", service.capabilityTags);
            Assert.Contains("Autonomous", service.capabilityTags);
            Assert.Contains("RemoteControl", service.capabilityTags);
            Assert.Contains("Communication", service.capabilityTags);
            Assert.Equal(3800f, service.massKg, 3);
            XElement serviceXml = LoadPartXml(TransportPreset.PartServiceModule);
            Assert.Equal("0", (string?)serviceXml.Element("tankInitialKg") ?? ""); // 不凭空满罐
            XElement tankPreset = serviceXml.Element("presets")!.Elements("li").Single(p => (string?)p.Element("typeId") == "PropellantTankComponentData");
            Assert.Equal("40000", (string?)tankPreset.Element("parameters")!.Elements("li").Single(x => (string?)x.Element("key") == "capacityKg").Element("value"));
            Assert.Equal("PF_Propellant_Chemical", (string?)tankPreset.Element("parameters")!.Elements("li").Single(x => (string?)x.Element("key") == "propellant").Element("value"));
            Assert.Contains(serviceXml.Element("presets")!.Elements("li"), p => (string?)p.Element("typeId") == "ControlCoreComponentData");

            ShipPartDef cabin = catalog[TransportPreset.PartCrewCabin];
            Assert.Equal("cabin", cabin.category);
            Assert.Equal(2f, cabin.crewCapacity, 3);
            Assert.Equal(900f, cabin.massKg, 3);
            Assert.Contains("Crew", cabin.capabilityTags);
            Assert.Contains(TransportPreset.PartCrewCabin, TransportPreset.BuildSmallCrewed().parts.Select(p => p.defName));
            Assert.DoesNotContain(TransportPreset.PartCrewCabin, TransportPreset.BuildUncrewedCargo().parts.Select(p => p.defName));
            Assert.DoesNotContain(TransportPreset.PartCrewCabin, TransportPreset.BuildReturnCargo().parts.Select(p => p.defName));

            ShipPartDef cargo = catalog[TransportPreset.PartCargoBay];
            Assert.Equal("cargo", cargo.category);
            Assert.Equal(30000f, TransportPreset.CargoCapacityKgOf(cargo), 3);
            Assert.Equal(700f, cargo.massKg, 3);
            Assert.Contains("Cargo", cargo.capabilityTags);
            XElement cargoPreset = LoadPartXml(TransportPreset.PartCargoBay).Element("presets")!.Elements("li").Single(p => (string?)p.Element("typeId") == "CargoComponentData");
            Assert.Equal("30000", (string?)cargoPreset.Element("parameters")!.Elements("li").Single(x => (string?)x.Element("key") == "capacityKg").Element("value"));

            ShipPartDef ret = catalog[TransportPreset.PartReturnModule];
            Assert.Equal(1200f, ret.massKg, 3);
            Assert.Contains("Recovery", ret.capabilityTags);
            Assert.Contains(TransportPreset.PartReturnModule, TransportPreset.BuildReturnCargo().parts.Select(p => p.defName));
            Assert.DoesNotContain(TransportPreset.PartReturnModule, TransportPreset.BuildUncrewedCargo().parts.Select(p => p.defName));
            // 所有预设引用的部件都在真实目录里（PFL 或 NFexp ShipParts）。
            foreach (string id in TransportPreset.DesignIds)
                foreach (DesignPartSpec entry in TransportPreset.Build(id).parts)
                    Assert.True(catalog.ContainsKey(entry.defName), $"{id} 引用了不存在的 ShipPartDef：{entry.defName}");
        }

        [Fact]
        public void TransportEntries_Available_RequiresRealPartDefs()
        {
            Dictionary<string, ShipPartDef> catalog = ReadFullCatalog();
            ShipPartDef[] previous = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            try
            {
                DefDatabase<ShipPartDef>.Clear();
                foreach (ShipPartDef def in catalog.Values) DefDatabase<ShipPartDef>.Add(def);
                foreach (FlightPreset preset in FlightPreset.TransportEntries)
                    Assert.True(preset.Available(), preset.Id + " 部件存在时应可用");
                DefDatabase<ShipPartDef>.Clear();
                foreach (FlightPreset preset in FlightPreset.TransportEntries)
                    Assert.False(preset.Available(), preset.Id + " 部件缺失时不可用");
            }
            finally
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previous);
            }
        }

        [Fact]
        public void Transport_KeyedAndDefInjected_AreLocalizedInBothLanguages()
        {
            static Dictionary<string, string> LoadKeyed(string lang) => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Languages", lang, "Keyed", "NFexp_UI_Transport.xml"))
                .Root!.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value);
            var zh = LoadKeyed("ChineseSimplified");
            var en = LoadKeyed("English");
            Assert.Equal(zh.Keys.OrderBy(k => k, StringComparer.Ordinal), en.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Contains(TransportPreset.LabelKeySection, zh.Keys);
            foreach (FlightPreset preset in FlightPreset.TransportEntries)
            {
                Assert.True(zh.ContainsKey(preset.LabelKey), "中文缺 Keyed：" + preset.LabelKey);
                Assert.True(en.ContainsKey(preset.LabelKey), "英文缺 Keyed：" + preset.LabelKey);
            }
            foreach (string key in zh.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(zh[key]), key);
                Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
            }

            static Dictionary<string, string> LoadInjected(string lang) => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Languages", lang, "DefInjected", "PioneerFramework.ShipPartDef", "NFexp_Transport.xml"))
                .Root!.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value);
            var zhInjected = LoadInjected("ChineseSimplified");
            var enInjected = LoadInjected("English");
            foreach (string name in NewPartDefNames)
            {
                Assert.True(zhInjected.ContainsKey(name + ".label"), "中文 DefInjected 缺 label：" + name);
                Assert.True(zhInjected.ContainsKey(name + ".description"), "中文 DefInjected 缺 description：" + name);
                Assert.True(enInjected.ContainsKey(name + ".label"), "英文 DefInjected 缺 label：" + name);
                Assert.True(enInjected.ContainsKey(name + ".description"), "英文 DefInjected 缺 description：" + name);
                Assert.False(string.IsNullOrWhiteSpace(enInjected[name + ".label"]));
                Assert.False(string.IsNullOrWhiteSpace(enInjected[name + ".description"]));
            }
        }
    }
}
