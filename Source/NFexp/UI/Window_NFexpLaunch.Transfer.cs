using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

public sealed partial class Window_NFexpLaunch
{
    static bool TransferUsable(CraftDockRelation r)
        => r != null && CraftDockingService.ValidateDockedRelation(r, out _)
           && DockTransferPlanner.TryFindStationAndShip(r, out _, out _, out _);

    static List<CraftDockRelation> TransferRelations()
        => CraftDockingLedger.Instance?.Relations.Where(TransferUsable).ToList() ?? new List<CraftDockRelation>();

    static int ParseTransferCount(Thing thing, string? text)
    {
        if (thing is Pawn) return 1;
        string raw = (text ?? "").Trim();
        if (!int.TryParse(raw, out int count) || count <= 0 || count > thing.stackCount) return -1;
        return count;
    }

    void ApplyTransfer(CraftDockRelation rel, CraftRecord source, CraftRecord target, List<CraftTransferLine> lines)
    {
        if (!Valid(page.target)) { Reject(T("Gone")); return; }
        if (!CraftDockingService.ValidateDockedRelation(rel, out string why)) { Reject(T("TransferRelationChanged") + "：" + why); return; }
        if (!DockTransferPlanner.TryBuildRequest(rel, source.craftId, target.craftId, out CraftTransferRequest? fresh, out string error))
        {
            Reject(T("TransferBlocked") + "：" + error);
            return;
        }
        CraftTransferResult result = CraftTransferService.TryTransfer(fresh!, lines);
        if (result.partial)
        {
            string detail = string.Join("；", result.lines.Where(l => l.transferredCount < l.requestedCount && !string.IsNullOrEmpty(l.reason))
                .Take(3).Select(l => l.label + "：" + l.reason));
            Messages.Message(result.message + (detail.Length > 0 ? " " + detail : ""), MessageTypeDefOf.NeutralEvent, false);
        }
        else if (result.success) Messages.Message(result.message, MessageTypeDefOf.PositiveEvent, false);
        else
        {
            string detail = result.reasons.Count > 0
                ? string.Join("；", result.reasons.Take(3))
                : string.Join("；", result.lines.Where(l => !string.IsNullOrEmpty(l.reason)).Take(3).Select(l => l.label + "：" + l.reason));
            Messages.Message(result.message + (detail.Length > 0 ? " " + detail : ""), MessageTypeDefOf.RejectInput, false);
        }
        page.transferThingId = -1;
        page.transferCount = "";
    }

    void ExecuteTransferSingle(CraftDockRelation rel, CraftRecord source, CraftRecord target, CraftTransferRequest request, Thing thing, string? countText)
    {
        int count = ParseTransferCount(thing, countText);
        if (count <= 0) { Reject(T("TransferBadCount")); return; }
        var lines = new List<CraftTransferLine> { new() { thing = thing, count = count } };
        ApplyTransfer(rel, source, target, lines);
    }

    void ExecuteTransferAll(CraftDockRelation rel, CraftRecord source, CraftRecord target, List<Thing> objects)
    {
        if (!Valid(page.target)) { Reject(T("Gone")); return; }
        var lines = new List<CraftTransferLine>();
        foreach (Thing t in objects)
        {
            if (t == null || t.Destroyed) continue;
            lines.Add(new CraftTransferLine { thing = t, count = -1 });
        }
        if (lines.Count == 0) { Reject(T("TransferEmpty")); return; }
        Confirm(T("TransferAllConfirm") + "\n" + CraftTitle(source) + "  →  " + CraftTitle(target), () => ApplyTransfer(rel, source, target, lines));
    }

    void DrawTransfer()
    {
        if (!Valid(page.target)) { Line(T("Gone"), Warn); return; }
        List<CraftDockRelation> relations = TransferRelations();
        if (relations.Count == 0) { Line(T("TransferNoDock"), Warn); return; }
        CraftDockRelation? rel = relations.FirstOrDefault(r => string.Equals(r.relationId, page.transferRelationId, StringComparison.Ordinal));
        if (rel == null)
        {
            page.transferRelationId = "";
            Section(T("TransferPickDock"));
            foreach (CraftDockRelation r in relations)
            {
                if (!DockTransferPlanner.TryFindStationAndShip(r, out CraftRecord? st, out CraftRecord? sh, out _)) continue;
                CraftDockRelation captured = r;
                Row(CraftTitle(st!) + "  ↔  " + CraftTitle(sh!), $"{r.hostPortId}  ↔  {r.visitorPortId}", T("Select"), () =>
                {
                    page.transferRelationId = captured.relationId ?? "";
                    page.transferThingId = -1;
                    page.transferCount = "";
                    page.scroll = Vector2.zero;
                });
            }
            return;
        }
        if (!DockTransferPlanner.TryFindStationAndShip(rel, out CraftRecord? station, out CraftRecord? ship, out string pairError))
        {
            Line(pairError, Warn);
            return;
        }
        Row(CraftTitle(station!) + "  ↔  " + CraftTitle(ship!), $"{rel.hostPortId}  ↔  {rel.visitorPortId}", T("ChangeDock"), () =>
        {
            page.transferRelationId = "";
            page.transferThingId = -1;
            page.transferCount = "";
        });

        bool auto = DockTransferService.Instance?.IsAutoUnloadEnabled(ship!.craftId) ?? false;
        Row(T("AutoUnload"), auto ? T("AutoUnloadOn") : T("AutoUnloadOff"), auto ? T("AutoUnloadOff") : T("AutoUnloadOn"),
            () => DockTransferService.Require().SetAutoUnload(ship.craftId, !auto));
        Line(T("AutoUnloadHint"), Muted);
        if (DockTransferPlanner.TryResolveStationCell(station, rel.PortOf(station!.craftId), out IntVec3 receiveCell, out string cellError))
            Line(T("ReceiveCell") + $"：({receiveCell.x}, {receiveCell.z})  ·  " + T("ReceiveCellHint"), Muted);
        else
            Line(T("ReceiveCellBlocked") + "：" + cellError, Warn);

        Choices((T("ShipToStation"), () => { page.transferToStation = true; page.transferThingId = -1; page.transferCount = ""; }, page.transferToStation),
            (T("StationToShip"), () => { page.transferToStation = false; page.transferThingId = -1; page.transferCount = ""; }, !page.transferToStation));
        bool toStation = page.transferToStation;
        CraftRecord source = toStation ? ship : station;
        CraftRecord target = toStation ? station : ship;
        if (!DockTransferPlanner.TryBuildRequest(rel, source.craftId, target.craftId, out CraftTransferRequest? request, out string reqError))
        {
            Line(T("TransferBlocked") + "：" + reqError, Warn);
            return;
        }

        CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
        if (!toStation && containment != null)
        {
            CraftCrewHold? th = containment.FindHold(ship.craftId);
            int cap = th != null && th.explicitCapacity ? Math.Max(0, th.capacity) : CrewContainmentRules.CapacityOf(containment.ResolveCrewCapacity(ship));
            int used = th?.contents?.OfType<Pawn>().Count() ?? 0;
            float cargoCap = containment.ResolveCargoCapacity(ship);
            float cargoUsed = 0f;
            bool cargoKnown = th == null || CraftCrewContainmentService.TrySumCargoMassKg(th.contents, out cargoUsed, out _);
            Line(T("TargetRemaining") + $"：{T("Seats")} {Math.Max(0, cap - used)} / {cap}  ·  {T("CargoHold")} {(cargoKnown ? Math.Max(0f, cargoCap - cargoUsed) : cargoCap):0.#} / {cargoCap:0.#} kg", Muted);
        }

        List<Thing> objects;
        if (toStation) objects = DockTransferPlanner.ListShipObjects(ship.craftId);
        else
        {
            objects = DockTransferPlanner.ListStationObjects(station, out string listError);
            if (listError.Length > 0) Line(listError, Warn);
        }
        CraftDockRelation capturedRel = rel;
        CraftRecord capturedSource = source;
        CraftRecord capturedTarget = target;
        if (objects.Count == 0)
        {
            Line(toStation ? T("ShipEmpty") : T("StationEmpty"), Muted);
        }
        else
        {
            Section(toStation ? T("ShipContents") : T("StationContents"));
            foreach (Thing th in objects)
            {
                if (th == null) continue;
                bool selected = page.transferThingId == th.thingIDNumber;
                Thing capturedThing = th;
                Row(DockTransferPlanner.DescribeThing(th), selected ? T("Selected") : "", selected ? T("Unselect") : T("Select"), () =>
                {
                    page.transferThingId = selected ? -1 : capturedThing.thingIDNumber;
                    page.transferCount = capturedThing is Pawn ? "1" : capturedThing.stackCount.ToString();
                });
                if (!selected) continue;
                int parsedCount = ParseTransferCount(th, page.transferCount);
                bool countValid = parsedCount > 0;
                int effectiveCount = countValid ? parsedCount : (th is Pawn ? 1 : th.stackCount);
                CraftTransferPreview preview = CraftTransferService.PreviewTransfer(request!, new List<CraftTransferLine> { new() { thing = th, count = effectiveCount } });
                if (preview.lines.Count == 1 && !preview.lines[0].allowed)
                    Line(T("BlockedReason") + "：" + preview.lines[0].reason, Warn);
                if (!countValid) Line(T("TransferBadCount"), Warn);
                Add(34, r =>
                {
                    Widgets.DrawBoxSolid(r, Fill);
                    TextAt(new Rect(12, r.y, 90, 34), T("Count"), Color.white);
                    page.transferCount = Widgets.TextField(new Rect(102, r.y + 3, 120, 28), page.transferCount ?? "");
                });
                Row(T("TransferSelected"), DockTransferPlanner.DescribeThing(th), T("TransferAction"),
                    countValid ? () => ExecuteTransferSingle(capturedRel, capturedSource, capturedTarget, request!, capturedThing, page.transferCount) : null);
            }
        }
        if (toStation && objects.Count > 0)
        {
            Row(T("UnloadAll"), $"{objects.Count} 项", T("TransferAll"),
                () => ExecuteTransferAll(capturedRel, capturedSource, capturedTarget, objects));
        }
        else if (!toStation && objects.Count > 0)
        {
            Row(T("LoadAll"), $"{objects.Count} 项", T("TransferAll"),
                () => ExecuteTransferAll(capturedRel, capturedSource, capturedTarget, objects));
        }
        AutoUnloadRecord? last = DockTransferService.Instance?.LastAutoUnload(rel.relationId ?? "");
        if (last != null)
            Line(T("AutoUnloadLast") + "：" + last.message + (last.success ? "" : "（" + T("AutoUnloadOnce") + "）"), last.success ? Muted : Warn);
    }
}
