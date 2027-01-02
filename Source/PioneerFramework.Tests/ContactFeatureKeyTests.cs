using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **B3：接触特征键留存率**（2026-12-10 台架计划）——warm start 的准入门槛。
    ///
    /// 问题：warm start 要求「上一步的同一个接触点」这一步还能认出来。
    /// 我们的 SAT 只给 normal/depth/point，没有 feature ID；这里用
    /// `(part 点量化, SAT 轴号 0..14, 符号)` 当键，统计相邻步留存率。
    ///
    /// 场景：两盒 40×40×40，B 相对 A 平移 39.999 m（1 mm 挤压），300 步微漂：
    ///   · 纯平移：relTrans 加 ±0.1 mm 抖动，relRot = identity；
    ///   · 微旋转：再叠 ±1e-5 rad 绕 Z（模拟静置微姿态）。
    ///
    /// 判据（计划 §2 B3）：
    ///   · 留存 ≥90% ⇒ warm start 可行；
    ///   · 70–90% ⇒ 需加点邻域匹配，成本上升，登记待裁；
    ///   · <70% ⇒ 判不接。
    /// 本测试对纯平移做 ≥90% 硬断言（它应当稳定）；微旋转只打印，不设阈值（读数决定）。
    /// </summary>
    public class ContactFeatureKeyTests
    {
        private readonly ITestOutputHelper _out;
        public ContactFeatureKeyTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;

        private readonly struct Key : IEquatable<Key>
        {
            public readonly long Qx, Qy, Qz;
            public readonly int Axis, Sign;

            public Key(long qx, long qy, long qz, int axis, int sign)
            {
                Qx = qx; Qy = qy; Qz = qz; Axis = axis; Sign = sign;
            }

            public bool Equals(Key other)
                => Qx == other.Qx && Qy == other.Qy && Qz == other.Qz
                   && Axis == other.Axis && Sign == other.Sign;

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(Qx, Qy, Qz, Axis, Sign);
        }

        private static List<CombatManager.PartLocal> OneBox()
            => new()
            {
                new CombatManager.PartLocal(DVector3.zero,
                    new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };

        private static int AddCross(DVector3[] axes, int n, DVector3 a, DVector3 b)
        {
            DVector3 c = DVector3.Cross(a, b);
            if (c.sqrMagnitude > 1e-18) axes[n++] = c.normalized;
            return n;
        }

        /// <summary>A 的轴 + B 的轴 + 9 根叉积；按 |dot(normal, axis)| 取最近轴号与符号。</summary>
        private static Key KeyOf(in CollisionContactPoint c, DQuaternion relRot)
        {
            var axes = new DVector3[15];
            PartGeometry.Axes(DQuaternion.identity, out DVector3 ax, out DVector3 ay, out DVector3 az);
            PartGeometry.Axes(relRot, out DVector3 bx, out DVector3 by, out DVector3 bz);
            axes[0] = ax; axes[1] = ay; axes[2] = az;
            axes[3] = bx; axes[4] = by; axes[5] = bz;
            int n = 6;
            n = AddCross(axes, n, ax, bx);
            n = AddCross(axes, n, ax, by);
            n = AddCross(axes, n, ax, bz);
            n = AddCross(axes, n, ay, bx);
            n = AddCross(axes, n, ay, by);
            n = AddCross(axes, n, ay, bz);
            n = AddCross(axes, n, az, bx);
            n = AddCross(axes, n, az, by);
            n = AddCross(axes, n, az, bz);

            int best = 0;
            double bestAbs = -1.0;
            for (int i = 0; i < n; i++)
            {
                double d = Math.Abs(DVector3.Dot(c.Normal, axes[i]));
                if (d > bestAbs) { bestAbs = d; best = i; }
            }
            int sign = DVector3.Dot(c.Normal, axes[best]) >= 0.0 ? 1 : -1;

            // 0.5 m 量化：一个盒对只有一个接触，这个量化只为把「点跳变」算进键里；
            // 微漂 ±0.1 mm 不会跨格。
            long qx = (long)Math.Round(c.Point.x * 2.0, MidpointRounding.AwayFromZero);
            long qy = (long)Math.Round(c.Point.y * 2.0, MidpointRounding.AwayFromZero);
            long qz = (long)Math.Round(c.Point.z * 2.0, MidpointRounding.AwayFromZero);
            return new Key(qx, qy, qz, best, sign);
        }

        private readonly struct Stats
        {
            public readonly double Retention;
            public readonly int AxisFlips;
            public readonly int ContactChanges;
            public readonly int Samples;
            public Stats(double retention, int axisFlips, int contactChanges, int samples)
            {
                Retention = retention; AxisFlips = axisFlips;
                ContactChanges = contactChanges; Samples = samples;
            }
        }

        private static Stats Run(bool rotate)
        {
            var a = OneBox();
            var b = OneBox();
            var contacts = new List<CollisionContactPoint>(8);
            var prev = new HashSet<Key>();

            long matched = 0, total = 0;
            int axisFlips = 0, contactChanges = 0, samples = 0;
            int prevAxis = int.MinValue;

            for (int step = 0; step < 300; step++)
            {
                double t = step * 0.1;
                double s = Math.Sin(t), cos = Math.Cos(t);
                DQuaternion rot = rotate
                    ? DQuaternion.AngleAxis(1e-5 * s, new DVector3(0, 0, 1))
                    : DQuaternion.identity;
                var rel = new DVector3(2 * Half - 0.001 + 1e-4 * s, 1e-4 * cos, 0);

                contacts.Clear();
                CombatManager.CollectLocalExactForTest(a, b, rot, rel,
                    DVector3.zero, DQuaternion.identity, contacts, 8);
                if (contacts.Count == 0)
                {
                    contactChanges++;
                    prev.Clear();
                    prevAxis = int.MinValue;
                    continue;
                }

                samples++;
                var cur = new HashSet<Key>();
                for (int i = 0; i < contacts.Count; i++) cur.Add(KeyOf(contacts[i], rot));

                if (prev.Count > 0)
                {
                    int m = 0;
                    foreach (var k in cur) if (prev.Contains(k)) m++;
                    matched += m;
                    total += Math.Max(prev.Count, cur.Count);
                }

                if (contacts.Count == 1)
                {
                    int axis = KeyOf(contacts[0], rot).Axis;
                    if (prevAxis != int.MinValue && axis != prevAxis) axisFlips++;
                    prevAxis = axis;
                }

                prev = cur;
            }

            double retention = total == 0 ? 0.0 : (double)matched / total;
            return new Stats(retention, axisFlips, contactChanges, samples);
        }

        [Fact]
        public void PureTranslation_KeyRetention_MeetsGate()
        {
            var st = Run(rotate: false);
            _out.WriteLine($"[B3] 纯平移 300 步：留存={st.Retention * 100.0:F2}%  轴翻转={st.AxisFlips}  接触丢失={st.ContactChanges}  样本={st.Samples}");
            Assert.True(st.Samples >= 290, $"B3 台架失效：纯平移只有 {st.Samples}/300 步有接触");
            Assert.True(st.ContactChanges == 0, $"B3：纯平移下接触丢了 {st.ContactChanges} 次（键统计不成立）");
            Assert.True(st.Retention >= 0.90,
                $"B3：纯平移留存只有 {st.Retention * 100.0:F2}%（<90%，warm start 不可行）");
        }

        [Fact]
        public void MicroRotation_KeyRetention_Measured()
        {
            var st = Run(rotate: true);
            _out.WriteLine($"[B3] 微旋转 ±1e-5 rad 300 步：留存={st.Retention * 100.0:F2}%  轴翻转={st.AxisFlips}  接触丢失={st.ContactChanges}  样本={st.Samples}");
            _out.WriteLine("[B3] 判定：≥90% 可行 / 70–90% 需点邻域匹配 / <70% 判不接（本测试只打印，不设阈值）");

            Assert.True(st.Samples >= 250, $"B3 台架失效：微旋转只有 {st.Samples}/300 步有接触");
            Assert.InRange(st.Retention, 0.0, 1.0);
        }
    }
}
