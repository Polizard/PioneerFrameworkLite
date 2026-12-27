using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **B1：多接触面的位置修正残余**（2026-12-10 台架计划）。
    ///
    /// 场景：8 个 part 对，4 个沿 +X 接触、4 个沿 +Y 接触（轴对齐 ⇒ SAT 法线确定），
    /// 初始每对挤压 20 mm。这样「只推最深一个点」只能消掉一个轴，另一个轴留残余。
    ///
    /// 变体（只测**位置修正**，solver 不参与——位置与速度解耦）：
    ///   A. 最深点、单轴、1 轮 = 生产 exact part 路径（`ResolveContacts` 的 `posIters==0` 后 break）；
    ///   B. 最深点、单轴、最多 8 轮 = 生产盒回退路径；
    ///   C. 全接触均分、最多 4 轮 = NGS-lite（只平移，不含旋转；用于回答「多接触值不值得做」）。
    ///
    /// 判据（计划 §2 B1）：
    ///   · 1 轮后 max 残余 ≤5 mm ⇒ 现状够用，NGS 不立项；
    ///   · 5–50 mm ⇒ NGS 候选；>50 mm ⇒ 必做。
    /// 本测试把读数打出来，并对「8 轮/全接触能收敛」做硬断言；
    /// 1 轮残余只做**台架自证**（必须 >5 mm，否则说明场景没构造出多轴残余）。
    /// </summary>
    public class MultiContactProjectionTests
    {
        private readonly ITestOutputHelper _out;
        public MultiContactProjectionTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;
        private const double Step = 100.0;
        private const double Pen = 0.02;   // 20 mm

        private static List<CombatManager.PartLocal> AParts()
        {
            var list = new List<CombatManager.PartLocal>(8);
            for (int i = 0; i < 8; i++)
                list.Add(new CombatManager.PartLocal(
                    new DVector3(0, i * Step, 0),
                    new DVector3(Half, Half, Half),
                    new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
            return list;
        }

        private static List<CombatManager.PartLocal> BParts()
        {
            var list = new List<CombatManager.PartLocal>(8);
            for (int i = 0; i < 8; i++)
            {
                // 偶数：B 在 A 的 +X 侧，挤压 Pen（法线 +X）
                // 奇数：B 在 A 的 -Y 侧，挤压 Pen（法线 -Y）
                DVector3 c = (i & 1) == 0
                    ? new DVector3(2 * Half - Pen, i * Step, 0)
                    : new DVector3(0, i * Step - (2 * Half - Pen), 0);
                list.Add(new CombatManager.PartLocal(c,
                    new DVector3(Half, Half, Half),
                    new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
            }
            return list;
        }

        private readonly struct Result
        {
            public readonly double Residual;
            public readonly int Rounds;
            public readonly double Moved;
            public Result(double residual, int rounds, double moved)
            {
                Residual = residual; Rounds = rounds; Moved = moved;
            }
        }

        /// <summary>
        /// 镜像生产投影语义：每轮取最深点（或全接触）、沿法线推 `max(pen,1mm)`、质量反比在相对坐标里等价于
        /// `relTrans += n * d`（A 固定，B 走满 d；`SeparatePositions` 两边分摊，相对量仍是 d）。
        /// </summary>
        private static Result Run(int maxRounds, bool allContacts)
        {
            var a = AParts();
            var b = BParts();
            var contacts = new List<CollisionContactPoint>(8);
            DVector3 rel = DVector3.zero;
            double moved = 0.0;
            int used = 0;

            for (int r = 0; r < maxRounds; r++)
            {
                contacts.Clear();
                CombatManager.CollectLocalExactForTest(a, b, DQuaternion.identity, rel,
                    DVector3.zero, DQuaternion.identity, contacts, 8);
                if (contacts.Count == 0) break;
                used = r + 1;

                if (allContacts)
                {
                    double share = 1.0 / contacts.Count;
                    for (int i = 0; i < contacts.Count; i++)
                    {
                        var c = contacts[i];
                        double d = Math.Max(c.Penetration, 0.001) * share;
                        rel = rel + c.Normal * d;
                        moved += d;
                    }
                }
                else
                {
                    int deepest = 0;
                    for (int i = 1; i < contacts.Count; i++)
                        if (contacts[i].Penetration > contacts[deepest].Penetration) deepest = i;
                    var c = contacts[deepest];
                    double d = Math.Max(c.Penetration, 0.001);
                    rel = rel + c.Normal * d;
                    moved += d;
                }
            }

            contacts.Clear();
            CombatManager.CollectLocalExactForTest(a, b, DQuaternion.identity, rel,
                DVector3.zero, DQuaternion.identity, contacts, 8);
            double residual = 0.0;
            for (int i = 0; i < contacts.Count; i++)
                if (contacts[i].Penetration > residual) residual = contacts[i].Penetration;

            return new Result(residual, used, moved);
        }

        [Fact]
        public void MultiContact_TwoAxis_VariantsCompared()
        {
            var one = Run(1, false);
            var eight = Run(8, false);
            var all = Run(4, true);

            _out.WriteLine("[B1] 8 接触（4×+X / 4×-Y），初始每对挤压 20 mm");
            _out.WriteLine($"[B1] A 最深点 1 轮（exact 路径） : 残余={one.Residual * 1000.0:F2} mm  轮={one.Rounds}  总位移={one.Moved * 1000.0:F2} mm");
            _out.WriteLine($"[B1] B 最深点 8 轮（盒回退路径） : 残余={eight.Residual * 1000.0:F2} mm  轮={eight.Rounds}  总位移={eight.Moved * 1000.0:F2} mm");
            _out.WriteLine($"[B1] C 全接触 4 轮（NGS-lite）   : 残余={all.Residual * 1000.0:F2} mm  轮={all.Rounds}  总位移={all.Moved * 1000.0:F2} mm");

            // 台架自证：场景必须真的构造出「1 轮消不掉的多轴残余」；否则是本测试写错了。
            Assert.True(double.IsFinite(one.Residual) && double.IsFinite(eight.Residual) && double.IsFinite(all.Residual));
            Assert.True(one.Residual > 0.005,
                $"B1 台架失效：1 轮后残余只有 {one.Residual * 1000.0:F2} mm，场景没有构造出多轴残余");
            Assert.True(eight.Residual <= 0.005,
                $"B1：8 轮最深点仍未收敛，残余 {eight.Residual * 1000.0:F2} mm（盒回退路径的既有假设不成立）");
            Assert.True(all.Residual <= 0.005,
                $"B1：全接触 4 轮未收敛，残余 {all.Residual * 1000.0:F2} mm（NGS-lite 不成立）");
        }
    }
}
