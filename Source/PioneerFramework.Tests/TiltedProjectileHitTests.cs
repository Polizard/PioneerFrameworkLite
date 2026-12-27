using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **倾斜装甲件的真实射弹命中链**（2026-12-11，tests-only）。
    ///
    /// 覆盖：`SpaceEntity.GetLocalBounds` 粗筛 → 射弹一步扫掠 → `CombatManager` 命中/伤害 → `ArmorMath`。
    /// 两条生产路径都跑：
    ///   · 配置化 ShotDef（`PF_Weapon_ProjectileCannon` 的 `PF_Shot_AP` 走这条）；
    ///   · 旧版 ProjectileInstance（`PF_Weapon_DroneGun` 走这条）。
    ///
    /// 几何固定：20×400×20 件、绕 Z 倾斜 45°、件心在实体原点，实体/组姿态 = identity。
    /// 扫掠段 = 世界系 `(-150,100,0) → (-50,100,0)`（沿 +X 一步 100 m）：
    ///   · 倾斜件件级 OBB 在 y=100 的入口 x = −100 − 10√2 = −114.142；
    ///   · C 之前的粗筛是未旋转的 ±10（x∈[−10,10]）⇒ 对这段**必然 miss**；
    ///     C 之后粗筛 x=±148.49 ⇒ 进件级窄相。**这条台架真的区分 C 修复。**
    ///
    /// 台架手法：`FireWeapon` 生成生产弹丸后，把一步的 `prevPosition/position` 预置成上面的扫掠段，
    /// 再调生产私有 `CheckProjectileCollision`（与 `ShotSpaceImpactTests` 同一手法）。
    /// 不走 `UpdateProjectiles` 的积分，是为了让扫掠段与几何常数逐位可复现；命中函数本身是生产实现。
    /// </summary>
    public class TiltedProjectileHitTests
    {
        private const double HalfX = 10, HalfY = 200, HalfZ = 10;
        private const int TargetGroupId = 21;
        private static readonly DVector3 Half = new(HalfX, HalfY, HalfZ);
        private static readonly DQuaternion Tilt = DQuaternion.AngleAxis(Math.PI / 4, new DVector3(0, 0, 1));
        private static readonly DVector3 SweepFrom = new(-150, 100, 0);
        private static readonly DVector3 SweepTo = new(-50, 100, 0);
        private static readonly DVector3 GrazeTo = new(-120, 100, 0);
        /// <summary>倾斜件在 y=100 的 OBB 入口：−100 − 10√2。</summary>
        private static readonly double HitX = -100 - 10 * Math.Sqrt(2);

        private readonly ITestOutputHelper _out;
        public TiltedProjectileHitTests(ITestOutputHelper output) => _out = output;

        // ── 几何 / 命中 ─────────────────────────────────────────────────────

        [Fact]
        public void ConfiguredShot_HitsTiltedPart_ThroughTheFixedBroadphase()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, entity, parts) = AddTarget(host, tilted: true, addSensor: false);
            var part = parts[0];

            entity.GetLocalBounds(out DVector3 min, out DVector3 max);
            Assert.True(RayHits(SweepFrom, SweepTo, min, max),
                "C 修复后粗筛必须覆盖倾斜件");
            Assert.True(Math.Abs(max.x - 148.492) < 0.01,
                $"倾斜件 localBounds.x 应 ≈148.49，实际 {max.x:F3}");
            Assert.False(RayHits(SweepFrom, SweepTo, -Half, Half),
                "台架失效：旧未旋转粗筛（±10）不应命中这段，否则测不出 C");

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, ConfiguredWeapon(DirectShot(partDamage: 20, pen: 20)),
                SweepFrom, SweepTo);

            Assert.Empty(combat.ActiveProjectiles);
            Assert.True(part.hp < SpacePart.MaxHp, "倾斜件必须被射弹命中");
            var impact = Assert.Single(ReadImpacts(combat));
            Assert.Equal(CombatImpactKind.Contact, impact.Kind);
            Assert.Equal(entity.EntityId, impact.TargetEntityId);
            Assert.True(impact.TargetLocalPoint.HasValue);
            Assert.Equal(HitX, impact.TargetLocalPoint!.Value.x, 2);
            Assert.Equal(100.0, impact.TargetLocalPoint.Value.y, 2);
            Assert.Equal(0.0, impact.TargetLocalPoint.Value.z, 2);

            _out.WriteLine($"[射弹·倾斜] 粗筛 x=±{max.x:F2} · " +
                           $"命中点=({impact.TargetLocalPoint.Value.x:F3},{impact.TargetLocalPoint.Value.y:F1}) · hp={part.hp:F1}");
        }

        [Fact]
        public void ConfiguredShot_UntiltedControl_DoesNotHit()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, entity, parts) = AddTarget(host, tilted: false, addSensor: false);

            entity.GetLocalBounds(out DVector3 min, out DVector3 max);
            Assert.Equal(10.0, max.x, 2);
            Assert.False(RayHits(SweepFrom, SweepTo, min, max));

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, ConfiguredWeapon(DirectShot(partDamage: 20, pen: 20)),
                SweepFrom, SweepTo);

            Assert.Single(combat.ActiveProjectiles);
            Assert.Equal(SpacePart.MaxHp, parts[0].hp, 4);
            Assert.Empty(ReadImpacts(combat));
        }

        [Fact]
        public void ConfiguredShot_GrazeControl_BroadphasePasses_ButPartMisses()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, entity, parts) = AddTarget(host, tilted: true, addSensor: false);

            entity.GetLocalBounds(out DVector3 min, out DVector3 max);
            Assert.True(RayHits(SweepFrom, GrazeTo, min, max),
                "擦边段必须进粗筛（否则测的是粗筛而不是件级窄相）");

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, ConfiguredWeapon(DirectShot(partDamage: 20, pen: 20)),
                SweepFrom, GrazeTo);

            Assert.Single(combat.ActiveProjectiles);
            Assert.Equal(SpacePart.MaxHp, parts[0].hp, 4);
            Assert.Empty(ReadImpacts(combat));
        }

        // ── 装甲 / 伤害（ArmorTests 同口径：20 伤害、20 穿透、装甲 20 ⇒ 系数 0.5）──

        [Fact]
        public void LegacyProjectile_ArmorMatchesArmorTests()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, entity, parts) = AddTarget(host, tilted: true, addSensor: false);
            var part = parts[0];

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, LegacyWeapon(damage: 20, pen: 20), SweepFrom, SweepTo);

            Assert.Empty(combat.ActiveProjectiles);
            _out.WriteLine($"[装甲·旧版射弹] hp={part.hp:F2}（= 90.00）· condition={part.condition:F4}（= 0.8400）");
            Assert.Equal(90f, part.hp, 4);
            Assert.Equal(0.9f - ArmorMath.WearAmount(20f), part.condition, 5);
            var impact = Assert.Single(ReadImpacts(combat));
            Assert.Equal(HitX, impact.TargetLocalPoint!.Value.x, 2);
            Assert.Equal(entity.EntityId, impact.TargetEntityId);
        }

        /// <summary>
        /// 配置化射弹（真实 `PF_Weapon_ProjectileCannon` 路径）必须与 `ArmorTests` 同口径。
        /// **当前预期红**：`ResolveConfiguredSegment.ApplyDirect` 调的是 `ApplyDamage`（无装甲），
        /// 而不是 `ApplyProjectileDamage`。红 = 生产缺陷证据，不放宽。
        /// </summary>
        [Fact]
        public void ConfiguredProjectile_ArmorMatchesArmorTests()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, _, parts) = AddTarget(host, tilted: true, addSensor: false);
            var part = parts[0];

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, ConfiguredWeapon(DirectShot(partDamage: 20, pen: 20)),
                SweepFrom, SweepTo);

            Assert.Empty(combat.ActiveProjectiles);
            _out.WriteLine($"[装甲·配置化射弹] hp={part.hp:F2}（ArmorTests 口径 = 90.00）· " +
                           $"condition={part.condition:F4}（= 0.8400）");
            Assert.Equal(90f, part.hp, 4);
            Assert.Equal(0.9f - ArmorMath.WearAmount(20f), part.condition, 5);
        }

        /// <summary>
        /// 配置化爆炸（`PF_Shot_HE` 路径）也必须与 `ArmorTests` 同口径。
        /// 传感器件放在爆心 z+6 m：原始伤害 60×(1−6/20)=42，装甲 20/穿透 0.1 ⇒ ×0.05 = 2.1 ⇒ hp 97.9。
        /// **当前预期红**：`ApplyShotExplosion` 调的是 `ApplyDamage`（无装甲）。
        /// </summary>
        [Fact]
        public void ConfiguredExplosion_ArmorMatchesArmorTests()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var shooter = AddShooter(host);
            var (_, _, parts) = AddTarget(host, tilted: true, addSensor: true);
            var armorPart = parts[0];
            var sensor = parts[1];

            var combat = host.Game.GetComponent<CombatManager>();
            FireAndSweep(host, shooter, ConfiguredWeapon(ExplosiveShot(partCenterDamage: 60, pen: 0.1f, radius: 20)),
                SweepFrom, SweepTo);

            Assert.Empty(combat.ActiveProjectiles);
            var detonation = Assert.Single(Array.FindAll(ReadImpacts(combat), e => e.Kind == CombatImpactKind.Detonation));
            Assert.Equal(20.0, detonation.RadiusMeters, 3);
            // 装甲件本体距爆心 ≈143 m > 20 m ⇒ 不吃爆炸；只有传感器在半径内。
            Assert.Equal(SpacePart.MaxHp, armorPart.hp, 4);
            _out.WriteLine($"[装甲·配置化爆炸] 爆心=({detonation.PointSystem.x:F2},{detonation.PointSystem.y:F1}) " +
                           $"半径={detonation.RadiusMeters:F1} · 装甲件 hp={armorPart.hp:F2} · " +
                           $"传感器 hp={sensor.hp:F2}（ArmorTests 口径 = 97.90）");
            Assert.Equal(97.9f, sensor.hp, 3);
        }

        // ── 台架 ────────────────────────────────────────────────────────────

        private static bool RayHits(in DVector3 a, in DVector3 b, in DVector3 min, in DVector3 max)
            => CombatGrid.RaySlabIntersection(a, b, min, max, out _, out _, out _);

        private static SpaceEntityGroup AddShooter(SpaceAiRuntimeTestHost host)
        {
            // 只做射弹源组：不依赖测试宿主的 AddShip/AI fleet（该 helper 在工作区里另有未提交改动）。
            var shooter = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0,
                IsCollidable = true,
                IsMovable = true,
            };
            shooter.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(-500, 100, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(shooter);
            RefreshGridCoverage(host, shooter);
            return shooter;
        }

        private static (SpaceEntityGroup group, SpaceEntity entity, List<SpacePart> parts) AddTarget(
            SpaceAiRuntimeTestHost host, bool tilted, bool addSensor)
        {
            var group = new SpaceEntityGroup(TargetGroupId, 3) { CelestialBodyId = 0, IsCollidable = true };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)DVector3.zero,
                velocitySystem = (SystemVec3)DVector3.zero,
            };
            var entity = new SpaceEntity(TargetGroupId + 100, 3) { GroupId = TargetGroupId };
            entity.SetRotation(DQuaternion.identity);

            // 钢：2 防护/mm × 10 mm = 装甲 20（ArmorTests 同口径）。
            var steel = new ArmorMaterialDef { defName = "PF_Armor_Steel_Test", protectionPerMm = 2f };
            var parts = new List<SpacePart>
            {
                new()
                {
                    partId = 1,
                    defName = "PF_ShipPart_ArmorPlate",
                    positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(2 * HalfX, 2 * HalfY, 2 * HalfZ),
                    rotationShip = tilted ? Tilt : DQuaternion.identity,
                    armorMaterial = steel,
                    armorThicknessMm = 10f,
                },
            };
            if (addSensor)
            {
                parts.Add(new SpacePart
                {
                    partId = 2,
                    defName = "PF_ShipPart_Sensor",
                    // 爆心 z+6 m；z 跨度 [5,7] 避开射弹扫掠线（z=0），只吃爆炸。
                    positionShip = new DVector3(HitX, 100, 6),
                    boundsSizeShip = new DVector3(2, 2, 2),
                    rotationShip = DQuaternion.identity,
                    armorMaterial = steel,
                    armorThicknessMm = 10f,
                });
            }

            entity.SetParts(parts);
            host.Space.RegisterGroup(group);
            host.Space.RegisterEntity(entity);
            // 生产顺序是「组入网格 → 实体后注册」；首步 SyncAllShipsToGrid 才会把覆盖盒扩到件级 AABB。
            // 台架不跑物理步，所以在这里补一次同语义刷新（Remove+Add = 重算覆盖盒）。
            RefreshGridCoverage(host, group);
            return (group, entity, parts);
        }

        private static void RefreshGridCoverage(SpaceAiRuntimeTestHost host, SpaceEntityGroup group)
        {
            host.Grid.RemoveShip(group);
            host.Grid.AddShip(group);
        }

        private static WeaponInstance ConfiguredWeapon(ShotDef shot) => new()
        {
            def = new WeaponDef
            {
                defName = "PF_Weapon_ProjectileCannon_Test",
                weaponType = WeaponType.Projectile,
                defaultShot = shot,
                allowedShots = new() { shot },
                maxRange = 5000f,
                projectileSpeed = 1000f,
            },
        };

        private static WeaponInstance LegacyWeapon(float damage, float pen) => new()
        {
            def = new WeaponDef
            {
                defName = "PF_Weapon_DroneGun_Test",
                weaponType = WeaponType.Projectile,
                damagePerShot = damage,
                armorPenetration = pen,
                maxRange = 5000f,
                projectileSpeed = 1000f,
            },
        };

        private static ShotDef DirectShot(float partDamage, float pen)
        {
            var shot = new ShotDef { defName = "PF_Shot_AP_Test", label = "AP test" };
            shot.comps.Add(new ShotCompProperties_Ballistic
            {
                referenceSpeed = 1000f, massKg = 0.5f, lifetimeSeconds = 10f,
            });
            shot.comps.Add(new ShotCompProperties_DirectDamage
            {
                partDamage = partDamage, mapDamage = 0f, armorPenetration = pen,
            });
            return shot;
        }

        private static ShotDef ExplosiveShot(float partCenterDamage, float pen, float radius)
        {
            var shot = new ShotDef { defName = "PF_Shot_HE_Test", label = "HE test" };
            shot.comps.Add(new ShotCompProperties_Ballistic
            {
                referenceSpeed = 1000f, massKg = 0.6f, lifetimeSeconds = 10f,
            });
            shot.comps.Add(new ShotCompProperties_Explosion
            {
                trigger = ShotTrigger.Stop,
                mapRadiusCells = 0f, mapCenterDamage = 0f,
                spaceRadiusMeters = radius, partCenterDamage = partCenterDamage,
                armorPenetration = pen, falloffExponent = 1f,
            });
            return shot;
        }

        /// <summary>
        /// 起一发生产弹丸，把一步扫掠段预置成 `from → to`，再走生产 `CheckProjectileCollision`。
        /// 弹丸速度取段长/1 s，仅用于事件方向与诊断；命中判定只读 prev/cur 两个位置。
        /// </summary>
        private static ProjectileInstance FireAndSweep(SpaceAiRuntimeTestHost host, SpaceEntityGroup shooter,
            WeaponInstance weapon, in DVector3 from, in DVector3 to)
        {
            var combat = host.Game.GetComponent<CombatManager>();
            combat.FireWeapon(shooter.GroupId, weapon, new DVector3(0, 100, 0));
            var projectile = Assert.Single(combat.ActiveProjectiles);

            projectile.spawnPosition = (SystemVec3)from;
            projectile.prevPosition = (SystemVec3)from;
            projectile.position = (SystemVec3)to;
            projectile.velocity = (SystemVec3)(to - from);

            AccessTools.Method(typeof(CombatManager), "CheckProjectileCollision")
                .Invoke(combat, new object[] { projectile, host.Space });
            return projectile;
        }

        private static CombatImpactEvent[] ReadImpacts(CombatManager combat)
        {
            var events = new CombatImpactEvent[16];
            int count = combat.CopyImpactEvents(0, events);
            Array.Resize(ref events, count);
            return events;
        }
    }
}
