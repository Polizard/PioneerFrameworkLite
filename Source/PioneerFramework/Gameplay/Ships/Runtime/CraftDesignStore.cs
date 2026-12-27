using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 装配设计草稿库（GameComponent，随存档持久化）。设计可独立保存；是否可执行由船坞/总装订单另行判定。
    /// </summary>
    public sealed class CraftDesignStore : GameComponent
    {
        private List<CraftDesign> designs = new();
        private int nextDesignNumber = 1;

        public CraftDesignStore(Game game) { }

        public IReadOnlyList<CraftDesign> AllDesigns => designs;

        public static CraftDesignStore? Instance => Current.Game?.GetComponent<CraftDesignStore>();

        public static CraftDesignStore Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftDesignStore requires Current.Game.");
            CraftDesignStore? store = game.GetComponent<CraftDesignStore>();
            if (store == null)
            {
                store = new CraftDesignStore(game);
                game.components.Add(store);
            }
            return store;
        }

        public CraftDesign CreateDraft(CraftKind kind, string name, int mapWidth = 0, int mapHeight = 0, bool hasMap = false)
        {
            string id = "ship-design-" + nextDesignNumber++;
            var design = new CraftDesign
            {
                designId = id,
                name = string.IsNullOrEmpty(name) ? "未命名设计" : name,
                kind = kind,
                hull = new CraftHullSpec
                {
                    instanceId = ShipGeometry.HullPartId,
                    defName = "",
                    bounds = new System.Numerics.Vector3(10f, 4f, 10f),
                    mapWidth = mapWidth,
                    mapHeight = mapHeight,
                    hasMap = hasMap || mapWidth > 0 || mapHeight > 0
                }
            };
            if (design.hull.mapWidth <= 0 && design.hull.hasMap) design.hull.mapWidth = 10;
            if (design.hull.mapHeight <= 0 && design.hull.hasMap) design.hull.mapHeight = 10;
            designs.Add(design);
            return design;
        }

        public CraftDesign SaveDraft(CraftDesign design)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            CraftDesign copy = design.Clone();
            if (string.IsNullOrEmpty(copy.designId))
            {
                copy.designId = "ship-design-" + nextDesignNumber++;
                copy.revision = 1;
                designs.Add(copy);
                return copy;
            }
            for (int i = 0; i < designs.Count; i++)
            {
                if (designs[i].designId != copy.designId) continue;
                copy.revision = Math.Max(designs[i].revision, copy.revision) + 1;
                copy.isCommitted = designs[i].isCommitted;
                designs[i] = copy;
                return copy;
            }
            copy.revision = Math.Max(1, copy.revision);
            designs.Add(copy);
            return copy;
        }

        public CraftDesign? GetCopy(string designId)
        {
            if (string.IsNullOrEmpty(designId)) return null;
            for (int i = 0; i < designs.Count; i++)
                if (designs[i].designId == designId) return designs[i].Clone();
            return null;
        }

        /// <summary>返回库内对象（只读用途；修改请走 SaveDraft）。</summary>
        public CraftDesign? Peek(string designId)
        {
            if (string.IsNullOrEmpty(designId)) return null;
            for (int i = 0; i < designs.Count; i++)
                if (designs[i].designId == designId) return designs[i];
            return null;
        }

        public bool MarkCommitted(string designId, int revision)
        {
            CraftDesign? design = Peek(designId);
            if (design == null) return false;
            design.isCommitted = true;
            design.revision = Math.Max(design.revision, revision);
            return true;
        }

        public bool Remove(string designId)
        {
            if (string.IsNullOrEmpty(designId)) return false;
            for (int i = 0; i < designs.Count; i++)
                if (designs[i].designId == designId) { designs.RemoveAt(i); return true; }
            return false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref designs, "shipDesigns", LookMode.Deep);
            Scribe_Values.Look(ref nextDesignNumber, "nextShipDesignNumber", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                designs ??= new List<CraftDesign>();
                designs.RemoveAll(d => d == null);
                for (int i = 0; i < designs.Count; i++)
                    if (string.IsNullOrEmpty(designs[i].designId)) designs[i].designId = "ship-design-" + (nextDesignNumber++);
                nextDesignNumber = Math.Max(1, nextDesignNumber);
            }
        }

        public override void StartedNewGame()
        {
            designs.Clear();
            nextDesignNumber = 1;
        }
    }
}
