using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PioneerFramework.Celestial
{
    public interface ICelestialAtmosphereCompositionCapability
    {
        CelestialAtmosphereSample Sample(double altitudeMeters);
    }
    public sealed record CelestialAtmosphereSample(double PressurePascals, double DensityKilogramsPerCubicMeter,
        double OxygenPartialPressurePascals, double CarbonDioxidePartialPressurePascals, double TemperatureKelvin);
    public sealed record CelestialGasFraction(string Gas, double MoleFraction);
    public sealed record CelestialResolvedGasFraction(string Gas, double MoleFraction, double MolarMassKilogramsPerMole, double IsentropicIndex);
    public sealed partial class AtmosphereResolvedProperties
    {
        public const double GasConstant = 8.31446261815324;
        public double? PressurePascals { get; }
        public double? TemperatureKelvin { get; }
        public double? SurfaceGravityMetersPerSecondSquared { get; }
        /// <summary>P0-3：混合气体的比热比 γ（v1 密度-only 剖面没有热力学，恒 0）。</summary>
        public double IsentropicIndex { get; }
        /// <summary>P0-3：当地音速 (m/s)（等温模型；v1 密度-only 剖面恒 0，不伪造）。</summary>
        public double SoundSpeedMetersPerSecond { get; }
        public IReadOnlyList<CelestialGasFraction> Composition { get; } = Array.Empty<CelestialGasFraction>();
        public IReadOnlyList<CelestialResolvedGasFraction> ResolvedComposition { get; } = Array.Empty<CelestialResolvedGasFraction>();
        private readonly double oxygenFraction;
        private readonly double carbonDioxideFraction;
        public static double MolarMass(string gas) => CelestialAtmosphereGasRegistry.Global.TryGetMolarMass(gas, out double mass) ? mass :
            throw new ArgumentException("UnknownAtmosphereGas: " + gas);
        public static double IsentropicIndexOf(string gas) => CelestialAtmosphereGasRegistry.Global.TryGetIsentropicIndex(gas, out double gamma) ? gamma :
            throw new ArgumentException("UnknownAtmosphereGas: " + gas);
        private static CelestialResolvedGasFraction[] ResolveComposition(IReadOnlyList<CelestialGasFraction> composition)
        {
            if (composition == null || composition.Any(item => item == null)) throw new ArgumentException("InvalidAtmosphereComposition");
            return composition.Select(item => new CelestialResolvedGasFraction(item.Gas, item.MoleFraction, MolarMass(item.Gas), IsentropicIndexOf(item.Gas))).ToArray();
        }
        public static double ValidateComposition(IReadOnlyList<CelestialGasFraction> composition) => ValidateResolvedComposition(ResolveComposition(composition));
        private static double ValidateResolvedComposition(IReadOnlyList<CelestialResolvedGasFraction> composition)
        {
            if (composition == null || composition.Count == 0 || composition.Any(item => item == null) ||
                composition.Select(item => item.Gas).Distinct(StringComparer.Ordinal).Count() != composition.Count)
                throw new ArgumentException("InvalidAtmosphereComposition");
            double sum = 0, mass = 0;
            foreach (var item in composition)
            {
                if (!CelestialAtmosphereGasRegistry.ValidId(item.Gas) || !double.IsFinite(item.MoleFraction) || item.MoleFraction < 0 || item.MoleFraction > 1 ||
                    !double.IsFinite(item.MolarMassKilogramsPerMole) || item.MolarMassKilogramsPerMole <= 0 ||
                    !double.IsFinite(item.IsentropicIndex) || item.IsentropicIndex <= 1.0)
                    throw new ArgumentException("InvalidAtmosphereComposition");
                sum += item.MoleFraction; mass += item.MolarMassKilogramsPerMole * item.MoleFraction;
            }
            if (Math.Abs(sum - 1) > 1e-12 || !double.IsFinite(mass) || mass <= 0) throw new ArgumentException("AtmosphereCompositionNotNormalized");
            return mass;
        }
        public AtmosphereResolvedProperties(string key, double pressurePascals, double temperatureKelvin,
            double topAltitude, double surfaceGravityMetersPerSecondSquared, IReadOnlyList<CelestialGasFraction> composition)
            : this(key, pressurePascals, temperatureKelvin, topAltitude, surfaceGravityMetersPerSecondSquared, ResolveComposition(composition)) { }
        private AtmosphereResolvedProperties(string key, double pressurePascals, double temperatureKelvin,
            double topAltitude, double surfaceGravityMetersPerSecondSquared, IReadOnlyList<CelestialResolvedGasFraction> composition)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            if (!double.IsFinite(pressurePascals) || pressurePascals < 0 || !double.IsFinite(temperatureKelvin) || temperatureKelvin <= 0 ||
                !double.IsFinite(topAltitude) || topAltitude <= 0 || !double.IsFinite(surfaceGravityMetersPerSecondSquared) || surfaceGravityMetersPerSecondSquared <= 0)
                throw new ArgumentException("InvalidPressureAtmosphere");
            double mass = ValidateResolvedComposition(composition);
            Key = key; PressurePascals = pressurePascals; TemperatureKelvin = temperatureKelvin; TopAltitude = topAltitude;
            SurfaceGravityMetersPerSecondSquared = surfaceGravityMetersPerSecondSquared;
            ResolvedComposition = Array.AsReadOnly(composition.ToArray());
            Composition = Array.AsReadOnly(composition.Select(item => new CelestialGasFraction(item.Gas, item.MoleFraction)).ToArray());
            oxygenFraction = composition.SingleOrDefault(item => item.Gas == "Oxygen")?.MoleFraction ?? 0;
            carbonDioxideFraction = composition.SingleOrDefault(item => item.Gas == "CarbonDioxide")?.MoleFraction ?? 0;
            Rho0 = pressurePascals * mass / (GasConstant * temperatureKelvin);
            ScaleHeight = GasConstant * temperatureKelvin / (mass * surfaceGravityMetersPerSecondSquared);
            if (!double.IsFinite(Rho0) || !double.IsFinite(ScaleHeight) || ScaleHeight <= 0) throw new ArgumentException("InvalidPressureAtmosphere");
            // P0-3：γ 来自气体表（冻结在 resolved 分率）；混合 Cv = Σ x_i·R/(γ_i−1)，γ = 1 + R/Cv，a = sqrt(γ·R·T/M)。
            double mixtureCv = 0;
            foreach (var item in composition) mixtureCv += item.MoleFraction * (GasConstant / (item.IsentropicIndex - 1.0));
            double mixtureGamma = mixtureCv > 0 ? 1.0 + GasConstant / mixtureCv : 0;
            double soundSpeed = Math.Sqrt(mixtureGamma * GasConstant * temperatureKelvin / mass);
            if (!double.IsFinite(mixtureGamma) || mixtureGamma <= 1.0 || !double.IsFinite(soundSpeed) || soundSpeed <= 0)
                throw new ArgumentException("InvalidPressureAtmosphere");
            IsentropicIndex = mixtureGamma;
            SoundSpeedMetersPerSecond = soundSpeed;
        }
        public CelestialAtmosphereSample Sample(double altitudeMeters)
        {
            if (!double.IsFinite(altitudeMeters)) throw new ArgumentOutOfRangeException(nameof(altitudeMeters));
            if (!PressurePascals.HasValue) throw new InvalidOperationException("AtmosphereCompositionUnavailable");
            double factor = altitudeMeters >= TopAltitude ? 0 : Math.Exp(-Math.Max(0, altitudeMeters) / ScaleHeight);
            double pressure = PressurePascals.Value * factor;
            return new(pressure, Rho0 * factor, pressure * oxygenFraction, pressure * carbonDioxideFraction, TemperatureKelvin!.Value);
        }
        private ReadOnlyMemory<byte> SerializePressure() => JsonSerializer.SerializeToUtf8Bytes(new PressureConfiguration(
            PressurePascals!.Value, TemperatureKelvin!.Value, TopAltitude, SurfaceGravityMetersPerSecondSquared!.Value, Rho0, ScaleHeight, ResolvedComposition));
        private sealed record PressureConfiguration(double PressurePascals, double TemperatureKelvin, double TopAltitude,
            double SurfaceGravityMetersPerSecondSquared, double Rho0, double ScaleHeight, IReadOnlyList<CelestialResolvedGasFraction> Composition);
        private static CelestialResult<AtmosphereResolvedProperties> DeserializePressure(string key, ReadOnlyMemory<byte> payload)
        {
            try
            {
                var data = CelestialResolvedJson.Read<PressureConfiguration>(payload);
                var properties = new AtmosphereResolvedProperties(key, data.PressurePascals, data.TemperatureKelvin,
                    data.TopAltitude, data.SurfaceGravityMetersPerSecondSquared, data.Composition);
                if (BitConverter.DoubleToInt64Bits(properties.Rho0) != BitConverter.DoubleToInt64Bits(data.Rho0) ||
                    BitConverter.DoubleToInt64Bits(properties.ScaleHeight) != BitConverter.DoubleToInt64Bits(data.ScaleHeight))
                    throw new ArgumentException("InconsistentResolvedAtmosphere");
                return CelestialResult.Ok(properties);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            { return CelestialResult.Reject<AtmosphereResolvedProperties>(new CelestialError("InvalidConfigurationPayload", CompKey: key, Detail: exception.Message)); }
        }
    }
}
