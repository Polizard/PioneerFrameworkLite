using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// B1 Group 气动表缓存判据：单 part 无 Map 的 useAeroTable 组按 GeometryVersion 烘焙；
    /// 几何变化重烘；多 part 置位 ⇒ 表无效（失败，不退回 T1）。
    /// </summary>
    public class AeroTableCacheTests
    {
        private static (SpaceAiRuntimeTestHost Host, SpaceEntityGroup Group, SpaceEntity Entity, SpacePart Part) Ship()
        {
            var host = new SpaceAiRuntimeTestHost();
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = false,
                useAeroTable = true,
            };
            host.Space.RegisterGroup(group);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            var part = new SpacePart
            {
                partId = 1, defName = "PF_B1_Test", positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(4, 2, 10), hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            return (host, group, entity, part);
        }

        private static AeroPartDef WingAeroDef(bool controlSurface = false)
        {
            var airfoil = new AirfoilDef
            {
                defName = "PF_B2a_Airfoil", label = "test", slices = new List<AirfoilMachSlice>(),
            };
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var points = new List<AirfoilPoint>();
                for (int a = -180; a <= 180; a += 10)
                    points.Add(new AirfoilPoint { alphaDeg = a, cl = 0.1f * a, cd = 0.02f });
                airfoil.slices.Add(new AirfoilMachSlice
                {
                    mach = (float)mach, clDeflectPerRadian = controlSurface ? 4f : 0f, points = points,
                });
            }
            var surface = new AeroSurfaceDef
            {
                kind = controlSurface ? AeroSurfaceKind.ControlSurface : AeroSurfaceKind.Wing,
                channel = controlSurface ? AeroControlChannel.Pitch : AeroControlChannel.None,
                positionY = 1f, spanMeters = 10f, areaSquareMeters = 10f,
                maxDeflectionDeg = controlSurface ? 25f : 0f,
                deflectionRateDegPerSec = controlSurface ? 60f : 0f,
                actuatorTorqueNm = controlSurface ? 5000f : 0f,
                airfoil = airfoil,
            };
            return new AeroPartDef
            {
                defName = "PF_B2a_AeroPart", label = "test",
                surfaces = new List<AeroSurfaceDef> { surface },
            };
        }

        private static void Prepare(SpaceAiRuntimeTestHost host)
        {
            var method = AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables");
            Assert.NotNull(method);
            method!.Invoke(host.Space, null);
        }

        [Fact]
        public void SinglePart_TableBakes_AndRebakesOnGeometryVersion()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                Prepare(host);
                Assert.NotNull(group.aeroTable);
                Assert.True(group.aeroTable!.hasGeometry);
                Assert.Equal(group.GeometryVersion, group.aeroTableGeometryVersion);
                Assert.Equal(0.35 * 4 * 2, group.aeroTable.DragAlphaValue(6, 0), 12);   // 前向 CdA = x*y

                // 改物理盒 → P0-4 几何事件 → 表按新版本重烘。
                part.boundsSizeShip = new DVector3(10, 2, 4);
                part.NotifyGeometryChanged();
                int v = group.GeometryVersion;
                Prepare(host);
                Assert.Equal(v, group.aeroTableGeometryVersion);
                Assert.Equal(0.35 * 10 * 2, group.aeroTable!.DragAlphaValue(6, 0), 12);
            }
        }

        [Fact]
        public void AeroDef_SinglePart_AutoSelectsT2AndBakesWing()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                part.aeroDef = WingAeroDef();
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                // 体轴 α=-10° ⇒ 局部 +10° ⇒ CL=+1.0；面积 10 ⇒ L/q=10（盒无升力）。
                Assert.Equal(10.0, group.aeroTable!.LiftAlphaValue(5, 0), 9);
                Assert.True(group.aeroTable.LongMomentXValue(5, 0) > 0.0);
            }
        }

        [Fact]
        public void AeroDef_ControlSurface_AutoT2AndFlightControl()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                part.aeroDef = WingAeroDef(controlSurface: true);
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                Assert.True(group.useFlightControl);
                Assert.Equal(2.4, group.aeroTable!.controlPitchRate, 6);   // 60°/s / 25°（float 数据）
            }
        }

        [Fact]
        public void FlightControl_ActualDeflectionRateLimitsAndClamps()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                part.aeroDef = WingAeroDef(controlSurface: true);
                Prepare(host);
                Assert.True(group.useFlightControl);

                var step = AccessTools.Method(typeof(SpaceGameComp), "StepFlightControl");
                Assert.NotNull(step);
                group.SetFlightControlCommand(new DVector3(1, 0, 0));
                step!.Invoke(host.Space, new object[] { 0.1 });
                Assert.Equal(0.24, group.flightControlActual.x, 6);
                step.Invoke(host.Space, new object[] { 0.1 });
                Assert.Equal(0.48, group.flightControlActual.x, 6);

                group.SetFlightControlCommand(DVector3.zero);
                for (int i = 0; i < 10; i++) step.Invoke(host.Space, new object[] { 0.1 });
                Assert.Equal(0.0, group.flightControlActual.x, 6);

                group.SetFlightControlCommand(new DVector3(1, 0, 0));
                for (int i = 0; i < 10; i++) step.Invoke(host.Space, new object[] { 0.1 });
                Assert.Equal(1.0, group.flightControlActual.x, 12);
            }
        }

        [Fact]
        public void AeroDef_Invalid_FailsInsteadOfFallingBack()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                part.aeroDefResolved = true;
                part.aeroDefInvalid = true;
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.Null(group.aeroTable);
            }
        }

        [Fact]
        public void MultiPart_Flagged_FailsInsteadOfFallingBack()
        {
            var (host, group, entity, _) = Ship();
            using (host)
            {
                Prepare(host);
                Assert.NotNull(group.aeroTable);

                var extra = new SpacePart
                {
                    partId = 2, defName = "PF_B1_Test2", positionShip = new DVector3(5, 0, 0),
                    boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
                };
                extra.AddComponent(new HullMassComponent { mass = 10f });
                Assert.True(entity.AddPart(extra));
                Prepare(host);
                Assert.Null(group.aeroTable);
                Assert.Equal(group.GeometryVersion, group.aeroTableGeometryVersion);
            }
        }
    }
}
