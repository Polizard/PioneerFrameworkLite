using System;
using UnityEngine;
using Verse;
using NVector3 = System.Numerics.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 装配设计器窗口（工作项 B / T04）：左侧选件目录 + 已装件 + 船体尺寸；中间 3D 视口；右侧待放置预览/选中件详情/全设计校验。
    ///
    /// 契约（其他窗口/子模组调用）：<see cref="ShipDesignerLauncher.Open"/> 或直接 <c>new Window_ShipDesigner(design, onSaved)</c>。
    /// 编辑的是传入设计的**工作副本**；点“保存草稿”才调用 <see cref="CraftDesignStore.SaveDraft"/>，并把返回的已保存副本交给 onSaved。
    /// 窗口不关闭、继续编辑工作副本；未保存的编辑不会反向改动调用方/store 里的对象。
    ///
    /// UI 只通过 <see cref="ShipDesignerController"/> 操作设计；几何/碰撞/折叠/接口规则全部由 ShipGeometry 判定，
    /// 本窗口不重算任何几何或变换。
    /// </summary>
    public partial class Window_ShipDesigner : Window
    {
        private const float HeaderHeight = 46f;
        private const float StatusHeight = 24f;
        private const float PanelGap = 8f;

        private static readonly Color PanelFill = new(0.065f, 0.085f, 0.105f, 0.95f);
        private static readonly Color ViewportFill = new(0.045f, 0.062f, 0.078f, 0.98f);
        private static readonly Color PanelBorder = new(1f, 1f, 1f, 0.11f);
        private static readonly Color RowHover = new(1f, 1f, 1f, 0.07f);
        private static readonly Color RowSelected = new(0.2f, 0.38f, 0.46f, 0.9f);
        private static readonly Color Gold = new(0.96f, 0.84f, 0.55f, 1f);
        private static readonly Color Dim = new(0.7f, 0.77f, 0.82f, 0.9f);
        private static readonly Color Good = new(0.55f, 0.92f, 0.66f, 1f);
        private static readonly Color Warn = new(0.98f, 0.8f, 0.42f, 1f);
        private static readonly Color Danger = new(1f, 0.56f, 0.52f, 1f);
        private static readonly Color Info = new(0.6f, 0.84f, 0.98f, 1f);

        private readonly ShipDesignerController controller;
        private readonly ShipDesignerViewport viewport;
        private readonly Action<CraftDesign>? onSaved;

        private string catalogFilter = "";
        private Vector2 catalogScroll;
        private Vector2 partsScroll;
        private Vector2 rightScroll;
        private Vector2 validationScroll;

        /// <summary>由 <see cref="ShipDesignerLauncher.Open"/> 或调用方 new 出后加入 Find.WindowStack。</summary>
        public Window_ShipDesigner(CraftDesign design, Action<CraftDesign>? onSaved = null)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            this.onSaved = onSaved;
            controller = new ShipDesignerController(design);
            viewport = new ShipDesignerViewport(controller);

            forcePause = true;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
            draggable = true;
            resizeable = true;
            doCloseX = true;
            doCloseButton = false;
            doWindowBackground = true;
        }

        public override Vector2 InitialSize => new(Mathf.Min(1320f, Mathf.Max(820f, UI.screenWidth - 32f)),
            Mathf.Min(840f, Mathf.Max(560f, UI.screenHeight - 48f)));

        protected override float Margin => 8f;

        /// <summary>公开控制器，供子模组/测试在其他入口驱动同一份设计状态（窗口自身的按钮也走它）。</summary>
        public ShipDesignerController Controller => controller;

        public override void PreClose()
        {
            viewport.Dispose();
            base.PreClose();
        }

        public override void DoWindowContents(Rect inRect)
        {
            HandleKeyboard();
            DrawWindowBackdrop(inRect);
            DrawHeader(inRect);
            ComputeLayout(inRect, out Rect leftRect, out Rect centerRect, out Rect rightRect);
            DrawLeftPanel(leftRect);
            DrawCenterPanel(centerRect);
            DrawRightPanel(rightRect);
            DrawStatusBar(new Rect(inRect.x, inRect.yMax - StatusHeight, inRect.width, StatusHeight));
        }

        // ── 布局 ──

        private static void ComputeLayout(Rect inRect, out Rect left, out Rect center, out Rect right)
        {
            float top = inRect.y + HeaderHeight;
            float bodyHeight = Mathf.Max(140f, inRect.height - HeaderHeight - StatusHeight - 2f);
            float leftWidth = Mathf.Clamp(inRect.width * 0.19f, 200f, 264f);
            float rightWidth = Mathf.Clamp(inRect.width * 0.29f, 312f, 388f);
            if (leftWidth + rightWidth + 420f > inRect.width)
            {
                float available = Mathf.Max(360f, inRect.width - 420f);
                float scale = available / (leftWidth + rightWidth);
                leftWidth = Mathf.Max(164f, leftWidth * scale);
                rightWidth = Mathf.Max(248f, rightWidth * scale);
            }
            left = new Rect(inRect.x, top, leftWidth, bodyHeight);
            right = new Rect(inRect.xMax - rightWidth, top, rightWidth, bodyHeight);
            center = new Rect(left.xMax + PanelGap, top, Mathf.Max(120f, right.x - left.xMax - PanelGap * 2f), bodyHeight);
        }

        private void DrawCenterPanel(Rect rect)
        {
            var toolbar = new Rect(rect.x, rect.y, rect.width, 28f);
            var view = new Rect(rect.x, toolbar.yMax + 2f, rect.width, Mathf.Max(40f, rect.height - 32f));
            DrawViewportToolbar(toolbar);
            DrawPanel(view, ViewportFill);
            viewport.Draw(view);
            viewport.HandleInput(view);
        }

        private void DrawWindowBackdrop(Rect inRect)
        {
            // 窗口自带背景（doWindowBackground=true），这里只压一层近黑底以提高文字对比。
            Widgets.DrawBoxSolid(inRect, new Color(0.035f, 0.045f, 0.058f, 0.96f));
            Widgets.DrawBoxSolid(new Rect(inRect.x, inRect.y, inRect.width, 2f), new Color(0.55f, 0.72f, 0.82f, 0.85f));
        }

        // ── 顶栏 ──

        private void DrawHeader(Rect inRect)
        {
            CraftDesign design = controller.Design;
            const float buttonWidth = 88f;
            const float buttonHeight = 28f;
            const float gap = 6f;
            float summaryWidth = 190f;
            float by = inRect.y + 6f;
            float bx = inRect.xMax - buttonWidth;
            var saveRect = new Rect(bx, by, buttonWidth, buttonHeight);
            bx -= gap + buttonWidth;
            var redoRect = new Rect(bx, by, buttonWidth, buttonHeight);
            bx -= gap + buttonWidth;
            var undoRect = new Rect(bx, by, buttonWidth, buttonHeight);
            var summaryRect = new Rect(bx - summaryWidth - 6f, by, summaryWidth, buttonHeight);
            float titleWidth = Mathf.Max(180f, summaryRect.x - inRect.x - 8f);

            DrawText(new Rect(inRect.x, inRect.y - 2f, titleWidth, 26f), "装配设计器 — " + design.name, GameFont.Medium, Color.white);
            string id = string.IsNullOrEmpty(design.designId) ? "(未分配)" : design.designId;
            string sub = $"设计 {id} · 修订 {design.revision} · 船体 {design.hull.bounds.X:0.#}×{design.hull.bounds.Y:0.#}×{design.hull.bounds.Z:0.#} m · 已装 {ActivePartCount()} 件 · 总质量 {ActiveMassKg():0} kg";
            DrawText(new Rect(inRect.x, inRect.y + 24f, titleWidth, 16f), sub, GameFont.Tiny, Dim);

            int blocking = 0, deployedOnly = 0;
            foreach (CraftValidationIssue issue in controller.Validation.issues)
            {
                if (issue == null) continue;
                if (ShipDesignerController.IsDeployedIssue(issue)) deployedOnly++;
                else blocking++;
            }
            if (blocking == 0 && deployedOnly == 0)
            {
                DrawText(summaryRect, "全设计校验通过", GameFont.Tiny, Good, TextAnchor.MiddleRight);
            }
            else
            {
                DrawText(summaryRect, $"校验：安装 {blocking} · 展开 {deployedOnly}", GameFont.Tiny,
                    blocking > 0 ? Danger : Warn, TextAnchor.MiddleRight);
            }

            if (Button(undoRect, "撤销", controller.CanUndo)) controller.Undo();
            TooltipHandler.TipRegion(undoRect, "撤销上一步设计修改（Ctrl+Z）");
            if (Button(redoRect, "重做", controller.CanRedo)) controller.Redo();
            TooltipHandler.TipRegion(redoRect, "重做（Ctrl+Y / Ctrl+Shift+Z）");
            if (Button(saveRect, "保存草稿"))
            {
                CraftDesign? saved = controller.SaveDraft();
                if (saved != null)
                {
                    try
                    {
                        onSaved?.Invoke(saved);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("[PFL ShipDesigner] onSaved callback failed: " + ex);
                    }
                }
            }
            TooltipHandler.TipRegion(saveRect, "保存草稿到 CraftDesignStore（校验不通过也允许保存草稿；是否可施工由船坞/订单另行判定）");
        }

        private void DrawViewportToolbar(Rect rect)
        {
            if (Button(new Rect(rect.x, rect.y, 72f, 26f), "看全貌")) viewport.Fit();
            if (Button(new Rect(rect.x + 76f, rect.y, 82f, 26f), "重置视角")) viewport.ResetView();
            if (rect.width > 520f)
            {
                const string hint = "左键 选件/接口（双击目标接口=放置） · 右键拖动 旋转 · 中键拖动 平移 · 滚轮 缩放 · Delete 删除";
                DrawText(new Rect(rect.x + 166f, rect.y, rect.width - 166f, 26f), hint, GameFont.Tiny, Dim, TextAnchor.MiddleRight);
            }
        }

        private void DrawStatusBar(Rect rect)
        {
            string message = controller.StatusMessage;
            if (string.IsNullOrEmpty(message)) message = "就绪。";
            if (message.Length > 130) message = message.Substring(0, 128) + "…";
            DrawText(new Rect(rect.x, rect.y, rect.width - 200f, rect.height), message, GameFont.Tiny,
                controller.StatusIsError ? Danger : Dim);
            string right = $"修订 {controller.Design.revision} · 已装 {ActivePartCount()} 件 · 撤销 {controller.UndoCount} / 重做 {controller.RedoCount}";
            DrawText(new Rect(rect.xMax - 200f, rect.y, 200f, rect.height), right, GameFont.Tiny, Dim, TextAnchor.MiddleRight);
        }

        // ── 键盘 ──

        private void HandleKeyboard()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.KeyDown || GUIUtility.keyboardControl != 0) return;
            if (e.keyCode == KeyCode.Delete)
            {
                if (controller.SelectedPartId.Length > 0) { RequestDeleteSelected(); e.Use(); }
                return;
            }
            if (e.control || e.command)
            {
                if (e.keyCode == KeyCode.Z)
                {
                    if (e.shift)
                    {
                        if (controller.CanRedo) controller.Redo();
                    }
                    else if (controller.CanUndo)
                    {
                        controller.Undo();
                    }
                    e.Use();
                }
                else if (e.keyCode == KeyCode.Y)
                {
                    if (controller.CanRedo) controller.Redo();
                    e.Use();
                }
            }
        }

        // ── 基础绘制辅助 ──

        public void RequestDeleteSelected()
        {
            string id = controller.SelectedPartId;
            int count = ShipGeometry.RemovePartCascade(controller.Design.Clone(), id);
            if (count <= 1) { controller.DeleteSelected(); return; }
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation($"一起删除这件零件和它的 {count - 1} 个子件？", () =>
            {
                if (controller.SelectedPartId == id) controller.DeleteSelected();
            }, true));
        }

        private static bool Button(Rect rect, string label, bool enabled = true)
        {
            bool old = GUI.enabled;
            GUI.enabled = old && enabled;
            bool clicked = Widgets.ButtonText(rect, label);
            GUI.enabled = old;
            return clicked;
        }

        private static void DrawText(Rect rect, string text, GameFont font, Color color,
            TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = true)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            bool oldWrap = Text.WordWrap;
            Color oldColor = GUI.color;
            Text.Font = font;
            Text.Anchor = anchor;
            Text.WordWrap = wrap;
            GUI.color = color;
            Widgets.Label(rect, text);
            GUI.color = oldColor;
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }

        private static void DrawPanel(Rect rect, Color? fill = null)
        {
            Widgets.DrawBoxSolid(rect, fill ?? PanelFill);
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, rect.width, 1f), PanelBorder);
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), PanelBorder);
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, 1f, rect.height), PanelBorder);
            Widgets.DrawBoxSolid(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), PanelBorder);
        }

        private static float Section(float x, float y, float width, string title)
        {
            DrawText(new Rect(x, y, width, 20f), title, GameFont.Small, Color.white);
            Widgets.DrawBoxSolid(new Rect(x, y + 21f, width, 1f), PanelBorder);
            return y + 27f;
        }

        private int ActivePartCount()
        {
            int count = 0;
            foreach (PartPlacement _ in controller.Design.ActiveParts) count++;
            return count;
        }

        private float ActiveMassKg()
        {
            float mass = 0f;
            for (int i = 0; i < controller.Catalog.Count; i++)
            {
                ShipDesignerCatalogEntry entry = controller.Catalog[i];
                int n = 0;
                foreach (PartPlacement part in controller.Design.ActiveParts)
                    if (part.defName == entry.defName) n++;
                mass += entry.massKg * n;
            }
            return mass;
        }
    }
}
