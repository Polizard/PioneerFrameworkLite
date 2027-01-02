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
        /// <summary>控制面单位偏转（弧度，|δ| 单侧）的阻力增量导数（0 = 无阻力增量）。</summary>
        internal readonly double cdDeflectPerRadian;
        internal readonly double[] alphaDeg;
        internal readonly double[] cl;
        internal readonly double[] cd;

        internal AeroAirfoilSlice(double mach, double clDeflectPerRadian, double[] alphaDeg, double[] cl, double[] cd,
            double cdDeflectPerRadian = 0.0)
        {
            this.mach = mach;
            this.clDeflectPerRadian = clDeflectPerRadian;
            this.cdDeflectPerRadian = cdDeflectPerRadian;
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
                if (!double.IsFinite(slice.cdDeflectPerRadian) || slice.cdDeflectPerRadian < 0.0) return false;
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
                    (double[])slice.alphaDeg.Clone(), (double[])slice.cl.Clone(), (double[])slice.cd.Clone(),
                    slice.cdDeflectPerRadian);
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
            int si = slices.Length == 1 ? 0 : MachSegment(mach);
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

        /// <summary>控制面升力导数与阻力增量导数一次 Mach 分段求值；Mach 越界 ⇒ false（表达式与原两个入口一致）。</summary>
        internal bool TryDeflectDerivatives(double mach, out double clDeflect, out double cdDeflect)
        {
            clDeflect = 0.0;
            cdDeflect = 0.0;
            if (slices.Length == 0) return false;
            if (!(mach >= slices[0].mach && mach <= slices[slices.Length - 1].mach)) return false;
            if (slices.Length == 1)
            {
                clDeflect = slices[0].clDeflectPerRadian;
                cdDeflect = slices[0].cdDeflectPerRadian;
                return true;
            }
            int si = MachSegment(mach);
            double span = slices[si + 1].mach - slices[si].mach;
            double mf = span > 0.0 ? (mach - slices[si].mach) / span : 0.0;
            if (mf < 0.0) mf = 0.0; else if (mf > 1.0) mf = 1.0;
            clDeflect = slices[si].clDeflectPerRadian
                + (slices[si + 1].clDeflectPerRadian - slices[si].clDeflectPerRadian) * mf;
            cdDeflect = slices[si].cdDeflectPerRadian
                + (slices[si + 1].cdDeflectPerRadian - slices[si].cdDeflectPerRadian) * mf;
            return true;
        }

        /// <summary>控制面升力导数 clDeflectPerRadian(M)；Mach 越界 ⇒ false。</summary>
        internal bool TryClDeflect(double mach, out double clDeflect)
            => TryDeflectDerivatives(mach, out clDeflect, out _);

        /// <summary>控制面阻力增量导数 cdDeflectPerRadian(M)；Mach 越界 ⇒ false。</summary>
        internal bool TryCdDeflect(double mach, out double cdDeflect)
            => TryDeflectDerivatives(mach, out _, out cdDeflect);

        private int MachSegment(double mach)
        {
            int last = slices.Length - 1;
            int lo = 0, hi = last - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (mach > slices[mid + 1].mach) lo = mid + 1; else hi = mid;
            }
            if (mach >= slices[last].mach) lo = last - 1;
            return lo;
        }

        private static bool InterpSlice(in AeroAirfoilSlice slice, double alphaDeg, out double cl, out double cd)
        {
            cl = 0.0;
            cd = 0.0;
            int n = slice.alphaDeg.Length;
            if (n < 2) return false;
            if (!(alphaDeg >= slice.alphaDeg[0] && alphaDeg <= slice.alphaDeg[n - 1])) return false;
            int lo = 0, hi = n - 2;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (alphaDeg > slice.alphaDeg[mid + 1]) lo = mid + 1; else hi = mid;
            }
            int i = lo;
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
            if (!ComputeLocalFlow(u, axisChord, axisNormal, out double vcn2, out double alphaLocalDeg,
                    out DVector3 vhat, out DVector3 liftDir)) return true;   // 气流沿展向：合法零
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
            if (!ComputeLocalFlow(u, axisChord, axisNormal, out double vcn2, out _, out _, out DVector3 liftDir))
                return true;
            if (!airfoil.TryClDeflect(mach, out double clDeflect)) return false;
            double controlCl = clDeflect * maxDeflectionRad * controlSign;
            fqDeriv = liftDir * (controlCl * area * vcn2);
            mqDeriv = AeroMath.Cross(position, fqDeriv);
            return true;
        }

        /// <summary>
        /// 控制面归一化偏转的**阻力增量**导数/q（按 |s| 单侧线性：ΔCD = cdDeflectPerRadian·maxDeflectionRad；
        /// 方向沿局部气流反方向 −v̂，与 controlSign/偏转正负无关）。
        /// 只改阻力（不叠加升力）；非该通道/非操纵面 ⇒ 合法零；翼型 Mach 越界/数据非法 ⇒ false。
        /// </summary>
        internal bool TryControlDragForcePerQ(in DVector3 u, double mach, int channel, out DVector3 fqDeriv,
            out DVector3 mqDeriv)
        {
            fqDeriv = DVector3.zero;
            mqDeriv = DVector3.zero;
            if (controlChannel != channel || controlChannel == 0 || !(maxDeflectionRad > 0.0)) return true;
            if (!ComputeLocalFlow(u, axisChord, axisNormal, out double vcn2, out _, out DVector3 vhat, out _))
                return true;
            if (!airfoil.TryCdDeflect(mach, out double cdDeflect)) return false;
            double controlCd = cdDeflect * maxDeflectionRad;
            fqDeriv = -vhat * (controlCd * area * vcn2);
            mqDeriv = AeroMath.Cross(position, fqDeriv);
            return true;
        }

        /// <summary>2026-12-25：统一局部流计算（正交归一翼轴解析式，去冗余投影/二次 sqrt；行为同旧 LocalFlow）。
        /// 返回 false = 气流沿展向（vcn²≤1e-18，合法零）。</summary>
        internal static bool ComputeLocalFlow(in DVector3 u, in DVector3 axisChord, in DVector3 axisNormal,
            out double vcn2, out double localAlphaDeg, out DVector3 vhat, out DVector3 liftDir)
        {
            vcn2 = 0.0;
            localAlphaDeg = 0.0;
            vhat = DVector3.zero;
            liftDir = DVector3.zero;
            double vc = DVector3.Dot(u, axisChord);
            double vn = DVector3.Dot(u, axisNormal);
            vcn2 = vc * vc + vn * vn;
            if (!(vcn2 > 1e-18)) return false;
            double vcn = Math.Sqrt(vcn2);
            double invVcn = 1.0 / vcn;
            vhat = (axisChord * vc + axisNormal * vn) * invVcn;
            double ratio = Math.Abs(vc) * invVcn;
            if (ratio > 1e-9)
            {
                double sgn = vc >= 0.0 ? 1.0 : -1.0;
                liftDir = (axisNormal * vc - axisChord * vn) * (sgn * invVcn);
            }
            else liftDir = axisChord;   // α=±90°：法向与气流共线，取确定性弦向 fallback
            localAlphaDeg = Math.Atan2(-vn, vc) * AeroMath.Rad2Deg;
            return true;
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

        // 2026-12-25：T2 全精确元素求值——不再烘焙/持有任何 α/β/M 解耦表或控制导数网格。
        // 几何副本不可变；Empty 零数组；访问器按旧定义从精确几何即时算。
        private readonly AeroBoxElement[]? exactBoxes;
        private readonly double[]? exactFaceArea;
        private readonly double[]? exactFaceMomX;
        private readonly double[]? exactFaceMomY;
        private readonly double[]? exactFaceMomZ;
        private readonly AeroWingElement[]? exactWings;
        /// <summary>按通道预索引的操纵翼 [0=Pitch,1=Roll,2=Yaw]；无该通道控制面时为 null。</summary>
        private readonly AeroWingElement[]?[]? exactControlWings;
        /// <summary>2026-12-25 运行时热路径：按 (弦轴,法轴,翼型对象) 合并的等效翼组，
        /// 同组局部流/翼型查表只做一次；基面力与力矩按面积/面积一阶矩线性求和（控制导数按带符号权重/一阶矩）。</summary>
        private readonly WingGroup[]? wingGroups;

        private sealed class WingGroup
        {
            public readonly DVector3 chord;
            public readonly DVector3 normal;
            public readonly AeroAirfoilTable airfoil;
            public double areaSum;
            public DVector3 areaPosSum;
            public bool hasControl;
            public readonly double[] liftWeight = new double[3];
            public readonly double[] dragWeight = new double[3];
            public readonly DVector3[] liftPosSum = new DVector3[3];
            public readonly DVector3[] dragPosSum = new DVector3[3];
            /// <summary>2026-12-25 性能打磨：构建期控制掩码（bit0/1/2 = pitch/roll/yaw），
            /// 与旧 hasLift/hasDrag 判定完全一致；热路径免逐帧重复判零/求平方。</summary>
            public int controlChannelMask;
            public int liftMask;
            public int dragMask;

            public WingGroup(AeroWingElement w)
            {
                chord = w.axisChord;
                normal = w.axisNormal;
                airfoil = w.airfoil;
            }

            public bool Matches(AeroWingElement w)
                => ReferenceEquals(airfoil, w.airfoil)
                   && chord.x == w.axisChord.x && chord.y == w.axisChord.y && chord.z == w.axisChord.z
                   && normal.x == w.axisNormal.x && normal.y == w.axisNormal.y && normal.z == w.axisNormal.z;
        }

        private static WingGroup[]? BuildWingGroups(AeroWingElement[]? wings)
        {
            if (wings == null || wings.Length == 0) return null;
            var list = new List<WingGroup>();
            for (int i = 0; i < wings.Length; i++)
            {
                var w = wings[i];
                WingGroup? g = null;
                for (int j = 0; j < list.Count; j++)
                    if (list[j].Matches(w)) { g = list[j]; break; }
                if (g == null) { g = new WingGroup(w); list.Add(g); }
                g.areaSum += w.area;
                g.areaPosSum += w.position * w.area;
                int ch = w.controlChannel;
                if (ch > 0 && w.maxDeflectionRad > 0.0)
                {
                    int ci = ch - 1;
                    g.hasControl = true;
                    double wl = w.area * w.maxDeflectionRad * w.controlSign;
                    g.liftWeight[ci] += wl;
                    g.liftPosSum[ci] += w.position * wl;
                    double wd = w.area * w.maxDeflectionRad;
                    g.dragWeight[ci] += wd;
                    g.dragPosSum[ci] += w.position * wd;
                }
            }
            for (int j = 0; j < list.Count; j++)
            {
                var g = list[j];
                for (int ch = 0; ch < 3; ch++)
                {
                    bool hasLift = g.liftWeight[ch] != 0.0 || g.liftPosSum[ch].sqrMagnitude > 0.0;
                    bool hasDrag = g.dragWeight[ch] != 0.0 || g.dragPosSum[ch].sqrMagnitude > 0.0;
                    if (hasLift) g.liftMask |= 1 << ch;
                    if (hasDrag) g.dragMask |= 1 << ch;
                    if (hasLift || hasDrag) g.controlChannelMask |= 1 << ch;
                }
            }
            return list.ToArray();
        }

        internal readonly bool hasGeometry;
        internal readonly int geometryVersion;
        internal readonly bool hasControlSurfaces;
        internal readonly double controlPitchRate;
        internal readonly double controlRollRate;
        internal readonly double controlYawRate;

        private GroupAeroTable(int geometryVersion, bool hasGeometry,
            bool hasControlSurfaces, double controlPitchRate, double controlRollRate, double controlYawRate,
            AeroBoxElement[]? exactBoxes, double[]? exactFaceArea, double[]? exactFaceMomX,
            double[]? exactFaceMomY, double[]? exactFaceMomZ, AeroWingElement[]? exactWings,
            AeroWingElement[]?[]? exactControlWings, WingGroup[]? wingGroups)
        {
            this.geometryVersion = geometryVersion;
            this.hasGeometry = hasGeometry;
            this.hasControlSurfaces = hasControlSurfaces;
            this.controlPitchRate = controlPitchRate;
            this.controlRollRate = controlRollRate;
            this.controlYawRate = controlYawRate;
            this.exactBoxes = exactBoxes;
            this.exactFaceArea = exactFaceArea;
            this.exactFaceMomX = exactFaceMomX;
            this.exactFaceMomY = exactFaceMomY;
            this.exactFaceMomZ = exactFaceMomZ;
            this.exactWings = exactWings;
            this.exactControlWings = exactControlWings;
            this.wingGroups = wingGroups;
        }

        internal static GroupAeroTable Empty(int geometryVersion)
        {
            return new GroupAeroTable(geometryVersion, false, false, 0.0, 0.0, 0.0,
                null, null, null, null, null, null, null, null);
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
            => TryBuildCore(boxes, wings, null, null, null, null, 1.0, DVector3.zero, geometryVersion, out table);

        /// <summary>2026-12-24 Phase2：单独 Mappart 体素暴露面 24 桶 → 表（+可选 aeroDef 翼面）。
        /// 桶布局 = tag(4)×normal(6)；法向顺序 +X,-X,+Y,-Y,+Z,-Z；面积计数 × cellSize²、半格整数一阶矩。
        /// 全零面且无翼面 ⇒ Empty（合法空）；数组非法/越界 ⇒ false。</summary>
        internal static bool TryBuildFromFaces(IReadOnlyList<AeroWingElement>? wings,
            int[] area, long[] hx, long[] hy, long[] hz, double cellSize, DVector3 origin,
            int geometryVersion, out GroupAeroTable? table)
        {
            table = null;
            if (area == null || hx == null || hy == null || hz == null) return false;
            if (area.Length != 24 || hx.Length != 24 || hy.Length != 24 || hz.Length != 24) return false;
            int totalFaces = 0;
            for (int i = 0; i < 24; i++)
            {
                if (area[i] < 0) return false;
                totalFaces += area[i];
            }
            var w = wings ?? Array.Empty<AeroWingElement>();
            if (totalFaces == 0 && w.Count == 0)
            {
                table = Empty(geometryVersion);
                return true;
            }
            return TryBuildCore(Array.Empty<AeroBoxElement>(), w, area, hx, hy, hz, cellSize, origin,
                geometryVersion, out table);
        }

        private static readonly DVector3[] FaceNormals =
        {
            new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
        };

        private static void FaceContribution(in DVector3 u, double[] areaM, double[] momX, double[] momY,
            double[] momZ, out DVector3 fq, out DVector3 mq)
        {
            double aeff = 0.0, mx = 0.0, my = 0.0, mz = 0.0;
            for (int tagI = 0; tagI < 4; tagI++)
            for (int nI = 0; nI < 6; nI++)
            {
                int bi = tagI * 6 + nI;
                double area = areaM[bi];
                if (!(area > 0.0)) continue;
                double proj = DVector3.Dot(u, FaceNormals[nI]);
                if (!(proj > 0.0)) continue;
                double cd = AeroShape.DefaultDragCoefficient;
                aeff += proj * area * cd;
                DVector3 v = -u * (proj * cd);
                double px = momX[bi], py = momY[bi], pz = momZ[bi];
                mx += py * v.z - pz * v.y;
                my += pz * v.x - px * v.z;
                mz += px * v.y - py * v.x;
            }
            fq = u * (-aeff);
            mq = new DVector3(mx, my, mz);
        }

        private static bool TryBuildCore(IReadOnlyList<AeroBoxElement> boxes, IReadOnlyList<AeroWingElement> wings,
            int[]? faceArea, long[]? faceHx, long[]? faceHy, long[]? faceHz, double faceCellSize,
            DVector3 faceOrigin, int geometryVersion, out GroupAeroTable? table)
        {
            table = null;
            if (boxes == null || wings == null) return false;
            bool hasFaces = faceArea != null;
            if (hasFaces)
            {
                if (faceHx == null || faceHy == null || faceHz == null) return false;
                if (faceArea!.Length != 24 || faceHx.Length != 24 || faceHy.Length != 24 || faceHz.Length != 24)
                    return false;
                if (!(faceCellSize > 0.0) || !double.IsFinite(faceCellSize) || !faceOrigin.IsFinite()) return false;
            }
            if (boxes.Count == 0 && wings.Count == 0 && !hasFaces) return false;
            for (int i = 0; i < boxes.Count; i++)
                if (!boxes[i].IsValid) return false;
            for (int i = 0; i < wings.Count; i++)
                if (wings[i] == null || !wings[i].IsValid) return false;

            double[]? faceAreaM = null, faceMomX = null, faceMomY = null, faceMomZ = null;
            if (hasFaces)
            {
                faceAreaM = new double[24]; faceMomX = new double[24];
                faceMomY = new double[24]; faceMomZ = new double[24];
                double areaCell = faceCellSize * faceCellSize;
                double halfCell = faceCellSize * 0.5;
                for (int i = 0; i < 24; i++)
                {
                    int cnt = faceArea![i];
                    if (cnt == 0) continue;
                    double a = areaCell * cnt;
                    faceAreaM[i] = a;
                    faceMomX[i] = areaCell * (faceOrigin.x * cnt + halfCell * faceHx![i]);
                    faceMomY[i] = areaCell * (faceOrigin.y * cnt + halfCell * faceHy![i]);
                    faceMomZ[i] = areaCell * (faceOrigin.z * cnt + halfCell * faceHz![i]);
                }
            }

            // 2026-12-25：纯盒/面 exact-only 轻表——不烘 800-double 旧解耦表、不分配表数组；
            // TryEvaluate 直接解析；旧访问器在数组为 null 时按网格角从精确几何即时算。
            if (wings.Count == 0 && (boxes.Count > 0 || hasFaces))
            {
                AeroBoxElement[]? exactBoxes = null;
                if (boxes.Count > 0)
                {
                    exactBoxes = new AeroBoxElement[boxes.Count];
                    for (int i = 0; i < boxes.Count; i++) exactBoxes[i] = boxes[i];
                }
                table = new GroupAeroTable(geometryVersion, true, false, 0.0, 0.0, 0.0,
                    exactBoxes,
                    hasFaces ? faceAreaM : null,
                    hasFaces ? faceMomX : null,
                    hasFaces ? faceMomY : null,
                    hasFaces ? faceMomZ : null,
                    null, null, null);
                return true;
            }

            // 2026-12-25：T2 全精确元素求值——只保存不可变几何副本；不烘任何 α/β/M 解耦表。
            AeroBoxElement[]? geometryBoxes = null;
            if (boxes.Count > 0)
            {
                geometryBoxes = new AeroBoxElement[boxes.Count];
                for (int i = 0; i < boxes.Count; i++) geometryBoxes[i] = boxes[i];
            }
            AeroWingElement[]? geometryWings = null;
            if (wings.Count > 0)
            {
                geometryWings = new AeroWingElement[wings.Count];
                for (int i = 0; i < wings.Count; i++) geometryWings[i] = wings[i];
            }

            bool hasControls = false;
            AeroWingElement[]?[]? controlWings = null;
            var controlLists = new List<AeroWingElement>?[3];
            var rates = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            var rateSeen = new bool[3];
            if (geometryWings != null)
            {
                for (int i = 0; i < geometryWings.Length; i++)
                {
                    var w = geometryWings[i];
                    int ch = w.controlChannel;
                    if (ch <= 0) continue;
                    hasControls = true;
                    int ci = ch - 1;
                    (controlLists[ci] ??= new List<AeroWingElement>()).Add(w);
                    if (!(w.normalizedRatePerSec < rates[ci])) continue;
                    rates[ci] = w.normalizedRatePerSec;
                    rateSeen[ci] = true;
                }
                if (hasControls)
                {
                    controlWings = new AeroWingElement[]?[3];
                    for (int c = 0; c < 3; c++)
                        if (controlLists[c] != null) controlWings[c] = controlLists[c]!.ToArray();
                }
                for (int c = 0; c < 3; c++)
                    if (!rateSeen[c]) rates[c] = 0.0;

                // 保留旧表烘焙的越界失败口径：在旧 α/β×Mach 网格采样校验（不落表）。
                for (int a = 0; a < AlphaCount; a++)
                {
                    double ar = AlphaDeg[a] * AeroMath.Deg2Rad;
                    var u = new DVector3(0.0, Math.Sin(ar), Math.Cos(ar));
                    for (int m = 0; m < MachCount; m++)
                    {
                        for (int i = 0; i < geometryWings.Length; i++)
                            if (!geometryWings[i].TryForcePerQ(u, MachGrid[m], out _, out _)) return false;
                    }
                }
                for (int b = 0; b < BetaCount; b++)
                {
                    double br = BetaDeg[b] * AeroMath.Deg2Rad;
                    var u = new DVector3(Math.Sin(br), 0.0, Math.Cos(br));
                    for (int m = 0; m < MachCount; m++)
                    {
                        for (int i = 0; i < geometryWings.Length; i++)
                            if (!geometryWings[i].TryForcePerQ(u, MachGrid[m], out _, out _)) return false;
                    }
                }
                if (hasControls && controlWings != null)
                {
                    for (int c = 1; c <= 3; c++)
                    {
                        var list = controlWings[c - 1];
                        if (list == null) continue;
                        for (int a = 0; a < AlphaCount; a++)
                        {
                            double ar = AlphaDeg[a] * AeroMath.Deg2Rad;
                            var u = new DVector3(0.0, Math.Sin(ar), Math.Cos(ar));
                            for (int m = 0; m < MachCount; m++)
                            for (int i = 0; i < list.Length; i++)
                            {
                                if (!list[i].TryControlForcePerQ(u, MachGrid[m], c, out _, out _)) return false;
                                if (!list[i].TryControlDragForcePerQ(u, MachGrid[m], c, out _, out _)) return false;
                            }
                        }
                        for (int b = 0; b < BetaCount; b++)
                        {
                            double br = BetaDeg[b] * AeroMath.Deg2Rad;
                            var u = new DVector3(Math.Sin(br), 0.0, Math.Cos(br));
                            for (int m = 0; m < MachCount; m++)
                            for (int i = 0; i < list.Length; i++)
                            {
                                if (!list[i].TryControlForcePerQ(u, MachGrid[m], c, out _, out _)) return false;
                                if (!list[i].TryControlDragForcePerQ(u, MachGrid[m], c, out _, out _)) return false;
                            }
                        }
                    }
                }
            }

            WingGroup[]? wingGroups = BuildWingGroups(geometryWings);
            table = new GroupAeroTable(geometryVersion, true, hasControls, rates[0], rates[1], rates[2],
                geometryBoxes,
                hasFaces ? faceAreaM : null, hasFaces ? faceMomX : null,
                hasFaces ? faceMomY : null, hasFaces ? faceMomZ : null,
                geometryWings, controlWings, wingGroups);
            return true;
        }

        // 2026-12-25：全精确元素访问器——按旧表同定义（α 行 β=0 / β 列 α=0，Mach 网格索引）即时计算；
        // Empty 全零；构建时已校验网格样本，访问器越界属程序错误（显式抛出，不静默）。
        private void ExactGeometryAt(in DVector3 u, double mach, out DVector3 fq, out DVector3 mq)
        {
            fq = DVector3.zero;
            mq = DVector3.zero;
            if (exactBoxes != null)
            {
                for (int i = 0; i < exactBoxes.Length; i++)
                {
                    DVector3 fb = exactBoxes[i].ForcePerQ(u);
                    fq += fb;
                    mq += Cross(exactBoxes[i].center, fb);
                }
            }
            if (exactFaceArea != null)
            {
                FaceContribution(u, exactFaceArea, exactFaceMomX!, exactFaceMomY!, exactFaceMomZ!,
                    out DVector3 ffq, out DVector3 fmq);
                fq += ffq;
                mq += fmq;
            }
            if (exactWings != null)
            {
                for (int i = 0; i < exactWings.Length; i++)
                {
                    if (!exactWings[i].TryForcePerQ(u, mach, out DVector3 fw, out DVector3 mw))
                        throw new InvalidOperationException("ExactGeometryAt: wing airfoil out of range (unvalidated accessor)");
                    fq += fw;
                    mq += mw;
                }
            }
        }

        private void ExactControlForceAt(in DVector3 u, double mach, int channel,
            out DVector3 fqDeriv, out DVector3 mqDeriv)
        {
            fqDeriv = DVector3.zero;
            mqDeriv = DVector3.zero;
            if (exactControlWings == null || channel < 1 || channel > 3) return;
            var list = exactControlWings[channel - 1];
            if (list == null) return;
            for (int i = 0; i < list.Length; i++)
            {
                if (!list[i].TryControlForcePerQ(u, mach, channel, out DVector3 fw, out DVector3 mw))
                    throw new InvalidOperationException("ExactControlForceAt: airfoil clDeflect out of range");
                fqDeriv += fw;
                mqDeriv += mw;
            }
        }

        private void ExactAlphaAt(int alphaIndex, double mach, out double drag, out double lift,
            out double mx, out double my, out double mz)
        {
            double ar = AlphaDeg[alphaIndex] * AeroMath.Deg2Rad;
            double sinA = Math.Sin(ar), cosA = Math.Cos(ar);
            var u = new DVector3(0.0, sinA, cosA);
            var z = new DVector3(0.0, cosA, -sinA);
            ExactGeometryAt(u, mach, out DVector3 fq, out DVector3 mq);
            drag = -DVector3.Dot(fq, u);
            lift = DVector3.Dot(fq, z);
            mx = mq.x; my = mq.y; mz = mq.z;
        }

        private void ExactBetaAt(int betaIndex, double mach, out double drag, out double side,
            out double mx, out double my, out double mz)
        {
            double br = BetaDeg[betaIndex] * AeroMath.Deg2Rad;
            double sinB = Math.Sin(br), cosB = Math.Cos(br);
            var u = new DVector3(sinB, 0.0, cosB);
            var y = new DVector3(cosB, 0.0, -sinB);
            ExactGeometryAt(u, mach, out DVector3 fq, out DVector3 mq);
            drag = -DVector3.Dot(fq, u);
            side = DVector3.Dot(fq, y);
            mx = mq.x; my = mq.y; mz = mq.z;
        }

        internal double DragAlphaValue(int alphaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactAlphaAt(alphaIndex, MachGrid[machIndex], out double drag, out _, out _, out _, out _);
            return drag;
        }
        internal double LiftAlphaValue(int alphaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactAlphaAt(alphaIndex, MachGrid[machIndex], out _, out double lift, out _, out _, out _);
            return lift;
        }
        internal double LongMomentXValue(int alphaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactAlphaAt(alphaIndex, MachGrid[machIndex], out _, out _, out double mx, out _, out _);
            return mx;
        }
        internal double LongMomentYValue(int alphaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactAlphaAt(alphaIndex, MachGrid[machIndex], out _, out _, out _, out double my, out _);
            return my;
        }
        internal double LongMomentZValue(int alphaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactAlphaAt(alphaIndex, MachGrid[machIndex], out _, out _, out _, out _, out double mz);
            return mz;
        }
        internal double DragBetaValue(int betaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactBetaAt(betaIndex, MachGrid[machIndex], out double drag, out _, out _, out _, out _);
            return drag;
        }
        internal double SideBetaValue(int betaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactBetaAt(betaIndex, MachGrid[machIndex], out _, out double side, out _, out _, out _);
            return side;
        }
        internal double LatMomentXValue(int betaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactBetaAt(betaIndex, MachGrid[machIndex], out _, out _, out double mx, out _, out _);
            return mx;
        }
        internal double LatMomentYValue(int betaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactBetaAt(betaIndex, MachGrid[machIndex], out _, out _, out _, out double my, out _);
            return my;
        }
        internal double LatMomentZValue(int betaIndex, int machIndex)
        {
            if (exactBoxes == null && exactFaceArea == null && exactWings == null) return 0.0;
            ExactBetaAt(betaIndex, MachGrid[machIndex], out _, out _, out _, out _, out double mz);
            return mz;
        }

        internal double ControlLongLValue(int channel, int alphaIndex, int machIndex)
        {
            if (exactControlWings == null || channel < 0 || channel >= 3) return 0.0;
            double ar = AlphaDeg[alphaIndex] * AeroMath.Deg2Rad;
            var u = new DVector3(0.0, Math.Sin(ar), Math.Cos(ar));
            var z = new DVector3(0.0, Math.Cos(ar), -Math.Sin(ar));
            ExactControlForceAt(u, MachGrid[machIndex], channel + 1, out DVector3 fq, out _);
            return DVector3.Dot(fq, z);
        }
        internal double ControlLongMxValue(int channel, int alphaIndex, int machIndex)
        {
            if (exactControlWings == null || channel < 0 || channel >= 3) return 0.0;
            double ar = AlphaDeg[alphaIndex] * AeroMath.Deg2Rad;
            var u = new DVector3(0.0, Math.Sin(ar), Math.Cos(ar));
            ExactControlForceAt(u, MachGrid[machIndex], channel + 1, out _, out DVector3 mq);
            return mq.x;
        }
        internal double ControlLatYValue(int channel, int betaIndex, int machIndex)
        {
            if (exactControlWings == null || channel < 0 || channel >= 3) return 0.0;
            double br = BetaDeg[betaIndex] * AeroMath.Deg2Rad;
            var u = new DVector3(Math.Sin(br), 0.0, Math.Cos(br));
            var y = new DVector3(Math.Cos(br), 0.0, -Math.Sin(br));
            ExactControlForceAt(u, MachGrid[machIndex], channel + 1, out DVector3 fq, out _);
            return DVector3.Dot(fq, y);
        }
        internal double ControlLatMxValue(int channel, int betaIndex, int machIndex)
        {
            if (exactControlWings == null || channel < 0 || channel >= 3) return 0.0;
            double br = BetaDeg[betaIndex] * AeroMath.Deg2Rad;
            var u = new DVector3(Math.Sin(br), 0.0, Math.Cos(br));
            ExactControlForceAt(u, MachGrid[machIndex], channel + 1, out _, out DVector3 mq);
            return mq.x;
        }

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

        /// <summary>2026-12-25：翼组精确基面+控制求值（同轴/同翼型组局部流+翼型查表一次；控制权重按符号一阶矩）。
        /// 输出为 q 归一的力/力矩本体系系数（fq 沿 q 力，mq 关于组体原点）。</summary>
        private bool EvaluateWingsGrouped(in DVector3 u, double mach, in DVector3 controlActual,
            out DVector3 fq, out DVector3 mq)
        {
            fq = DVector3.zero;
            mq = DVector3.zero;
            if (wingGroups == null) return true;
            int inputMask = 0;
            if (controlActual.x != 0.0) inputMask |= 1;
            if (controlActual.y != 0.0) inputMask |= 2;
            if (controlActual.z != 0.0) inputMask |= 4;
            for (int gi = 0; gi < wingGroups.Length; gi++)
            {
                var g = wingGroups[gi];
                if (!AeroWingElement.ComputeLocalFlow(u, g.chord, g.normal, out double vcn2,
                        out double alphaLocalDeg, out DVector3 vhat, out DVector3 liftDir)) continue;
                if (!g.airfoil.TryClCd(mach, alphaLocalDeg, out double cl, out double cd)) return false;
                DVector3 dirQ = (liftDir * cl - vhat * cd) * vcn2;
                fq += dirQ * g.areaSum;
                mq += Cross(g.areaPosSum, dirQ);

                int activeChannels = g.controlChannelMask & inputMask;
                if (activeChannels == 0) continue;
                if (!g.airfoil.TryDeflectDerivatives(mach, out double clDeflect, out double cdDeflect))
                    return false;
                DVector3 liftQ = liftDir * (clDeflect * vcn2);
                DVector3 dragQ = -vhat * (cdDeflect * vcn2);
                for (int ch = 0; ch < 3; ch++)
                {
                    int bit = 1 << ch;
                    if ((activeChannels & bit) == 0) continue;
                    double s = ch == 0 ? controlActual.x : ch == 1 ? controlActual.y : controlActual.z;
                    double absS = s < 0.0 ? -s : s;
                    if ((g.liftMask & bit) != 0)
                    {
                        fq += liftQ * (s * g.liftWeight[ch]);
                        mq += Cross(g.liftPosSum[ch], liftQ * s);
                    }
                    if ((g.dragMask & bit) != 0)
                    {
                        fq += dragQ * (absS * g.dragWeight[ch]);
                        mq += Cross(g.dragPosSum[ch], dragQ * absS);
                    }
                }
            }
            return true;
        }

        /// <summary>2026-12-25：三通道控制效能导数系数（力/力矩 per q，本体系；含升力导数+阻力导数）。</summary>
        private bool EvaluateWingControlColumns(in DVector3 u, double mach,
            out DVector3 f0, out DVector3 m0, out DVector3 f1, out DVector3 m1,
            out DVector3 f2, out DVector3 m2)
        {
            f0 = f1 = f2 = DVector3.zero;
            m0 = m1 = m2 = DVector3.zero;
            if (wingGroups == null) return true;
            for (int gi = 0; gi < wingGroups.Length; gi++)
            {
                var g = wingGroups[gi];
                if (g.controlChannelMask == 0) continue;
                if (!AeroWingElement.ComputeLocalFlow(u, g.chord, g.normal, out double vcn2,
                        out _, out DVector3 vhat, out DVector3 liftDir)) continue;
                if (!g.airfoil.TryDeflectDerivatives(mach, out double clDeflect, out double cdDeflect))
                    return false;
                DVector3 liftQ = liftDir * (clDeflect * vcn2);
                DVector3 dragQ = -vhat * (cdDeflect * vcn2);
                for (int ch = 0; ch < 3; ch++)
                {
                    if ((g.controlChannelMask & (1 << ch)) == 0) continue;
                    DVector3 fc = liftQ * g.liftWeight[ch] + dragQ * g.dragWeight[ch];
                    DVector3 mc = Cross(g.liftPosSum[ch], liftQ) + Cross(g.dragPosSum[ch], dragQ);
                    if (ch == 0) { f0 += fc; m0 += mc; }
                    else if (ch == 1) { f1 += fc; m1 += mc; }
                    else { f2 += fc; m2 += mc; }
                }
            }
            return true;
        }

        /// <summary>B7b：三通道控制效能列（本体系 Nm / 归一化偏转），(pos−neg)/2；给操纵面分配用。
        /// 2026-12-25 全精确：列 = q·(M_c − com×(f_q,c))，由翼组精确导数一次算出。</summary>
        internal bool TryControlTorqueColumns(in DVector3 vAirWorld, DQuaternion rotation, double rho,
            double soundSpeed, double mass, in DVector3 comBody,
            out DVector3 pitch, out DVector3 roll, out DVector3 yaw)
        {
            pitch = roll = yaw = DVector3.zero;
            if (!hasControlSurfaces) return true;
            if (!hasGeometry) return true;
            if (!(rho > 0.0)) return true;
            if (!(soundSpeed > 0.0) || !(mass > 0.0)) return false;

            DVector3 body = DVector3.Rotate(vAirWorld, DQuaternion.Inverse(rotation));
            double speed = body.magnitude;
            if (!(speed > 0.0)) return true;
            DVector3 u = body / speed;
            double mach = speed / soundSpeed;
            if (!(mach >= MachGrid[0] && mach <= MachGrid[MachCount - 1])) return false;
            double q = 0.5 * rho * speed * speed;
            if (!EvaluateWingControlColumns(u, mach,
                    out DVector3 f0, out DVector3 m0, out DVector3 f1, out DVector3 m1,
                    out DVector3 f2, out DVector3 m2)) return false;
            pitch = (m0 - Cross(comBody, f0)) * q;
            roll = (m1 - Cross(comBody, f1)) * q;
            yaw = (m2 - Cross(comBody, f2)) * q;
            return true;
        }

        /// <summary>B1/B2a 兼容入口：零偏转。</summary>
        internal bool TryEvaluate(in DVector3 vAirWorld, DQuaternion rotation, double rho, double soundSpeed,
            double mass, double dtSeconds, in DVector3 comBody, out DVector3 accelWorld, out DVector3 torqueBody)
            => TryEvaluate(vAirWorld, rotation, rho, soundSpeed, mass, dtSeconds, comBody, DVector3.zero,
                out accelWorld, out torqueBody);

        /// <summary>
        /// 热路径评估（2026-12-25 全精确元素）：世界系速度→本体系→精确盒/面/翼/操纵面求和→
        /// 隐式阻力→世界系加速度（已含 /m）与本体系力矩（关于 `comBody`）。
        /// `controlActual` 分量顺序 = (pitch, roll, yaw)，归一化 [-1,1]。
        /// 无几何/真空/零速度 ⇒ 合法零（true）；质量/音速缺失 ⇒ false；有翼型几何的 Mach 超表 / 翼型越界 ⇒ false。
        /// 纯盒/体素面几何的 Cd 与 Mach 无关，不检查 Mach 表界（高 Mach 再入仍须产生阻力）。
        /// </summary>
        internal bool TryEvaluate(in DVector3 vAirWorld, DQuaternion rotation, double rho, double soundSpeed,
            double mass, double dtSeconds, in DVector3 comBody, in DVector3 controlActual,
            out DVector3 accelWorld, out DVector3 torqueBody)
        {
            accelWorld = DVector3.zero;
            torqueBody = DVector3.zero;
            if (!hasGeometry) return true;
            if (!(rho > 0.0)) return true;
            if (!(soundSpeed > 0.0) || !(mass > 0.0)) return false;

            DVector3 body = DVector3.Rotate(vAirWorld, DQuaternion.Inverse(rotation));
            double speed = body.magnitude;
            if (!(speed > 0.0)) return true;
            DVector3 u = body / speed;
            double q = 0.5 * rho * speed * speed;

            // 纯盒/面（无翼/无控）保持标量快速路径（力恒沿 -u；隐式修正=整体缩放 q/(1+x)）。
            // 2026-12-30：Mach 表界只约束翼型的 Mach 索引数据；纯盒/面的 Cd 与 Mach 无关，
            // 不得以 MachOutOfRange 拒绝高 Mach 再入（R3 再入试验箭纯盒 Mach 17 曾被拒 ⇒ 零气动）。
            if (exactWings == null)
            {
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                if (exactBoxes != null)
                {
                    for (int i = 0; i < exactBoxes.Length; i++)
                    {
                        DVector3 fb = exactBoxes[i].ForcePerQ(u);
                        fqExact += fb;
                        mqExact += Cross(exactBoxes[i].center, fb);
                    }
                }
                if (exactFaceArea != null)
                {
                    FaceContribution(u, exactFaceArea, exactFaceMomX!, exactFaceMomY!, exactFaceMomZ!,
                        out DVector3 ffq, out DVector3 fmq);
                    fqExact += ffq;
                    mqExact += fmq;
                }
                double totalDragExact = -DVector3.Dot(fqExact, u);
                double forceScale = q;
                if (dtSeconds > 0.0)
                {
                    double x = Math.Abs(totalDragExact) * q * dtSeconds / (mass * speed);
                    if (x > 0.0) forceScale /= (1.0 + x);
                }
                DVector3 forceExact = fqExact * forceScale;
                torqueBody = mqExact * q - Cross(comBody, forceExact);
                accelWorld = DVector3.Rotate(forceExact / mass, rotation);
                return true;
            }

            // 含翼面/操纵面：精确逐元素求和（组合角不再走 α/β 解耦混合）。
            double mach = speed / soundSpeed;
            if (!(mach >= MachGrid[0] && mach <= MachGrid[MachCount - 1])) return false;
            DVector3 fq = DVector3.zero, mq = DVector3.zero;
            if (exactBoxes != null)
            {
                for (int i = 0; i < exactBoxes.Length; i++)
                {
                    DVector3 fb = exactBoxes[i].ForcePerQ(u);
                    fq += fb;
                    mq += Cross(exactBoxes[i].center, fb);
                }
            }
            if (exactFaceArea != null)
            {
                FaceContribution(u, exactFaceArea, exactFaceMomX!, exactFaceMomY!, exactFaceMomZ!,
                    out DVector3 ffq, out DVector3 fmq);
                fq += ffq;
                mq += fmq;
            }
            if (!EvaluateWingsGrouped(u, mach, controlActual, out DVector3 wfq, out DVector3 wmq))
                return false;
            fq += wfq;
            mq += wmq;

            double totalDrag = -DVector3.Dot(fq, u);
            DVector3 force = fq * q;
            if (dtSeconds > 0.0)
            {
                DVector3 dragForce = -u * (totalDrag * q);
                double x = dragForce.magnitude * dtSeconds / (mass * speed);
                if (x > 0.0) force = force - dragForce + dragForce / (1.0 + x);
            }
            torqueBody = mq * q - Cross(comBody, force);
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
