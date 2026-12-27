using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-2：船列表窗口。选中一条船后可涂/擦/重命名/改色/删除；真实入口留给 P2-3 的锚建筑，
    /// 现在从 Debug 菜单打开（见 <see cref="DebugTabMenu_PFL"/>）。
    /// </summary>
    public sealed class Window_ShipRegistry : Window
    {
        private static readonly Color[] Palette =
        {
            Color.white, Color.red, new Color(1f, 0.55f, 0.1f), Color.yellow,
            Color.green, Color.cyan, Color.blue, new Color(0.65f, 0.3f, 0.85f)
        };

        private Vector2 scroll;
        private int selectedCraftId = -1;
        private string renameBuffer = "";

        public Window_ShipRegistry()
        {
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            doCloseX = true;
            absorbInputAroundWindow = true;
        }

        public override Vector2 InitialSize => new Vector2(760f, 570f);

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 30f), "船格列表（P2-2）");
            Text.Font = GameFont.Small;

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                Widgets.Label(new Rect(0f, 36f, inRect.width, 24f), "GameComponent_ShipRegistry 未注册。");
                return;
            }
            Map? map = Find.CurrentMap;
            if (map == null)
            {
                Widgets.Label(new Rect(0f, 36f, inRect.width, 24f), "当前没有地图。");
                return;
            }

            var records = new List<ShipRecord>();
            var areas = new List<Area_Ship>();
            for (int i = 0; i < registry.Ships.Count; i++)
            {
                ShipRecord rec = registry.Ships[i];
                if (rec.MapId != map.uniqueID) continue;
                Area_Ship? area = registry.GetArea(rec);
                if (area == null) continue;
                records.Add(rec);
                areas.Add(area);
            }

            int selectedIndex = -1;
            for (int i = 0; i < records.Count; i++)
                if (records[i].CraftId == selectedCraftId) { selectedIndex = i; break; }
            if (selectedIndex < 0) selectedCraftId = -1;
            else areas[selectedIndex].MarkForDraw();   // 窗口开着时也把选中船格画出来

            Widgets.Label(new Rect(0f, 32f, inRect.width, 22f),
                $"本图 {records.Count}/{GameComponent_ShipRegistry.MaxShipsPerMap} 条船（软上限）" +
                (selectedIndex >= 0 ? $"｜选中 #{records[selectedIndex].CraftId} {areas[selectedIndex].Label}" : "｜未选中"));
            float y = 58f;

            Rect listRect = new Rect(0f, y, inRect.width, 300f);
            float rowH = 42f;
            Widgets.BeginScrollView(listRect, ref scroll, new Rect(0f, 0f, inRect.width - 20f, records.Count * rowH));
            for (int i = 0; i < records.Count; i++)
            {
                ShipRecord rec = records[i];
                Area_Ship area = areas[i];
                float rowY = i * rowH;
                Widgets.DrawBoxSolid(new Rect(0f, rowY + 9f, 22f, 22f), area.Color);
                GUI.color = selectedCraftId == rec.CraftId ? Color.yellow : Color.white;
                Widgets.Label(new Rect(30f, rowY + 9f, 300f, 24f),
                    $"#{rec.CraftId}  {area.Label}  [{area.TrueCount} 格]");
                GUI.color = Color.white;

                if (Widgets.ButtonText(new Rect(inRect.width - 300f, rowY + 6f, 52f, 28f), "选中"))
                {
                    selectedCraftId = rec.CraftId;
                    renameBuffer = area.Label;
                    Designator_ShipPaint.SelectedShip = area;
                }
                if (Widgets.ButtonText(new Rect(inRect.width - 244f, rowY + 6f, 52f, 28f), "涂"))
                {
                    Widgets.EndScrollView();
                    Designator_ShipPaint.SelectedShip = area;
                    Find.DesignatorManager.Select(new Designator_ShipPaint());
                    Close();
                    return;
                }
                if (Widgets.ButtonText(new Rect(inRect.width - 188f, rowY + 6f, 52f, 28f), "擦"))
                {
                    Widgets.EndScrollView();
                    Designator_ShipPaint.SelectedShip = area;
                    Find.DesignatorManager.Select(new Designator_ShipErase());
                    Close();
                    return;
                }
                if (Widgets.ButtonText(new Rect(inRect.width - 132f, rowY + 6f, 52f, 28f), "删"))
                {
                    Widgets.EndScrollView();
                    registry.DeleteShip(rec);
                    if (selectedCraftId == rec.CraftId) selectedCraftId = -1;
                    return;
                }
            }
            Widgets.EndScrollView();
            y = listRect.yMax + 8f;

            if (selectedIndex < 0)
            {
                Widgets.Label(new Rect(0f, y, inRect.width, 24f), "先选中一条船；没有船时点下面的“新建空船（调试）”。");
            }
            else
            {
                Area_Ship area = areas[selectedIndex];
                Widgets.Label(new Rect(0f, y, 90f, 28f), "名字");
                renameBuffer = Widgets.TextField(new Rect(94f, y, 260f, 28f), renameBuffer);
                if (Widgets.ButtonText(new Rect(360f, y, 90f, 28f), "重命名"))
                {
                    string trimmed = renameBuffer.Trim();
                    if (trimmed.Length == 0) Messages.Message("船名不能为空。", MessageTypeDefOf.RejectInput, false);
                    else area.SetLabel(trimmed);
                }
                if (Widgets.ButtonText(new Rect(456f, y, 120f, 28f), "删除此船"))
                {
                    registry.DeleteShip(records[selectedIndex]);
                    selectedCraftId = -1;
                    return;
                }
                y += 36f;

                Widgets.Label(new Rect(0f, y, 90f, 28f), "颜色");
                float x = 94f;
                for (int i = 0; i < Palette.Length; i++)
                {
                    Rect swatch = new Rect(x + i * 34f, y + 3f, 28f, 24f);
                    Widgets.DrawBoxSolid(swatch, Palette[i]);
                    if (Widgets.ButtonInvisible(swatch)) area.SetColor(Palette[i]);
                }
                y += 36f;

                if (area.TrueCount == 0)
                    Widgets.Label(new Rect(0f, y, inRect.width, 24f), "这条船还没有格子：点“涂”后在地图上拖拽；地板不满足的格子会被拒。");
                else
                    Widgets.Label(new Rect(0f, y, inRect.width, 24f), $"已有 {area.TrueCount} 格；点“涂”/“擦”在地图上拖拽。");
            }

            Rect footer = new Rect(0f, inRect.height - 36f, inRect.width, 32f);
            if (Widgets.ButtonText(new Rect(0f, footer.y, 180f, 30f), "新建空船（P2-2 调试）"))
            {
                ShipRecord created = registry.CreateShip(map, Faction.OfPlayer.loadID,
                    "船 " + (records.Count + 1), Color.white);
                selectedCraftId = created.CraftId;
                renameBuffer = "船 " + (records.Count + 1);
            }
            Widgets.Label(new Rect(190f, footer.y + 6f, inRect.width - 190f, 24f),
                "P2-3 锚建筑落地后由锚创建/打开；本窗口是 P2-2 的临时入口。");
        }
    }
}
