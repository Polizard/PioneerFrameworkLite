// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：c9003a3
using System;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    [StaticConstructorOnStartup]
    public static class CalendarAndSunPatch
    {

        static CalendarAndSunPatch()
        {
            Harmony harmony = new Harmony("com.pioneerframework.calendarandsun");

            var prefix = new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(GenDate_TicksAbs_Prefix));

            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.DayOfYear), [typeof(long), typeof(float)]), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.DayPercent), [typeof(long), typeof(float)]), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.HourInteger), [typeof(long), typeof(float)]), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.DayOfTwelfth), [typeof(long), typeof(float)]), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.Quadrum), [typeof(long), typeof(float)]), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.Year), [typeof(long), typeof(float)]), prefix: prefix);

            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.Season), [typeof(long), typeof(Vector2)]),
                prefix: new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(GenDate_Season_Prefix)));

            harmony.Patch(AccessTools.Method(typeof(GenDate), nameof(GenDate.DateReadoutStringAt), [typeof(long), typeof(Vector2)]),
                prefix: new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(GenDate_DateReadoutStringAt_Prefix)));

            // 殖民地 Map 光照
            harmony.Patch(AccessTools.Method(typeof(GenCelestial), nameof(GenCelestial.CurCelestialSunGlow), [typeof(Map)]),
                prefix: new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(CurCelestialSunGlow_Prefix)));

            // 殖民地 Map 太阳方向（GetLightSourceInfo → GenLocalDate.DayPercent(Map)）
            // 必须也使用天体自转周期，否则太阳位置和亮度不同步
            harmony.Patch(AccessTools.Method(typeof(GenLocalDate), nameof(GenLocalDate.DayPercent), [typeof(Map)]),
                prefix: new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(GenLocalDate_DayPercent_Map_Prefix)));

            // 世界地图太阳位置
            harmony.Patch(AccessTools.Method(typeof(GenCelestial), nameof(GenCelestial.CurSunPositionInWorldSpace)),
                prefix: new HarmonyMethod(typeof(CalendarAndSunPatch), nameof(CurSunPositionInWorldSpace_Prefix)));

            // 2026-10-15 反射清理：原先这里还要 AccessTools.Field 私有曲线 + AccessTools.Method 私有叶子
            //（CelestialSunGlowPercent）+ Delegate.CreateDelegate——现全部改走**就地移植**的 `PF_SunMath`，
            // 本类**不再有任何反射**（只剩 Harmony 补丁本身）。
            Log.Message("[PioneerFramework] Patched GenDate and GenCelestial for time scaling");
        }

        /// <summary>
        /// 时间倍速来源的缓存引用（2026-10-16 降成本）：原先每个 prefix **每次调用**都走
        /// `Current.Game?.GetComponent&lt;TimeScaleManager&gt;()`（组件表查）——而这些 prefix 全是
        /// **每帧多次**的热方法（日期读数 / 地图光照 / 太阳方向）。`GameComponentRef` 跨局自动失效、
        /// 命中后是纯字段读（见该类头注）。
        /// </summary>
        private static readonly GameComponentRef<TimeScaleManager> timeScaleRef = new();

        /// <summary>
        /// 日历 tick 缩放：始终使用 TimeScaleManager.GetDisplayTicksAbs()，
        /// 无论 Normal/Fast 模式，保证切换时间流速时数值连续。
        /// 始终以地球时间为准，不叠加天体自转缩放。
        /// </summary>
        private static long GetTimeScaledTicksAbs(long originalTicksAbs)
        {
            var timeScaleManager = timeScaleRef.Get();
            return (timeScaleManager != null)
                ? (long)timeScaleManager.GetDisplayTicksAbs()
                : originalTicksAbs;
        }

        /// <summary>
        /// 时间倍速 + 天体自转周期缩放（太阳光用）。
        /// dayLengthSource: 天体自转周期来源。传 null 则使用当前选中天体 layer。
        /// </summary>
        private static long GetCelestialScaledTicksAbs(float? dayLengthSource = null)
        {
            var timeScaleManager = timeScaleRef.Get();
            long ticksAbs = (timeScaleManager != null)
                ? (long)timeScaleManager.GetDisplayTicksAbs()
                : Find.TickManager.TicksAbs;

            float dayLength = dayLengthSource ?? CelestialBodyLayerManager.GetCurrentDayLength();
            if (Math.Abs(dayLength - 60000f) > 10f)
            {
                ticksAbs = (long)(ticksAbs * (60000.0 / dayLength));
            }

            return ticksAbs;
        }
        private static double GetCelestialDisplayTicksAbs() => timeScaleRef.Get()?.GetDisplayTicksAbs() ?? Find.TickManager?.TicksAbs ?? 0;

        public static bool GenDate_TicksAbs_Prefix(ref long absTicks)
        {
            absTicks = GetTimeScaledTicksAbs(absTicks);
            return true;
        }

        public static bool GenDate_Season_Prefix(ref long absTicks, ref Vector2 longLat)
        {
            absTicks = GetTimeScaledTicksAbs(absTicks);
            return true;
        }

        public static bool GenDate_DateReadoutStringAt_Prefix(ref long absTicks, ref Vector2 location)
        {
            absTicks = GetTimeScaledTicksAbs(absTicks);
            return true;
        }

        /// <summary>
        /// 殖民地 Map 光照：绕过 GenDate 链路，直接用天体缩放 ticks 调用**就地移植**的太阳叶子函数
        /// （<see cref="PF_SunMath.SunGlowPercent"/>）。避免 GenDate_TicksAbs_Prefix 覆盖掉天体自转缩放后的 tick 值。
        /// </summary>
        public static bool CurCelestialSunGlow_Prefix(Map map, ref float __result)
        {
            if (map == null || map.Tile < 0) return true;
            if (Megastructures.SurfaceEnvironmentBridge.TrySunGlow(map.Tile.Layer,out float artificialSunGlow))
            {
                __result = artificialSunGlow;
                return false;
            }

            // 2026-11-23：物理光照（v2）直接用已缓存的地表样本；与 GetLightSourceInfo / GenLocalDate 共用同一份。
            if (Celestial.CelestialPlanetEnvironmentHooks.TrySample(map.Tile, out var physical) && physical.UsesCommittedLight)
            {
                __result = (float)Math.Clamp(physical.SunGlow, 0, 1);
                return false;
            }

            // 1221 新瓦片坐标适配（离球面瓦片安全）；物理光照 v2 快路径以当前分支（Aero/master）为准。
            Vector2 naturalLongLat = Celestial.CelestialTileCoordinates.LongLat(map.Tile);
            if (Celestial.CelestialEnvironmentBridge.TryEvaluate(map.Tile.Layer,
                new(GetCelestialDisplayTicksAbs(), naturalLongLat.x, naturalLongLat.y, map.Biome.defName), out var natural))
            {
                __result = natural.SunGlow;
                return false;
            }

            // 用 Map 所在 tile 的天体自转周期，而非当前查看的星球
            float dayLength = CelestialBodyLayerManager.GetDayLengthForMap(map);
            long celestialTicks = GetCelestialScaledTicksAbs(dayLength);
            Vector2 longLat = Celestial.CelestialTileCoordinates.LongLat(map.Tile);

            // 绕过 GenDate：等价于 GenDate.DayPercent / GenDate.DayOfYear
            // DayPercent = PositiveMod(adjustedTicks, 60000) / 60000f (fractional part of days)
            // DayOfYear  = PositiveModRemap(adjustedTicks, 60000, 60)    (0-based, 0~59)
            double adjustedTicks = (double)celestialTicks + (double)(longLat.x / 360f * 60000f);
            double days = adjustedTicks / 60000.0;

            // fractional part (safe for negative)
            float dayPercent = (float)(((days % 1.0) + 1.0) % 1.0);
            // 0-based day of year (0~59), matching GenDate.DayOfYear convention
            int dayOfYear = (int)(((Math.Floor(days) % 60.0) + 60.0) % 60.0);

            // 2026-10-15 反射清理：改走就地移植的叶子（PF_SunMath）。
            // ⚠ 不能改调公开的 `GenCelestial.CelestialSunGlow(Map, int)`——它内部再入
            //   `GenDate.DayOfYear/DayPercent`，而那两个正是本类打了"时间刻度替换"补丁的方法
            //   ⇒ 会被二次替换、算出错值（这正是当年要反射拿私有叶子的原因）。
            __result = PF_SunMath.SunGlowPercent(longLat.y, dayOfYear, dayPercent);
            return false;
        }

        /// <summary>
        /// GenLocalDate.DayPercent(Map) 的 Prefix。
        /// GetLightSourceInfo 通过此方法获取太阳方向，必须也使用天体自转周期，
        /// 否则太阳位置（方向）和亮度（glow）不同步，导致光源在太阳/月亮模式间跳变。
        /// </summary>
        public static bool GenLocalDate_DayPercent_Map_Prefix(Map map, ref float __result)
        {
            if (map == null || map.Tile < 0) return true;
            if (Megastructures.SurfaceEnvironmentBridge.TryDayPercent(map.Tile.Layer,out float artificialDayPercent))
            {
                __result = artificialDayPercent;
                return false;
            }

            // 1221 新瓦片坐标适配；保留当前分支的物理光照 v2 快路径。
            Vector2 naturalLongLat = Celestial.CelestialTileCoordinates.LongLat(map.Tile);
            // 2026-11-23：v2（物理光照）的地图太阳方向必须跟物理姿态，而不是日历相位。
            // TrySample 自带按 (world, layer, tile, 显示时刻) 的缓存，和 GetLightSourceInfo 复用同一份样本。
            if (Celestial.CelestialPlanetEnvironmentHooks.TrySample(map.Tile, out var physical) && physical.UsesCommittedLight)
            {
                __result = (float)physical.DayPercentAt(naturalLongLat.x, naturalLongLat.y);
                return false;
            }
            if (Celestial.CelestialEnvironmentBridge.TryEvaluate(map.Tile.Layer,
                new(GetCelestialDisplayTicksAbs(), naturalLongLat.x, naturalLongLat.y, map.Biome.defName), out var natural))
            {
                __result = natural.DayPercent;
                return false;
            }

            float dayLength = CelestialBodyLayerManager.GetDayLengthForMap(map);
            if (Math.Abs(dayLength - 60000f) <= 10f) return true; // Earth，走原版

            // 2026-11-23：这里曾经在 GetCelestialScaledTicksAbs(dayLength) 之后又乘一次
            // 60000/dayLength（二次缩放 ⇒ 太阳方向周期 = dayLength²/60000，与亮度的 dayLength 不同步）。
            // 现在与 CurCelestialSunGlow 共用 PF_SunMath.EvaluateCycle，缩放只发生一次。
            __result = PF_SunMath.EvaluateCycle(GetCelestialDisplayTicksAbs(), dayLength, naturalLongLat.x).DayPercent;
            return false;
        }

        /// <summary>
        /// 世界地图太阳位置：统一使用 physicsTick + 天体自转周期计算，
        /// 不经过 GenDate（避免 GenDate 补丁再次缩放 TimeScaleManager）。
        /// </summary>
        public static bool CurSunPositionInWorldSpace_Prefix(ref Vector3 __result)
        {
            if (Celestial.CelestialEnvironmentBridge.TrySample(PlanetLayer.Selected,
                new(GetCelestialDisplayTicksAbs(), 0, 0), out var physical) && physical.UsesCommittedLight)
            {
                __result = new Vector3((float)physical.SunEast, (float)physical.SunNorth, (float)-physical.SunUp);
                return false;
            }
            if (Celestial.CelestialEnvironmentBridge.TryEvaluate(PlanetLayer.Selected,
                new(GetCelestialDisplayTicksAbs(), 0, 0), out var natural))
            {
                __result = PF_SunMath.SunPositionUnmodified(natural.DayOfYearFraction, natural.DayPercent, new Vector3(0f, 0f, -1f), 0f);
                return false;
            }
            long scaledTicks = GetCelestialScaledTicksAbs();
            double days = (double)scaledTicks / 60000.0;

            // 绕过 GenDate 直接计算（避免被 GenDate_TicksAbs_Prefix 二次缩放）
            // dayPercent = fractional_part(days), matching GenDate.DayPercent convention
            float dayPercent = (float)(((days % 1.0) + 1.0) % 1.0);
            // 使用等价于 GenDate.DayOfYear 的连续值（0-60），与 SunPositionUnmodified 兼容
            float dayOfYearF = (float)(((days % 60.0) + 60.0) % 60.0);

            // 2026-10-15 反射清理：等价于 vanilla `SunPositionUnmodified(dayOfYear, dayPercent, (0,0,-1), 0)`
            // 的一行调用（曲线与叶子数学都在 PF_SunMath 里就地移植，不再每帧读私有字段）。
            __result = PF_SunMath.SunPositionUnmodified(dayOfYearF, dayPercent, new Vector3(0f, 0f, -1f), 0f);
            return false;
        }
    }
}
