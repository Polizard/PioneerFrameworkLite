using System;
using System.Collections.Generic;
using System.Linq;

namespace PioneerFramework.Celestial
{
    /// <summary>
    /// Explicit stable gas identifiers. Registrations are append-only; each resolved atmosphere freezes its own
    /// molar masses and isentropic indices (γ). 2026-12-20 P0-3：γ 是气体表的一等字段 ——
    /// 缺 γ 的气体不能注册，也不允许在需要音速时默认 1.4（注册三参、无两参重载）。
    /// </summary>
    public sealed class CelestialAtmosphereGasRegistry
    {
        private readonly record struct GasEntry(double MolarMassKilogramsPerMole, double IsentropicIndex);

        private readonly object gate = new();
        private readonly Dictionary<string, GasEntry> gases = new(StringComparer.Ordinal) {
            // γ at standard conditions (diatomic ≈ 7/5, monatomic ≈ 5/3; CO2/CH4/H2O approximate).
            ["Nitrogen"] = new(.0280134, 1.4), ["Oxygen"] = new(.0319988, 1.4), ["CarbonDioxide"] = new(.0440095, 1.3),
            ["Argon"] = new(.039948, 1.667), ["Hydrogen"] = new(.00201588, 1.4), ["Helium"] = new(.004002602, 1.667),
            ["Methane"] = new(.0160425, 1.31), ["WaterVapor"] = new(.01801528, 1.33) };
        public static CelestialAtmosphereGasRegistry Global { get; } = new();
        internal static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsWhiteSpace);
        public CelestialResult<bool> Register(string stableId, double molarMassKilogramsPerMole, double isentropicIndex)
        {
            if (!ValidId(stableId) || !double.IsFinite(molarMassKilogramsPerMole) || molarMassKilogramsPerMole <= 0 ||
                !double.IsFinite(isentropicIndex) || isentropicIndex <= 1.0)
                return CelestialResult.Reject<bool>(new CelestialError("InvalidAtmosphereGasRegistration", Detail: stableId));
            lock (gate) return gases.TryAdd(stableId, new GasEntry(molarMassKilogramsPerMole, isentropicIndex)) ? CelestialResult.Ok(true) :
                CelestialResult.Reject<bool>(new CelestialError("DuplicateAtmosphereGas", Detail: stableId));
        }
        public bool TryGetMolarMass(string stableId, out double molarMassKilogramsPerMole)
        {
            lock (gate)
            {
                molarMassKilogramsPerMole = 0;
                if (!ValidId(stableId) || !gases.TryGetValue(stableId, out var entry)) return false;
                molarMassKilogramsPerMole = entry.MolarMassKilogramsPerMole;
                return true;
            }
        }
        public bool TryGetIsentropicIndex(string stableId, out double isentropicIndex)
        {
            lock (gate)
            {
                isentropicIndex = 0;
                if (!ValidId(stableId) || !gases.TryGetValue(stableId, out var entry)) return false;
                isentropicIndex = entry.IsentropicIndex;
                return true;
            }
        }
    }
}
