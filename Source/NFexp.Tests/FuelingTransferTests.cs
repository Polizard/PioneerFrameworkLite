using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// T4 加注/质量守恒与首飞构型验收：1 单位化合燃料 = 100 kg；0/50,000/100,000 kg；分批、争用、库满回输；
    /// 质量/推重比/Δv 与交接稿 §2.3 对齐；首飞预设材料账直接核对 PFL ShipPartDef XML（630 钢铁 / 18 零部件 / 6,700 kg）。
    /// </summary>
    public sealed class FuelingTransferTests
    {
        private sealed record PartDef(string DefName, double MassKg, double TankCapKg, double TankInitKg, double Ve, double Flow, int Steel, int Comps, string Category);

        private static List<PartDef> LoadPflParts()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "PFLDefs", "ShipParts");
            if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("缺少 PFL ShipParts XML 拷贝：" + dir);
            var list = new List<PartDef>();
            foreach (string file in Directory.GetFiles(dir, "ShipParts*.xml"))
            {
                XDocument doc = XDocument.Load(file);
                foreach (XElement e in doc.Root!.Elements("ShipPartDef"))
                {
                    int steel = 0, comps = 0;
                    XElement? cost = e.Element("assemblyCost");
                    if (cost != null)
                    {
                        steel = int.Parse((string)cost.Element("Steel") ?? "0");
                        comps = int.Parse((string)cost.Element("ComponentIndustrial") ?? "0");
                    }
                    list.Add(new PartDef(
                        (string)e.Element("defName")!,
                        double.Parse((string)e.Element("massKg") ?? "0"),
                        double.Parse((string)e.Element("tankCapacityKg") ?? "0"),
                        double.Parse((string)e.Element("tankInitialKg") ?? "0"),
                        double.Parse((string)e.Element("exhaustVelocity") ?? "0"),
                        double.Parse((string)e.Element("massFlowRate") ?? "0"),
                        steel, comps, (string)e.Element("category") ?? ""));
                }
            }
            return list;
        }

        private static (double dry, double steel, double comps, int engines, int parts, double thrust, double flow, double tankCap, double tankInit) AuditDesign(PioneerFramework.GroundAssembly.RocketDesignSpec design)
        {
            List<PartDef> defs = LoadPflParts();
            double dry = 0, steel = 0, comps = 0, thrust = 0, flow = 0, tankCap = 0, tankInit = 0;
            int engines = 0, parts = 0;
            foreach (var entry in design.parts)
            {
                PartDef def = defs.Single(d => d.DefName == entry.defName);
                int count = entry.quantity * entry.parallelCount;
                parts += count;
                dry += def.MassKg * count;
                steel += def.Steel * count;
                comps += def.Comps * count;
                if (def.Category == "thruster") { engines += count; thrust += def.Ve * def.Flow * count; flow += def.Flow * count; }
                if (def.Category == "tank") { tankCap += def.TankCapKg * count; tankInit += (def.TankInitKg > 0 ? def.TankInitKg : def.TankCapKg) * count; }
            }
            return (dry, steel, comps, engines, parts, thrust, flow, tankCap, tankInit);
        }

        [Fact]
        public void FirstFlightPreset_MatchesHandoffSpec_AndMaterialQuote()
        {
            var design = FirstFlightPreset.BuildFirstFlight();
            Assert.Equal(4, design.parts.Count);
            Assert.All(design.parts, p => { Assert.Equal(0, p.stageId); Assert.Equal(0, p.blockId); Assert.Equal(1, p.quantity); });
            Assert.Equal(1, design.parts[0].parallelCount);
            Assert.Equal(1, design.parts[1].parallelCount);
            Assert.Equal(1, design.parts[2].parallelCount);
            Assert.Equal(2, design.parts[3].parallelCount);
            Assert.Equal(new[] { "PF_ShipPart_PayloadBay_Debug", "PF_ShipPart_ControlCore_Debug", "PF_ShipPart_Tank_Kerolox_Medium", "PF_ShipPart_Engine_Lifter_Small" },
                design.parts.Select(p => p.defName));
            Assert.Equal(FirstFlightPreset.FinishedRocketDef, design.rocketDefName);
            Assert.Equal(PioneerFramework.GroundAssembly.RocketCabinType.None, design.CabinType);

            var audit = AuditDesign(design);
            Assert.Equal(5, audit.parts);
            Assert.Equal(2, audit.engines);
            Assert.Equal(6700.0, audit.dry, 6);
            Assert.Equal(630.0, audit.steel, 6);
            Assert.Equal(18.0, audit.comps, 6);
            Assert.Equal(100000.0, audit.tankCap, 6);
            Assert.Equal(1200000.0, audit.thrust, 6);
            Assert.Equal(400.0, audit.flow, 6);
            Assert.Equal(3000.0, audit.thrust / audit.flow, 6);

            // 加一件 100 kg 科学载荷 + 满罐 100 t：总质量 106.8 t，g=8 ⇒ TWR≈1.4045，理论 Δv≈8.26 km/s
            RocketMassEstimate mass = NfFuelingCore.Estimate(audit.dry, 100.0, 100000.0, audit.thrust, audit.thrust / audit.flow, 8.0);
            Assert.Equal(106800.0, mass.totalMassKg, 6);
            Assert.Equal(1200000.0 / (106800.0 * 8.0), mass.twr, 9);
            Assert.InRange(mass.twr, 1.40, 1.41);
            Assert.InRange(mass.idealDeltaV / 1000.0, 8.20, 8.30);
        }

        [Fact]
        public void ChemfuelConversion_WholeUnitsAndResidue()
        {
            Assert.Equal(100.0, NfFuelingCore.UnitsToKg(1.0));
            Assert.Equal(50000.0, NfFuelingCore.UnitsToKg(500.0));
            Assert.Equal(100000.0, NfFuelingCore.UnitsToKg(1000.0));
            Assert.Equal(500.0, NfFuelingCore.KgToUnits(50000.0));
            // 零头保留：0.5 单位 = 50 kg，不四舍五入
            Assert.Equal(50.0, NfFuelingCore.UnitsToKg(0.5));
            Assert.Equal(0.5, NfFuelingCore.KgToUnits(50.0), 12);
        }

        [Fact]
        public void AllocateFromStores_HalfEmptyAndFullTankConservation()
        {
            // 0 单位 → 0 kg
            Assert.Empty(NfFuelingCore.AllocateFromStores(new float[] { 0f, 0f }, new float[] { 100000f, 100000f }, 100000f));
            // 500 单位（两个罐 250/250）= 50,000 kg
            var half = NfFuelingCore.AllocateFromStores(new float[] { 25000f, 25000f }, new float[] { 100000f }, 100000f);
            Assert.Equal(2, half.Count);
            Assert.Equal(25000f, half[0].kg);
            Assert.Equal(25000f, half[1].kg);
            Assert.Equal(50000.0, NfFuelingCore.Sum(half), 6);
            // 补 500 单位（再 50,000 kg）→ 满 100,000 kg
            var rest = NfFuelingCore.AllocateFromStores(new float[] { 25000f, 25000f }, new float[] { 50000f }, 100000f);
            Assert.Equal(50000.0, NfFuelingCore.Sum(rest), 6);
            double total = NfFuelingCore.Sum(half) + NfFuelingCore.Sum(rest);
            Assert.Equal(100000.0, total, 6);

            // 稳定顺序：先近后远；第二罐只剩 30,000 → 总取 80,000，绝不凭空补齐
            var partial = NfFuelingCore.AllocateFromStores(new float[] { 50000f, 30000f }, new float[] { 100000f }, 100000f);
            Assert.Equal(2, partial.Count);
            Assert.Equal(50000f, partial[0].kg);
            Assert.Equal(30000f, partial[1].kg);
            Assert.Equal(80000.0, NfFuelingCore.Sum(partial), 6);

            // 缺料等待：只取到 40,000，不超额
            var scarce = NfFuelingCore.AllocateFromStores(new float[] { 20000f, 20000f }, new float[] { 100000f }, 100000f);
            Assert.Equal(40000.0, NfFuelingCore.Sum(scarce), 6);
        }

        [Fact]
        public void AllocateToStores_RespectsRemainingCapacity_AndNoItemCreation()
        {
            // 回输 60,000 kg 到两罐（剩余库容 10,000 + 30,000 = 40,000）→ 只接收 40,000，其余必须留在箭内（由调用方约束请求）
            var put = NfFuelingCore.AllocateToStores(new float[] { 10000f, 30000f }, 60000f);
            Assert.Equal(40000.0, NfFuelingCore.Sum(put), 6);
            Assert.Equal(10000f, put[0].kg);
            Assert.Equal(30000f, put[1].kg);
            // 满罐 → 0
            Assert.Empty(NfFuelingCore.AllocateToStores(new float[] { 0f, 0f }, 50000f));
        }

        [Fact]
        public void TwoTanks_OneEmptyOneFull_NotJustTotal()
        {
            // 防止只看总量：A 空、B 满时，从 A 只能取 0；从 B 最多取满
            Assert.Empty(NfFuelingCore.AllocateFromStores(new float[] { 0f, 100000f }, new float[] { 0f, 0f }, 100000f)); // A 空、B 满，但箭内两罐库容都为 0
            var fromB = NfFuelingCore.AllocateFromStores(new float[] { 0f, 100000f }, new float[] { 100000f }, 100000f);
            Assert.Single(fromB);
            Assert.Equal(1, fromB[0].storeIndex);
            Assert.Equal(100000f, fromB[0].kg);
        }

        [Fact]
        public void PumpAndDrain_ConservationInvariant_ShadowLedger()
        {
            // 模拟：地面可用 G + 箭内 F 在加注/回输/缺料/库满前后守恒（排除飞行消耗）。
            double ground = 50000.0, rocket = 0.0, rocketCap = 100000.0;
            double g0 = ground, f0 = rocket;
            // 加注一次（只取地面全部 50,000）
            {
                var plan = NfFuelingCore.AllocateFromStores(new float[] { (float)ground }, new float[] { (float)(rocketCap - rocket) }, 100000f);
                double moved = NfFuelingCore.Sum(plan);
                ground -= moved; rocket += moved;
            }
            Assert.Equal(50000.0, rocket, 6);
            Assert.Equal(0.0, ground, 6);
            Assert.Equal(g0 + f0, ground + rocket, 6);
            // 再补 50,000 地面（500 单位）→ 加满 100,000
            ground += 50000.0;
            {
                var plan = NfFuelingCore.AllocateFromStores(new float[] { (float)ground }, new float[] { (float)(rocketCap - rocket) }, 100000f);
                double moved = NfFuelingCore.Sum(plan);
                ground -= moved; rocket += moved;
            }
            Assert.Equal(100000.0, rocket, 6);
            Assert.Equal(0.0, ground, 6);
            // 回输 30,000（地面库容 25,000）→ 只回输 25,000，箭内剩 75,000；总守恒
            ground = 0.0; double groundCap = 25000.0;
            {
                double request = Math.Min(30000.0, Math.Min(rocket, Math.Max(0.0, groundCap - ground)));
                var put = NfFuelingCore.AllocateToStores(new float[] { (float)(groundCap - ground) }, (float)request);
                double moved = NfFuelingCore.Sum(put);
                rocket -= moved; ground += moved;
            }
            Assert.Equal(25000.0, ground, 6);
            Assert.Equal(75000.0, rocket, 6);
            Assert.Equal(100000.0, ground + rocket, 6);
        }

        [Fact]
        public void TwrBoundary_EmptyOrSingleEngineRejected()
        {
            // 单台小发动机满罐：干重 6,700 + 100 载荷 + 100,000 燃料 = 106,800 kg；推力 600 kN；g=8 ⇒ TWR≈0.702 ≤ 1
            double singleTwr = NfFuelingCore.Twr(600000.0, 106800.0, 8.0);
            Assert.True(singleTwr < 1.0);
            // 双机：1,200 kN ⇒ 1.4045 > 1
            Assert.True(NfFuelingCore.Twr(1200000.0, 106800.0, 8.0) > 1.0);
            // 空罐（只有干重+载荷）：TWR 更高但不能起飞（fuelOk 由调用方判）
            Assert.True(NfFuelingCore.Twr(1200000.0, 6800.0, 8.0) > 1.0);
            // 质量/Δv 的边界：无燃料时 Δv=0（不除零、不返回 NaN）
            Assert.Equal(0.0, NfFuelingCore.IdealDeltaV(3000.0, 6800.0, 6800.0));
            Assert.Equal(0.0, NfFuelingCore.IdealDeltaV(3000.0, 0.0, 6800.0));
        }

        [Fact]
        public void GizmoDockOccurrence_RoleReversalDedupes()
        {
            // 角色颠倒的默认 operationId 归一为同一发生项；自定义 operationId 保持唯一（每次独立对接）
            Assert.Equal("dock-mech", NFexp.Launch.FollowUpMissions.NormalizeDockOccurrence("dock-mech:3>7"));
            Assert.Equal("dock-mech", NFexp.Launch.FollowUpMissions.NormalizeDockOccurrence("dock-mech:7>3"));
            Assert.Equal("dock-op-42", NFexp.Launch.FollowUpMissions.NormalizeDockOccurrence("dock-op-42"));
            Assert.Equal("docking", NFexp.Launch.FollowUpMissions.NormalizeDockOccurrence(""));
        }

        // ── 2026-12-28：R2 简易台直接搬入化合燃料（不依赖 R3 储罐）+ 单件探空试验段预算 ──

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到仓库根（global.json + NFexp/）：" + AppContext.BaseDirectory);
        }

        private static XElement LoadNfexpShipPart(string defName)
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "Defs", "ShipParts");
            if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("缺少 NFexp ShipParts XML 拷贝：" + dir);
            foreach (string file in Directory.GetFiles(dir, "*.xml"))
            {
                XDocument doc = XDocument.Load(file);
                foreach (XElement e in doc.Root!.Elements("ShipPartDef"))
                    if ((string?)e.Element("defName") == defName) return e;
            }
            throw new FileNotFoundException("找不到 NFexp ShipPartDef：" + defName);
        }

        private static PartComponentPreset TankPreset(float capacityKg, string propellant = "PF_Propellant_Chemical")
            => new PartComponentPreset
            {
                typeId = "PropellantTankComponentData",
                parameters = new List<PartComponentPresetParam>
                {
                    new PartComponentPresetParam { key = "capacityKg", value = capacityKg.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    new PartComponentPresetParam { key = "propellant", value = propellant }
                }
            };

        [Fact]
        public void SimpleFuel_UsesWholeUnits_100kgPerUnit_AndCapacityClamping()
        {
            // 1 单位 = 100 kg（唯一换算）；整单位搬运不切分物品
            Assert.Equal(100.0, NfFuelingCore.UnitsToKg(1.0));

            // free=1050kg ⇒ 只能装 10 整单位（1000kg），余 50kg 零头空间单列、不四舍五入成第 11 单位
            NearbyFuelLoadPlan plan = NfFuelingCore.PlanNearbyLoad(nearbyUnits: 20, freeTankKg: 1050.0, maxKg: 1_000_000.0);
            Assert.Equal(20, plan.nearbyUnits);
            Assert.Equal(10, plan.requestedUnits);
            Assert.Equal(10, plan.movedUnits);
            Assert.Equal(0, plan.shortfallUnits);
            Assert.Equal(1000.0, plan.kgMoved, 6);
            Assert.Equal(50.0, plan.capacityResidueKg, 6);

            // free=150kg ⇒ 只能装 1 单位（100kg），余 50kg 零头
            plan = NfFuelingCore.PlanNearbyLoad(20, 150.0, 1_000_000.0);
            Assert.Equal(1, plan.movedUnits);
            Assert.Equal(100.0, plan.kgMoved, 6);
            Assert.Equal(50.0, plan.capacityResidueKg, 6);

            // free<100kg ⇒ 0 单位；不足 1 整单位的空间不得被“补”成 1 单位
            Assert.Equal(0, NfFuelingCore.LoadableWholeUnits(20, 99.0, 1_000_000.0));
            Assert.Equal(0, NfFuelingCore.LoadableWholeUnits(20, 0.0, 1_000_000.0));
            Assert.Equal(0, NfFuelingCore.LoadableWholeUnits(20, -10.0, 1_000_000.0));
            Assert.Equal(99.0, NfFuelingCore.PlanNearbyLoad(20, 99.0, 1_000_000.0).capacityResidueKg, 6);
            Assert.Equal(0, NfFuelingCore.PlanNearbyLoad(20, 99.0, 1_000_000.0).movedUnits);

            // 供应不足：罐容可装 10 单位，附近只有 5 单位 ⇒ 搬 5 留缺口 5 单位（500kg）
            plan = NfFuelingCore.PlanNearbyLoad(5, 1000.0, 1_000_000.0);
            Assert.Equal(10, plan.requestedUnits);
            Assert.Equal(5, plan.movedUnits);
            Assert.Equal(5, plan.shortfallUnits);
            Assert.Equal(500.0, plan.kgShortfall, 6);
            Assert.Equal(500.0, plan.kgMoved, 6);

            // 自动加注预算：每步 250kg ⇒ 每步最多 2 整单位；不足 1 单位的预算（50kg）⇒ 0 单位
            plan = NfFuelingCore.PlanNearbyLoad(20, 1000.0, 250.0);
            Assert.Equal(2, plan.requestedUnits);
            Assert.Equal(2, plan.movedUnits);
            Assert.Equal(0, plan.shortfallUnits);
            Assert.Equal(0, NfFuelingCore.LoadableWholeUnits(20, 1000.0, 50.0));
            Assert.Equal(0, NfFuelingCore.PlanNearbyLoad(20, 1000.0, 50.0).requestedUnits);

            // 附近为 0：明确报缺口（不能悄悄返回 0 而不说缺多少）
            plan = NfFuelingCore.PlanNearbyLoad(0, 1000.0, 1_000_000.0);
            Assert.Equal(0, plan.movedUnits);
            Assert.Equal(10, plan.shortfallUnits);
            Assert.Equal(1000.0, plan.kgShortfall, 6);

            // 无限预算（手动一次性）与超大有限预算（float.MaxValue）结果一致
            Assert.Equal(10, NfFuelingCore.LoadableWholeUnits(20, 1000.0, double.PositiveInfinity));
            Assert.Equal(10, NfFuelingCore.LoadableWholeUnits(20, 1000.0, float.MaxValue));
        }

        [Fact]
        public void SimpleFuel_Load_ConservesMass_AcrossShortfallAndBudgetedSteps()
        {
            // 模拟“地面整单位库存 + 罐内 kg”守恒：整单位搬入只转移，不复制、不凭空补满
            int groundUnits = 6;
            double tankKg = 0.0, capacityKg = 1000.0;
            double initialTotal = groundUnits * 100.0 + tankKg;

            NearbyFuelLoadPlan first = NfFuelingCore.PlanNearbyLoad(groundUnits, capacityKg - tankKg, double.PositiveInfinity);
            Assert.Equal(6, first.movedUnits);
            Assert.Equal(4, first.shortfallUnits); // 罐容 10 单位，只搬了 6 单位 ⇒ 缺 4 单位（400kg）
            Assert.Equal(400.0, first.kgShortfall, 6);
            groundUnits -= first.movedUnits;
            tankKg += first.kgMoved;
            Assert.Equal(600.0, tankKg, 6);
            Assert.Equal(0, groundUnits);
            Assert.Equal(initialTotal, tankKg + groundUnits * 100.0, 6);

            // 再补 5 单位（+500kg 地面）：这次只搬 4 单位装满罐，余 1 单位留在附近
            groundUnits += 5;
            initialTotal += 500.0;
            NearbyFuelLoadPlan second = NfFuelingCore.PlanNearbyLoad(groundUnits, capacityKg - tankKg, double.PositiveInfinity);
            Assert.Equal(4, second.requestedUnits);
            Assert.Equal(4, second.movedUnits);
            Assert.Equal(0, second.shortfallUnits);
            groundUnits -= second.movedUnits;
            tankKg += second.kgMoved;
            Assert.Equal(1000.0, tankKg, 6);
            Assert.Equal(1, groundUnits);
            Assert.Equal(initialTotal, tankKg + groundUnits * 100.0, 6);
            Assert.Equal(1100.0, tankKg + groundUnits * 100.0, 6);

            // 自动加注按预算分步：罐空 1000kg 容量、附近 10 单位、每步 250kg ⇒ 每步 2 单位，5 步装满
            int g = 10;
            double t = 0.0;
            int steps = 0;
            while (t < 1000.0 - 1e-9 && steps < 20)
            {
                NearbyFuelLoadPlan step = NfFuelingCore.PlanNearbyLoad(g, 1000.0 - t, 250.0);
                g -= step.movedUnits;
                t += step.kgMoved;
                steps++;
            }
            Assert.Equal(5, steps);
            Assert.Equal(1000.0, t, 6);
            Assert.Equal(0, g);
            Assert.Equal(1000.0, t + g * 100.0, 6);
        }

        [Fact]
        public void SimpleFuel_Return_WholeUnits_ResidueStaysInTank_NoRoundingUp()
        {
            // 罐内 1250kg：回输全部 ⇒ 只能放回 12 整单位（1200kg），余 50kg 零头留罐
            Assert.Equal(12, NfFuelingCore.ReturnableWholeUnits(1250.0, 20_000.0));
            Assert.Equal(50.0, 1250.0 - 12 * 100.0, 6);
            // 请求 150kg ⇒ 只回 1 单位（100kg），余 1150kg（不四舍五入到 2 单位）
            Assert.Equal(1, NfFuelingCore.ReturnableWholeUnits(1250.0, 150.0));
            // 请求 <100kg ⇒ 0 单位（不能向上取整刷出 1 单位）
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(1250.0, 50.0));
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(1250.0, 99.0));
            // 罐内 <100kg ⇒ 0 单位；零头 forever 留罐（不能“凑整”）
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(50.0, 20_000.0));
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(99.0, 20_000.0));
            // 罐内 0 / 负 / NaN ⇒ 0
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(0.0, 20_000.0));
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(-5.0, 20_000.0));
            Assert.Equal(0, NfFuelingCore.ReturnableWholeUnits(double.NaN, 20_000.0));
            // 罐内 25,000kg、请求 20,000kg ⇒ 200 单位（20,000kg），余 5,000kg
            Assert.Equal(200, NfFuelingCore.ReturnableWholeUnits(25000.0, 20_000.0));
            // 无限请求 ⇒ 罐内整单位全部
            Assert.Equal(12, NfFuelingCore.ReturnableWholeUnits(1250.0, double.PositiveInfinity));

            // 守恒模拟：罐内 1250kg → 地面 1200kg + 罐内 50kg；再回输 0 单位（不足 100kg 留在罐内），绝不刷成 1300
            double tankKg = 1250.0;
            int groundUnits = 0;
            double initialTotal = tankKg + groundUnits * 100.0;
            int units = NfFuelingCore.ReturnableWholeUnits(tankKg, 20_000.0);
            int returned = 0;
            int expectUnits = units;
            while (returned < expectUnits)
            {
                int chunk = Math.Min(expectUnits - returned, 150);
                returned += chunk;
            }
            groundUnits += returned;
            tankKg -= returned * 100.0;
            Assert.Equal(12, returned);
            Assert.Equal(1200.0, groundUnits * 100.0, 6);
            Assert.Equal(50.0, tankKg, 6);
            Assert.Equal(initialTotal, tankKg + groundUnits * 100.0, 6);

            int again = NfFuelingCore.ReturnableWholeUnits(tankKg, 20_000.0);
            Assert.Equal(0, again);
            groundUnits += again;
            tankKg -= again * 100.0;
            Assert.Equal(50.0, tankKg, 6);
            Assert.Equal(1250.0, tankKg + groundUnits * 100.0, 6);
        }

        [Fact]
        public void SimplePad_Routing_NeverUsesStores_AndIntegratedTankIsRecognized()
        {
            // 路由纯核：Simple→附近松散物品；Orbital→原储罐。Simple 路径绝不调用 StoresForPad / PumpFuel。
            Assert.Equal(FuelSourceRoute.NearbyItems, NfFuelingCore.RouteForPad(isSimple: true));
            Assert.Equal(FuelSourceRoute.Stores, NfFuelingCore.RouteForPad(isSimple: false));

            // 回归守卫：Simple 实现文件不引用储罐查找；服务层按 RouteForPad(pad.IsSimple) 分支
            string root = RepoRoot();
            string simpleSource = File.ReadAllText(Path.Combine(root, "Source", "NFexp", "Ground", "FuelingBridge.Simple.cs"));
            Assert.DoesNotContain("StoresForPad", simpleSource);
            Assert.DoesNotContain("PumpFuel(", simpleSource);
            Assert.DoesNotContain("DrainToStores(", simpleSource);
            string serviceSource = File.ReadAllText(Path.Combine(root, "Source", "NFexp", "Ground", "AerospaceGroundService.cs"));
            Assert.Contains("RouteForPad(pad.IsSimple)", serviceSource);
            Assert.Contains("PumpNearbyFuel(", serviceSource);
            Assert.Contains("DrainToNearby(", serviceSource);
            Assert.Contains("LoadNearbyFuelNow(", serviceSource);
            Assert.Contains("ReturnNearbyFuelNow(", serviceSource);
            Assert.Contains("NearbyFuelStatus(", serviceSource);

            // 整合件 tank 判定：只看“容量>0 且化学推进剂”，不看 category
            Assert.True(NfFuelingCore.IsChemicalTankPart("PF_Propellant_Chemical", 10000f));
            Assert.True(NfFuelingCore.IsChemicalTankPart("PF_Propellant_Chemical", 1000f));
            Assert.False(NfFuelingCore.IsChemicalTankPart("PF_Propellant_Chemical", 0f));
            Assert.False(NfFuelingCore.IsChemicalTankPart("PF_Propellant_Chemical", -1f));
            Assert.False(NfFuelingCore.IsChemicalTankPart("PF_Propellant_Hydrogen", 10000f));
            Assert.False(NfFuelingCore.IsChemicalTankPart("", 10000f));

            // FuelingBridge.ChemicalTankCapacityKgOf：单件探空试验段（category=thruster + tank 走 presets）识别为 10t 化学罐
            var integrated = new ShipPartDef
            {
                defName = "Test_SoundingVehicle", category = "thruster", propellantDefName = "PF_Propellant_Chemical",
                tankCapacityKg = 10000f, presets = new List<PartComponentPreset> { TankPreset(10000f) }
            };
            Assert.Equal(10000f, FuelingBridge.ChemicalTankCapacityKgOf(integrated));
            // 不应把 def.tankCapacityKg 与 preset 容量相加（同一物理罐只登记一次）
            Assert.Equal(10000f, FuelingBridge.ChemicalTankCapacityKgOf(integrated), 3);

            // 普通 tank 件仍识别；非化学推进剂不登记；presets-only 容量（def 字段未写）兜底识别
            var tank = new ShipPartDef { defName = "Test_Tank", category = "tank", propellantDefName = "PF_Propellant_Chemical", tankCapacityKg = 100000f };
            Assert.Equal(100000f, FuelingBridge.ChemicalTankCapacityKgOf(tank));
            var hydrogen = new ShipPartDef { defName = "Test_H2", category = "tank", propellantDefName = "PF_Propellant_Hydrogen", tankCapacityKg = 20000f };
            Assert.Equal(0f, FuelingBridge.ChemicalTankCapacityKgOf(hydrogen));
            var presetOnly = new ShipPartDef
            {
                defName = "Test_PresetOnly", category = "thruster", propellantDefName = "PF_Propellant_Chemical",
                tankCapacityKg = 0f, presets = new List<PartComponentPreset> { TankPreset(600f) }
            };
            Assert.Equal(600f, FuelingBridge.ChemicalTankCapacityKgOf(presetOnly));
            Assert.Equal(0f, FuelingBridge.ChemicalTankCapacityKgOf(null));
        }

        [Fact]
        public void SoundingPreset_IsSingleIntegratedPart_AndHasEnoughDeltaVFor100km()
        {
            // 2026-12-28 架构调整（lead）：探空改用单件 DMSNF_SoundingVehicle（category=thruster + presets 罐/载荷舱/控制核心），
            // 避免 PFL 多 part 无图编队触地一律残骸；不再用 4 件套。原 4 件套预算：干重 1.4t、燃料 1.0t、ideal Δv≈1532.5 m/s、
            // TWR(湿)=30、重力损失 40 m/s，到 100km 需 1252.45 m/s，仅余 ~240 m/s 阻力预算（真空顶点约 151km）——偏紧。
            RocketDesignSpec design = FirstFlightPreset.BuildSounding();
            Assert.Single(design.parts);
            DesignPartSpec entry = design.parts[0];
            Assert.Equal(FirstFlightPreset.PartSoundingVehicle, entry.defName);
            Assert.Equal("thruster", entry.category);
            Assert.Equal(1, entry.quantity);
            Assert.Equal(1, entry.parallelCount);
            Assert.Equal(0, entry.stageId);

            XElement def = LoadNfexpShipPart(FirstFlightPreset.PartSoundingVehicle);
            Assert.Equal("thruster", (string?)def.Element("category"));
            double dry = double.Parse((string)def.Element("massKg")!, System.Globalization.CultureInfo.InvariantCulture);
            double ve = double.Parse((string)def.Element("exhaustVelocity")!, System.Globalization.CultureInfo.InvariantCulture);
            double flow = double.Parse((string)def.Element("massFlowRate")!, System.Globalization.CultureInfo.InvariantCulture);
            double tankCap = double.Parse((string)def.Element("tankCapacityKg")!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(1800.0, dry, 6);
            Assert.Equal(3000.0, ve, 6);
            Assert.Equal(200.0, flow, 6);
            Assert.Equal(10000.0, tankCap, 6); // 10t 罐 = 100 单位 Chemfuel
            Assert.Equal(100.0, NfFuelingCore.KgToUnits(tankCap), 6);
            Assert.Equal(200, int.Parse((string)def.Element("assemblyCost")!.Element("Steel")!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(8, int.Parse((string)def.Element("assemblyCost")!.Element("ComponentIndustrial")!, System.Globalization.CultureInfo.InvariantCulture));
            List<XElement> presets = def.Element("presets")!.Elements("li").ToList();
            Assert.Contains(presets, p => (string?)p.Element("typeId") == "PropellantTankComponentData");
            Assert.Contains(presets, p => (string?)p.Element("typeId") == "PayloadBayComponentData");
            Assert.Contains(presets, p => (string?)p.Element("typeId") == "ControlCoreComponentData");
            XElement tankPreset = presets.Single(p => (string?)p.Element("typeId") == "PropellantTankComponentData");
            Assert.Equal("10000", (string?)tankPreset.Element("parameters")!.Elements("li").Single(x => (string?)x.Element("key") == "capacityKg").Element("value"));

            // 单件干重 1800kg + 科学载荷 100kg + 满罐 10,000kg = 11,900kg；推力 = 3000×200 = 600kN；g=8
            double thrust = ve * flow;
            RocketMassEstimate mass = NfFuelingCore.Estimate(dry, 100.0, tankCap, thrust, ve, 8.0);
            Assert.Equal(11900.0, mass.totalMassKg, 6);
            Assert.Equal(600000.0, mass.thrustN, 6);
            Assert.Equal(600000.0 / (11900.0 * 8.0), mass.twr, 9);
            Assert.InRange(mass.twr, 6.25, 6.35); // ≈6.3025，远大于 1
            Assert.InRange(mass.idealDeltaV, 5450.0, 5550.0); // ≈5504.05 m/s

            // Earth：R=5,000,000 m、GM=2e14、大气顶 100,000 m
            double g0 = 2e14 / (5_000_000.0 * 5_000_000.0);
            Assert.Equal(8.0, g0, 9);
            double requiredTo100km = NfFuelingCore.VacuumDeltaVToReachRadius(2e14, 5_000_000.0, 5_100_000.0);
            Assert.InRange(requiredTo100km, 1250.0, 1255.0); // ≈1252.45 m/s（真空、无损失下界）
            Assert.True(mass.idealDeltaV - requiredTo100km > 4000.0, "单件探空试验段理想 Δv 应对 100km 大气顶有充足余量");
            // 满罐全烧的重力损失上界（g0 × 燃尽 50s = 400 m/s）；扣掉后仍余 >4000 m/s 可用于姿态/阻力/着陆制动。
            double fullBurnSeconds = tankCap / flow;
            double fullBurnGravityLoss = g0 * fullBurnSeconds;
            Assert.Equal(50.0, fullBurnSeconds, 6);
            Assert.Equal(400.0, fullBurnGravityLoss, 6);
            Assert.True(mass.idealDeltaV - fullBurnGravityLoss - requiredTo100km > 3800.0);

            // 高度估算：上升段预算 2600 m/s（SoundingFlightService.AscentBurnDvBudget，控制器提前关机）从地表静止的理想真空顶点
            double ascentBudget = NFexp.Launch.SoundingFlightService.AscentBurnDvBudget;
            Assert.InRange(ascentBudget, 2400.0, 2800.0);
            double apogeeAtBudget = NfFuelingCore.VacuumApogeeAltitude(2e14, 5_000_000.0, ascentBudget);
            Assert.True(apogeeAtBudget > 100_000.0 + NFexp.Launch.SoundingFlightService.ApogeeMarginMeters,
                "2600 m/s 上升预算的真空顶点应超过大气顶 + 30km 余量（实际约 461km）");
            Assert.InRange(apogeeAtBudget, 440_000.0, 480_000.0);
            // 出大气层最小速度（真实下界）反算：以 1252.45 m/s 出发的真空顶点恰为 100km；用理想 Δv 则远超
            double apogeeAtIdeal = NfFuelingCore.VacuumApogeeAltitude(2e14, 5_000_000.0, mass.idealDeltaV);
            Assert.True(apogeeAtIdeal > 2_000_000.0);
            Assert.Equal(0.0, NfFuelingCore.VacuumDeltaVToReachRadius(2e14, 5_000_000.0, 5_000_000.0));
        }

        [Fact]
        public void SimpleFuel_ResultSummaries_ReportShortfallAndRemainingStock()
        {
            // “不足时明确报缺多少”：Summary 必须直接说还缺几单位/kg（UI 可直接显示）
            var load = new SimpleFuelLoadResult
            {
                ok = true, requestedUnits = 10, unitsMoved = 6, kgAdded = 600f, kgRequested = 1000f,
                shortfallUnits = 4, shortfallKg = 400f, tankActualKgAfter = 600f, tankCapacityKg = 1000f,
                nearbyUnitsAfter = 0, nearbyKgAfter = 0f, nearbyStacksAfter = 0, capacityResidueKg = 0f
            };
            Assert.Contains("还缺 4 单位（400 kg）", load.Summary);
            Assert.Contains("已装入 6 单位（600 kg）", load.Summary);
            Assert.Contains("附近剩余 0 单位", load.Summary);
            // 零头容量单列（free=150 ⇒ 1 单位 100kg，余 50kg 不能四舍五入）
            var residue = new SimpleFuelLoadResult
            {
                ok = true, requestedUnits = 1, unitsMoved = 1, kgAdded = 100f, kgRequested = 100f,
                tankActualKgAfter = 100f, tankCapacityKg = 250f, capacityResidueKg = 150f,
                nearbyUnitsAfter = 0, nearbyKgAfter = 0f, nearbyStacksAfter = 0
            };
            Assert.Contains("不足 1 整单位", residue.Summary);
            // 已满：不报缺口
            var full = new SimpleFuelLoadResult
            {
                ok = true, requestedUnits = 0, unitsMoved = 0, kgAdded = 0f, tankActualKgAfter = 1000f, tankCapacityKg = 1000f,
                nearbyUnitsAfter = 5, nearbyKgAfter = 500f, nearbyStacksAfter = 1
            };
            Assert.Contains("罐容已满", full.Summary);
            // 失败：直接把 reason 作为 Summary
            Assert.Equal("缺少地图/订单，无法从附近装入化合燃料。", new SimpleFuelLoadResult { ok = false, reason = "缺少地图/订单，无法从附近装入化合燃料。" }.Summary);

            // 剩余库存显示：附近 X 单位、罐内 A/B kg、装满还需 U、附近还缺 V
            var status = new SimpleFuelStatus
            {
                ok = true, isSimplePad = true, nearbyUnits = 6, nearbyStacks = 2, nearbyKg = 600f,
                tankActualKg = 0f, tankCapacityKg = 1000f, tankFreeKg = 1000f,
                wholeUnitsToFill = 10, missingUnits = 4, missingKg = 400f, capacityResidueKg = 0f, autoFuel = true
            };
            Assert.Contains("附近化合燃料：6 单位 / 600 kg（2 堆，半径 30 格）", status.Summary);
            Assert.Contains("罐内 0/1000 kg，装满还需 10 单位（1000 kg）", status.Summary);
            Assert.Contains("附近还缺 4 单位（400 kg）", status.Summary);
            Assert.Contains("自动装料=开", status.Summary);
        }

        [Fact]
        public void PropellantStore_IntakeEnabled_DefaultsTrue_AndRespectsForbidden()
        {
            // 2026-12-28 修复：intakeEnabled 旧默认 false 会让 CollectStores 永远跳过新造储罐；
            // 新实例必须默认开启（Scribe 旧档/新档默认值均 true），仍可按设置关闭或跳过 forbidden 物品。
            var store = new CompPropellantStore();
            Assert.True(store.intakeEnabled);
            Assert.True(store.CanCollect(forbidden: false));
            Assert.False(store.CanCollect(forbidden: true));
            store.intakeEnabled = false;
            Assert.False(store.CanCollect(forbidden: false));
        }
    }
}
