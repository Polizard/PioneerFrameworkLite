using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace PioneerFramework.Celestial
{
    /// <summary>
    /// 子模组显式声明可兼容的旧版密度剖面。只在飞行参数投影时读取固定的新版气体定义，
    /// 不重抽随机参数，不替换存档里的天体配置，也不为任意缺少热力学的天体猜测音速。
    /// </summary>
    public sealed class LegacyAtmosphereExtension : DefModExtension
    {
        public double rho0;
        public double scaleHeight;
        public double topAltitude;
        public double radiusMeters;
        public double gravitationalParameter;

        public bool TryBuildFlightProfile(AtmosphereResolvedProperties saved, IEnumerable<CelestialCompProperties> components,
            double radius, double gm, out AtmosphereProfile profile)
        {
            profile = default;
            if (saved.Version != 1 || saved.Rho0 != rho0 || saved.ScaleHeight != scaleHeight
                || saved.TopAltitude != topAltitude || radius != radiusMeters || gm != gravitationalParameter
                || !(radius > 0) || !(gm > 0)) return false;

            var air = components.OfType<CompProperties_Atmosphere>().FirstOrDefault(c => c.key == saved.Key);
            if (air?.pressurePascals?.value is not double pressure || air.temperatureKelvin?.value is not double temperature
                || air.topAltitude?.value != topAltitude || air.ConfigErrors().Any()) return false;
            var gases = air.composition.Select(item => new CelestialGasFraction(item.gas, item.moleFraction)).ToArray();
            profile = new AtmosphereResolvedProperties(saved.Key, pressure, temperature, topAltitude,
                gm / (radius * radius), gases).BuildProfile();
            return profile.HasThermodynamics;
        }
    }
}
