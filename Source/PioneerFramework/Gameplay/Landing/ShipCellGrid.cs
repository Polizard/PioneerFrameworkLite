using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-1（D12）：每图派生 <c>cellShip</c> 的纯存储。0 = 无船；1..N = 该图船槽位（按 CraftId 升序）。
    /// **不存档**：由 <see cref="GameComponent_ShipRegistry"/> 从 <see cref="Area_Ship"/> 脏重建。
    /// 索引口径与 <see cref="BoolGrid"/> 一致：<see cref="CellIndicesUtility.CellToIndex(IntVec3, int)"/>。
    /// </summary>
    public sealed class ShipGrid
    {
        private readonly ushort[] cells;

        public ShipGrid(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Ship grid width must be positive.");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Ship grid height must be positive.");
            Width = width;
            Height = height;
            cells = new ushort[checked(width * height)];
        }

        public int Width { get; }

        public int Height { get; }

        public int Count => cells.Length;

        public ushort Get(IntVec3 c) => cells[Index(c)];

        public void Set(IntVec3 c, ushort value) => cells[Index(c)] = value;

        /// <summary>越界**抛**，不返回 0（D13：不能把界外格静默当成空格）。</summary>
        public int Index(IntVec3 c)
        {
            if (c.x < 0 || c.x >= Width || c.z < 0 || c.z >= Height)
                throw new ArgumentOutOfRangeException(nameof(c), c, $"Cell is outside the {Width}x{Height} ship grid.");
            return CellIndicesUtility.CellToIndex(c, Width);
        }
    }

    /// <summary>
    /// D15/D23 的地板判据：实心人工地板 + 可通行。
    /// 注意：原版**普通地板**（Concrete/PavedTile/SterileTile/Flagstone…）的 `isFoundation` 是 **false**，
    /// `isFoundation=true` 的是桥/逆重基架（Bridge/HeavyBridge/Substructure）。所以判据是：
    /// `(isFoundation || tags 含 Floor) && Walkable && Heavy && !natural && !IsWater && defName != "Space"`。
    /// D25 的 TerrainDef 细则仍未定；本判据只放行明确满足者，不命中即拒绝。
    /// </summary>
    public static class ShipFloorRule
    {
        public static bool IsShipFloor(TerrainDef? terrain)
        {
            // P3b-3a：船格只认专用船用地板（Odyssey Substructure 式）。不再逐格判 natural/水/承重。
            return terrain != null && terrain.defName == "PFL_ShipFloor";
        }
    }

    /// <summary>P2-1：一次船格涂/擦的结果。确认对话框（<see cref="NeedsConfirmation"/>）由 P2-2 接。</summary>
    public enum ShipCellResult
    {
        Assigned,
        Cleared,
        NoChange,
        RejectedOutOfBounds,
        RejectedFloor,
        RejectedNonPlayer,
        NeedsConfirmation
    }
}
