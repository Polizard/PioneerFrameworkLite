using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-1（D12）：一条船的船格区。<b>唯一事实源</b>——格子、名字、颜色随 <see cref="AreaManager"/> 存档；
    /// <see cref="GameComponent_ShipRegistry"/> 只存身份记录（CraftId / FactionId / MapId / AreaId）。
    ///
    /// 为什么用 <see cref="Area"/> 而不是自建格子表：RimWorld 的 AreaManager 已经负责随图深存档、
    /// 区域列表/重命名/着色；见 `AreaManager.ExposeData` 的 `Scribe_Collections.Look(ref areas, "areas", LookMode.Deep)`。
    /// 自定义 Area 必须有 parameterless ctor 才能被 deep load（`Area_Allowed` 同构）。
    /// </summary>
    public sealed class Area_Ship : Area
    {
        public int CraftId = -1;

        private string name = "";
        private Color colorInt = Color.white;

        public override string Label => RenamableLabel;

        public override Color Color => colorInt;

        public override int ListPriority => 450;

        public override bool Mutable => true;

        public override string RenamableLabel
        {
            get => name.Length > 0 ? name : BaseLabel;
            set => name = value;
        }

        public override string BaseLabel => "PFL_ShipArea".Translate();

        /// <summary>deep load 用；<see cref="Area.areaManager"/> 由 <see cref="AreaManager"/> 的 PostLoadInit 补。</summary>
        public Area_Ship()
        {
        }

        public Area_Ship(AreaManager areaManager, int craftId, string? name, Color color) : base(areaManager)
        {
            CraftId = craftId;
            this.name = name ?? "";
            colorInt = color;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref CraftId, "craftId", -1);
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Values.Look(ref colorInt, "color");
        }

        public override string GetUniqueLoadID() => "PFL_Area_Ship_" + ID;

        public void SetColor(Color color)
        {
            colorInt = color;
            InvalidateColorTexture();
        }

        public void SetLabel(string label) => name = label ?? "";

        /// <summary>
        /// 任何 `area[cell] = true/false` 都走这里：D15 地板 + D13/D14 抢占规则。
        /// registry 内部写格走 <see cref="ApplyCellFromRegistry"/>，避免递归。
        /// </summary>
        protected override void Set(IntVec3 c, bool val)
        {
            GameComponent_ShipRegistry registry = GameComponent_ShipRegistry.Require();
            if (!val)
            {
                base.Set(c, val);
                registry.UpdateCachedCell(this, c, false);
                return;
            }

            ShipCellResult result = registry.TryAssignCell(this, c, true, Map.terrainGrid.TerrainAt(c), out string reason);
            if (result != ShipCellResult.Assigned && result != ShipCellResult.NoChange)
                throw new InvalidOperationException($"Area_Ship {CraftId} rejected cell {c}: {reason}");
        }

        /// <summary>只给 <see cref="GameComponent_ShipRegistry"/> 用；调用方必须先过地板/抢占判据。</summary>
        internal void ApplyCellFromRegistry(IntVec3 c, bool val) => base.Set(c, val);
    }
}
