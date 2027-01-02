using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **次生影响收口 · 改前/改后差分判据**（2026-11-29，见
    /// `DesignNotes/判据-20261129-次生影响收口.md`）。
    ///
    /// 统一场景：组在 (1000,0,0)、组姿态 R_y(90°)；实体偏移 (40,0,0)（组体系）、
    /// 实体姿态 = 组姿态；零件在实体局部 (10,0,0)、10³、identity 姿态。
    /// ⇒ 零件世界位 = (1000,0,-50)，零件在实体局部 = (10,0,0)；
    ///   沿世界 +X 的弹道在 x=995 处从零件近面进入（零件世界 AABB x∈[995,1005]）。
    ///
    /// 这些用例**先在旧代码上跑出红**（P1/P7/P5b/P4/P3），再在收口后转绿 —— 差分本身就是判据。
    /// </summary>
    public class SecondaryImpactFrameTests
    {
        private static readonly DQuaternion Yaw90 =
            DQuaternion.AngleAxis(Math.PI / 2.0, new DVector3(0, 1, 0));

        /// <summary>在给定 host 上建"旋转组 + 偏移实体 + 单件"，返回组/实体/零件。</summary>
        private static (SpaceEntityGroup Group, SpaceEntity Entity, SpacePart Part) RotatedOffsetShip(
            SpaceAiRuntimeTestHost host, double partX = 10.0, double partSize = 10.0)
        {
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2)
            {
                IsActive = true,
                IsCollidable = true,
                CelestialBodyId = 0,
                exemptPlanetCollision = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(1000, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = Yaw90,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2) { GroupId = gid, IsCollidable = true, IsMovable = true };
            entity.SetPositionVelocity(new DVector3(40, 0, 0), DVector3.zero);
            entity.SetRotation(Yaw90);
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Cube",
                positionShip = new DVector3(partX, 0, 0),
                boundsSizeShip = new DVector3(partSize, partSize, partSize),
                hp = 100f,
            };
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return (group, entity, part);
        }

        private static ProjectileInstance Ballistic(DVector3 from, DVector3 to)
        {
            var p = new ProjectileInstance
            {
                weaponDef = new WeaponDef { defName = "TestBallistic" },
                sourceGroupId = -1,
                systemBodyId = 0,
                prevPosition = (SystemVec3)from,
                position = (SystemVec3)to,
                velocity = (SystemVec3)(to - from),
                damage = 10f,
                armorPenetration = 100f,
                prevUpdatePhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
            };
            p.remainingLife = 10f;
            return p;
        }

        private static bool SegmentHit(CombatManager combat, ProjectileInstance proj, SpaceEntityGroup group)
            => (bool)AccessTools.Method(typeof(CombatManager), "CheckSegmentGroupHit")!
                .Invoke(combat, new object[] { proj, group })!;

        private static void SyncGrid(CombatManager combat)
            => AccessTools.Method(typeof(CombatManager), "SyncAllShipsToGrid")!.Invoke(combat, null);

        private static CombatImpactEvent[] Impacts(CombatManager combat)
        {
            var buffer = new CombatImpactEvent[16];
            int n = combat.CopyImpactEvents(0, buffer);
            Array.Resize(ref buffer, n);
            return buffer;
        }

        // ───────────────────────────── P1：射弹路径 ─────────────────────────────

        [Fact]
        public void P1_Projectile_HitsPart_ThroughRotatedOffsetFrame()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, _, part) = RotatedOffsetShip(host);
            var combat = host.Game.GetComponent<CombatManager>();
            var proj = Ballistic(new DVector3(900, 0, -50), new DVector3(1100, 0, -50));

            bool hit = SegmentHit(combat, proj, group);
            Assert.True(hit, "射弹应当命中旋转组 + 偏移实体上真实在弹道上的零件" +
                            $"（旧帧把实体局部线段算到 x=50、零件在 x=10 ⇒ 必 miss）；命中={hit} HP={part.hp}");
            Assert.Equal(90f, part.hp);

            var impact = Assert.Single(Impacts(combat));
            Assert.Equal(CombatImpactKind.Contact, impact.Kind);
            Assert.Equal(995.0, impact.PointSystem.v.x, 9);
            Assert.Equal(-50.0, impact.PointSystem.v.z, 9);
            Assert.NotNull(impact.TargetLocalPoint);
            Assert.Equal(10.0, impact.TargetLocalPoint!.Value.x, 9);
            Assert.Equal(-5.0, impact.TargetLocalPoint.Value.z, 9);
        }

        [Fact]
        public void P1_Projectile_StillMissesThroughTheGap()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, _, part) = RotatedOffsetShip(host, partX: -30);   // 零件世界位 = (1000,0,-10)
            var combat = host.Game.GetComponent<CombatManager>();
            var proj = Ballistic(new DVector3(900, 0, -50), new DVector3(1100, 0, -50));

            Assert.False(SegmentHit(combat, proj, group), "射线离零件 40 m，不许判命中（防修过头）");
            Assert.Equal(100f, part.hp);
        }

        // ───────────────────────────── P7：配置化射击路径 ─────────────────────────────

        [Fact]
        public void P7_ConfiguredRay_UsesSameFrameAsProjectile()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, _, part) = RotatedOffsetShip(host);
            var shooter = host.AddShip();
            var combat = host.Game.GetComponent<CombatManager>();
            SyncGrid(combat);

            var shot = new ShotDef
            {
                defName = "SecondaryFrameRay",
                comps = new()
                {
                    new ShotCompProperties_InstantRay { rangeMeters = 2000 },
                    new ShotCompProperties_DirectDamage { partDamage = 10, mapDamage = 0, armorPenetration = 100 },
                },
            };
            var weapon = new WeaponInstance
            {
                def = new WeaponDef
                {
                    defName = "SecondaryFrameGun", weaponType = WeaponType.Projectile,
                    defaultShot = shot, allowedShots = new() { shot }, maxRange = 2000,
                },
                ammo = 2,
            };

            combat.FireWeapon(shooter.GroupId, weapon,
                targetPosition: new DVector3(1100, 0, -50),
                spawnPosition: new DVector3(900, 0, -50));

            Assert.Equal(90f, part.hp);
            var first = Assert.Single(Impacts(combat));
            Assert.Equal(995.0, first.PointSystem.v.x, 9);
            Assert.Equal(-50.0, first.PointSystem.v.z, 9);

            // 与射弹路径同口径：同一线段 → 同一入口点。
            part.hp = 100f;
            Assert.True(SegmentHit(combat, Ballistic(new DVector3(900, 0, -50), new DVector3(1100, 0, -50)), group));
            var both = Impacts(combat);
            Assert.Equal(2, both.Length);
            Assert.Equal(both[0].PointSystem.v.x, both[1].PointSystem.v.x, 9);
            Assert.Equal(both[0].PointSystem.v.z, both[1].PointSystem.v.z, 9);
        }

        // ───────────────────────────── P5b：爆炸伤害落点 ─────────────────────────────

        [Fact]
        public void P5b_ExplosionDamage_UsesPartWorldPos()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, _, part) = RotatedOffsetShip(host);
            var combat = host.Game.GetComponent<CombatManager>();
            SyncGrid(combat);

            int damaged = (int)AccessTools.Method(typeof(CombatManager), "ApplyExplosionDamage")!.Invoke(
                combat,
                new object[] { 0, new DVector3(1000, 0, -50), 10.0, 50.0, -1, null! })!;

            Assert.Equal(1, damaged);
            Assert.Equal(50f, part.hp);
        }

        // ───────────────────────────── P4：静置凭证复位 ─────────────────────────────

        [Fact]
        public void P4_ResetSweepHistory_ClearsRestingPair()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (a, _, _) = RotatedOffsetShip(host, partX: 0);
            var (b, _, _) = RotatedOffsetShip(host, partX: 0);
            var combat = host.Game.GetComponent<CombatManager>();

            b.CurrentOrbit.positionSystem = (SystemVec3)new DVector3(1000, 0, 40);

            // P4 的主题是"复位入口有没有清静置凭证"，不是"凭证怎么记上" ⇒ 直接播种形状戳，
            // 不依赖 SyncAllShipsToGrid（测试宿主与生产同步链的差异会把这条判据带偏）。
            var stamps = (System.Collections.IDictionary)AccessTools.Field(typeof(CombatManager), "shipLastShapeStamps")!
                .GetValue(combat)!;
            stamps[a.GroupId] = 11;
            stamps[b.GroupId] = 22;

            AccessTools.Method(typeof(CombatManager), "RecordRestingPair")!.Invoke(
                combat, new object[] { a, b, new DVector3(0, 1, 0) });

            var pairs = (System.Collections.IDictionary)AccessTools.Field(typeof(CombatManager), "restingPairs")!
                .GetValue(combat)!;
            Assert.True(pairs.Count == 1,
                $"静置凭证没记上：count={pairs.Count} stamps={stamps.Count} " +
                $"enabled={CombatManager.RestingPairSleepEnabled} capture={AccessTools.Field(typeof(CombatManager), "CaptureCollisionRecords")!.GetValue(null)} " +
                $"detail={CombatManager.DebugDetailedCollision}");

            combat.ResetSweepHistory(a);
            Assert.True(pairs.Count == 0, $"ResetSweepHistory 之后静置凭证还在：count={pairs.Count}");
        }

        // ───────────────────────────── P3：行星碰撞 = 最低零件 ─────────────────────────────

        private static SpaceEntityGroup LongShip(SpaceAiRuntimeTestHost host, DVector3 position, bool longAxisY)
        {
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 0,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)position,
                velocitySystem = (SystemVec3)new DVector3(0, -200, 0),
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2)
            {
                GroupId = gid,
                IsCollidable = true,
                IsMovable = true,
                IsAffectedByGravity = false,
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetParts(new List<SpacePart>
            {
                new SpacePart
                {
                    partId = 1,
                    positionShip = DVector3.zero,
                    boundsSizeShip = longAxisY
                        ? new DVector3(40, 560, 40)
                        : new DVector3(560, 40, 40),
                },
            });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return group;
        }

        [Fact]
        public void P3_VerticalLongShip_TouchesGroundOneHalfLengthEarly()
        {
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                double surface = host.Space.GetBodySurfaceRadius(0);
                // 起点 R+250、一步 -200 m/s ⇒ 步末原点 R+50：竖放时最低件在 R−230（新判据必坠毁），
                // 旧判据只看原点（R+50 > R）⇒ 不坠毁。
                var group = LongShip(host, new DVector3(0, surface + 250, 0), longAxisY: true);
                int gid = group.GroupId;

                TimeScaleProtocolTests.SetTick(101);
                host.Space.AdvancePhysics(101);

                Assert.Null(host.Space.GetGroupById(gid));   // 最低零件已在表面下 230 m ⇒ 首步坠毁
            });
        }

        [Fact]
        public void P3_HorizontalLongShip_DoesNotTouchEarly()
        {
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                double surface = host.Space.GetBodySurfaceRadius(0);
                // 同一位置/速度，横放时支撑半径只有 20 m ⇒ 步末原点 R+50、最低件 R+30，还在地表上方。
                var group = LongShip(host, new DVector3(0, surface + 250, 0), longAxisY: false);
                int gid = group.GroupId;

                TimeScaleProtocolTests.SetTick(101);
                host.Space.AdvancePhysics(101);

                Assert.NotNull(host.Space.GetGroupById(gid));
            });
        }
    }
}
