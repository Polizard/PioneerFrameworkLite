using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-3a（D16/D17/D19）：船锚只是**标志物入口**，只存 `CraftId`；坏掉不清船格归属。
    /// 放锚 → Gizmo 新建/绑定船 → 涂船格；起飞前置由后续批次接。
    /// </summary>
    public sealed class Building_ShipAnchor : Building
    {
        public int CraftId = -1;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref CraftId, "craftId", -1);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (respawningAfterLoad) return;

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                Log.Error("[PFL ShipAnchor] GameComponent_ShipRegistry is missing; anchor cannot validate its cell.");
                return;
            }
            if (!registry.CanPlaceAnchor(map, Position, CraftId, out string reason))
            {
                Messages.Message("PFL_ShipAnchorBlocked".Translate(reason), MessageTypeDefOf.RejectInput, false);
                Destroy(DestroyMode.Refund);
            }
        }

        public override string GetInspectString()
        {
            string text = base.GetInspectString();
            string bind = CraftId >= 0
                ? "PFL_ShipAnchorBound".Translate(CraftId)
                : "PFL_ShipAnchorUnbound".Translate();
            return text.NullOrEmpty() ? bind : text + "\n" + bind;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Action
            {
                defaultLabel = "PFL_ShipAnchorOpen".Translate(),
                defaultDesc = "PFL_ShipAnchorOpenDesc".Translate(),
                action = () => Find.WindowStack.Add(new Window_ShipRegistry())
            };
            yield return new Command_Action
            {
                defaultLabel = "PFL_ShipAnchorBind".Translate(),
                defaultDesc = "PFL_ShipAnchorBindDesc".Translate(),
                action = OpenBindMenu
            };
            yield return new Command_Action
            {
                defaultLabel = "PFL_TakeoffCheck".Translate(),
                defaultDesc = "PFL_TakeoffCheckDesc".Translate(),
                action = ShowTakeoffCheck
            };
            yield return new Command_Action
            {
                defaultLabel = "PFL_TakeoffLaunch".Translate(),
                defaultDesc = "PFL_TakeoffLaunchDesc".Translate(),
                action = ConfirmLaunch
            };
        }

        private void ConfirmLaunch()
        {
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("PFL_TakeoffConfirm".Translate(), LaunchShip, true));
        }

        /// <summary>锚入口执行起飞并打 `[PFL Takeoff]` 探针；确认/结果弹窗由 <see cref="LaunchShip"/> 负责。</summary>
        internal TakeoffReport? LaunchFromAnchor()
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            ShipRecord? record = registry?.GetRecord(CraftId);
            if (record == null)
            {
                Messages.Message("PFL_TakeoffNoShip".Translate(), MessageTypeDefOf.RejectInput, false);
                return null;
            }
            ShipTakeoffService.TryLaunchToPocket(Map, record, out TakeoffReport report);
            Map? pocket = report.PocketMapId >= 0 ? SpaceMapGenerator.FindPocketMap(report.PocketMapId) : null;
            SpaceMapComp? pocketComp = pocket?.GetComponent<SpaceMapComp>();
            Log.Message($"[PFL Takeoff] anchor craft={record.CraftId} canLaunch={report.CanLaunch} group={report.LaunchedGroupId} pocket={report.PocketMapId} owner={pocketComp?.ownerEntityId ?? -1}/{pocketComp?.ownerPartId ?? -1} blocks={string.Join(" | ", report.HardBlocks)}");
            return report;
        }

        private void LaunchShip()
        {
            TakeoffReport? report = LaunchFromAnchor();
            if (report == null) return;
            Find.WindowStack.Add(new Dialog_MessageBox(report.Describe(), "OK".Translate()));
        }

        private void ShowTakeoffCheck()
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            ShipRecord? record = registry?.GetRecord(CraftId);
            if (record == null)
            {
                Messages.Message("PFL_TakeoffNoShip".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            TakeoffReport report = ShipTakeoffService.Evaluate(Map, record);
            Find.WindowStack.Add(new Dialog_MessageBox(report.Describe(), "OK".Translate()));
        }

        private void OpenBindMenu()
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                Messages.Message("PFL_ShipRegistryMissing".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map map = Map;
            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("PFL_ShipAnchorNewShip".Translate(), () =>
                {
                    ShipRecord created = registry.CreateShip(map, Faction.OfPlayer.loadID,
                        "船 " + (registry.Ships.Count + 1), Color.white);
                    CraftId = created.CraftId;
                    Messages.Message("PFL_ShipAnchorBound".Translate(CraftId), MessageTypeDefOf.PositiveEvent, false);
                })
            };
            for (int i = 0; i < registry.Ships.Count; i++)
            {
                ShipRecord record = registry.Ships[i];
                if (record.MapId != map.uniqueID || record.CraftId == CraftId) continue;
                int id = record.CraftId;
                Area_Ship? area = registry.GetArea(record);
                string label = area == null ? "#" + id : "#" + id + " " + area.Label;
                options.Add(new FloatMenuOption(label, () =>
                {
                    CraftId = id;
                    Messages.Message("PFL_ShipAnchorBound".Translate(CraftId), MessageTypeDefOf.PositiveEvent, false);
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }
    }
}
