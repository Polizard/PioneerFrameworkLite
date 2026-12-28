using System;
using System.Linq;
using System.Collections.Generic;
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
    void FuelChoice()
    {
        Choices((T("AutoAfterBuild"),()=>page.manualFuel=false,!page.manualFuel),
            (T("ManualAfterBuild"),()=>page.manualFuel=true,page.manualFuel));
    }

    void DrawPayload(CompLaunchPad pad,GroundOrderRecord order)
    {
        var manifest=pad.Manifest;
        if (manifest == null) { Line(T("NeedCargo"),Warn); return; }
        if (manifest.Count>0)
        {
            var cell=pad.parent.InteractionCell.IsValid && pad.parent.InteractionCell.InBounds(map) ? pad.parent.InteractionCell : pad.parent.Position;
            Row(string.Join(" · ",manifest.Items.Select(t=>t.LabelCap.ToString())),T("Loaded")+"  ·  "+T("UnloadAt"),
                T("Unload"),()=>
            {
                if (!order.CanTransfer || pad.CurrentOrder!=order) return;
                if (!manifest.TryUnloadToCell(cell,map,out var why)) Reject(why);
            },Accent);
            return;
        }
        bool optional = order.missionKind == FirstFlightPreset.MissionShuttle;
        if (optional) Line(T("OptionalCargo"));
        const float radius=PayloadSearchRules.DefaultPadSearchRadius;
        var center=CompPayloadManifest.PadSearchCenter(pad.parent);
        var def=DefDatabase<ThingDef>.GetNamedSilentFail(AerospaceConstants.SciencePayloadDefName);
        if (def==null) { Line(T("NeedCargo"),Warn); return; }
        var all=map.listerThings.ThingsOfDef(def).Where(t=>t.Spawned && t.stackCount>0)
            .OrderBy(t=>(t.Position-center).LengthHorizontalSquared).ThenBy(t=>t.thingIDNumber).ToList();
        var item=all.FirstOrDefault(t=>!t.IsForbidden(Faction.OfPlayer)) ?? all.FirstOrDefault();
        if (item==null)
        {
            if (optional) return;
            var table=map.listerBuildings.allBuildingsColonist.FirstOrDefault(t=>t.def.defName=="TableMachining");
            Row(def.LabelCap,T("CraftAt"),table!=null ? T("Locate") : "",table!=null ? ()=>Jump(table) : null,Warn);
            return;
        }
        bool allowed=!item.IsForbidden(Faction.OfPlayer);
        float d=(item.Position-center).LengthHorizontal;
        bool can=allowed && d<=radius+0.001f;
        string status=!allowed ? T("Forbidden") : !can ? T("MoveCloser") : T("AvailableItem");
        Row(item.LabelCap,$"{status}   ·   {Math.Ceiling(d):0} / {radius:0} {T("Cells")}",can ? T("Load") : T("Locate"),()=>
        {
            if (!can) { Jump(item); return; }
            if (order.CanTransfer && pad.CurrentOrder==order && item.Spawned && item.Map==map && !item.IsForbidden(Faction.OfPlayer)
                && (item.Position-center).LengthHorizontal<=radius+0.001f && !manifest.TryLoad(item,out string reason)) Reject(reason);
        },can ? null : Warn);
        if (can) Choices((T("FindItem"),()=>Jump(item),false));
    }

    void DrawFuel(AerospaceGroundService service,CompLaunchPad pad,GroundOrderRecord order)
    {
        var kg=FuelingBridge.FuelKgOf(order);
        var capacity=FuelingBridge.CapacityKgOf(order);
        var stores=pad.IsSimple ? new List<CompPropellantStore>() : FuelingBridge.StoresForPad(map,pad.parent.Position);
        float stock=FuelingBridge.TotalStoreKg(stores);
        float free=stores.Sum(t=>t.FreeKg);
        if (pad.IsSimple)
        {
            FuelingBridge.CountNearbyChemfuel(map,pad.parent.Position,FuelingBridge.SimpleFuelRadius,out var units,out _);
            stock=(float)NfFuelingCore.UnitsToKg(units);
            free=kg;
        }
        Row($"{T("Fuel")}    {Fuel(kg)} / {Fuel(capacity)}",T(order.autoFuel ? "PumpOn" : "PumpOff"),
            T(order.autoFuel ? "StopPump" : "StartPump"),()=>
        {
            if (order.CanTransfer && pad.CurrentOrder==order) order.autoFuel=!order.autoFuel;
        });
        if (capacity>0) Progress(kg/capacity);
        float need=capacity-kg-stock;
        string source=pad.IsSimple ? $"{T("Pickup")} · {FuelingBridge.SimpleFuelRadius:0} {T("Cells")}" : T("Storage");
        Line($"{source}   {Units(stock)}"+(need>0.01f ? $"    ·    {T("Short")}  {Units(need)}" : ""));
        if (!pad.IsSimple && stores.Count==0) Line(T("NoTank"),Warn);
        foreach(var store in stores)
            Row(Name(store.parent),store.CompInspectStringExtra(),T("Supply"),()=>Show(store.parent));
        if (capacity<=0) return;
        void Pump()
        {
            if (pad.CurrentOrder==order && order.CanTransfer && service.PumpNow(order.orderId,capacity-kg)<=0) Reject(T("NoMove"));
        }
        void ChooseAmount(bool drain)
        {
            float max=drain ? Math.Min(free,kg) : Math.Min(stock,capacity-kg);
            void Move(float amount)
            {
                if (!Valid(pad.parent) || pad.CurrentOrder!=order || !order.CanTransfer || FuelingBridge.FuelKgOf(order)!=kg)
                { Reject(T("Changed")); return; }
                float moved=drain ? service.DrainNow(order.orderId,amount) : service.PumpNow(order.orderId,amount);
                if (moved<=0) Reject(T("NoMove"));
                else if (!drain) order.autoFuel=false;
            }
            var options=new List<FloatMenuOption>();
            foreach (var n in new[]{100f,1000f,5000f,20000f}.Where(n=>n<max))
                options.Add(new FloatMenuOption(Fuel(n)+"  ·  "+Units(n),()=>Move(n)));
            options.Add(new FloatMenuOption(T(drain ? "All" : "MaxFill")+"  "+Fuel(max),()=>Move(max)));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        bool canFill=kg<capacity && stock>0;
        Choices((T("Fill"),canFill ? Pump : null,false),
            (T("SetAmount"),canFill && !order.autoFuel ? ()=>ChooseAmount(false) : null,false),
            (T("Drain"),kg>0 && free>0 ? ()=>ChooseAmount(true) : null,false));
    }
}
