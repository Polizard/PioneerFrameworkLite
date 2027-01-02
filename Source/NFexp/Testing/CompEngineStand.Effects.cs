using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.Testing
{
    /// <summary>
    /// 试车台表现与事故后果：点火/喷焰/蒸汽/热光（邻格可见）、火灾/爆炸热影响、脱落残骸（钢铁/钢渣）、
    /// 拆除时放回未用材料。全部使用 1.7 已知 API（FleckMaker / GenExplosion / FireUtility / GenPlace）。
    /// </summary>
    public partial class CompEngineStand
    {
        private const int WreckPlaceIntervalTicks = 30;

        private void EmitIgnitionEffects()
        {
            Map? map = parent?.Map;
            if (map == null || parent.Map != Find.CurrentMap) return;
            IntVec3 center = parent.Position;
            Vector3 cv = center.ToVector3Shifted();
            for (int i = 0; i < 4; i++)
                FleckMaker.ThrowSmoke(cv + Gen.RandomHorizontalVector(0.9f), map, Rand.Range(1.7f, 2.5f));
            FleckMaker.ThrowHeatGlow(center, map, 0.9f);
            FleckMaker.ThrowFireGlow(cv + Gen.RandomHorizontalVector(0.7f), map, Rand.Range(0.7f, 1.0f));
        }

        private void EmitBurningEffects()
        {
            Map? map = parent?.Map;
            if (map == null || parent.Map != Find.CurrentMap) return;
            IntVec3 center = parent.Position;
            Vector3 cv = center.ToVector3Shifted();
            FleckMaker.ThrowSmoke(cv + Gen.RandomHorizontalVector(1.1f), map, Rand.Range(2.0f, 3.0f));
            FleckMaker.ThrowHeatGlow(center, map, 0.75f);
            if (Rand.Chance(0.5f))
                FleckMaker.ThrowFireGlow(cv + Gen.RandomHorizontalVector(0.8f), map, Rand.Range(0.6f, 0.9f));
        }

        private void EmitSuccessEffects()
        {
            Map? map = parent?.Map;
            if (map == null || parent.Map != Find.CurrentMap) return;
            IntVec3 center = parent.Position;
            Vector3 cv = center.ToVector3Shifted();
            for (int i = 0; i < 8; i++)
                FleckMaker.ThrowSmoke(cv + Gen.RandomHorizontalVector(1.2f), map, Rand.Range(2.2f, 3.2f));
            FleckMaker.ThrowHeatGlow(center, map, 1.0f);
        }

        private void EmitAccidentSmoke(int count)
        {
            Map? map = parent?.Map;
            if (map == null || parent.Map != Find.CurrentMap) return;
            IntVec3 center = parent.Position;
            Vector3 cv = center.ToVector3Shifted();
            for (int i = 0; i < count; i++)
                FleckMaker.ThrowSmoke(cv + Gen.RandomHorizontalVector(1.6f), map, Rand.Range(2.2f, 3.2f));
            FleckMaker.ThrowHeatGlow(center, map, 1.1f);
            FleckMaker.ThrowFireGlow(cv + Gen.RandomHorizontalVector(0.7f), map, Rand.Range(0.7f, 1.0f));
        }

        /// <summary>事故终态：不结算、不占次数；产生可见热影响（火灾/爆炸/脱落）。</summary>
        private void HandleAccident(EngineStandWorkUpdate update)
        {
            lastSettlementAccepted = false;
            lastDataGain = 0.0;
            lastSettlementSummary = "";
            switch (update.outcome)
            {
                case EngineTestOutcome.Fire:
                    ApplyFireAccident();
                    Messages.Message("NFexp_EngineTest_Msg_AccidentFire".Translate(parent.LabelShort, update.batchSerial).ToString(),
                        MessageTypeDefOf.NegativeEvent, false);
                    break;
                case EngineTestOutcome.Explosion:
                    ApplyExplosionAccident();
                    Messages.Message("NFexp_EngineTest_Msg_AccidentExplosion".Translate(parent.LabelShort, update.batchSerial).ToString(),
                        MessageTypeDefOf.NegativeEvent, false);
                    break;
                case EngineTestOutcome.Detach:
                    if (update.wreckSteel > 0) QueueWreck(update.wreckSteel);
                    EmitAccidentSmoke(5);
                    Messages.Message("NFexp_EngineTest_Msg_AccidentDetach".Translate(parent.LabelShort, update.batchSerial,
                        update.wreckSteel).ToString(), MessageTypeDefOf.NegativeEvent, false);
                    break;
                default:
                    Log.Error("[NFexp] 试车事故结果无效：" + update.outcome + "（批次 " + update.batchSerial + "）。");
                    break;
            }
        }

        private void ApplyFireAccident()
        {
            Map? map = parent?.Map;
            if (map == null) return;
            var ignored = new List<Thing> { parent };
            // 小半径火焰爆炸：邻格灼伤 + 火焰视觉效果（不毁掉台体自身）。
            GenExplosion.DoExplosion(
                center: parent.Position,
                map: map,
                radius: Math.Max(0.5f, Props.fireEffectRadius),
                damType: DamageDefOf.Flame,
                instigator: parent,
                damAmount: Math.Max(1, Props.fireDamage),
                armorPenetration: 0.1f,
                chanceToStartFire: Props.accidentFireChance,
                damageFalloff: true,
                ignoredThings: ignored,
                doVisualEffects: true,
                doSoundEffects: true);

            // 邻格明火：优先 FireUtility（判断可燃性）；若地形全不可燃则直接生成一处火实体，保证玩家看得见。
            int started = 0;
            CellRect own = parent.OccupiedRect();
            foreach (IntVec3 cell in own.ExpandedBy(2))
            {
                if (started >= 5) break;
                if (!cell.InBounds(map) || own.Contains(cell)) continue;
                int dx = cell.x - parent.Position.x;
                int dz = cell.z - parent.Position.z;
                if (dx * dx + dz * dz > 6) continue;
                if (Rand.Chance(0.4f) && cell.Walkable(map)
                    && FireUtility.TryStartFireIn(cell, map, Rand.Range(0.4f, 0.8f), parent))
                    started++;
            }
            if (started == 0)
            {
                var candidates = new List<IntVec3>();
                foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(parent))
                {
                    if (!c.InBounds(map) || own.Contains(c) || !c.Walkable(map)) continue;
                    if (c.GetFirstThing(map, ThingDefOf.Fire) != null) continue;
                    candidates.Add(c);
                }
                if (candidates.Count > 0)
                {
                    IntVec3 cell = candidates[Rand.Range(0, candidates.Count)];
                    Fire fire = (Fire)ThingMaker.MakeThing(ThingDefOf.Fire);
                    fire.fireSize = Rand.Range(0.5f, 0.9f);
                    fire.instigator = parent;
                    GenSpawn.Spawn(fire, cell, map, Rot4.North);
                    started = 1;
                }
            }
            if (started == 0)
                Log.Warning("[NFexp] 试车台火灾事故未能在邻格生成明火（地形/占用限制）；已用火焰爆炸与烟雾表现热影响。");
        }

        private void ApplyExplosionAccident()
        {
            Map? map = parent?.Map;
            if (map == null) return;
            var ignored = new List<Thing> { parent };
            GenExplosion.DoExplosion(
                center: parent.Position,
                map: map,
                radius: Math.Max(1f, Props.explosionEffectRadius),
                damType: DamageDefOf.Bomb,
                instigator: parent,
                damAmount: Math.Max(1, Props.explosionDamage),
                armorPenetration: 0.2f,
                chanceToStartFire: Props.accidentFireChance * 0.6f,
                damageFalloff: true,
                ignoredThings: ignored,
                doVisualEffects: true,
                doSoundEffects: true);
            EmitAccidentSmoke(4);
        }

        // ── 脱落残骸（钢渣以少量钢铁物品表示）────────────────────────

        private void QueueWreck(int steel)
        {
            if (steel <= 0) return;
            pendingWreckSteel = checked(pendingWreckSteel + steel);
            TryFlushPendingWreck();
        }

        private bool TryFlushPendingWreck()
        {
            if (pendingWreckSteel <= 0) return true;
            Map? map = parent?.Map;
            if (map == null || parent == null || !parent.Spawned) return false;
            return TryPlaceWreckOnMap(map, parent.Position);
        }

        private bool TryPlaceWreckOnMap(Map map, IntVec3 position)
        {
            if (pendingWreckSteel <= 0) return true;
            int remaining = pendingWreckSteel;
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, Math.Max(1, ThingDefOf.Steel.stackLimit));
                Thing steel = ThingMaker.MakeThing(ThingDefOf.Steel);
                steel.stackCount = chunk;
                if (!GenPlace.TryPlaceThing(steel, position, map, ThingPlaceMode.Near))
                {
                    Log.Warning("[NFexp] 试车台脱落残骸（钢铁 " + remaining + "）暂时无法放到地面，保留待下次重试。");
                    break;
                }
                remaining -= chunk;
            }
            pendingWreckSteel = remaining;
            return pendingWreckSteel == 0;
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            // 清状态与未使用强制开关；已点火消耗的材料不退。
            core.Cancel(Inventory);
            if (pendingWreckSteel > 0)
            {
                Map? wreckMap = previousMap ?? parent?.Map;
                if (wreckMap != null && parent != null) TryPlaceWreckOnMap(wreckMap, parent.Position);
                if (pendingWreckSteel > 0)
                    Log.Warning("[NFexp] 试车台拆除时仍有 " + pendingWreckSteel + " 份残骸钢铁无法落地。");
            }
            if (HasStock)
            {
                Map? map = previousMap ?? parent?.Map;
                bool dropped = map != null && parent != null && TryDropStockOnMap(map, parent.Position);
                if (!dropped)
                {
                    Log.Warning("[NFexp] 试车台被摧毁时材料无法放回地面，剩余 " + (stock?.Count ?? 0) + " 堆已销毁。");
                    stock?.ClearAndDestroyContents();
                }
            }
            base.PostDestroy(mode, previousMap);
        }
    }
}
