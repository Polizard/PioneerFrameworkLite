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
                useAeroTable = true, aeroInMediumThisStep = true,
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
                Assert.Equal(AeroTableSourceKind.SinglePartBox, group.aeroTableSourceKind);
                Assert.Equal(-1, group.aeroTableSourceId);
                Assert.Equal(-1, group.aeroTableSourceVersion);
                Assert.Equal(0.35 * 4 * 2, group.aeroTable.DragAlphaValue(6, 0), 12);   // 前向 CdA = x*y

                // 统一维护键：来源/版本未变 ⇒ 复用同一张表。
                var firstTable = group.aeroTable;
                Prepare(host);
                Assert.Same(firstTable, group.aeroTable);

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
        public void SinglePart_UnifiedSource_MatchesDirectBoxBuild_Bitwise()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                Prepare(host);
                Assert.NotNull(group.aeroTable);
                double cd = AeroShape.DefaultDragCoefficient;
                var b = part.boundsSizeShip;
                var box = new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                    cd * b.y * b.z, cd * b.x * b.z, cd * b.x * b.y);
                Assert.True(GroupAeroTable.TryBuild(in box, group.GeometryVersion, out var expected));
                Assert.NotNull(expected);

                DVector3[] velocities =
                {
                    new DVector3(0, 0, 10), new DVector3(0, 5, 10),
                    new DVector3(7, -3, 12), new DVector3(-4, 2, -9),
                };
                DQuaternion[] rotations =
                {
                    DQuaternion.identity, DQuaternion.AngleAxis(0.4, DVector3.up),
                };
                var com = new DVector3(0.1, -0.2, 0.3);
                foreach (var v in velocities)
                foreach (var r in rotations)
                {
                    Assert.True(expected!.TryEvaluate(v, r, 0.5, 340.0, 1000.0, 0.25, com, DVector3.zero,
                        out DVector3 ea, out DVector3 et));
                    Assert.True(group.aeroTable!.TryEvaluate(v, r, 0.5, 340.0, 1000.0, 0.25, com, DVector3.zero,
                        out DVector3 aa, out DVector3 at));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(ea.x), BitConverter.DoubleToInt64Bits(aa.x));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(ea.y), BitConverter.DoubleToInt64Bits(aa.y));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(ea.z), BitConverter.DoubleToInt64Bits(aa.z));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(et.x), BitConverter.DoubleToInt64Bits(at.x));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(et.y), BitConverter.DoubleToInt64Bits(at.y));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(et.z), BitConverter.DoubleToInt64Bits(at.z));
                }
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
                Assert.Equal(AeroTableSourceKind.SinglePartBox, group.aeroTableSourceKind);
            }
        }

        [Fact]
        public void MultiPart_Flagged_BuildsEnvelopeBoxInsteadOfFailing()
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
                // 2026-12-24 Phase1 A 方案：多 part 显式置位 = 整船包络盒（不再无条件失败）。
                Assert.NotNull(group.aeroTable);
                Assert.Equal(group.GeometryVersion, group.aeroTableGeometryVersion);
                Assert.False(group.aeroTable!.hasControlSurfaces);
                // 包络：x∈[-2,6](8)、y∈[-1,1](2)、z∈[-5,5](10) ⇒ 前向 CdA = 0.35·8·2 = 5.6。
                Assert.Equal(0.35 * 8.0 * 2.0, group.aeroTable.DragAlphaValue(6, 0), 9);
                Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                Assert.Equal(-1, group.aeroTableSourceId);
                Assert.Equal(-1, group.aeroTableSourceVersion);
            }
        }

        private static (SpaceEntityGroup group, SpaceEntity entity, SpacePart hull, SpacePart wingPart)
            MultiShip(SpaceAiRuntimeTestHost host, bool withControl, bool reverseOrder = false)
        {
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = false,
                useAeroTable = false, aeroDefCheckVersion = -1, aeroInMediumThisStep = true,
            };
            host.Space.RegisterGroup(group);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            var hull = new SpacePart
            {
                partId = 1, defName = "PF_B1_Hull", positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(4, 2, 6), hp = 100f,
            };
            hull.AddComponent(new HullMassComponent { mass = 1000f });
            var wingPart = new SpacePart
            {
                partId = 2, defName = "PF_B1_WingPart", positionShip = new DVector3(0, 0.6, 0),
                boundsSizeShip = new DVector3(12, 0.2, 2), hp = 100f,
                aeroDef = WingAeroDef(controlSurface: withControl),
            };
            wingPart.AddComponent(new HullMassComponent { mass = 50f });
            entity.SetParts(reverseOrder
                ? new List<SpacePart> { wingPart, hull }
                : new List<SpacePart> { hull, wingPart });
            host.Space.RegisterEntity(entity);
            return (group, entity, hull, wingPart);
        }

        [Fact]
        public void MultiPart_AeroDef_AutoSelectsT2_EnvelopeBoxAndWing()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, _, _, _) = MultiShip(host, withControl: false);
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                // 包络含两件：x[-6,6]×y[-1,1]×z[-3,3] ⇒ 盒前向 CdA = 0.35·12·2 = 8.4；
                // α=0 时翼面自身阻力（面积 10、CD=0.02）= 0.2 ⇒ 表总阻力 8.6。
                Assert.Equal(0.35 * 12.0 * 2.0 + 10.0 * 0.02, group.aeroTable!.DragAlphaValue(6, 0), 6);
                // 翼面已接入：α=-10° 行（index 5）翼面升力系数（面积 10、CL=+1）→ 10.0。
                Assert.Equal(10.0, group.aeroTable.LiftAlphaValue(5, 0), 9);
                Assert.False(group.useFlightControl);
                Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                Assert.Equal(-1, group.aeroTableSourceId);
                Assert.Equal(-1, group.aeroTableSourceVersion);

                // 来源/版本未变 ⇒ 复用同一张表（统一缓存键命中）。
                var firstTable = group.aeroTable;
                Prepare(host);
                Assert.Same(firstTable, group.aeroTable);
            }
        }

        [Fact]
        public void MultiPart_AeroDef_ControlSurface_EnablesFlightControlAndRate()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, _, _, _) = MultiShip(host, withControl: true);
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                Assert.True(group.aeroTable!.hasControlSurfaces);
                Assert.True(group.useFlightControl);
                Assert.Equal(2.4, group.aeroTable.controlPitchRate, 6);
                Assert.Equal(10.0, group.aeroTable.LiftAlphaValue(5, 0), 9);
            }
        }

        [Fact]
        public void MultiPart_OrderIndependent_SameTable()
        {
            using (var hostA = new SpaceAiRuntimeTestHost())
            using (var hostB = new SpaceAiRuntimeTestHost())
            {
                var (groupA, _, _, _) = MultiShip(hostA, withControl: true, reverseOrder: false);
                Prepare(hostA);
                var (groupB, _, _, _) = MultiShip(hostB, withControl: true, reverseOrder: true);
                Prepare(hostB);
                Assert.NotNull(groupA.aeroTable);
                Assert.NotNull(groupB.aeroTable);
                Assert.Equal(groupA.aeroTable!.DragAlphaValue(6, 0), groupB.aeroTable!.DragAlphaValue(6, 0), 12);
                Assert.Equal(groupA.aeroTable.LiftAlphaValue(5, 0), groupB.aeroTable.LiftAlphaValue(5, 0), 12);
                Assert.Equal(groupA.aeroTable.LongMomentXValue(5, 0), groupB.aeroTable.LongMomentXValue(5, 0), 12);
                Assert.Equal(groupA.aeroTable.ControlLongLValue(0, 5, 0), groupB.aeroTable.ControlLongLValue(0, 5, 0), 12);
            }
        }

        [Fact]
        public void MultiPart_EntityPosition_ShiftsWingMoment()
        {
            using (var hostA = new SpaceAiRuntimeTestHost())
            using (var hostB = new SpaceAiRuntimeTestHost())
            {
                var (groupA, _, _, _) = MultiShip(hostA, withControl: false);
                Prepare(hostA);
                var (groupB, entityB, _, _) = MultiShip(hostB, withControl: false, reverseOrder: true);
                entityB.Position = new DVector3(10, 0, 0);
                Prepare(hostB);
                Assert.NotNull(groupA.aeroTable);
                Assert.NotNull(groupB.aeroTable);
                Assert.Equal(groupA.aeroTable!.LiftAlphaValue(5, 0), groupB.aeroTable!.LiftAlphaValue(5, 0), 9);
                Assert.NotEqual(groupA.aeroTable.LongMomentZValue(5, 0), groupB.aeroTable.LongMomentZValue(5, 0));
            }
        }

        [Fact]
        public void MultiPart_DestroyedExcluded_AndAllDestroyedGivesEmptyTable()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, entity, hull, wingPart) = MultiShip(host, withControl: false);
                Prepare(host);
                Assert.NotNull(group.aeroTable);

                // 摧毁带翼面 part：剩 hull（4×2×6）→ 包络前向 CdA = 0.35·4·2 = 2.8；翼面出局。
                entity.MarkPartDestroyed(wingPart.partId);
                Prepare(host);
                Assert.NotNull(group.aeroTable);
                Assert.Equal(0.35 * 4.0 * 2.0, group.aeroTable!.DragAlphaValue(6, 0), 9);
                Assert.Equal(0.0, group.aeroTable.LiftAlphaValue(5, 0), 12);
                Assert.False(group.useFlightControl);

                // 全部摧毁 ⇒ 合法 Empty 表（无几何/零气动），不失败。
                entity.MarkPartDestroyed(hull.partId);
                Prepare(host);
                Assert.NotNull(group.aeroTable);
                Assert.False(group.aeroTable!.hasGeometry);
            }
        }

        [Fact]
        public void MultiPart_AeroDefInvalid_FailsInsteadOfT1()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, _, _, wingPart) = MultiShip(host, withControl: false);
                wingPart.aeroDef = null;
                wingPart.aeroDefResolved = true;
                wingPart.aeroDefInvalid = true;
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.Null(group.aeroTable);
                Assert.Equal(group.GeometryVersion, group.aeroTableGeometryVersion);
                Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
            }
        }

        [Fact]
        public void MultiPart_NoAeroDef_AutoSelectsT2_Phase3()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, entity, _, wingPart) = MultiShip(host, withControl: false);
                wingPart.aeroDef = null;
                wingPart.aeroDefResolved = true;
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                // 包络 x[-6,6]×y[-1,1]×z[-3,3] ⇒ 前向 CdA = 0.35·12·2 = 8.4（无 aeroDef 无翼面）。
                Assert.Equal(0.35 * 12.0 * 2.0, group.aeroTable!.DragAlphaValue(6, 0), 9);
                Assert.Equal(2, entity.Parts.Count);
            }
        }

        [Fact]
        public void SinglePart_NoAeroDef_AutoSelectsT2_Phase3()
        {
            var (host, group, _, part) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                part.aeroDef = null;
                part.aeroDefResolved = true;
                Prepare(host);
                Assert.True(group.useAeroTable);
                Assert.NotNull(group.aeroTable);
                Assert.Equal(AeroTableSourceKind.SinglePartBox, group.aeroTableSourceKind);
                Assert.Equal(0.35 * 4 * 2, group.aeroTable!.DragAlphaValue(6, 0), 12);
            }
        }

        [Fact]
        public void Vacuum_SkipsTableBuild_UntilAeroInMedium()
        {
            var (host, group, _, _) = Ship();
            using (host)
            {
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                group.aeroInMediumThisStep = false;   // 不在大气内
                Prepare(host);
                Assert.True(group.useAeroTable);      // Phase 3 对象类选择照常
                Assert.Null(group.aeroTable);         // 惰性：真空不建表
                group.aeroInMediumThisStep = true;    // 进入大气介质
                Prepare(host);
                Assert.NotNull(group.aeroTable);
                Assert.Equal(AeroTableSourceKind.SinglePartBox, group.aeroTableSourceKind);
            }
        }

        [Fact]
        public void Debris_StaysT1_Phase3()
        {
            using (var host = new SpaceAiRuntimeTestHost())
            {
                var (group, entity, _, wingPart) = MultiShip(host, withControl: false);
                group.debrisExpireTick = 100.0;
                group.useAeroTable = false;
                group.aeroDefCheckVersion = -1;
                Prepare(host);
                Assert.True(group.IsDebris);
                Assert.False(group.useAeroTable);
                Assert.Null(group.aeroTable);
                Assert.Equal(2, entity.Parts.Count);
            }
        }
    }
}
