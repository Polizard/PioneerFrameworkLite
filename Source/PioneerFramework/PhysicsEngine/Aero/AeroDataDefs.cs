using System.Collections.Generic;
using System.Xml;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **P0-2 翼面/操纵面数据层**（2026-12-20，授权件
    /// `后端变更授权-20261220-气动二期批A-P0-4几何版本与P0-2数据层.md`）。
    ///
    /// 本批只冻结数据模型/引用语义/校验；**没有运行时气动消费者**（Group 表/力矩闭环在后续批）。
    /// 机体盒 = 每个 part 的物理盒（boundsSizeShip + boundsCenterShip）的默认阻力来源；
    /// 翼面/操纵面才需要显式 `AeroPartDef`：`ShipPartDef.aeroRef`（无则 = 无翼面，合法缺席；
    /// 有引用但解析失败 = ConfigErrors 红）。
    ///
    /// 单位/轴向（件局部）：位置米；`+Z` 前、`+Y` 上；翼面局部轴 = 展向 X、弦向 Z、法向 Y；
    /// `yawDeg/pitchDeg/rollDeg` = 绕 +Y、+X、+Z 的 Tait-Bryan 角（后续烘焙器按此顺序构造）。
    /// 控制面极曲线之外还要 `maxDeflectionDeg / deflectionRateDegPerSec / actuatorTorqueNm`；
    /// 缺字段/引用/非法值一律 `ConfigErrors` 报错，不用默认值糊。
    /// 运行时改翼面/操纵面几何（若有）必须走 `SpacePart.NotifyGeometryChanged`（P0-4）。
    /// </summary>
    public enum AeroSurfaceKind : byte
    {
        Unset = 0,
        Wing = 1,
        ControlSurface = 2,
    }

    public enum AeroControlChannel : byte
    {
        Unset = 0,
        None = 1,
        Pitch = 2,
        Roll = 3,
        Yaw = 4,
    }

    /// <summary>翼型引用：保留配置的 defName（缺席 ≠ 引用缺失，同 `ShotDefReference` 语义）。</summary>
    public sealed class AirfoilDefReference
    {
        public string defName = "";
        private AirfoilDef? direct;
        public AirfoilDef? Resolve() => direct ?? (string.IsNullOrWhiteSpace(defName) ? null : DefDatabase<AirfoilDef>.GetNamedSilentFail(defName));
        public void LoadDataFromXmlCustom(XmlNode node) => defName = node.InnerText.Trim();
        public static implicit operator AirfoilDefReference?(AirfoilDef? definition) => definition == null ? null :
            new AirfoilDefReference { direct = definition, defName = definition.defName };
    }

    /// <summary>气动零件数据引用：保留配置的 defName；解析不到即为数据错误（不当作“无翼面”）。</summary>
    public sealed class AeroPartDefReference
    {
        public string defName = "";
        private AeroPartDef? direct;
        public AeroPartDef? Resolve() => direct ?? (string.IsNullOrWhiteSpace(defName) ? null : DefDatabase<AeroPartDef>.GetNamedSilentFail(defName));
        public void LoadDataFromXmlCustom(XmlNode node) => defName = node.InnerText.Trim();
        public static implicit operator AeroPartDefReference?(AeroPartDef? definition) => definition == null ? null :
            new AeroPartDefReference { direct = definition, defName = definition.defName };
    }

    /// <summary>翼型极曲线的一道 Mach 切片的 α 点。</summary>
    public class AirfoilPoint
    {
        public float alphaDeg;
        public float cl;
        public float cd;
    }

    /// <summary>翼型极曲线的 Mach 切片：`clDeflectPerRadian` = 控制面单位偏转（弧度）的升力导数；
    /// `cdDeflectPerRadian` = 控制面单位偏转（弧度，|δ| 单侧）的阻力增量导数（0 = 无控制面阻力增量）。</summary>
    public class AirfoilMachSlice
    {
        public float mach;
        public float clDeflectPerRadian;
        public float cdDeflectPerRadian;
        public List<AirfoilPoint> points = new();
    }

    /// <summary>翼型曲线 `CL/CD(α, M)` + 控制导数（数据；运行时查表由后续批实现）。</summary>
    public class AirfoilDef : Def
    {
        public List<AirfoilMachSlice> slices = new();

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (slices == null || slices.Count == 0)
            {
                yield return "AirfoilDef.slices must be non-empty";
                yield break;
            }

            float previousMach = float.NegativeInfinity;
            for (int i = 0; i < slices.Count; i++)
            {
                var slice = slices[i];
                if (slice == null)
                {
                    yield return $"AirfoilDef.slices[{i}] is null";
                    continue;
                }
                if (!float.IsFinite(slice.mach) || slice.mach < 0f)
                    yield return $"AirfoilDef.slices[{i}].mach must be finite and >= 0";
                else if (!(slice.mach > previousMach))
                    yield return $"AirfoilDef.slices[{i}].mach must be strictly increasing";
                else
                    previousMach = slice.mach;
                if (!float.IsFinite(slice.clDeflectPerRadian))
                    yield return $"AirfoilDef.slices[{i}].clDeflectPerRadian must be finite";
                if (!float.IsFinite(slice.cdDeflectPerRadian) || slice.cdDeflectPerRadian < 0f)
                    yield return $"AirfoilDef.slices[{i}].cdDeflectPerRadian must be finite and >= 0";
                if (slice.points == null || slice.points.Count < 2)
                {
                    yield return $"AirfoilDef.slices[{i}].points must contain at least 2 points";
                    continue;
                }

                float previousAlpha = float.NegativeInfinity;
                for (int j = 0; j < slice.points.Count; j++)
                {
                    var point = slice.points[j];
                    if (point == null)
                    {
                        yield return $"AirfoilDef.slices[{i}].points[{j}] is null";
                        continue;
                    }
                    if (!float.IsFinite(point.alphaDeg))
                        yield return $"AirfoilDef.slices[{i}].points[{j}].alphaDeg must be finite";
                    else if (!(point.alphaDeg > previousAlpha))
                        yield return $"AirfoilDef.slices[{i}].points[{j}].alphaDeg must be strictly increasing";
                    else
                        previousAlpha = point.alphaDeg;
                    if (!float.IsFinite(point.cl))
                        yield return $"AirfoilDef.slices[{i}].points[{j}].cl must be finite";
                    if (!float.IsFinite(point.cd) || point.cd < 0f)
                        yield return $"AirfoilDef.slices[{i}].points[{j}].cd must be finite and >= 0";
                }
            }
        }
    }

    /// <summary>一个翼面/操纵面基元（件局部；数据层）。</summary>
    public class AeroSurfaceDef
    {
        public AeroSurfaceKind kind = AeroSurfaceKind.Unset;
        public AeroControlChannel channel = AeroControlChannel.Unset;
        public float positionX;
        public float positionY;
        public float positionZ;
        public float yawDeg;
        public float pitchDeg;
        public float rollDeg;
        public float spanMeters;
        public float areaSquareMeters;
        public AirfoilDefReference? airfoil;
        public float maxDeflectionDeg;
        public float deflectionRateDegPerSec;
        public float actuatorTorqueNm;
        /// <summary>B4a：同通道成对操纵面的偏转符号（右副翼 +1、左副翼 -1）；默认 1 兼容旧 XML。</summary>
        public float controlSign = 1f;
    }

    /// <summary>气动零件数据：只列翼面/操纵面；机体盒默认来自 part 物理盒。</summary>
    public class AeroPartDef : Def
    {
        public List<AeroSurfaceDef> surfaces = new();

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (surfaces == null || surfaces.Count == 0)
            {
                yield return "AeroPartDef.surfaces must be non-empty";
                yield break;
            }

            for (int i = 0; i < surfaces.Count; i++)
            {
                var surface = surfaces[i];
                if (surface == null)
                {
                    yield return $"AeroPartDef.surfaces[{i}] is null";
                    continue;
                }
                if (surface.kind == AeroSurfaceKind.Unset)
                    yield return $"AeroPartDef.surfaces[{i}].kind must be Wing or ControlSurface";
                if (surface.channel == AeroControlChannel.Unset)
                    yield return $"AeroPartDef.surfaces[{i}].channel must be None/Pitch/Roll/Yaw";
                if (!float.IsFinite(surface.positionX) || !float.IsFinite(surface.positionY) || !float.IsFinite(surface.positionZ))
                    yield return $"AeroPartDef.surfaces[{i}].position must be finite";
                if (!float.IsFinite(surface.yawDeg) || !float.IsFinite(surface.pitchDeg) || !float.IsFinite(surface.rollDeg))
                    yield return $"AeroPartDef.surfaces[{i}].rotation must be finite";
                if (!float.IsFinite(surface.spanMeters) || surface.spanMeters <= 0f)
                    yield return $"AeroPartDef.surfaces[{i}].spanMeters must be finite and > 0";
                if (!float.IsFinite(surface.areaSquareMeters) || surface.areaSquareMeters <= 0f)
                    yield return $"AeroPartDef.surfaces[{i}].areaSquareMeters must be finite and > 0";

                AirfoilDef? airfoil = surface.airfoil?.Resolve();
                if (surface.airfoil == null)
                    yield return $"AeroPartDef.surfaces[{i}].airfoil is required";
                else if (airfoil == null)
                    yield return $"AeroPartDef.surfaces[{i}].airfoil '{surface.airfoil.defName}' does not resolve";

                if (surface.kind == AeroSurfaceKind.Wing)
                {
                    if (surface.channel != AeroControlChannel.None)
                        yield return $"AeroPartDef.surfaces[{i}]: Wing requires channel None";
                }
                else if (surface.kind == AeroSurfaceKind.ControlSurface)
                {
                    if (surface.channel == AeroControlChannel.None)
                        yield return $"AeroPartDef.surfaces[{i}]: ControlSurface requires Pitch/Roll/Yaw";
                    if (!float.IsFinite(surface.maxDeflectionDeg) || surface.maxDeflectionDeg <= 0f)
                        yield return $"AeroPartDef.surfaces[{i}].maxDeflectionDeg must be finite and > 0";
                    if (!float.IsFinite(surface.deflectionRateDegPerSec) || surface.deflectionRateDegPerSec <= 0f)
                        yield return $"AeroPartDef.surfaces[{i}].deflectionRateDegPerSec must be finite and > 0";
                    if (!float.IsFinite(surface.actuatorTorqueNm) || surface.actuatorTorqueNm <= 0f)
                        yield return $"AeroPartDef.surfaces[{i}].actuatorTorqueNm must be finite and > 0";
                    if (!float.IsFinite(surface.controlSign) || surface.controlSign == 0f)
                        yield return $"AeroPartDef.surfaces[{i}].controlSign must be finite and non-zero";
                    if (airfoil != null && !HasControlDerivative(airfoil))
                        yield return $"AeroPartDef.surfaces[{i}]: ControlSurface airfoil '{airfoil.defName}' has no non-zero clDeflectPerRadian";
                }
            }
        }

        private static bool HasControlDerivative(AirfoilDef airfoil)
        {
            if (airfoil.slices == null) return false;
            for (int i = 0; i < airfoil.slices.Count; i++)
            {
                var slice = airfoil.slices[i];
                if (slice != null && float.IsFinite(slice.clDeflectPerRadian) && slice.clDeflectPerRadian != 0f)
                    return true;
            }
            return false;
        }
    }
}
