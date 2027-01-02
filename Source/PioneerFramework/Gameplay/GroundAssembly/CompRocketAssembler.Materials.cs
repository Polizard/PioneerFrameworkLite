using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.GroundAssembly;

/// <summary>Material quantities from an assembly order. The Def can be missing in an older save.</summary>
public readonly record struct AssemblyMaterialRow(string DefName, ThingDef? Def, int Required, int Delivered)
{
    public int Missing => Math.Max(0, Required - Delivered);
    public string Label => Def?.LabelCap.ToString() ?? DefName;
}

public partial class CompRocketAssembler
{
    private const int CurrentMaterialOrderSchema = 1;
    private int materialOrderSchema;
    private int buildOrderVersion;
    private bool buildPaused;
    private bool refundPending;
    private string? materialMigrationError;
    private List<MaterialRequirement>? materialRequirements;
    private ThingOwner<Thing>? receivedMaterials;
    private int materialReadinessTick = -1;
    private bool materialsReady;
    private string? readinessError;

    IThingHolder? IThingHolder.ParentHolder => parent?.ParentHolder;

    public ThingOwner GetDirectlyHeldThings()
        => receivedMaterials ??= new ThingOwner<Thing>(this, oneStackOnly: false);

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        if (receivedMaterials != null) ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, receivedMaterials);
    }

    internal int BuildOrderVersion => buildOrderVersion;
    public bool IsBuildPaused => buildPaused;
    internal bool IsRefundPending => refundPending;
    private bool HasHeldMaterials => receivedMaterials is { Count: > 0 };

    /// <summary>Calculates a quote for the current design without creating or changing an order.</summary>
    public bool TryQuoteAssemblyMaterials(out List<ThingDefCountClass> materials, out string reason,
        Func<string, ShipPartDef?>? catalogLookup = null)
        => RocketAssemblyMaterials.TryQuote(Design, out materials, out reason, parts: catalogLookup);

    internal bool UsesDefaultAssemblyCost(string name)
        => DefDatabase<ShipPartDef>.GetNamedSilentFail(name) is { assemblyCost: null };

    /// <summary>Enumerates the order's fixed material requirements and quantities currently delivered.</summary>
    public IEnumerable<AssemblyMaterialRow> MaterialRows()
    {
        if (materialRequirements == null) yield break;
        ThingOwner? stock = AssemblyMaterialStock;
        foreach (MaterialRequirement requirement in materialRequirements)
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(requirement.DefName);
            int delivered = def == null ? 0 : stock?.TotalStackCountOfDef(def) ?? 0;
            yield return new AssemblyMaterialRow(requirement.DefName, def, requirement.Count, delivered);
        }
    }

    /// <summary>Returns a localized error when the saved assembly order cannot proceed.</summary>
    public string? MaterialOrderError
    {
        get
        {
            RefreshMaterialReadiness();
            return readinessError;
        }
    }

    internal int MissingMaterial(ThingDef def)
    {
        if (materialRequirements == null) return 0;
        foreach (MaterialRequirement material in materialRequirements)
        {
            if (material.DefName == def.defName)
                return Math.Max(0, material.Count - (AssemblyMaterialStock?.TotalStackCountOfDef(def) ?? 0));
        }
        return 0;
    }

    /// <summary>Whether the active order holds all required materials.</summary>
    public bool HasAssemblyMaterials
    {
        get
        {
            RefreshMaterialReadiness();
            return materialsReady;
        }
    }

    // Physical stock is shared by all builders. Reuse a single check within a game tick.
    private void RefreshMaterialReadiness()
    {
        int tick = parent?.Spawned == true ? Find.TickManager.TicksGame : -1;
        if (tick >= 0 && tick == materialReadinessTick) return;
        materialReadinessTick = tick;
        readinessError = materialMigrationError;
        materialsReady = false;
        if (state != AssemblerState.Building || readinessError != null) return;
        if (materialRequirements is not { Count: > 0 })
        {
            readinessError = "PF_AssemblyOrderMissing".Translate();
            return;
        }

        ThingOwner? stock = AssemblyMaterialStock;
        bool complete = stock is { Count: > 0 };
        foreach (MaterialRequirement requirement in materialRequirements)
        {
            ThingDef? def = string.IsNullOrEmpty(requirement.DefName) ? null
                : DefDatabase<ThingDef>.GetNamedSilentFail(requirement.DefName);
            if (requirement.Count <= 0 || def is not { category: ThingCategory.Item, stackLimit: > 0, destroyOnDrop: false })
            {
                readinessError = $"{"PF_AssemblyOrderMissingMaterial".Translate()} {requirement.DefName}";
                return;
            }
            if (complete && stock!.TotalStackCountOfDef(def) < requirement.Count) complete = false;
        }
        materialsReady = complete;
    }

    private void InvalidateMaterialReadiness() => materialReadinessTick = -1;

    private bool RecheckAssemblyMaterials()
    {
        InvalidateMaterialReadiness();
        return HasAssemblyMaterials;
    }

    internal bool IsOpenBuildOrder(int version)
        => version == buildOrderVersion && state == AssemblerState.Building
            && !buildPaused && !refundPending && MaterialOrderError == null;

    public bool PauseBuild()
    {
        if (state != AssemblerState.Building || buildPaused || refundPending) return false;
        buildPaused = true;
        AdvanceOrder();
        InterruptNativeDeliveries();
        return true;
    }

    public bool ResumeBuild()
    {
        if (state != AssemblerState.Building || !buildPaused || refundPending) return false;
        buildPaused = false;
        return true;
    }

    private void AdvanceOrder()
    {
        buildOrderVersion = buildOrderVersion == int.MaxValue ? 1 : buildOrderVersion + 1;
        InvalidateMaterialReadiness();
        lastAssemblyWorkTick = -1;
        ClearAssemblyVisuals();
    }

    private void SetMaterialOrder(List<ThingDefCountClass> quote)
    {
        materialRequirements = quote.ConvertAll(line => new MaterialRequirement
        {
            DefName = line.thingDef.defName,
            Count = line.count,
        });
        materialOrderSchema = CurrentMaterialOrderSchema;
        materialMigrationError = null;
        buildPaused = false;
        refundPending = false;
        AdvanceOrder();
    }

    private void ResetMaterialOrder()
    {
        InvalidateMaterialReadiness();
        materialRequirements = null;
        nativeMaterialQuote = null;
        materialMigrationError = null;
        buildPaused = false;
        refundPending = false;
    }

    private void CancelMaterialOrder()
    {
        if (!refundPending) AdvanceOrder();
        refundPending = true;
        TryRefundMaterials();
    }

    private void TryRefundMaterials()
    {
        InvalidateMaterialReadiness();
        if (HasHeldMaterials)
        {
            Map? map = parent?.Map;
            if (map == null || !receivedMaterials!.TryDropAll(parent!.Position, map, ThingPlaceMode.Near)) return;
        }
        ResetCancelledAssembly();
    }

    private void ResetCancelledAssembly()
    {
        state = AssemblerState.Designing;
        workDone = 0;
        workRequired = 0;
        ResetMaterialOrder();
        ClearProductRequest();
    }

    private void ClearSettledMaterials()
    {
        if (!HasHeldMaterials) return;
        try
        {
            // The Complete state is committed before item callbacks. Leftovers can only be destroyed.
            receivedMaterials!.ClearAndDestroyContents();
        }
        catch (Exception exception)
        {
            Log.ErrorOnce($"[PFL] Rocket material cleanup failed on {parent}: {exception}",
                Gen.HashCombineInt(1960457721, parent?.thingIDNumber ?? 0));
        }
    }

    public override void PostDestroy(DestroyMode mode, Map previousMap)
    {
        ClearAssemblyVisuals();
        RemoveNativeSite(state == AssemblerState.Building ? DestroyMode.Cancel : DestroyMode.Vanish);
        if (HasHeldMaterials)
        {
            if (state is AssemblerState.Complete or AssemblerState.Launching)
            {
                ClearSettledMaterials();
            }
            else if (previousMap == null || !receivedMaterials!.TryDropAll(parent.Position, previousMap, ThingPlaceMode.Near))
            {
                // A destroyed pad has no holder to retain items that cannot be placed on the map.
                Log.Warning($"[PFL] Some materials from destroyed pad {parent} could not be placed.");
                receivedMaterials!.ClearAndDestroyContents();
            }
        }
        base.PostDestroy(mode, previousMap);
    }

    private void ExposeMaterialOrder()
    {
        Scribe_Values.Look(ref materialOrderSchema, "assemblerMaterialOrderSchema", 0);
        Scribe_Values.Look(ref buildOrderVersion, "assemblerBuildOrderVersion", 0);
        Scribe_Values.Look(ref buildPaused, "assemblerBuildPaused", false);
        Scribe_Values.Look(ref refundPending, "assemblerRefundPending", false);
        Scribe_Values.Look(ref materialMigrationError, "assemblerMaterialOrderError");
        Scribe_Collections.Look(ref materialRequirements, "assemblerMaterialRequirements", LookMode.Deep);
        Scribe_Deep.Look(ref receivedMaterials, "assemblerReceivedMaterials", this);
        if (Scribe.mode != LoadSaveMode.PostLoadInit || state != AssemblerState.Building) return;
        InvalidateMaterialReadiness();

        if (materialOrderSchema == 0)
        {
            if (TryQuoteAssemblyMaterials(out var quote, out string reason)) SetMaterialOrder(quote);
            else
            {
                materialOrderSchema = CurrentMaterialOrderSchema;
                materialMigrationError = reason;
            }
        }
        else if (materialOrderSchema != CurrentMaterialOrderSchema)
        {
            materialMigrationError = "PF_AssemblyUnsupportedOrder".Translate();
        }
        else if (materialMigrationError == null)
        {
            foreach (DesignPartSpec entry in Design.parts)
            {
                if (entry == null) continue;
                if (!string.IsNullOrEmpty(entry.defName) && DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.defName) != null)
                    continue;
                materialMigrationError = $"{"PF_AssemblyUnknownPart".Translate()} {entry.defName}";
                break;
            }
        }
    }

    private sealed class MaterialRequirement : IExposable
    {
        public string DefName = string.Empty;
        public int Count;

        public void ExposeData()
        {
            Scribe_Values.Look(ref DefName, "defName", string.Empty);
            Scribe_Values.Look(ref Count, "count", 0);
        }
    }
}
