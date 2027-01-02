using System.Collections.Generic;
using System.Xml;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **P0-2 翼面/操纵面数据层**（2026-12-20，批 A）：类型/引用/校验；
    /// 没有运行时气动消费。缺数据/非法数据必须 ConfigErrors 报错，不默认糊。
    /// </summary>
    public class AeroDataTests
    {
        private static AirfoilDef Airfoil(float clDeflect = 4f, string name = "PF_TestAirfoil")
        {
            return new AirfoilDef
            {
                defName = name,
                label = "test",
                slices = new List<AirfoilMachSlice>
                {
                    new()
                    {
                        mach = 0f,
                        clDeflectPerRadian = clDeflect,
                        points = new List<AirfoilPoint>
                        {
                            new() { alphaDeg = -10f, cl = -0.8f, cd = 0.02f },
                            new() { alphaDeg = 0f, cl = 0f, cd = 0.01f },
                            new() { alphaDeg = 10f, cl = 0.8f, cd = 0.02f },
                        },
                    },
                    new()
                    {
                        mach = 0.5f,
                        clDeflectPerRadian = clDeflect,
                        points = new List<AirfoilPoint>
                        {
                            new() { alphaDeg = -10f, cl = -0.75f, cd = 0.03f },
                            new() { alphaDeg = 0f, cl = 0f, cd = 0.015f },
                            new() { alphaDeg = 10f, cl = 0.75f, cd = 0.03f },
                        },
                    },
                },
            };
        }

        private static AeroSurfaceDef Wing(AirfoilDef airfoil) => new()
        {
            kind = AeroSurfaceKind.Wing,
            channel = AeroControlChannel.None,
            positionY = 1f,
            spanMeters = 10f,
            areaSquareMeters = 10f,
            airfoil = airfoil,
        };

        private static AeroSurfaceDef Control(AirfoilDef airfoil) => new()
        {
            kind = AeroSurfaceKind.ControlSurface,
            channel = AeroControlChannel.Pitch,
            positionZ = 2f,
            spanMeters = 4f,
            areaSquareMeters = 2f,
            maxDeflectionDeg = 25f,
            deflectionRateDegPerSec = 60f,
            actuatorTorqueNm = 5000f,
            airfoil = airfoil,
        };

        private static AeroPartDef PartDef(params AeroSurfaceDef[] surfaces) => new()
        {
            defName = "PF_TestAeroPart",
            label = "test",
            surfaces = new List<AeroSurfaceDef>(surfaces),
        };

        private static void AssertError(Def def, string fragment)
            => Assert.Contains(fragment, string.Join(" | ", def.ConfigErrors()));

        [Fact]
        public void ValidData_HasNoConfigErrors()
        {
            var airfoil = Airfoil();
            var aeroPart = PartDef(Wing(airfoil), Control(airfoil));
            var shipPart = new ShipPartDef { defName = "PF_TestShipPart", aeroRef = aeroPart };

            Assert.Empty(airfoil.ConfigErrors());
            Assert.Empty(aeroPart.ConfigErrors());
            Assert.Empty(shipPart.ConfigErrors());
        }

        [Fact]
        public void ShipPart_NoAeroRef_IsLegal()
        {
            // 无气动 Def = 无翼面（合法缺席；机体盒由物理盒承担，不在这里报错）。
            var shipPart = new ShipPartDef { defName = "PF_TestNoAeroPart" };
            Assert.Empty(shipPart.ConfigErrors());
        }

        [Fact]
        public void ShipPart_MissingAeroRef_Fails()
        {
            var shipPart = new ShipPartDef
            {
                defName = "PF_TestMissingAeroRef",
                aeroRef = new AeroPartDefReference { defName = "PF_Missing_AeroPart" },
            };
            AssertError(shipPart, "does not resolve to an AeroPartDef");
        }

        [Fact]
        public void Airfoil_Malformed_Fails()
        {
            var empty = Airfoil();
            empty.slices!.Clear();
            AssertError(empty, "slices must be non-empty");

            var mach = Airfoil();
            mach.slices![1].mach = 0f;
            AssertError(mach, "mach must be strictly increasing");

            var points = Airfoil();
            points.slices![0].points.RemoveRange(1, 2);
            AssertError(points, "at least 2 points");

            var cd = Airfoil();
            cd.slices![0].points[0].cd = -0.1f;
            AssertError(cd, "cd must be finite and >= 0");

            var cl = Airfoil();
            cl.slices![0].points[0].cl = float.NaN;
            AssertError(cl, "cl must be finite");

            var deflect = Airfoil();
            deflect.slices![0].clDeflectPerRadian = float.NaN;
            AssertError(deflect, "clDeflectPerRadian must be finite");

            var alpha = Airfoil();
            alpha.slices![0].points[1].alphaDeg = alpha.slices[0].points[0].alphaDeg;
            AssertError(alpha, "alphaDeg must be strictly increasing");
        }

        [Fact]
        public void AeroPart_Malformed_Fails()
        {
            var airfoil = Airfoil();
            AssertError(PartDef(), "surfaces must be non-empty");

            var unsetKind = Wing(airfoil);
            unsetKind.kind = AeroSurfaceKind.Unset;
            AssertError(PartDef(unsetKind), "kind must be Wing or ControlSurface");

            var unsetChannel = Wing(airfoil);
            unsetChannel.channel = AeroControlChannel.Unset;
            AssertError(PartDef(unsetChannel), "channel must be None/Pitch/Roll/Yaw");

            var wingChannel = Wing(airfoil);
            wingChannel.channel = AeroControlChannel.Pitch;
            AssertError(PartDef(wingChannel), "Wing requires channel None");

            var controlNoChannel = Control(airfoil);
            controlNoChannel.channel = AeroControlChannel.None;
            AssertError(PartDef(controlNoChannel), "ControlSurface requires Pitch/Roll/Yaw");

            var maxDeflection = Control(airfoil);
            maxDeflection.maxDeflectionDeg = 0f;
            AssertError(PartDef(maxDeflection), "maxDeflectionDeg must be finite and > 0");

            var rate = Control(airfoil);
            rate.deflectionRateDegPerSec = 0f;
            AssertError(PartDef(rate), "deflectionRateDegPerSec must be finite and > 0");

            var torque = Control(airfoil);
            torque.actuatorTorqueNm = 0f;
            AssertError(PartDef(torque), "actuatorTorqueNm must be finite and > 0");

            var noAirfoil = Wing(airfoil);
            noAirfoil.airfoil = null;
            AssertError(PartDef(noAirfoil), "airfoil is required");

            var span = Wing(airfoil);
            span.spanMeters = 0f;
            AssertError(PartDef(span), "spanMeters must be finite and > 0");

            var area = Wing(airfoil);
            area.areaSquareMeters = 0f;
            AssertError(PartDef(area), "areaSquareMeters must be finite and > 0");

            var position = Wing(airfoil);
            position.positionX = float.NaN;
            AssertError(PartDef(position), "position must be finite");

            var rotation = Wing(airfoil);
            rotation.yawDeg = float.NaN;
            AssertError(PartDef(rotation), "rotation must be finite");

            var noControlDerivative = Control(Airfoil(clDeflect: 0f));
            AssertError(PartDef(noControlDerivative), "has no non-zero clDeflectPerRadian");
        }

        [Fact]
        public void AeroPart_MissingAirfoilRef_Fails()
        {
            var wing = Wing(Airfoil());
            wing.airfoil = new AirfoilDefReference { defName = "PF_Missing_Airfoil" };
            AssertError(PartDef(wing), "does not resolve");
        }

        [Fact]
        public void Airfoil_CdDeflectPerRadian_MustBeFiniteAndNonNegative()
        {
            var valid = Airfoil();
            valid.slices[0].cdDeflectPerRadian = 0.5f;
            Assert.Empty(valid.ConfigErrors());

            var negative = Airfoil();
            negative.slices[0].cdDeflectPerRadian = -0.1f;
            AssertError(negative, "cdDeflectPerRadian must be finite and >= 0");

            var nan = Airfoil();
            nan.slices[0].cdDeflectPerRadian = float.NaN;
            AssertError(nan, "cdDeflectPerRadian must be finite and >= 0");
        }

        [Fact]
        public void References_ReadXmlText()
        {
            var doc = new XmlDocument();
            var airfoilNode = doc.CreateElement("airfoil");
            airfoilNode.InnerText = "  PF_Airfoil_Test  ";
            var airfoilRef = new AirfoilDefReference();
            airfoilRef.LoadDataFromXmlCustom(airfoilNode);
            Assert.Equal("PF_Airfoil_Test", airfoilRef.defName);

            var aeroNode = doc.CreateElement("aeroRef");
            aeroNode.InnerText = "  PF_AeroPart_Test  ";
            var aeroRef = new AeroPartDefReference();
            aeroRef.LoadDataFromXmlCustom(aeroNode);
            Assert.Equal("PF_AeroPart_Test", aeroRef.defName);
        }
    }
}
