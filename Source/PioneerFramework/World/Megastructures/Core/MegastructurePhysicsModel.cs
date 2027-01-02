using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>节点物理体数据（2026-12-26 P1）：定义与持久化快照同块；缺省 IsPhysicsBody=false 走旧硬定位，不参与新破坏。</summary>
    public sealed class PhysicsBodyData
    {
        public bool IsPhysicsBody { get; set; }
        public double MassKg { get; set; }
        public List<string> HardLinks { get; set; } = new List<string>();
        /// <summary>参与新破坏判定/自由卫星的节点 tag；空 = 不参与破坏判定(旧兼容/纯物理无破坏)。</summary>
        public string DamageTag { get; set; } = "";
        public DVector3 PositionSystem { get; set; }
        public DVector3 VelocitySystem { get; set; }
        public DVector3 AngularVelocity { get; set; }
        public RotationData Rotation { get; set; } = RotationData.Identity;
        public double PhysicsTick { get; set; }
        public int GroupId { get; set; } = -1;
        public int BodyId { get; set; } = -1;
        public PhysicsColliderData Collider { get; set; } = new PhysicsColliderData();
        public List<PhysicsThrusterData> Thrusters { get; set; } = new List<PhysicsThrusterData>();
        public string ControlRef { get; set; } = "";
        public PhysicsMaterialData Material { get; set; } = new PhysicsMaterialData();
        /// <summary>运行态累积损伤 0..1；Integrity 破坏判定用，达到 1 或单次冲击足够大触发破坏。</summary>
        public double Damage { get; set; }
    }

    public sealed class PhysicsColliderData
    {
        public string Shape { get; set; } = "Box";
        public DVector3 HalfExtents { get; set; } = new DVector3(0.5, 0.5, 0.5);
        public DVector3 LocalOffset { get; set; }
        public RotationData LocalRotation { get; set; } = RotationData.Identity;
        public string Layer { get; set; } = "default";
        public bool Collidable { get; set; } = true;
    }

    public sealed class PhysicsThrusterData
    {
        public string Id { get; set; } = "";
        public DVector3 LocalPosition { get; set; }
        public DVector3 ThrustAxis { get; set; } = new DVector3(0, 0, 1);
        public double MaxThrustN { get; set; }
        public string PropellantDefName { get; set; } = "";
        /// <summary>剩余推进剂 kg；-1 = 旧/不限燃料兼容，>=0 时由控制逻辑按推力消耗。</summary>
        public double PropellantKg { get; set; } = -1;
        public double Throttle { get; set; }
    }

    /// <summary>连续介质最小一组参数（不做有限元）：只用于简化应力估算与随机破坏判定。</summary>
    public sealed class PhysicsMaterialData
    {
        public double DensityKgM3 { get; set; } = 7850.0;
        public double YoungModulusPa { get; set; } = 2.0e11;
        public double PoissonRatio { get; set; } = 0.3;
        public double TensileStrengthPa { get; set; } = 5.0e8;
        public double CompressiveStrengthPa { get; set; } = 5.0e8;
        public double ShearStrengthPa { get; set; } = 3.0e8;
    }
}
