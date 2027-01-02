using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using NFexp.Payload;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

public sealed partial class Window_NFexpLaunch
{
    static bool PadBuildable(CompLaunchPad? pad)
        => pad?.parent != null && pad.AvailableForOrder && !pad.AwaitingFlight && pad.Assembler is { CanEditDesign: true };

    static string ProductStatus(GroundCraftProductRecord? p)
    {
        if (p == null) return T("NoCoreProduct");
        if (p.state == GroundCraftProductState.AwaitingPlacement) return T("AwaitingPlacement");
        if (p.state == GroundCraftProductState.Parked)
            return p.IsReserved ? F("ReservedBy", p.reservedBy) : T("Parked");
        if (p.state == GroundCraftProductState.Consumed) return T("ProductReady");
        return T("Failed");
    }

    void LocateProduct(GroundCraftProductRecord? product)
    {
        if (product == null) { Reject(T("Gone")); return; }
        Thing? thing = product.mapId == map.uniqueID && product.transportThingId >= 0
            ? MapCompCache.FindThingById(map, product.transportThingId)
            : null;
        if (thing == null || !thing.Spawned) { Reject(T("Gone")); return; }
        Jump(thing);
    }

    void DrawProductList(AerospaceGroundService service, bool selectable)
    {
        var products = service.GetAvailableProducts()
            .Where(p => StationPreset.IsCoreProduct(CraftRegistry.Instance?.Get(p.craftId)))
            .OrderBy(p => p.productId).ToList();
        if (products.Count == 0)
        {
            Line(T("NoProducts"), Warn);
            return;
        }
        foreach (GroundCraftProductRecord product in products)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(product.craftId);
            bool parked = product.state == GroundCraftProductState.Parked;
            bool canPick = selectable && parked && !product.IsReserved;
            bool selected = page.productCraftId == product.craftId;
            string value = ProductStatus(product) + (craft != null ? $" · {craft.name}" : "");
            Action? pick = canPick ? () => { page.productCraftId = selected ? -1 : product.craftId; } : null;
            string button = selectable ? (selected ? T("SelectedProduct") : T("SelectProduct")) : "";
            bool hasThing = product.mapId == map.uniqueID && product.transportThingId >= 0
                && MapCompCache.FindThingById(map, product.transportThingId) is { Spawned: true };
            Row(product.name + " #" + product.craftId, value, button, pick, selected ? Accent : null,
                hasThing ? T("Locate") : "", hasThing ? () => LocateProduct(product) : null);
        }
    }

    void DrawCoreBuildCenter(CompAssemblyCenter center, CompRocketAssembler a)
    {
        var service = AerospaceGroundService.Instance;
        if (service == null) return;
        Section(T("FixedCore"));
        RocketDesignSpec core = StationPreset.BuildCore();
        bool moduleOk = StationPreset.ModuleDefValid(out string moduleWhy);
        var preview = new CompRocketAssembler();
        FirstFlightPreset.ApplyInto(preview.Design, core);
        bool quoted = preview.TryQuoteAssemblyMaterials(out var materials, out string quoteWhy);
        RocketSchematic schematic = RocketSchematicBuilder.Build(core);
        string cost = quoted ? string.Join("    ", materials.Select(x => $"{x.thingDef.LabelCap} × {x.count}")) : "";
        Row(T("FixedCore"), cost, "", null);
        Line(T("CoreModuleNote"));
        Line($"干重 {schematic.dryMassKg / 1000.0:0.##} t · 推进剂容量 {schematic.capacityKg / 1000.0:0.##} t · 工位：普通轨道工位");
        if (!moduleOk) Line(moduleWhy, Warn);
        if (!quoted) Line(Prefs.DevMode ? quoteWhy : T("QuoteFailed"), Warn);
        string? issue = FlightDesignCheck.Issue(core, false, requirePayloadBay: false);
        if (issue != null) Line(T(issue), Warn);
        bool unlocked = ResearchReady(core);

        // 正在制造/等待待装位的独立成品单：允许查看工位、取消未完工施工。
        foreach (GroundOrderRecord order in service.StationOrdersForCenter(map.uniqueID, center.parent.thingIDNumber, GroundOrderIntent.BuildCraft)
            .Where(o => o.phase is GroundOrderPhase.Ordered or GroundOrderPhase.Building).OrderByDescending(o => o.orderId).Take(3))
        {
            CompLaunchPad? orderPad = service.PadOf(order);
            CompRocketAssembler? orderAsm = orderPad?.Assembler;
            string status = orderAsm == null ? order.lastReason : orderAsm.StateText;
            Row($"{T("ProductBuildActive")} · {order.designName}", status + " · " + order.lastReason,
                orderPad != null ? T("Open") : "", orderPad != null ? () => Show(orderPad.parent) : null);
            if (orderAsm != null && orderAsm.IsProductBuild && orderAsm.State == AssemblerState.Building)
            {
                Row($"{T("Building")}   {orderAsm.Progress01:P0}", "", T("Cancel"), () =>
                {
                    if (!service.CancelOrder(order.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                }, Warn);
            }
            else if (orderAsm != null && orderAsm.IsAwaitingProductPlacement)
            {
                Line(T("AwaitingProductHint"), Warn);
            }
        }

        Section(T("PickPad"));
        var pads = center.CandidatePads(out _);
        var chosen = pads.FirstOrDefault(p => p.parent == page.selected && PadBuildable(p));
        if (pads.Count == 0) Line($"{T("NoPads")} · {center.Props.padSearchRadius:0} {T("Cells")}", Warn);
        foreach (CompLaunchPad pad in pads)
        {
            bool selected = pad == chosen;
            bool free = PadBuildable(pad);
            string text = Range(center.parent, pad.parent) + " · " + Summary(pad);
            Row(Name(pad.parent), text, !free ? T("Project") : selected ? T("Locate") : T("Select"), () =>
            {
                if (!free) Show(pad.parent);
                else if (selected) Jump(pad.parent);
                else { page.selected = pad.parent; CameraJumper.TryJump(pad.parent); }
            }, selected ? Accent : null);
        }

        bool ready = unlocked && moduleOk && quoted && issue == null && chosen != null && PadBuildable(chosen);
        Main(T("BuildCore"), ready ? () =>
        {
            if (!Valid(chosen!.parent) || !center.CandidatePads(out _).Contains(chosen) || !PadBuildable(chosen))
            {
                Reject(T("Changed"));
                return;
            }
            var order = service.PlaceProductBuildOrder(map, chosen, center.parent.thingIDNumber,
                StationPreset.CoreModuleDefName, null, StationPreset.BuildCore(), StationPreset.CoreDesignId, out string why);
            if (order == null) RejectReason("BuildBlocked", why);
            else { page.selected = null; Show(chosen.parent); }
        } : null, ready ? Name(chosen!.parent)
            : T(issue ?? (!moduleOk ? "PartMissing" : !quoted ? "QuoteFailed" : !unlocked ? "ResearchLocked" : pads.Count == 0 ? "NoPads" : "PickPad")));

        Section(T("Products"));
        DrawProductList(service, selectable: false);
    }

    void DrawTransportCenter(CompAssemblyCenter center, CompRocketAssembler a)
    {
        var service = AerospaceGroundService.Instance;
        if (service == null) return;
        RocketDesignSpec design = a.Design;
        bool empty = design.parts.Count == 0;
        var model = empty ? T("Custom") : FlightPreset.FindCarrier(design)?.Label ?? T("Custom");

        void ApplyPreset(FlightPreset next)
        {
            if (!Valid(center.parent) || !a.CanEditDesign || !next.Available()) return;
            FirstFlightPreset.ApplyInto(a.Design, next.Build());
        }
        void SelectPreset()
        {
            var options = FlightPreset.Entries.Prepend(FlightPreset.HeavyShuttle).Where(p => p.Available())
                .Select(p => new FloatMenuOption(p.Label, () => ApplyPreset(p))).ToList();
            Find.WindowStack.Add(new FloatMenu(options));
        }
        void Edit() => Find.WindowStack.Add(new Window_RocketAssemblerC(a, T("PickPad"), () => page.scroll = Vector2.zero));
        Row(T("CarrierDesign") + " · " + model, T("TransportGoal"), T("Presets"), SelectPreset);
        var preview = new CompRocketAssembler();
        FirstFlightPreset.ApplyInto(preview.Design, design);
        bool quoted = preview.TryQuoteAssemblyMaterials(out var materials, out string quoteWhy);
        string cost = quoted ? string.Join("    ", materials.Select(x => $"{x.thingDef.LabelCap} × {x.count}")) : "";
        Row(empty ? T("Materials") : T("Draft"), cost, T("Editor"), Edit);
        string? issue = empty ? "PartMissing" : FlightDesignCheck.Issue(design, false, requirePayloadBay: false);
        if (issue != null) Line(T(issue), Warn);
        else if (!quoted) Line(Prefs.DevMode ? quoteWhy : T("QuoteFailed"), Warn);
        if (!empty)
        {
            RocketSchematic schematic = RocketSchematicBuilder.Build(design);
            Line($"干重 {schematic.dryMassKg / 1000.0:0.##} t · 推进剂容量 {schematic.capacityKg / 1000.0:0.##} t · {schematic.stageCount} 级");
        }
        bool unlocked = !empty && ResearchReady(design);
        if (StationPreset.MatchesCarrier(design)) Line(T("HeavyShuttleHint"));

        Section(T("Products"));
        DrawProductList(service, selectable: true);
        GroundCraftProductRecord? chosenProduct = page.productCraftId >= 0
            ? service.GetAvailableProducts().FirstOrDefault(p => p.craftId == page.productCraftId) : null;
        bool productOk = chosenProduct != null && chosenProduct.state == GroundCraftProductState.Parked && !chosenProduct.IsReserved
            && StationPreset.IsCoreProduct(CraftRegistry.Instance?.Get(chosenProduct.craftId));
        if (chosenProduct != null && !productOk) { page.productCraftId = -1; chosenProduct = null; }
        if (chosenProduct != null) Line(F("CoreSelectedForTransport", chosenProduct.name + " #" + chosenProduct.craftId), Accent);
        else if (service.GetAvailableProducts().All(p => !StationPreset.IsCoreProduct(CraftRegistry.Instance?.Get(p.craftId))))
            Line(T("NoCoreProduct"), Warn);

        string carrierIssue = "";
        if (productOk && issue == null && CraftRegistry.Instance?.Get(page.productCraftId) is { } core
            && !StationCarrier.CheckDesign(center.parent.Map, design, core, out carrierIssue))
            Line(carrierIssue, Warn);

        Section(T("PickPad"));
        var pads = center.CandidatePads(out _);
        var chosenPad = pads.FirstOrDefault(p => p.parent == page.selected && PadBuildable(p));
        if (pads.Count == 0) Line($"{T("NoPads")} · {center.Props.padSearchRadius:0} {T("Cells")}", Warn);
        foreach (CompLaunchPad pad in pads)
        {
            bool selected = pad == chosenPad;
            bool free = PadBuildable(pad);
            string text = Range(center.parent, pad.parent) + " · " + Summary(pad);
            Row(Name(pad.parent), text, !free ? T("Project") : selected ? T("Locate") : T("Select"), () =>
            {
                if (!free) Show(pad.parent);
                else if (selected) Jump(pad.parent);
                else { page.selected = pad.parent; CameraJumper.TryJump(pad.parent); }
            }, selected ? Accent : null);
        }

        foreach (GroundOrderRecord order in service.StationOrdersForCenter(map.uniqueID, center.parent.thingIDNumber, GroundOrderIntent.TransportCraft)
            .Where(o => !o.IsTerminal).OrderByDescending(o => o.orderId).Take(3))
        {
            GroundCraftProductRecord? bound = service.BoundProductOf(order);
            string text = (bound != null ? bound.name + " #" + bound.craftId : T("NoCoreProduct")) + " · " + Stage(order);
            CompLaunchPad? orderPad = service.PadOf(order);
            Row($"{T("TransportCraft")} · {order.designName}", text,
                orderPad != null ? T("Open") : "", orderPad != null ? () => Show(orderPad.parent) : null);
            if (order.phase is GroundOrderPhase.Ordered or GroundOrderPhase.Building)
            {
                Row("", "", T("Cancel"), () =>
                {
                    if (!service.CancelOrder(order.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                }, Warn);
            }
        }
        Section(T("DeployStation"));
        Choices((T("AutoDeployOff"),()=>page.autoDeploy=false,!page.autoDeploy),
            (T("AutoDeployOn"),()=>page.autoDeploy=true,page.autoDeploy));
        Choices(("40×40",()=>page.deploySize=40,page.deploySize==40),
            ("60×60",()=>page.deploySize=60,page.deploySize==60),
            ("80×80",()=>page.deploySize=80,page.deploySize==80));

        bool ready = unlocked && productOk && issue == null && carrierIssue.Length == 0 && quoted && chosenPad != null && PadBuildable(chosenPad);
        Main(T("BindCarrier"), ready ? () =>
        {
            if (!Valid(chosenPad!.parent) || !center.CandidatePads(out _).Contains(chosenPad) || !PadBuildable(chosenPad)
                || page.productCraftId < 0 || !productOk)
            {
                Reject(T("Changed"));
                return;
            }
            var preset = FlightPreset.FindCarrier(a.Design);
            var order = service.PlaceTransportOrder(map, chosenPad, center.parent.thingIDNumber, a.Design,
                preset?.Id ?? "NF_Custom_" + center.parent.thingIDNumber + "_" + AerospaceGroundService.CurrentTick,
                preset?.Label ?? T("Custom"), page.productCraftId, out string why,
                page.autoDeploy, page.deploySize, page.deploySize, "");
            if (order == null) RejectReason("BuildBlocked", why);
            else { page.productCraftId = -1; page.selected = null; Show(chosenPad.parent); }
        } : null, ready ? Name(chosenPad!.parent) : carrierIssue.Length > 0 ? T("ReviewCarrier")
            : T(issue ?? (!productOk ? "NoCoreProduct" : !quoted ? "QuoteFailed" : !unlocked ? "ResearchLocked" : pads.Count == 0 ? "NoPads" : "PickPad")));
    }

    /// <summary>工位页的 BuildCraft 分支：显示同一工位施工进度与取消；成品待摆位时提示腾空。</summary>
    void DrawBuildOrderPad(AerospaceGroundService service, CompLaunchPad pad, CompRocketAssembler a, GroundOrderRecord order)
    {
        Row(Title(order), Stage(order), T("Locate"), () => Jump(a.ConstructionSite ?? pad.parent), Accent);
        if (order.phase is GroundOrderPhase.Ordered or GroundOrderPhase.Building)
        {
            if (a.IsProductBuild && a.State == AssemblerState.Complete)
            {
                Progress(a.Progress01);
                Line(order.lastReason, Warn);
                if (a.IsAwaitingProductPlacement) Line(T("AwaitingProductHint"), Warn);
                return;
            }
            if (a.IsProductBuild)
            {
                Progress(a.Progress01);
                Section($"{T("Building")}   {a.Progress01:P0}");
                foreach (var row in a.MaterialRows())
                    Line($"{row.Label}     {row.Delivered} / {row.Required}", row.Missing > 0 ? Warn : Accent);
                if (!a.UsesNativeConstruction)
                    Row(T(a.IsBuildPaused ? "Paused" : "Building"), "", T(a.IsBuildPaused ? "Resume" : "Pause"),
                        () => { if (a.IsBuildPaused) a.ResumeBuild(); else a.PauseBuild(); });
                Row(T("CancelBuild"), "", T("Cancel"), () => Confirm(T("RefundBuild"), () =>
                {
                    if (pad.CurrentOrder != order || order.phase is not (GroundOrderPhase.Building or GroundOrderPhase.Ordered)) return;
                    if (!service.CancelOrder(order.orderId, out string why)) RejectReason("Changed", why);
                }, true), Warn);
                return;
            }
        }
        Line(order.lastReason, Warn);
    }

    /// <summary>工位页的 TransportCraft 分支：显示已绑定核心舱；挂载/发射由 T2 接通。</summary>
    void DrawBoundCore(CompLaunchPad pad, GroundOrderRecord order)
    {
        GroundCraftProductRecord? product = AerospaceGroundService.Instance?.BoundProductOf(order);
        if (product == null)
        {
            Line(T("NoCoreProduct"), Warn);
            return;
        }
        Section(T("SelectedProduct"));
        Row(product.name + " #" + product.craftId, ProductStatus(product), T("Locate"), () => LocateProduct(product), Accent);
        CraftMountService? mounts = CraftMountService.Instance;
        CraftMountRecord? mount = mounts?.FindActiveForHost(order.craftId);
        if (mount == null)
        {
            if (StationCarrier.CanReleaseShuttle(order, pad.Assembler?.Design, product))
            {
                Row(T("ReleaseCore"), T("Shuttle"), T("ReleaseCore"), () =>
                    Confirm(T("ReleaseCoreConfirm"), () =>
                    {
                        if (!StationCarrier.TryReleaseShuttle(pad, order, out string why)) RejectReason("Changed", why);
                        else page.scroll = Vector2.zero;
                    }));
            }
            if (order.phase == GroundOrderPhase.Built)
            {
                Row(T("MountCore"), T("TransportNotMounted"), T("MountCore"), () =>
                {
                    if (!LaunchCoordinator.TryMountTransport(order.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                });
            }
            Line(T("TransportNotMounted"), Warn);
            return;
        }
        if (mount.state == CraftMountState.Mounted)
        {
            Line(T("Mounted") + $" #{mount.mountId}", Accent);
            if (order.phase != GroundOrderPhase.Countdown && order.phase != GroundOrderPhase.Launched)
            {
                Row(T("MountCore"), T("Mounted"), T("UnmountCore"), () =>
                {
                    if (!LaunchCoordinator.TryUnmountTransport(order.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                });
            }
            return;
        }
        if (mount.state == CraftMountState.InFlight)
        {
            Line(T("TransportInFlight") + $" #{mount.mountId}", Accent);
            if (order.phase == GroundOrderPhase.Launched && AerospaceGroundService.Instance?.GetLaunch(order.launchId)?.orbitConfirmed == true)
            {
                Row(T("SeparateCore"), T("TransportOrbit"), T("SeparateCore"), () =>
                {
                    if (!LaunchCoordinator.TrySeparateTransportCore(order.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                });
            }
            return;
        }
        Line(T("TransportNotMounted"), Warn);
    }
}
