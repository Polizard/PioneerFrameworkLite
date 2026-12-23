using System;
using System.Collections.Generic;

namespace PioneerFramework
{
    /// <summary>气动热路径用的快 atan2 近似（设计：热路径不调 Math.Atan2；误差见纯测）。</summary>
    internal static class AeroMath
    {
        internal const double Deg2Rad = Math.PI / 180.0;
        internal const double Rad2Deg = 180.0 / Math.PI;

        /// <summary>atan2 近似：|误差| ≈ 1.15e-5 rad（全象限，纯测钉住）。</summary>
        internal static double Atan2Approx(double y, double x)
        {
            if (x == 0.0 && y == 0.0) return 0.0;
            double ax = Math.Abs(x), ay = Math.Abs(y);
            double a;
            if (ax >= ay)
            {
                double z = ay / ax;
                a = AtanSmall(z);
            }
            else
            {
                double z = ax / ay;
                a = Math.PI * 0.5 - AtanSmall(z);
            }
            if (x < 0.0) a = Math.PI - a;
            if (y < 0.0) a = -a;
            return a;
        }

        private static double AtanSmall(double z)
        {
            double z2 = z * z;
            return z * (0.9998660 + z2 * (-0.3302995 + z2 * (0.1801410 + z2 * (-0.0851330 + z2 * 0.0208351))));
        }

        internal static DVector3 Cross(in DVector3 a, in DVector3 b)
            => new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }

    /// <summary>
    /// **B1 BoxElement**：一个 part 的物理盒（组体系）。中心 = 包络中心；三轴 = 件旋转后的局部轴；
    /// `cdaX/Y/Z = Cd·(垂直于该轴的面积)`；单位气流（船穿气流方向 u）力 `F/q = −A_eff·u`，
    /// `A_eff = Σ |u·axis_i|·cda_i`。与旧 `AeroShape.ProjectedCdA` 同一盒模型，但用真实件旋转。
    /// </summary>
    internal readonly struct AeroBoxElement
    {
        internal readonly DVector3 center;
        internal readonly DVector3 axisRight;
        internal readonly DVector3 axisUp;
        internal readonly DVector3 axisForward;
        internal readonly double cdaRight;
        internal readonly double cdaUp;
        internal readonly double cdaForward;

        internal AeroBoxElement(DVector3 center, DVector3 axisRight, DVector3 axisUp, DVector3 axisForward,
            double cdaRight, double cdaUp, double cdaForward)
        {
            this.center = center;
            this.axisRight = axisRight;
            this.axisUp = axisUp;
            this.axisForward = axisForward;
            this.cdaRight = cdaRight;
            this.cdaUp = cdaUp;
            this.cdaForward = cdaForward;
        }

        internal bool IsValid
        {
            get
            {
                return center.IsFinite() && axisRight.IsFinite() && axisUp.IsFinite() &&
                    axisForward.IsFinite() && axisRight.sqrMagnitude > 0.5 && axisUp.sqrMagnitude > 0.5 &&
                    axisForward.sqrMagnitude > 0.5 && cdaRight > 0.0 && double.IsFinite(cdaRight) &&
                    cdaUp > 0.0 && double.IsFinite(cdaUp) && cdaForward > 0.0 && double.IsFinite(cdaForward);
            }
        }

        internal DVector3 ForcePerQ(in DVector3 u)
        {
            double a = Math.Abs(DVector3.Dot(u, axisRight)) * cdaRight
                + Math.Abs(DVector3.Dot(u, axisUp)) * cdaUp
                + Math.Abs(DVector3.Dot(u, axisForward)) * cdaForward;
            return u * (-a);
        }
    }

    /// <summary>翼型 Mach 切片（纯；主线程从 `AirfoilDef` 拷入，不在热路径解析 Def）。</summary>
    internal readonly struct AeroAirfoilSlice
    {
        internal readonly double mach;
        internal readonly double clDeflectPerRadian;
        internal readonly double[] alphaDeg;
        internal readonly double[] cl;
        internal readonly double[] cd;

        internal AeroAirfoilSlice(double mach, double clDeflectPerRadian, double[] alphaDeg, double[] cl, double[] cd)
        {
            this.mach = mach;
            this.clDeflectPerRadian = clDeflectPerRadian;
            this.alphaDeg = alphaDeg;
            this.cl = cl;
            this.cd = cd;
        }
    }

    /// <summary>
    /// **B2a AirfoilTable**（纯）：`CL/CD(α,M)` 双线性插值；α/M 越界 ⇒ false（不默认/不外推）。
    /// 控制导数 `clDeflectPerRadian` 存给 B2b；B2a 不消费。
    /// </summary>
    internal sealed class AeroAirfoilTable
    {
        private readonly AeroAirfoilSlice[] slices;

        private AeroAirfoilTable(AeroAirfoilSlice[] slices)
        {
            this.slices = slices;
        }

        internal static bool TryBuild(IReadOnlyList<AeroAirfoilSlice>? input, out AeroAirfoilTable? table)
        {
            table = null;
            if (input == null || input.Count == 0) return false;
            var slices = new AeroAirfoilSlice[input.Count];
            double prevMach = double.NegativeInfinity;
            for (int s = 0; s < input.Count; s++)
            {
                var slice = input[s];
                if (!double.IsFinite(slice.mach) || slice.mach < 0.0 || !(slice.mach > prevMach)) return false;
                if (!double.IsFinite(slice.clDeflectPerRadian)) return false;
                if (slice.alphaDeg == null || slice.cl == null || slice.cd == null) return false;
                int n = slice.alphaDeg.Length;
                if (n < 2 || slice.cl.Length != n || slice.cd.Length != n) return false;
                double prevAlpha = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (!double.IsFinite(slice.alphaDeg[i]) || !(slice.alphaDeg[i] > prevAlpha)) return false;
                    if (!double.IsFinite(slice.cl[i])) return false;
                    if (!double.IsFinite(slice.cd[i]) || slice.cd[i] < 0.0) return false;
                    prevAlpha = slice.alphaDeg[i];
                }
                prevMach = slice.mach;
                slices[s] = new AeroAirfoilSlice(slice.mach, slice.clDeflectPerRadian,
                    (double[])slice.alphaDeg.Clone(), (double[])slice.cl.Clone(), (double[])slice.cd.Clone());
            }
            table = new AeroAirfoilTable(slices);
            return true;
        }

        internal bool TryClCd(double mach, double alphaDeg, out double cl, out double cd)
        {
            cl = 0.0;
            cd = 0.0;
            if (slices.Length == 0) return false;
            if (!(mach >= slices[0].mach && mach <= slices[slices.Length - 1].mach)) return false;
            int si = 0;
            while (si < slices.Length - 2 && mach > slices[si + 1].mach) si++;
            if (mach >= slices[slices.Length - 1].mach) si = slices.Length - 2;
            if (si < 0) si = 0;
            if (slices.Length == 1)
            {
                return InterpSlice(slices[0], alphaDeg, out cl, out cd);
            }
            double mf = 0.0;
            double span = slices[si + 1].mach - slices[si].mach;
            if (span > 0.0) mf = (mach - slices[si].mach) / span;
            if (mf < 0.0) mf = 0.0; else if (mf > 1.0) mf = 1.0;
            if (!InterpSlice(slices[si], alphaDeg, out double cl0, out double cd0)) return false;
            if (!InterpSlice(slices[si + 1], alphaDeg, out double cl1, out double cd1)) return false;
            cl = cl0 + (cl1 - cl0) * mf;
            cd = cd0 + (cd1 - cd0) * mf;
            return true;
        }

        /// <summary>控制面升力导数 clDeflectPerRadian(M)；Mach 越界 ⇒ false。</summary>
        internal bool TryClDeflect(double mach, out double clDeflect)
        {
            clDeflect = 0.0;
            if (slices.Length == 0) return false;
            if (!(mach >= slices[0].mach && mach <= slices[slices.Length - 1].mach)) return false;
            if (slices.Length == 1)
            {
                clDeflect = slices[0].clDeflectPerRadian;
                return true;
            }
            int si = 0;
            while (si < slices.Length - 2 && mach > slices[si + 1].mach) si++;
            if (mach >= slices[slices.Length - 1].mach) si = slices.Length - 2;
            double span = slices[si + 1].mach - slices[si].mach;
            double mf = span > 0.0 ? (mach - slices[si].mach) / span : 0.0;
            if (mf < 0.0) mf = 0.0; else if (mf > 1.0) mf = 1.0;
            clDeflect = slices[si].clDeflectPerRadian
                + (slices[si + 1].clDeflectPerRadian - slices[si].clDeflectPerRadian) * mf;
            return true;
        }

        private static bool InterpSlice(in AeroAirfoilSlice slice, double alphaDeg, out double cl, out double cd)
        {
            cl = 0.0;
            cd = 0.0;
            int n = slice.alphaDeg.Length;
            if (n < 2) return false;
            if (!(alphaDeg >= slice.alphaDeg[0] && alphaDeg <= slice.alphaDeg[n - 1])) return false;
            int i = 0;
            while (i < n - 2 && alphaDeg > slice.alphaDeg[i + 1]) i++;
            if (alphaDeg >= slice.alphaDeg[n - 1]) i = n - 2;
            double span = slice.alphaDeg[i + 1] - slice.alphaDeg[i];
            if (!(span > 0.0)) return false;
            double f = (alphaDeg - slice.alphaDeg[i]) / span;
            if (f < 0.0) f = 0.0; else if (f > 1.0) f = 1.0;
            cl = slice.cl[i] + (slice.cl[i + 1] - slice.cl[i]) * f;
            cd = slice.cd[i] + (slice.cd[i + 1] - slice.cd[i]) * f;
            return true;
        }
    }

    /// <summary>
    /// **B2a WingElement**（纯）：翼面四分之一弦点位置、三轴（展 +X / 法 +Y / 弦 +Z）、面积；
    /// 局部 α = atan2(−v_n, v_c)，`F/q = S·(v_c²+v_n²)·(CL·liftDir − CD·v̂_cn)`。
    /// 局部气动力矩（无 Cm 数据）为零；力矩由位置叉乘得出。
    /// </summary>
    internal sealed class AeroWingElement
    {
        internal const int ChannelPitch = 1;
        internal const int ChannelRoll = 2;
        internal const int ChannelYaw = 3;

        internal readonly DVector3 position;
        internal readonly DVector3 axisSpan;
        internal readonly DVector3 axisChord;
        internal readonly DVector3 axisNormal;
        internal readonly double area;
        internal readonly double span;
        internal readonly AeroAirfoilTable airfoil;
        internal readonly int controlChannel;          // 0=无；1=Pitch；2=Roll；3=Yaw
        internal readonly double maxDeflectionRad;     // 归一化 s=1 时的实际偏转（弧度）
        internal readonly double normalizedRatePerSec; // 归一化 1/s
        /// <summary>B4a：同通道成对操纵面的符号（右副翼 +1、左副翼 -1）；默认 1。</summary>
        internal readonly double controlSign;

        internal AeroWingElement(DVector3 position, DVector3 axisSpan, DVector3 axisChord, DVector3 axisNormal,
            double area, double span, AeroAirfoilTable airfoil)
            : this(position, axisSpan, axisChord, axisNormal, area, span, airfoil, 0, 0.0, 0.0, 1.0)
        {
        }

        internal AeroWingElement(DVector3 position, DVector3 axisSpan, DVector3 axisChord, DVector3 axisNormal,
            double area, double span, AeroAirfoilTable airfoil, int controlChannel, double maxDeflectionRad,
            double normalizedRatePerSec, double controlSign = 1.0)
        {
            this.position = position;
            this.axisSpan = axisSpan;
            this.axisChord = axisChord;
            this.axisNormal = axisNormal;
            this.area = area;
            this.span = span;
            this.airfoil = airfoil;
            this.controlChannel = controlChannel;
            this.maxDeflectionRad = maxDeflectionRad;
            this.normalizedRatePerSec = normalizedRatePerSec;
            this.controlSign = controlSign;
        }

        internal bool IsValid
        {
            get
            {
                if (!position.IsFinite() || !axisSpan.IsFinite() || !axisChord.IsFinite() || !axisNormal.IsFinite() ||
                    !(axisSpan.sqrMagnitude > 0.5) || !(axisChord.sqrMagnitude > 0.5) ||
                    !(axisNormal.sqrMagnitude > 0.5) || !(area > 0.0) || !double.IsFinite(area) ||
                    !(span > 0.0) || !double.IsFinite(span) || airfoil == null) return false;
                if (controlChannel < 0 || controlChannel > 3) return false;
                if (controlChannel == 0) return true;
                return maxDeflectionRad > 0.0 && double.IsFinite(maxDeflectionRad) &&
                    normalizedRatePerSec > 0.0 && double.IsFinite(normalizedRatePerSec) &&
                    double.IsFinite(controlSign) && controlSign != 0.0;
            }
        }

        internal bool TryForcePerQ(in DVector3 u, double mach, out DVector3 fq, out DVector3 mq)
        {
            fq = DVector3.zero;
            mq = DVector3.zero;
            LocalFlow(u, out double vcn2, out DVector3 vhat, out DVector3 liftDir);
            if (!(vcn2 > 1e-18)) return true;   // 气流沿展向：合法零

            double vc = DVector3.Dot(u, axisChord);
            double vn = DVector3.Dot(u, axisNormal);
            double alphaLocalDeg = Math.Atan2(-vn, vc) * AeroMath.Rad2Deg;
            if (!airfoil.TryClCd(mach, alphaLocalDeg, out double cl, out double cd)) return false;
            fq = (liftDir * cl - vhat * cd) * (area * vcn2);
            mq = AeroMath.Cross(position, fq);
            return true;
        }

        /// <summary>
        /// 控制面单位归一化通道偏转（s=1 ⇒ δ=maxDeflectionRad）的力/力矩导数/q。
        /// 只改升力（数据无 CD 控制导数）；非该通道/非操纵面 ⇒ 合法零。
        /// </summary>
        internal bool TryControlForcePerQ(in DVector3 u, double mach, int channel, out DVector3 fqDeriv,
            out DVector3 mqDeriv)
        {
            fqDeriv = DVector3.zero;
            mqDeriv = DVector3.zero;
            if (controlChannel != channel || controlChannel == 0 || !(maxDeflectionRad > 0.0)) return true;
            LocalFlow(u, out double vcn2, out _, out DVector3 liftDir);
            if (!(vcn2 > 1e-18)) return true;
            if (!airfoil.TryClDeflect(mach, out double clDeflect)) return false;
            double controlCl = clDeflect * maxDeflectionRad * controlSign;
            fqDeriv = liftDir * (controlCl * area * vcn2);
            mqDeriv = AeroMath.Cross(position, fqDeriv);
            return true;
        }

        private void LocalFlow(in DVector3 u, out double vcn2, out DVector3 vhat, out DVector3 liftDir)
        {
            double vc = DVector3.Dot(u, axisChord);
            double vn = DVector3.Dot(u, axisNormal);
            vcn2 = vc * vc + vn * vn;
            if (!(vcn2 > 1e-18))
            {
                vhat = DVector3.zero;
                liftDir = DVector3.zero;
                return;
            }
            double vcnSpeed = Math.Sqrt(vcn2);
            vhat = (axisChord * vc + axisNormal * vn) / vcnSpeed;
            liftDir = axisNormal - vhat * DVector3.Dot(axisNormal, vhat);
            double ln = liftDir.magnitude;
            if (ln > 1e-9) liftDir = liftDir / ln;
            else liftDir = axisChord;   // α=±90°：法向与气流共线，取确定性弦向 fallback
        }
    }

    /// <summary>
    /// **B1/B2a/B2b1 Group T2 解耦气动表**（纯；单 part 无 Map；主线程烘焙、热路径只读插值）。
    ///
    /// 轴向 +X 右 / +Y 上 / +Z 前；u = 船穿气流方向；α = 仰角 [-90,90]，β = 方位 [-180,180]，
    /// M = |vAir|/a。表：纵向 Dα/Lα/全力矩 (Mx,My,Mz)（α×M）、侧向 Dβ/Yβ/全力矩（β×M）；
    /// 运行期阻力/力矩都按 `wLong=max(cosβ,0)²` 混合：`D=wLong·Dα+(1−wLong)·Dβ`，
    /// `M_ref=wLong·M_long+(1−wLong)·M_lat`（关于组体原点）；风轴
    /// `x_w=u, z_w=normalize(up−u.y·u), y_w=z_w×x_w`，`F/q = −D·x_w + Y·y_w + L·z_w`。
    /// `M_com = M_ref − com×F`。
    /// B1 盒元素 L=Y=0；B2a 翼面提供 L/D；B2b1 操纵面 clDeflect 控制导数按通道（Pitch/Roll/Yaw）
    /// 以归一化偏转 `controlActual` 加入（`TryEvaluate` 重载；旧重载=零偏转）。
    /// 隐式阻力：`x=|F_drag|·dt/(m·|vAir|)`，`F_drag→F_drag/(1+x)`（只作用平移阻力；表力矩不另缩）。
    /// 热路径无 Math.Atan2/exp、无分配；网格/插值确定性。
    /// </summary>
    internal sealed class GroupAeroTable
    {
        internal const int AlphaCount = 13;
        internal const int BetaCount = 7;
        internal const int MachCount = 8;

        internal static readonly double[] AlphaDeg =
            { -90.0, -60.0, -40.0, -30.0, -20.0, -10.0, 0.0, 10.0, 20.0, 30.0, 40.0, 60.0, 90.0 };
        internal static readonly double[] BetaDeg =
            { -180.0, -90.0, -30.0, 0.0, 30.0, 90.0, 180.0 };
        internal static readonly double[] MachGrid =
            { 0.0, 0.2, 0.5, 0.8, 0.95, 1.1, 2.0, 5.0 };

        private readonly double[] dragAlpha;
        private readonly double[] liftAlpha;
        private readonly double[] longMx;
        private readonly double[] longMy;
        private readonly double[] longMz;
        private readonly double[] dragBeta;
        private readonly double[] sideBeta;
        private readonly double[] latMx;
        private readonly double[] latMy;
        private readonly double[] latMz;

        // B2b1：每通道控制导数 [channel 0=Pitch,1=Roll,2=Yaw][grid]；无操纵面时为 null。
        private readonly double[][]? ctrlLongD;
        private readonly double[][]? ctrlLongL;
        private readonly double[][]? ctrlLongMx;
        private readonly double[][]? ctrlLongMy;
        private readonly double[][]? ctrlLongMz;
        private readonly double[][]? ctrlLatD;
        private readonly double[][]? ctrlLatY;
        private readonly double[][]? ctrlLatMx;
        private readonly double[][]? ctrlLatMy;
        private readonly double[][]? ctrlLatMz;

        internal readonly bool hasGeometry;
        internal readonly int geometryVersion;
        internal readonly bool hasControlSurfaces;
        internal readonly double controlPitchRate;
        internal readonly double controlRollRate;
        internal readonly double controlYawRate;

        private GroupAeroTable(int geometryVersion, bool hasGeometry,
            double[] dragAlpha, double[] liftAlpha, double[] longMx, double[] longMy, double[] longMz,
            double[] dragBeta, double[] sideBeta, double[] latMx, double[] latMy, double[] latMz,
            bool hasControlSurfaces, double controlPitchRate, double controlRollRate, double controlYawRate,
            double[][]? ctrlLongD, double[][]? ctrlLongL, double[][]? ctrlLongMx, double[][]? ctrlLongMy,
            double[][]? ctrlLongMz, double[][]? ctrlLatD, double[][]? ctrlLatY, double[][]? ctrlLatMx,
            double[][]? ctrlLatMy, double[][]? ctrlLatMz)
        {
            this.geometryVersion = geometryVersion;
            this.hasGeometry = hasGeometry;
            this.dragAlpha = dragAlpha;
            this.liftAlpha = liftAlpha;
            this.longMx = longMx;
            this.longMy = longMy;
            this.longMz = longMz;
            this.dragBeta = dragBeta;
            this.sideBeta = sideBeta;
            this.latMx = latMx;
            this.latMy = latMy;
            this.latMz = latMz;
            this.hasControlSurfaces = hasControlSurfaces;
            this.controlPitchRate = controlPitchRate;
            this.controlRollRate = controlRollRate;
            this.controlYawRate = controlYawRate;
            this.ctrlLongD = ctrlLongD;
            this.ctrlLongL = ctrlLongL;
            this.ctrlLongMx = ctrlLongMx;
            this.ctrlLongMy = ctrlLongMy;
            this.ctrlLongMz = ctrlLongMz;
            this.ctrlLatD = ctrlLatD;
            this.ctrlLatY = ctrlLatY;
            this.ctrlLatMx = ctrlLatMx;
            this.ctrlLatMy = ctrlLatMy;
            this.ctrlLatMz = ctrlLatMz;
        }

        internal static GroupAeroTable Empty(int geometryVersion)
        {
            return new GroupAeroTable(geometryVersion, false,
                new double[AlphaCount * MachCount], new double[AlphaCount * MachCount],
                new double[AlphaCount * MachCount], new double[AlphaCount * MachCount], new double[AlphaCount * MachCount],
                new double[BetaCount * MachCount], new double[BetaCount * MachCount],
                new double[BetaCount * MachCount], new double[BetaCount * MachCount], new double[BetaCount * MachCount],
                false, 0.0, 0.0, 0.0,
                null, null, null, null, null, null, null, null, null, null);
        }

        internal double ControlRate(int channel)
            => channel == 0 ? controlPitchRate : channel == 1 ? controlRollRate : channel == 2 ? controlYawRate : 0.0;

        /// <summary>B1 兼容入口：单盒表（无翼面）。</summary>
        internal static bool TryBuild(in AeroBoxElement box, int geometryVersion, out GroupAeroTable? table)
            => TryBuild(new[] { box }, Array.Empty<AeroWingElement>(), geometryVersion, out table);

        /// <summary>
        /// 从盒/翼面列表烘焙解耦表；任一元素无效或翼型 α/M 越界 ⇒ false（调用方失败/红，不默认）。
        /// </summary>
        internal static bool TryBuild(IReadOnlyList<AeroBoxElement> boxes, IReadOnlyList<AeroWingElement> wings,
            int geometryVersion, out GroupAeroTable? table)
        {
            table = null;
            if (boxes == null || wings == null) return false;
            if (boxes.Count == 0 && wings.Count == 0) return false;
            for (int i = 0; i < boxes.Count; i++)
                if (!boxes[i].IsValid) return false;
            for (int i = 0; i < wings.Count; i++)
                if (wings[i] == null || !wings[i].IsValid) return false;

            var dAlpha = new double[AlphaCount * MachCount];
            var lAlpha = new double[AlphaCount * MachCount];
            var lMx = new double[AlphaCount * MachCount];
            var lMy = new double[AlphaCount * MachCount];
            var lMz = new double[AlphaCount * MachCount];
            var dBeta = new double[BetaCount * MachCount];
            var sBeta = new double[BetaCount * MachCount];
            var tMx = new double[BetaCount * MachCount];
            var tMy = new double[BetaCount * MachCount];
            var tMz = new double[BetaCount * MachCount];

            for (int a = 0; a < AlphaCount; a++)
            {
                double ar = AlphaDeg[a] * AeroMath.Deg2Rad;
                double sinA = Math.Sin(ar), cosA = Math.Cos(ar);
                var u = new DVector3(0.0, sinA, cosA);
                var z = new DVector3(0.0, cosA, -sinA);
                for (int m = 0; m < MachCount; m++)
                {
                    DVector3 fq = DVector3.zero, mq = DVector3.zero;
                    for (int i = 0; i < boxes.Count; i++)
                    {
                        DVector3 fb = boxes[i].ForcePerQ(u);
                        fq += fb;
                        mq += Cross(boxes[i].center, fb);
                    }
                    for (int i = 0; i < wings.Count; i++)
                    {
                        if (!wings[i].TryForcePerQ(u, MachGrid[m], out DVector3 fw, out DVector3 mw))
                            return false;
                        fq += fw;
                        mq += mw;
                    }
                    int k = a * MachCount + m;
                    dAlpha[k] = -DVector3.Dot(fq, u);
                    lAlpha[k] = DVector3.Dot(fq, z);
                    lMx[k] = mq.x;
                    lMy[k] = mq.y;
                    lMz[k] = mq.z;
                }
            }

            for (int b = 0; b < BetaCount; b++)
            {
                double br = BetaDeg[b] * AeroMath.Deg2Rad;
                double sinB = Math.Sin(br), cosB = Math.Cos(br);
                var u = new DVector3(sinB, 0.0, cosB);
                var y = new DVector3(cosB, 0.0, -sinB);
                for (int m = 0; m < MachCount; m++)
                {
                    DVector3 fq = DVector3.zero, mq = DVector3.zero;
                    for (int i = 0; i < boxes.Count; i++)
                    {
                        DVector3 fb = boxes[i].ForcePerQ(u);
                        fq += fb;
                        mq += Cross(boxes[i].center, fb);
                    }
                    for (int i = 0; i < wings.Count; i++)
                    {
                        if (!wings[i].TryForcePerQ(u, MachGrid[m], out DVector3 fw, out DVector3 mw))
                            return false;
                        fq += fw;
                        mq += mw;
                    }
                    int k = b * MachCount + m;
                    dBeta[k] = -DVector3.Dot(fq, u);
                    sBeta[k] = DVector3.Dot(fq, y);
                    tMx[k] = mq.x;
                    tMy[k] = mq.y;
                    tMz[k] = mq.z;
                }
            }

            bool hasControls = false;
            var rates = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            var rateSeen = new bool[3];
            for (int i = 0; i < wings.Count; i++)
            {
                int ch = wings[i].controlChannel;
                if (ch <= 0) continue;
                hasControls = true;
                int ci = ch - 1;
                if (!(wings[i].normalizedRatePerSec < rates[ci])) continue;
                rates[ci] = wings[i].normalizedRatePerSec;
                rateSeen[ci] = true;
            }
            for (int c = 0; c < 3; c++)
                if (!rateSeen[c]) rates[c] = 0.0;

            double[][]? cLongD = null, cLongL = null, cLongMx = null, cLongMy = null, cLongMz = null;
            double[][]? cLatD = null, cLatY = null, cLatMx = null, cLatMy = null, cLatMz = null;
            if (hasControls)
            {
                static double[][] Alloc3()
                    => new[] { new double[AlphaCount * MachCount], new double[AlphaCount * MachCount],
                        new double[AlphaCount * MachCount] };
                static double[][] Alloc3Beta()
                    => new[] { new double[BetaCount * MachCount], new double[BetaCount * MachCount],
                        new double[BetaCount * MachCount] };
                cLongD = Alloc3(); cLongL = Alloc3(); cLongMx = Alloc3(); cLongMy = Alloc3(); cLongMz = Alloc3();
                cLatD = Alloc3Beta(); cLatY = Alloc3Beta(); cLatMx = Alloc3Beta(); cLatMy = Alloc3Beta(); cLatMz = Alloc3Beta();

                for (int c = 1; c <= 3; c++)
                {
                    int ci = c - 1;
                    for (int a = 0; a < AlphaCount; a++)
                    {
                        double ar = AlphaDeg[a] * AeroMath.Deg2Rad;
                        double sinA = Math.Sin(ar), cosA = Math.Cos(ar);
                        var u = new DVector3(0.0, sinA, cosA);
                        var z = new DVector3(0.0, cosA, -sinA);
                        for (int m = 0; m < MachCount; m++)
                        {
                            DVector3 dF = DVector3.zero, dM = DVector3.zero;
                            for (int i = 0; i < wings.Count; i++)
                            {
                                if (!wings[i].TryControlForcePerQ(u, MachGrid[m], c, out DVector3 fw, out DVector3 mw))
                                    return false;
                                dF += fw; dM += mw;
                            }
                            int k = a * MachCount + m;
                            cLongD[ci][k] = -DVector3.Dot(dF, u);
                            cLongL[ci][k] = DVector3.Dot(dF, z);
                            cLongMx[ci][k] = dM.x;
                            cLongMy[ci][k] = dM.y;
                            cLongMz[ci][k] = dM.z;
                        }
                    }
                    for (int b = 0; b < BetaCount; b++)
                    {
                        double br = BetaDeg[b] * AeroMath.Deg2Rad;
                        double sinB = Math.Sin(br), cosB = Math.Cos(br);
                        var u = new DVector3(sinB, 0.0, cosB);
                        var y = new DVector3(cosB, 0.0, -sinB);
                        for (int m = 0; m < MachCount; m++)
                        {
                            DVector3 dF = DVector3.zero, dM = DVector3.zero;
                            for (int i = 0; i < wings.Count; i++)
                            {
                                if (!wings[i].TryControlForcePerQ(u, MachGrid[m], c, out DVector3 fw, out DVector3 mw))
                                    return false;
                                dF += fw; dM += mw;
                            }
                            int k = b * MachCount + m;
                            cLatD[ci][k] = -DVector3.Dot(dF, u);
                            cLatY[ci][k] = DVector3.Dot(dF, y);
                            cLatMx[ci][k] = dM.x;
                            cLatMy[ci][k] = dM.y;
                            cLatMz[ci][k] = dM.z;
                        }
                    }
                }
            }

            table = new GroupAeroTable(geometryVersion, true,
                dAlpha, lAlpha, lMx, lMy, lMz, dBeta, sBeta, tMx, tMy, tMz,
                hasControls, rates[0], rates[1], rates[2],
                cLongD, cLongL, cLongMx, cLongMy, cLongMz, cLatD, cLatY, cLatMx, cLatMy, cLatMz);
            return true;
        }

        internal double DragAlphaValue(int alphaIndex, int machIndex) => dragAlpha[alphaIndex * MachCount + machIndex];
        internal double LiftAlphaValue(int alphaIndex, int machIndex) => liftAlpha[alphaIndex * MachCount + machIndex];
        internal double LongMomentXValue(int alphaIndex, int machIndex) => longMx[alphaIndex * MachCount + machIndex];
        internal double LongMomentYValue(int alphaIndex, int machIndex) => longMy[alphaIndex * MachCount + machIndex];
        internal double LongMomentZValue(int alphaIndex, int machIndex) => longMz[alphaIndex * MachCount + machIndex];
        internal double DragBetaValue(int betaIndex, int machIndex) => dragBeta[betaIndex * MachCount + machIndex];
        internal double SideBetaValue(int betaIndex, int machIndex) => sideBeta[betaIndex * MachCount + machIndex];
        internal double LatMomentXValue(int betaIndex, int machIndex) => latMx[betaIndex * MachCount + machIndex];
        internal double LatMomentYValue(int betaIndex, int machIndex) => latMy[betaIndex * MachCount + machIndex];
        internal double LatMomentZValue(int betaIndex, int machIndex) => latMz[betaIndex * MachCount + machIndex];

        internal double ControlLongLValue(int channel, int alphaIndex, int machIndex)
            => ctrlLongL == null ? 0.0 : ctrlLongL[channel][alphaIndex * MachCount + machIndex];
        internal double ControlLongMxValue(int channel, int alphaIndex, int machIndex)
            => ctrlLongMx == null ? 0.0 : ctrlLongMx[channel][alphaIndex * MachCount + machIndex];
        internal double ControlLatYValue(int channel, int betaIndex, int machIndex)
            => ctrlLatY == null ? 0.0 : ctrlLatY[channel][betaIndex * MachCount + machIndex];
        internal double ControlLatMxValue(int channel, int betaIndex, int machIndex)
            => ctrlLatMx == null ? 0.0 : ctrlLatMx[channel][betaIndex * MachCount + machIndex];

        /// <summary>B7a：操纵面实际控制力矩容量（Nm，本体系；每轴按各通道 ±1 的最大力矩差求和）。
        /// 只读调用 TryEvaluate(dt=0)；不改气动/力矩公式。</summary>
        internal bool TryControlTorqueCapacity(in DVector3 vAirWorld, DQuaternion rotation, double rho,
            double soundSpeed, double mass, in DVector3 comBody, out DVector3 capacityBody)
        {
            capacityBody = DVector3.zero;
            if (!hasControlSurfaces) return true;
            if (!TryEvaluate(vAirWorld, rotation, rho, soundSpeed, mass, 0.0, comBody, DVector3.zero,
                    out _, out DVector3 baseTorque)) return false;
            for (int c = 0; c < 3; c++)
            {
                DVector3 controlPos = new(c == 0 ? 1.0 : 0.0, c == 1 ? 1.0 : 0.0, c == 2 ? 1.0 : 0.0);
                DVector3 controlNeg = new(c == 0 ? -1.0 : 0.0, c == 1 ? -1.0 : 0.0, c == 2 ? -1.0 : 0.0);
                if (!TryEvaluate(vAirWorld, rotation, rho, soundSpeed, mass, 0.0, comBody, controlPos,
                        out _, out DVector3 torquePos)) return false;
                if (!TryEvaluate(vAirWorld, rotation, rho, soundSpeed, mass, 0.0, comBody, controlNeg,
                        out _, out DVector3 torqueNeg)) return false;
                DVector3 dPos = torquePos - baseTorque;
                DVector3 dNeg = torqueNeg - baseTorque;
                capacityBody.x += Math.Max(Math.Abs(dPos.x), Math.Abs(dNeg.x));
                capacityBody.y += Math.Max(Math.Abs(dPos.y), Math.Abs(dNeg.y));
                capacityBody.z += Math.Max(Math.Abs(dPos.z), Math.Abs(dNeg.z));
            }
            return true;
        }

        /// <summary>B7b：三通道控制效能列（本体系 Nm / 归一化偏转），(pos−neg)/2；给操纵面分配用。
        /// B6b-4 性能：控制项在 TryEvaluate 中线性叠加，故列 = q·(M_c − com×(f_q,c)) 可直接由
        /// 导数表与一次几何定位算出（原实现 7 次完整 TryEvaluate：base + 3 通道 ±1）。</summary>
        internal bool TryControlTorqueColumns(in DVector3 vAirWorld, DQuaternion rotation, double rho,
            double soundSpeed, double mass, in DVector3 comBody,
            out DVector3 pitch, out DVector3 roll, out DVector3 yaw)
        {
            pitch = roll = yaw = DVector3.zero;
            if (!hasControlSurfaces) return true;
            if (!hasGeometry) return true;
            if (!(rho > 0.0)) return true;
            double speedWorld = vAirWorld.magnitude;
            if (!(speedWorld > 0.0)) return true;
            if (!(soundSpeed > 0.0) || !(mass > 0.0)) return false;

            DVector3 body = DVector3.Rotate(vAirWorld, DQuaternion.Inverse(rotation));
            double speed = body.magnitude;
            if (!(speed > 0.0)) return true;
            DVector3 u = body / speed;
            double alpha = AeroMath.Atan2Approx(u.y, Math.Sqrt(u.x * u.x + u.z * u.z));
            double beta = AeroMath.Atan2Approx(u.x, u.z);
            double alphaDeg = alpha * AeroMath.Rad2Deg;
            double betaDeg = beta * AeroMath.Rad2Deg;
            if (alphaDeg < AlphaDeg[0]) alphaDeg = AlphaDeg[0];
            else if (alphaDeg > AlphaDeg[AlphaCount - 1]) alphaDeg = AlphaDeg[AlphaCount - 1];
            if (betaDeg < BetaDeg[0]) betaDeg = BetaDeg[0];
            else if (betaDeg > BetaDeg[BetaCount - 1]) betaDeg = BetaDeg[BetaCount - 1];
            double mach = speed / soundSpeed;
            if (!TrySegment(AlphaDeg, alphaDeg, out int ai, out double af)) return false;
            if (!TrySegment(BetaDeg, betaDeg, out int bi, out double bf)) return false;
            if (!TrySegment(MachGrid, mach, out int mi, out double mf)) return false;
            int aBase = ai * MachCount + mi;
            int bBase = bi * MachCount + mi;

            double cosB = Math.Cos(beta);
            double wLong = cosB > 0.0 ? cosB * cosB : 0.0;
            double wLat = 1.0 - wLong;
            DVector3 z = DVector3.up - u * u.y;
            double zn = z.magnitude;
            if (zn < 1e-9)
            {
                z = DVector3.forward - u * u.z;
                zn = z.magnitude;
            }
            if (zn > 1e-12) z = z / zn;
            else z = DVector3.up;
            DVector3 y = Cross(z, u);
            double q = 0.5 * rho * speed * speed;

            for (int c = 0; c < 3; c++)
            {
                double dDl = InterpAt(ctrlLongD![c], aBase, mf, af);
                double dLl = InterpAt(ctrlLongL![c], aBase, mf, af);
                double dMxl = InterpAt(ctrlLongMx![c], aBase, mf, af);
                double dMyl = InterpAt(ctrlLongMy![c], aBase, mf, af);
                double dMzl = InterpAt(ctrlLongMz![c], aBase, mf, af);
                double dDt = InterpAt(ctrlLatD![c], bBase, mf, bf);
                double dYt = InterpAt(ctrlLatY![c], bBase, mf, bf);
                double dMxt = InterpAt(ctrlLatMx![c], bBase, mf, bf);
                double dMyt = InterpAt(ctrlLatMy![c], bBase, mf, bf);
                double dMzt = InterpAt(ctrlLatMz![c], bBase, mf, bf);
                DVector3 mCoeff = new DVector3(dMxl, dMyl, dMzl) * wLong
                    + new DVector3(dMxt, dMyt, dMzt) * wLat;
                double dDrag = wLong * dDl + wLat * dDt;
                DVector3 fPerQ = (-u) * dDrag + y * dYt + z * dLl;
                DVector3 col = (mCoeff - Cross(comBody, fPerQ)) * q;
                if (c == 0) pitch = col; else if (c == 1) roll = col; else yaw = col;
            }
            return true;
        }

        /// <summary>B1/B2a 兼容入口：零偏转。</summary>
        internal bool TryEvaluate(in DVector3 vAirWorld, DQuaternion rotation, double rho, double soundSpeed,
            double mass, double dtSeconds, in DVector3 comBody, out DVector3 accelWorld, out DVector3 torqueBody)
            => TryEvaluate(vAirWorld, rotation, rho, soundSpeed, mass, dtSeconds, comBody, DVector3.zero,
                out accelWorld, out torqueBody);

        /// <summary>
        /// 热路径评估：世界系 `vAirWorld`（船相对大气速度）→ 本体系 → α/β/M → 解耦表 + 控制导数 →
        /// 隐式阻力 → 世界系加速度（已含 /m）与本体系气动力矩（关于 `comBody`）。
        /// `controlActual` 分量顺序 = (pitch, roll, yaw)，归一化 [-1,1]。
        /// 无几何/真空/零速度 ⇒ 合法零（true）；质量/音速缺失、Mach 超表 ⇒ false（调用方失败，不默认）。
        /// </summary>
        internal bool TryEvaluate(in DVector3 vAirWorld, DQuaternion rotation, double rho, double soundSpeed,
            double mass, double dtSeconds, in DVector3 comBody, in DVector3 controlActual,
            out DVector3 accelWorld, out DVector3 torqueBody)
        {
            accelWorld = DVector3.zero;
            torqueBody = DVector3.zero;
            if (!hasGeometry) return true;
            if (!(rho > 0.0)) return true;
            double speedWorld = vAirWorld.magnitude;
            if (!(speedWorld > 0.0)) return true;
            if (!(soundSpeed > 0.0) || !(mass > 0.0)) return false;

            DVector3 body = DVector3.Rotate(vAirWorld, DQuaternion.Inverse(rotation));
            double speed = body.magnitude;
            if (!(speed > 0.0)) return true;
            DVector3 u = body / speed;

            double alpha = AeroMath.Atan2Approx(u.y, Math.Sqrt(u.x * u.x + u.z * u.z));
            double beta = AeroMath.Atan2Approx(u.x, u.z);
            double alphaDeg = alpha * AeroMath.Rad2Deg;
            double betaDeg = beta * AeroMath.Rad2Deg;
            // 角度由单位速度算出，物理上已落在表界内；只做边界数值夹紧（避免 ±90/±180 的末位舍入误判缺数据）。
            if (alphaDeg < AlphaDeg[0]) alphaDeg = AlphaDeg[0];
            else if (alphaDeg > AlphaDeg[AlphaCount - 1]) alphaDeg = AlphaDeg[AlphaCount - 1];
            if (betaDeg < BetaDeg[0]) betaDeg = BetaDeg[0];
            else if (betaDeg > BetaDeg[BetaCount - 1]) betaDeg = BetaDeg[BetaCount - 1];
            double mach = speed / soundSpeed;

            // B6b-4 性能：网格分段查找每个评估只做一次（原实现每次 Interp 都重扫 α/β/Mach 网格；
            // 基础 10 次 + 操纵面最多 30 次插值 ⇒ 反复线性扫描）。分段/分数与旧 Interp 逐位同算法。
            if (!TrySegment(AlphaDeg, alphaDeg, out int ai, out double af)) return false;
            if (!TrySegment(BetaDeg, betaDeg, out int bi, out double bf)) return false;
            if (!TrySegment(MachGrid, mach, out int mi, out double mf)) return false;
            int aBase = ai * MachCount + mi;
            int bBase = bi * MachCount + mi;
            double dAlpha = InterpAt(dragAlpha, aBase, mf, af);
            double lift = InterpAt(liftAlpha, aBase, mf, af);
            double lMxValue = InterpAt(longMx, aBase, mf, af);
            double lMyValue = InterpAt(longMy, aBase, mf, af);
            double lMzValue = InterpAt(longMz, aBase, mf, af);
            double dBetaValue = InterpAt(dragBeta, bBase, mf, bf);
            double side = InterpAt(sideBeta, bBase, mf, bf);
            double tMxValue = InterpAt(latMx, bBase, mf, bf);
            double tMyValue = InterpAt(latMy, bBase, mf, bf);
            double tMzValue = InterpAt(latMz, bBase, mf, bf);

            double cosB = Math.Cos(beta);
            double wLong = cosB > 0.0 ? cosB * cosB : 0.0;
            double totalDrag = wLong * dAlpha + (1.0 - wLong) * dBetaValue;
            double totalLift = lift;
            double totalSide = side;
            DVector3 mLong = new DVector3(lMxValue, lMyValue, lMzValue);
            DVector3 mLat = new DVector3(tMxValue, tMyValue, tMzValue);
            DVector3 mRefCoeff = mLong * wLong + mLat * (1.0 - wLong);

            if (hasControlSurfaces)
            {
                for (int ch = 0; ch < 3; ch++)
                {
                    double s = ch == 0 ? controlActual.x : ch == 1 ? controlActual.y : controlActual.z;
                    if (s == 0.0) continue;
                    double dDl = InterpAt(ctrlLongD![ch], aBase, mf, af);
                    double dLl = InterpAt(ctrlLongL![ch], aBase, mf, af);
                    double dMxl = InterpAt(ctrlLongMx![ch], aBase, mf, af);
                    double dMyl = InterpAt(ctrlLongMy![ch], aBase, mf, af);
                    double dMzl = InterpAt(ctrlLongMz![ch], aBase, mf, af);
                    double dDt = InterpAt(ctrlLatD![ch], bBase, mf, bf);
                    double dYt = InterpAt(ctrlLatY![ch], bBase, mf, bf);
                    double dMxt = InterpAt(ctrlLatMx![ch], bBase, mf, bf);
                    double dMyt = InterpAt(ctrlLatMy![ch], bBase, mf, bf);
                    double dMzt = InterpAt(ctrlLatMz![ch], bBase, mf, bf);

                    totalDrag += s * (wLong * dDl + (1.0 - wLong) * dDt);
                    totalLift += s * dLl;
                    totalSide += s * dYt;
                    mRefCoeff += s * (new DVector3(dMxl, dMyl, dMzl) * wLong
                        + new DVector3(dMxt, dMyt, dMzt) * (1.0 - wLong));
                }
            }

            DVector3 z = DVector3.up - u * u.y;
            double zn = z.magnitude;
            if (zn < 1e-9)
            {
                z = DVector3.forward - u * u.z;
                zn = z.magnitude;
            }
            if (zn > 1e-12) z = z / zn;
            else z = DVector3.up;   // u 与 up/forward 都共线不可能（u 是单位）；防御
            DVector3 y = Cross(z, u);

            DVector3 fq = -u * totalDrag + y * totalSide + z * totalLift;
            double q = 0.5 * rho * speed * speed;
            DVector3 force = fq * q;

            if (dtSeconds > 0.0)
            {
                DVector3 dragForce = -u * (totalDrag * q);
                double x = dragForce.magnitude * dtSeconds / (mass * speed);
                if (x > 0.0) force = force - dragForce + dragForce / (1.0 + x);
            }

            DVector3 mRef = mRefCoeff * q;
            torqueBody = mRef - Cross(comBody, force);
            accelWorld = DVector3.Rotate(force / mass, rotation);
            return true;
        }

        /// <summary>B6b-4：在已定位的 (轴段, Mach 段) 基址上做双线性插值（与旧 Interp 同公式/同归约序）。</summary>
        private static double InterpAt(double[] table, int baseIndex, double mf, double gf)
        {
            int i0 = baseIndex;
            int i1 = baseIndex + 1;
            int i2 = baseIndex + MachCount;
            int i3 = i2 + 1;
            double a = table[i0] + (table[i1] - table[i0]) * mf;
            double b = table[i2] + (table[i3] - table[i2]) * mf;
            return a + (b - a) * gf;
        }

        private static bool TrySegment(double[] grid, double value, out int index, out double fraction)
        {
            index = 0;
            fraction = 0.0;
            if (grid.Length < 2) return false;
            int last = grid.Length - 1;
            if (!(value >= grid[0] && value <= grid[last])) return false;
            int i = 0;
            while (i < last - 1 && value > grid[i + 1]) i++;
            if (value >= grid[last]) i = last - 1;
            double span = grid[i + 1] - grid[i];
            if (!(span > 0.0)) return false;
            index = i;
            fraction = (value - grid[i]) / span;
            if (fraction < 0.0) fraction = 0.0;
            else if (fraction > 1.0) fraction = 1.0;
            return true;
        }

        private static DVector3 Cross(in DVector3 a, in DVector3 b)
            => new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }
}
