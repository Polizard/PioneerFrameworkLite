using System.Collections.Generic;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 宽相性能收口（2026-11-28）的**纯函数**判据：
    /// A（体素路径跳过旧窄相）里"盒流形最深接触 → 组级 nDir/contactPoint"的选取规则。
    /// 生产分派本身要体素宿主 + 注册表，只能在游戏内一键 A/B 里验；这里锁住可单测的那一半。
    /// </summary>
    public class WidePhaseCloseoutTests
    {
        private readonly ITestOutputHelper _out;
        public WidePhaseCloseoutTests(ITestOutputHelper output) => _out = output;

        private static CollisionContactPoint Contact(double x, double depth)
            => new CollisionContactPoint
            {
                Point = new DVector3(x, 0.0, 0.0),
                Normal = DVector3.right,
                Penetration = depth,
            };

        [Fact]
        public void DeepestVoxelContact_Picks_Max_Penetration()
        {
            var list = new List<CollisionContactPoint>
            {
                Contact(1.0, 0.5),
                Contact(2.0, 3.0),   // 最深
                Contact(3.0, 1.0),
            };
            Assert.True(CombatManager.TryTakeDeepestContact(list, out var n, out var p));
            Assert.Equal(DVector3.right, n);
            Assert.Equal(2.0, p.x);
            _out.WriteLine($"[跳过窄相] 最深接触：点.x={p.x:F1} 深度=3.0 法向=({n.x:F0},{n.y:F0},{n.z:F0})");
        }

        [Fact]
        public void DeepestVoxelContact_Empty_ReturnsFalse_NoStale()
        {
            var empty = new List<CollisionContactPoint>();
            Assert.False(CombatManager.TryTakeDeepestContact(empty, out var n, out var p));
            Assert.Equal(DVector3.zero, n);
            Assert.Equal(DVector3.zero, p);
            Assert.False(CombatManager.TryTakeDeepestContact(null, out _, out _));
        }

        [Fact]
        public void DeepestVoxelContact_Tie_Takes_First()
        {
            // 并列深度取先出现者：`VoxelBoxCollision` 按深度降序插入，[0] 就是它 ⇒ 不引入新裁决。
            var list = new List<CollisionContactPoint>
            {
                Contact(1.0, 2.0),
                Contact(2.0, 2.0),
            };
            Assert.True(CombatManager.TryTakeDeepestContact(list, out _, out var p));
            Assert.Equal(1.0, p.x);
        }
    }
}
