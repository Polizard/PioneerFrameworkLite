using System;
using PioneerFramework.Ships.Presentation;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 地图外显示的宿主组件（Game.FillComponents 自动创建，无需 XML/手动注册）。
    /// 只做三件事：每帧推进服务快照并提交网格；OnGUI 更新悬停并画 HUD；读档/新游戏清缓存。
    /// 所有逻辑在 ShipMapViewService / ShipExteriorHud；这里保持薄，避免与其它船框架组件抢职责。
    /// </summary>
    public sealed class ShipExteriorViewComponent : GameComponent
    {
        // GameComponent 基类只有无参构造；Game.FillComponents 用 Activator.CreateInstance(type, game) 调本构造。
        public ShipExteriorViewComponent(Game game) { }

        public override void ExposeData()
        {
            base.ExposeData();
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            ShipMapViewService.ResetForGameLoad();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            ShipMapViewService.ResetForGameLoad();
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            ShipMapViewService.ResetForGameLoad();
        }

        public override void GameComponentUpdate()
        {
            try
            {
                ShipMapViewService.OnFrameUpdate();
                DrawExterior();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipExteriorViewComponent.GameComponentUpdate failed: " + ex, 0x5E1201);
            }
        }

        public override void GameComponentOnGUI()
        {
            try
            {
                // 原版 UIRoot.UIRootOnGUI 只在 Current.Game != null 时调用 GameComponentOnGUI；
                // 这里再判空，防切回主菜单/读档过渡期的空引用（原型曾在此类时机 NRE）。
                if (Current.Game == null) return;
                ShipMapViewService.OnFrameUpdate();
                if (!ShipMapViewService.CanShowHud())
                {
                    ShipExteriorHud.PanelRect = default;
                    return;
                }
                ShipMapViewService.UpdateHover();
                ShipExteriorHud.OnGUI();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipExteriorViewComponent.GameComponentOnGUI failed: " + ex, 0x5E1202);
            }
        }

        /// <summary>
        /// 地图绘制层提交：每帧只遍历当前快照，按视图/剖切/视口过滤；不创建 Thing、不触碰 terrain/可走格。
        /// 绘制顺序 = 快照里按真实高度由低到高排好的 DrawOrder（多船统一深度）；聚焦时别船淡化。
        /// </summary>
        internal static void DrawExterior()
        {
            if (!ShipMapViewService.CanRender()) return;
            CameraDriver? driver = Find.CameraDriver;
            Camera? cam = driver?.MyCamera;
            if (driver == null || cam == null) return;

            CellRect view = driver.CurrentViewRect;
            float viewMinX = view.minX, viewMaxX = view.maxX, viewMinZ = view.minZ, viewMaxZ = view.maxZ;
            System.Collections.Generic.IReadOnlyList<ShipExteriorPart> parts = ShipMapViewService.Parts;
            System.Collections.Generic.IReadOnlyList<int> order = ShipMapViewService.DrawOrder;
            ShipViewState state = ShipMapViewService.State;
            int focus = state.FocusCraftId;
            ShipPartKey selected = state.Selected;
            ShipPartKey hovered = state.Hovered;
            ShipPartKey hudHovered = state.HudHovered;

            for (int oi = 0; oi < order.Count; oi++)
            {
                int index = order[oi];
                if (index < 0 || index >= parts.Count) continue;
                ShipExteriorPart part = parts[index];
                if (!ShipMapViewCore.IsVisible(part, state.Mode, state.SectionHeight)) continue;
                // 只处理相机视口附近（含余量）的件；离屏不提交网格。
                if (!ShipMapViewCore.IsInView(part, viewMinX, viewMaxX, viewMinZ, viewMaxZ)) continue;

                bool faded = focus >= 0 && part.craftId != focus;
                var key = new ShipPartKey(part.craftId, part.instanceId);
                ShipFrameStyle? frame = null;
                if (!part.installed) frame = ShipFrameStyle.Ghost;
                else if (key == selected) frame = ShipFrameStyle.Selected;
                else if (key == hovered || key == hudHovered) frame = ShipFrameStyle.Hover;
                else if ((part.flags & ShipPartVisualFlags.Conflict) != 0) frame = ShipFrameStyle.Conflict;
                else if ((part.flags & ShipPartVisualFlags.Working) != 0) frame = ShipFrameStyle.Working;

                // 施工目标只画半透明体 + 轮廓；已安装件先画体，再画轮廓框。
                ShipExteriorGeometry.DrawBase(part, faded || !part.installed);
                if (frame.HasValue) ShipExteriorGeometry.DrawFrame(part, frame.Value);
            }
        }
    }
}
