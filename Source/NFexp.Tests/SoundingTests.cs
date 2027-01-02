using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// 探空适配器纯逻辑回归（不启动游戏）：远地点公式（本次事故：误把半长轴当远地点）、
    /// 着陆制动速度剖面/命令加速度、单件探空试验段 Def 与预设、探空 Δv 预算。
    /// 真实物理飞行/落地/回收仍需实机验收（Unity + PFL 物理步）。
    /// </summary>
    public sealed class SoundingTests
    {
        private const double EarthRadius = 5_000_000.0;
        private const double EarthGm = 2.0e14;
        private const double EarthAtmoTop = 100_000.0;
        private const double EarthSurfaceG = EarthGm / (EarthRadius * EarthRadius);

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到仓库根");
        }

        [Fact]
        public void Apoapsis_UsesSemiMajorAxisTimesOnePlusEccentricity()
        {
            // 从 10 km 高度竖直向上 1367 m/s：能量恰好到达 R + 100 km + 30 km = 5130 km。
            double r0 = EarthRadius + 10_000.0;
            double target = EarthRadius + EarthAtmoTop + 30_000.0;
            double v = Math.Sqrt(2.0 * EarthGm * (1.0 / r0 - 1.0 / target));
            double apo = SoundingFlightService.ApoapsisRadius(new DVector3(r0, 0, 0), new DVector3(v, 0, 0), EarthGm);
            Assert.InRange(apo, target - 5_000.0, target + 5_000.0);
            // 旧错误公式 -GM/(2ε) = 半长轴 ≈ 2.56e6 + ... 会远小于目标（本例半长轴约 5.07e6？不，a 就在 r0..target 之间；
            // 关键是近垂直时 r_a ≈ 2a - r_p；用 a 当 r_a 会要求多烧近一倍能量）。用纯径向能量解复核 r_a 的解析值。
            // 近垂直 e≈1：r_a 应显著大于半长轴 a。
            double specific = 0.5 * v * v - EarthGm / r0;
            double a = -EarthGm / (2.0 * specific);
            Assert.True(apo > a * 1.5, $"apo={apo}, a={a}（远地点应≈2a）");
        }

        [Fact]
        public void Apoapsis_CircularOrbit_ReturnsRadius_AndEscapeReturnsInfinity()
        {
            double r = EarthRadius + 200_000.0;
            double vc = Math.Sqrt(EarthGm / r);
            double apo = SoundingFlightService.ApoapsisRadius(new DVector3(r, 0, 0), new DVector3(0, vc, 0), EarthGm);
            Assert.InRange(apo, r - 1.0, r + 1.0);
            double vEsc = Math.Sqrt(2.0 * EarthGm / r);
            Assert.Equal(double.PositiveInfinity, SoundingFlightService.ApoapsisRadius(new DVector3(r, 0, 0), new DVector3(0, vEsc, 0), EarthGm));
        }

        [Fact]
        public void SafeDescentSpeed_IsTouchdownSpeedAtGround_AndGrowsWithAltitude()
        {
            Assert.Equal(SoundingFlightService.TouchdownVerticalSpeedMps,
                SoundingFlightService.SafeDescentSpeed(0.0, 60.0, SoundingFlightService.TouchdownVerticalSpeedMps), 6);
            Assert.Equal(SoundingFlightService.TouchdownVerticalSpeedMps,
                SoundingFlightService.SafeDescentSpeed(30.0, 60.0, SoundingFlightService.TouchdownVerticalSpeedMps), 6);
            double low = SoundingFlightService.SafeDescentSpeed(1_000.0, 60.0, 12.0);
            double high = SoundingFlightService.SafeDescentSpeed(10_000.0, 60.0, 12.0);
            Assert.True(high > low);
            // 10 km、aBrake=60：sqrt(144 + 2*60*9960) ≈ 1093.6 m/s
            Assert.InRange(low, Math.Sqrt(144.0 + 120.0 * 960.0) - 1e-6, Math.Sqrt(144.0 + 120.0 * 960.0) + 1e-6);
        }

        [Fact]
        public void BrakeAccel_TracksProfile_AndClampsToAvailableNetAccel()
        {
            // 等于剖面速度 ⇒ 只给设计减速度；低于剖面 ⇒ 不制动；高于剖面 ⇒ 追加速差，但不超过 aNet。
            Assert.Equal(60.0, SoundingFlightService.BrakeAccel(-1000.0, 1000.0, 180.0, 60.0, 2.0), 6);
            Assert.Equal(10.0, SoundingFlightService.BrakeAccel(-900.0, 1000.0, 180.0, 60.0, 2.0), 6);
            Assert.Equal(0.0, SoundingFlightService.BrakeAccel(-500.0, 1000.0, 180.0, 60.0, 2.0), 6);
            Assert.Equal(180.0, SoundingFlightService.BrakeAccel(-1500.0, 1000.0, 180.0, 60.0, 2.0), 6);
            Assert.Equal(0.0, SoundingFlightService.BrakeAccel(-1000.0, 1000.0, 0.0, 60.0, 2.0), 6);
            Assert.Equal(60.0, SoundingFlightService.BrakeAccel(-1000.0, 1000.0, 180.0, 60.0, 0.0), 6);
        }

        [Fact]
        public void SoundingPreset_IsSingleIntegratedPart_WithTenTonChemicalTank()
        {
            var design = FirstFlightPreset.BuildSounding();
            Assert.Single(design.parts);
            Assert.Equal(FirstFlightPreset.PartSoundingVehicle, design.parts[0].defName);
            Assert.Equal("thruster", design.parts[0].category);
            Assert.Equal(1, design.parts[0].quantity);
            Assert.Equal(1, design.parts[0].parallelCount);

            string path = Path.Combine(RepoRoot(), "NFexp", "1.7", "Defs", "ShipParts", "NFexp_Sounding.xml");
            XDocument doc = XDocument.Load(path);
            XElement def = doc.Root!.Element("ShipPartDef")!;
            Assert.Equal("DMSNF_SoundingVehicle", (string?)def.Element("defName"));
            Assert.Equal("thruster", (string?)def.Element("category"));
            Assert.Equal("3000", (string?)def.Element("exhaustVelocity"));
            Assert.Equal("200", (string?)def.Element("massFlowRate"));
            Assert.Equal("10000", (string?)def.Element("tankCapacityKg"));
            Assert.Equal("1800", (string?)def.Element("massKg"));
            var presets = new List<string>();
            foreach (XElement p in def.Element("presets")!.Elements("li")) presets.Add((string?)p.Element("typeId") ?? "");
            Assert.Contains("PropellantTankComponentData", presets);
            Assert.Contains("PayloadBayComponentData", presets);
            Assert.Contains("ControlCoreComponentData", presets);
            // 单件 = PFL 安全着陆分支的前提（IsMultiPartShip = parts>1）；这也是不能用多件套的原因。
            // 由 Def 结构保证：无额外部件；运行时 DesignPartAssembler.BuildParts(includeCabin:false) 产出 1 件。
        }

        [Fact]
        public void SoundingFullTank_HasEnoughDeltaV_ForAtmosphereExitAndPoweredLanding()
        {
            double r0 = EarthRadius + SoundingFlightService.SpawnAltitudeMeters;
            double rApo = EarthRadius + EarthAtmoTop + SoundingFlightService.ApogeeMarginMeters;
            double dvToApo = Math.Sqrt(2.0 * EarthGm * (1.0 / r0 - 1.0 / rApo));
            double requiredIdeal = 2.3 * dvToApo + 450.0;
            RocketMassEstimate full = NfFuelingCore.Estimate(1800.0, 100.0, 10000.0, 600_000.0, 3000.0, EarthSurfaceG);
            Assert.True(full.twr > 1.0, $"TWR={full.twr}");
            Assert.True(full.idealDeltaV >= requiredIdeal,
                $"满罐理论Δv={full.idealDeltaV:F0} m/s 应 ≥ 探空最低预算 {requiredIdeal:F0} m/s（dvToApo={dvToApo:F0}）");
            // 不是满罐才能飞：6.5 t 也应满足最低预算（设计 §2.2“不要求满罐才能试飞，按实际性能评估”）。
            RocketMassEstimate partial = NfFuelingCore.Estimate(1800.0, 100.0, 6500.0, 600_000.0, 3000.0, EarthSurfaceG);
            Assert.True(partial.twr > 1.0);
            Assert.True(partial.idealDeltaV >= requiredIdeal,
                $"6.5t 理论Δv={partial.idealDeltaV:F0} 应 ≥ {requiredIdeal:F0}");
            // 6 t 及以下明确不够：含 PFL T2 气动阻力（CdA≈3.15）时离线模拟 6 t 仅到 ~112 km（勉强）且 5 t 仅 ~93 km；
            // 门槛留出余量，防止把最低量压得过低导致“出不了大气层/烧干”。
            RocketMassEstimate low = NfFuelingCore.Estimate(1800.0, 100.0, 6000.0, 600_000.0, 3000.0, EarthSurfaceG);
            Assert.True(low.idealDeltaV < requiredIdeal, $"6t 理论Δv={low.idealDeltaV:F0} 应低于最低预算 {requiredIdeal:F0}");
            RocketMassEstimate veryLow = NfFuelingCore.Estimate(1800.0, 100.0, 3000.0, 600_000.0, 3000.0, EarthSurfaceG);
            Assert.True(veryLow.idealDeltaV < requiredIdeal);
        }
    }
}