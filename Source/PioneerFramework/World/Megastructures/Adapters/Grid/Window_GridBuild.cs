// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：a9859a6
using System.Collections.Generic;
using System.Globalization;
using LudeonTK;
using UnityEngine;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 2D 建设窗口（B2）：在 B1 的命中测试之上，接上建造队列与结算。
    ///
    /// 当前能做：
    /// - 左键空格 → 入队一个默认建筑（GridBuildQueue，同格拒绝重复）
    /// - 左键进行中的格 → 取消该任务
    /// - 左键已完成的格 → 只提示，不重复建
    /// - 进度按 tick 推进（GridBuildCapability 的批量结算，可确定性重放）
    ///
    /// 当前**还**不做（下一步 B3/C）：
    /// - 不扣资源、不走 StructureCommand、不写存档；
    /// - 建筑类型固定为 "store"，等分类菜单做好再让玩家选。
    ///
    /// 状态只存在内存里，关闭游戏即丢弃——这是刻意的，避免半成品写坏存档。
    /// </summary>
    public class Window_GridBuild : Window
    {
        private readonly GridCanvas canvas = new GridCanvas
        {
            CellPixels = 22,
            Columns = 24,
            Rows = 12
        };

        // 内存态：只在本窗口生命周期内有效
        private GridBuildPayload payload = new GridBuildPayload { Speed = 1.0 };
        private double pendingTicks;          // 不足一 tick 的余量，避免低频帧丢进度
        // 可空：点空白处或再次点同一按钮 = 取消选择，避免“以为没选却建了东西”
        private GridBuildProject? selected = GridBuildCatalog.Default[0];
        private int hoverX = -1;
        private int hoverY = -1;

        // W5-2：外部宿主；为 null 时走原来的内存演示模式（行为完全不变）
        private readonly IGridBuildHost? host;
        private string? lastHint;
        private Vector2 groupScroll;
        private Vector2 catalogScroll;
        // 位姿模式下画布的屏幕矩形（随窗口大小/可缩放自适应）
        private Rect poseRect;
        // 位姿模式下的悬停格（引用比较：宿主每次调用返回同一批对象）
        private GridBuildCanvasCell? hoverCell;
        // 多格虚影：宿主的占地预览（格句柄集合）+ 是否可放 + 不可放原因
        private readonly HashSet<int> previewHandles = new HashSet<int>();
        private bool previewValid = true;
        private string? previewReason;

        public Window_GridBuild()
        {
            base.doCloseX = true;
            base.closeOnClickedOutside = false;
            // 不能拦截全局输入：否则窗口开着时玩家点不了地图/其他窗口
            base.absorbInputAroundWindow = false;
            base.forcePause = false;
            base.onlyOneOfTypeAllowed = true;
            base.resizeable = false;
            base.draggable = true;
        }

        /// <summary>宿主模式下窗口更大、可缩放：画布填满剩余区域。</summary>
        public override Vector2 InitialSize => host != null
            ? new Vector2(Mathf.Min(1200f, UI.screenWidth - 80f), Mathf.Min(780f, UI.screenHeight - 140f))
            : new Vector2(672f, 470f);

        /// <summary>
        /// W5-2：由外部宿主驱动（实例/节点/组、建筑目录、格子状态、落地与取消都由宿主给）。
        /// 画布大小与格数也来自宿主，窗口不假设任何几何。
        /// </summary>
        public Window_GridBuild(IGridBuildHost externalHost) : this()
        {
            host = externalHost;
            selected = null;
            canvas.Columns = externalHost.Columns;
            canvas.Rows = externalHost.Rows;
            poseMode = externalHost.Cells.Count > 0 && externalHost.Cells[0].HasPose;
            // 可缩放：画布随窗口大小自适应（位姿模式按正方形适配剩余区域）
            base.resizeable = true;
            base.doCloseX = true;
        }

        /// <summary>true = 格子由宿主给位姿（不按整数画布格排版，也不做整数格命中）。</summary>
        private readonly bool poseMode;

        /// <summary>按真实时间推进建造：每帧把 deltaTime 转成 tick，攒够整数再结算。</summary>
        public override void WindowUpdate()
        {
            base.WindowUpdate();
            if (host != null && host.ExternalAdvance)
            {
                // 施工推进归宿主（否则与域里的推进器双倍结算）
                return;
            }
            pendingTicks += Time.deltaTime * 60.0;   // 60 tick / 秒
            long ticks = (long)System.Math.Floor(pendingTicks);
            if (ticks <= 0)
            {
                return;
            }
            pendingTicks -= ticks;
            string encoded = MegastructureCodec.Encode(payload);
            string advanced = new GridBuildCapability().Advance(null!, encoded, ticks);
            if (advanced != encoded && GridBuildCapability.TryDecode(advanced, out GridBuildPayload? decoded, out _))
            {
                payload = decoded!;
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (host != null)
            {
                DoHostContents(inRect);
                return;
            }
            var header = new Rect(inRect.x, inRect.y, inRect.width, 24f);
            Widgets.Label(header, "网格建设（B3）：左侧选建筑　左键空格=建造　左键进行中=取消");

            var status = new Rect(inRect.x, inRect.y + 24f, inRect.width, 22f);
            string hover = hoverX >= 0 ? "(" + hoverX + ", " + hoverY + ")" : "画布外";
            Widgets.Label(status,
                "悬停：" + hover + "　队列 " + payload.Tasks.Count + "　完成 " + payload.Done.Count
                + "　速度 " + payload.Speed.ToString("F0", CultureInfo.InvariantCulture) + " 工时/tick　当前建筑：" + (selected == null ? "未选择" : selected.Label));

            // 左侧分类栏：建筑类型按钮
            var sidebar = new Rect(inRect.x, inRect.y + 50f, 110f, (float)canvas.HeightPixels);
            Widgets.DrawBoxSolid(sidebar, new Color(0.14f, 0.15f, 0.18f));
            for (int i = 0; i < GridBuildCatalog.Default.Count; i++)
            {
                GridBuildProject project = GridBuildCatalog.Default[i];
                var btn = new Rect(sidebar.x + 4f, sidebar.y + 4f + i * 30f, sidebar.width - 8f, 26f);
                if (Widgets.ButtonText(btn, project.Label + " " + project.TotalWork.ToString("F0", CultureInfo.InvariantCulture)))
                {
                    selected = (project == selected) ? null : project;   // 再点一次 = 取消
                    GridLog.Info(selected == null ? "已取消建筑选择" : "已选择建筑：" + project.Label);
                }
                if (project == selected)
                {
                    Widgets.DrawBox(btn, 2);
                }
            }
            Widgets.Label(new Rect(sidebar.x + 4f, sidebar.y + 130f, sidebar.width - 8f, 22f),
                          selected == null ? "当前：未选择" : "当前：" + selected.Label);

            // 演示按钮放侧栏（放窗口底部会被画布挤掉，用户实测看不到）
            var demoCreate = new Rect(sidebar.x + 4f, sidebar.y + 156f, sidebar.width - 8f, 26f);
            if (Widgets.ButtonText(demoCreate, "创建演示"))
            {
                GridDemoActions.CreateDemo();
            }
            var demoRead = new Rect(sidebar.x + 4f, sidebar.y + 186f, sidebar.width - 8f, 26f);
            if (Widgets.ButtonText(demoRead, "读取演示"))
            {
                GridDemoActions.InspectDemo();
            }

            canvas.PanX = inRect.x + 120f;
            canvas.PanY = inRect.y + 50f;
            var canvasRect = new Rect((float)canvas.PanX, (float)canvas.PanY,
                                      (float)canvas.WidthPixels, (float)canvas.HeightPixels);
            Widgets.DrawBoxSolid(canvasRect, new Color(0.10f, 0.11f, 0.13f));

            UpdateHover();

            for (int x = 0; x < canvas.Columns; x++)
            {
                for (int y = 0; y < canvas.Rows; y++)
                {
                    DrawCell(x, y);
                }
            }
            Widgets.DrawBox(canvasRect, 1);

            if (Event.current.type == EventType.MouseDown && Event.current.button == 0)
            {
                Vector2 mouse = Event.current.mousePosition;
                if (canvas.TryHit(mouse.x, mouse.y, out int cx, out int cy))
                {
                    OnCellClicked(cx, cy);
                    Event.current.Use();
                }
                else if (selected != null)
                {
                    // 点空白处 = 解除当前选择（用户诉求：空白处单击取消按钮选中态）
                    selected = null;
                    GridLog.Info("已取消建筑选择（点击空白处）");
                    Event.current.Use();
                }
            }
        }

        /// <summary>宿主模式：标题/组列表/目录/格子全部来自宿主，窗口只负责画和回传点击。</summary>
        private void DoHostContents(Rect inRect)
        {
            IGridBuildHost h = host!;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 24f), h.Title);
            // R 旋转：旋转状态归宿主，窗口只转达按键
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.R)
            {
                h.Rotate();
                lastHint = "已旋转（当前 " + (h.Rotation == 0 ? "0°" : "90°") + "）";
                Event.current.Use();
            }
            Widgets.Label(new Rect(inRect.x, inRect.y + 24f, inRect.width, 22f),
                          h.Subtitle + "　· R 旋转（当前 " + (h.Rotation == 0 ? "0°" : "90°") + "）");
            string hintText = lastHint ?? "";
            string? tip = previewReason;
            if (!string.IsNullOrEmpty(tip))
            {
                hintText = "不能放置：" + tip;
            }
            if (hintText.Length > 0)
            {
                Color oldHintColor = GUI.color;
                if (!string.IsNullOrEmpty(tip))
                {
                    GUI.color = new Color(1f, 0.65f, 0.55f);
                }
                Widgets.Label(new Rect(inRect.x, inRect.y + 46f, inRect.width, 20f), hintText);
                GUI.color = oldHintColor;
            }

            float top = inRect.y + 70f;
            // 内容区高度跟着窗口走（窗口可缩放）
            float contentH = Mathf.Max(120f, inRect.yMax - top - 8f);

            // 左一栏：组/面（宿主给的树，含分组标题）；只有一项时不占地方
            bool hasGroups = h.Groups != null && h.Groups.Count > 1;
            float groupW = hasGroups ? 150f : 0f;
            if (hasGroups)
            {
                var groupRect = new Rect(inRect.x, top, groupW, contentH);
                Widgets.DrawBoxSolid(groupRect, new Color(0.12f, 0.13f, 0.16f));
                var listRect = new Rect(groupRect.x, groupRect.y, groupRect.width - 6f, groupRect.height);
                float rowH = 22f;

                // 折叠：标题收起后，紧随其后所有 Level 更深的行都不画（宿主只给状态，窗口只做过滤）
                var visible = new List<GridBuildGroup>(h.Groups.Count);
                int hideDeeperThan = int.MaxValue;
                for (int i = 0; i < h.Groups.Count; i++)
                {
                    GridBuildGroup group = h.Groups[i];
                    if (group.Level > hideDeeperThan)
                    {
                        continue;
                    }
                    if (group.Level <= hideDeeperThan)
                    {
                        hideDeeperThan = int.MaxValue;
                    }
                    visible.Add(group);
                    if (group.IsHeader && !group.Expanded)
                    {
                        hideDeeperThan = group.Level;
                    }
                }

                var view = new Rect(0f, 0f, listRect.width - 16f, Mathf.Max(listRect.height, visible.Count * rowH + 4f));
                Widgets.BeginScrollView(listRect, ref groupScroll, view);
                float gy = 0f;
                for (int i = 0; i < visible.Count; i++)
                {
                    GridBuildGroup group = visible[i];
                    float indent = 4f + group.Level * 10f;
                    var row = new Rect(indent, gy, view.width - indent - 6f, rowH - 2f);
                    if (group.IsHeader)
                    {
                        // 标题行 = 展开/收起按钮（▾ 展开 / ▸ 收起）
                        string mark = group.Expanded ? "▾ " : "▸ ";
                        if (Widgets.ButtonText(row, mark + group.Label))
                        {
                            h.ToggleGroup(group.Key);
                        }
                    }
                    else if (Widgets.ButtonText(row, group.Label) || group.Id == h.SelectedGroupId)
                    {
                        if (group.Id != h.SelectedGroupId)
                        {
                            h.SelectGroup(group.Id);
                            lastHint = null;
                        }
                        Widgets.DrawBox(row, group.Id == h.SelectedGroupId ? 2 : 1);
                    }
                    gy += rowH;
                }
                Widgets.EndScrollView();
            }

            var sidebar = new Rect(inRect.x + groupW + (hasGroups ? 6f : 0f), top, 150f, contentH);
            Widgets.DrawBoxSolid(sidebar, new Color(0.14f, 0.15f, 0.18f));
            IReadOnlyList<GridBuildCatalogNode> items = h.CatalogItems;
            {
                var listRect = new Rect(sidebar.x, sidebar.y, sidebar.width - 6f, sidebar.height);
                var view = new Rect(0f, 0f, listRect.width - 16f, Mathf.Max(listRect.height, items.Count * 24f + 6f));
                Widgets.BeginScrollView(listRect, ref catalogScroll, view);
                float cy = 3f;
                for (int i = 0; i < items.Count; i++)
                {
                    GridBuildCatalogNode node = items[i];
                    float indent = 6f + node.Level * 12f;
                    var row = new Rect(indent, cy, view.width - indent - 4f, 22f);
                    if (node.IsHeader)
                    {
                        string mark = node.Expanded ? "▾ " : "▸ ";
                        if (Widgets.ButtonText(row, mark + node.Label))
                        {
                            h.ToggleCatalog(node.Key);
                        }
                    }
                    else
                    {
                        string label = node.Project != null ? node.Project.Label : node.Label;
                        if (Widgets.ButtonText(row, label))
                        {
                            selected = node.Project == selected ? null : node.Project;
                            lastHint = selected == null ? "已取消建筑选择" : "当前建筑：" + label;
                        }
                        if (node.Project != null && node.Project == selected)
                        {
                            Widgets.DrawBox(row, 2);
                        }
                    }
                    cy += 24f;
                }
                Widgets.EndScrollView();
            }

            // 画布区 = 剩余空间；位姿模式取其中的正方形并居中（面在 3D 里本就有自己的长宽比，
            // 这里按 ±0.5 归一化正方形投放，窗口拉大拉小都只改像素密度）
            var canvasArea = new Rect(sidebar.xMax + 8f, top, Mathf.Max(80f, inRect.xMax - sidebar.xMax - 16f), contentH);
            if (poseMode)
            {
                float side = Mathf.Max(80f, Mathf.Min(canvasArea.width, canvasArea.height));
                poseRect = new Rect(canvasArea.center.x - side * 0.5f, canvasArea.center.y - side * 0.5f, side, side);
            }
            else
            {
                canvas.PanX = canvasArea.x;
                canvas.PanY = canvasArea.y;
                poseRect = new Rect(canvasArea.x, canvasArea.y, (float)canvas.WidthPixels, (float)canvas.HeightPixels);
            }
            var canvasRect = poseRect;
            Widgets.DrawBoxSolid(canvasRect, new Color(0.10f, 0.11f, 0.13f));

            UpdateHover();
            UpdatePreview();

            IReadOnlyList<GridBuildCanvasCell> cells = h.Cells;
            for (int i = 0; i < cells.Count; i++)
            {
                DrawHostCell(cells[i]);
            }
            Widgets.DrawBox(canvasRect, 1);

            // 点击：按钮已经消费过的事件会把 type 改成 Used，所以这里只会收到"没被控件吃掉"的点击
            if (Event.current.type == EventType.MouseDown)
            {
                Vector2 mouse = Event.current.mousePosition;
                if (Event.current.button == 1 && inRect.Contains(mouse))
                {
                    // 右键：已建成的格 → 交给宿主弹菜单（拆除/修理/耐久）；其它 → 取消当前选择
                    GridBuildCanvasCell? rightClicked = HitPoseCell(mouse);
                    if (rightClicked != null)
                    {
                        float progress;
                        if (host!.StateOf(rightClicked.X, rightClicked.Y, out progress) == GridBuildCellState.Done)
                        {
                            host.OpenCellMenu(rightClicked.X);
                            Event.current.Use();
                            return;
                        }
                    }
                    selected = null;
                    lastHint = "已取消建筑选择（右键）";
                    Event.current.Use();
                    return;
                }
                if (Event.current.button == 0)
                {
                    GridBuildCanvasCell? clicked = HitPoseCell(mouse);
                    if (clicked != null)
                    {
                        OnHostCellClicked(clicked.X, clicked.Y);
                        Event.current.Use();
                    }
                    else if (!poseMode && canvas.TryHit(mouse.x, mouse.y, out int cx, out int cy))
                    {
                        // 非位姿模式没有"空白画布格"这回事，按整数格处理
                        OnHostCellClicked(cx, cy);
                        Event.current.Use();
                    }
                    else if (selected != null)
                    {
                        // 点在 UI 空白处（标题、边栏背景、画布空隙）= 取消选择
                        selected = null;
                        lastHint = "已取消建筑选择（空白处）";
                        Event.current.Use();
                    }
                }
            }
        }

        private void DrawHostCell(GridBuildCanvasCell cell)
        {
            IGridBuildHost h = host!;
            Rect rect;
            if (cell.HasPose)
            {
                rect = HostCellRect(cell);
            }
            else
            {
                canvas.CellRect(cell.X, cell.Y, out double px, out double py, out double w, out double hh);
                rect = new Rect((float)px, (float)py, (float)w - 1f, (float)hh - 1f);
            }
            float progress;
            GridBuildCellState state = h.StateOf(cell.X, cell.Y, out progress);
            Color color;
            switch (state)
            {
                case GridBuildCellState.Building:
                    color = new Color(0.85f, 0.55f, 0.15f);
                    break;
                case GridBuildCellState.Done:
                    color = new Color(0.25f, 0.65f, 0.30f);
                    break;
                default:
                    color = (cell.X + cell.Y) % 2 == 0
                        ? new Color(0.22f, 0.24f, 0.27f)
                        : new Color(0.18f, 0.20f, 0.23f);
                    break;
            }
            if (IsHovered(cell))
            {
                color = Color.Lerp(color, Color.white, 0.45f);
            }
            // 多格虚影：命中预览集合就整片染色（能放=绿，不能放=红），与宿主窗口同一配色
            if (previewHandles.Count > 0 && previewHandles.Contains(cell.X))
            {
                color = previewValid
                    ? new Color(0.35f, 0.85f, 0.45f, 0.55f)
                    : new Color(0.90f, 0.28f, 0.28f, 0.55f);
            }

            if (cell.HasPose)
            {
                Vector2[] quad = HostCellQuad(cell);
                FillQuad(quad, color);
                Color edge = new Color(0.85f, 0.92f, 1f, 0.55f);
                for (int i = 0; i < 4; i++)
                {
                    Widgets.DrawLine(quad[i], quad[(i + 1) % 4], edge, 1f);
                }
                if (state == GridBuildCellState.Building && progress > 0f)
                {
                    Vector2 center = (quad[0] + quad[1] + quad[2] + quad[3]) * 0.25f;
                    var bar = new Rect(center.x - rect.width * 0.3f, center.y,
                                       rect.width * 0.6f * Mathf.Clamp01(progress), 3f);
                    Widgets.DrawBoxSolid(bar, new Color(1f, 0.85f, 0.3f));
                }
                return;
            }

            Widgets.DrawBoxSolid(rect, color);
            if (state == GridBuildCellState.Building && progress > 0f)
            {
                var bar = new Rect(rect.x, rect.yMax - 4f, rect.width * Mathf.Clamp01(progress), 4f);
                Widgets.DrawBoxSolid(bar, new Color(1f, 0.85f, 0.3f));
            }
        }

        /// <summary>画布可用像素边长（归一化坐标的 1 个单位 = 这个边长）；随窗口大小变化。</summary>
        private float PoseCanvasSize()
        {
            if (poseRect.width <= 0f || poseRect.height <= 0f)
            {
                return (float)System.Math.Min(canvas.WidthPixels, canvas.HeightPixels);
            }
            return Mathf.Min(poseRect.width, poseRect.height);
        }

        /// <summary>格子中心在屏幕上的位置（归一化坐标 → 画布像素，y 向上）。</summary>
        private Vector2 HostCellCenter(GridBuildCanvasCell cell)
        {
            float size = PoseCanvasSize();
            return new Vector2(poseRect.center.x + cell.CenterX * size,
                               poseRect.center.y - cell.CenterY * size);
        }

        private Rect HostCellRect(GridBuildCanvasCell cell)
        {
            Vector2 c = HostCellCenter(cell);
            float size = PoseCanvasSize();
            float w = cell.Width * size;
            float h = cell.Height * size;
            return new Rect(c.x - w * 0.5f, c.y - h * 0.5f, Mathf.Max(1f, w), Mathf.Max(1f, h));
        }

        /// <summary>四边形四角：中心 ± 半格，按格子朝向旋转（与宿主窗口同一套算法）。</summary>
        private Vector2[] HostCellQuad(GridBuildCanvasCell cell)
        {
            Vector2 c = HostCellCenter(cell);
            float size = PoseCanvasSize();
            float hw = cell.Width * 0.5f * size;
            float hh = cell.Height * 0.5f * size;
            float a = cell.AngleDeg * Mathf.Deg2Rad;
            float ux = Mathf.Cos(a), uy = Mathf.Sin(a);
            float nx = -uy, ny = ux;
            var q = new Vector2[4];
            q[0] = new Vector2(c.x + ux * -hw + nx * -hh, c.y - (uy * -hw + ny * -hh));
            q[1] = new Vector2(c.x + ux * hw + nx * -hh, c.y - (uy * hw + ny * -hh));
            q[2] = new Vector2(c.x + ux * hw + nx * hh, c.y - (uy * hw + ny * hh));
            q[3] = new Vector2(c.x + ux * -hw + nx * hh, c.y - (uy * -hw + ny * hh));
            return q;
        }

        private bool IsHovered(GridBuildCanvasCell cell)
        {
            if (cell.HasPose)
            {
                return ReferenceEquals(hoverCell, cell);
            }
            return cell.X == hoverX && cell.Y == hoverY;
        }

        /// <summary>每帧刷新多格虚影：占哪些格、能不能放，全部问宿主。</summary>
        private void UpdatePreview()
        {
            previewHandles.Clear();
            previewValid = true;
            previewReason = null;
            if (host == null || selected == null || hoverCell == null)
            {
                return;
            }
            string? reason;
            IReadOnlyList<int> handles = host.PreviewFootprint(hoverCell.X, selected, out reason);
            for (int i = 0; i < handles.Count; i++)
            {
                previewHandles.Add(handles[i]);
            }
            previewValid = reason == null;
            previewReason = reason;
        }

        /// <summary>位姿模式下的命中：鼠标落在哪个四边形里（凸四边形四点判内，格数千级以内足够快）。</summary>
        private GridBuildCanvasCell? HitPoseCell(Vector2 mouse)
        {
            if (host == null)
            {
                return null;
            }
            IReadOnlyList<GridBuildCanvasCell> list = host.Cells;
            for (int i = 0; i < list.Count; i++)
            {
                GridBuildCanvasCell cell = list[i];
                if (!cell.HasPose)
                {
                    continue;
                }
                if (PointInQuad(HostCellQuad(cell), mouse))
                {
                    return cell;
                }
            }
            return null;
        }

        private static bool PointInQuad(Vector2[] q, Vector2 p)
        {
            float sign = 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector2 a = q[i];
                Vector2 b = q[(i + 1) % 4];
                float cross = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                if (Mathf.Abs(cross) < 1e-4f)
                {
                    continue;
                }
                if (sign == 0f)
                {
                    sign = Mathf.Sign(cross);
                }
                else if (Mathf.Sign(cross) != sign)
                {
                    return false;
                }
            }
            return true;
        }

        private static readonly float[] scanXs = new float[4];

        /// <summary>水平扫描线填充凸四边形（与宿主窗口同一做法，不依赖 GUI 矩阵旋转）。</summary>
        private static void FillQuad(Vector2[] q, Color color)
        {
            float minY = q[0].y, maxY = q[0].y;
            for (int i = 1; i < 4; i++)
            {
                if (q[i].y < minY) minY = q[i].y;
                if (q[i].y > maxY) maxY = q[i].y;
            }
            int y0 = Mathf.FloorToInt(minY);
            int y1 = Mathf.CeilToInt(maxY);
            for (int y = y0; y <= y1; y++)
            {
                float fy = y + 0.5f;
                int n = 0;
                for (int i = 0; i < 4; i++)
                {
                    Vector2 a = q[i];
                    Vector2 b = q[(i + 1) % 4];
                    if ((a.y <= fy && b.y > fy) || (b.y <= fy && a.y > fy))
                    {
                        float t = (fy - a.y) / (b.y - a.y);
                        scanXs[n++] = a.x + (b.x - a.x) * t;
                        if (n >= 2)
                        {
                            break;
                        }
                    }
                }
                if (n < 2)
                {
                    continue;
                }
                float left = Mathf.Min(scanXs[0], scanXs[1]);
                float right = Mathf.Max(scanXs[0], scanXs[1]);
                Widgets.DrawBoxSolid(new Rect(left, y, Mathf.Max(1f, right - left), 1f), color);
            }
        }

        /// <summary>宿主模式点击：已建成 → 提示；否则先尝试放置，失败再尝试取消（两者都由宿主判定）。</summary>
        private void OnHostCellClicked(int x, int y)
        {
            IGridBuildHost h = host!;
            float progress;
            if (h.StateOf(x, y, out progress) == GridBuildCellState.Done)
            {
                lastHint = "该格已建成 (" + x + ", " + y + ")";
                return;
            }
            if (selected == null)
            {
                lastHint = "先选建筑（左侧），或点空格放置";
                return;
            }
            string? error;
            if (h.TryPlace(x, y, selected, out error))
            {
                lastHint = "已放置 " + selected.Label + " (" + x + ", " + y + ")";
                GridLog.Info("建造窗口放置：" + selected.Type + " (" + x + ", " + y + ")");
                return;
            }
            string? cancelError;
            if (h.TryCancel(x, y, out cancelError))
            {
                lastHint = "已取消 (" + x + ", " + y + ")";
                GridLog.Info("建造窗口取消：" + selected.Type + " (" + x + ", " + y + ")");
                return;
            }
            lastHint = "不能放置：" + (error ?? "未知") + "；也不能取消：" + (cancelError ?? "未知");
            GridLog.Warn("建造窗口操作失败 (" + x + ", " + y + ")：" + (error ?? cancelError));
        }

        /// <summary>画一格：已完成绿色、进行中橙色+进度条、空地为棋盘格、悬停高亮。</summary>
        private void DrawCell(int x, int y)
        {
            canvas.CellRect(x, y, out double px, out double py, out double w, out double h);
            var cell = new Rect((float)px, (float)py, (float)w - 1f, (float)h - 1f);
            GridBuildTask? task = GridBuildQueue.Find(payload, x, y);
            bool hovered = x == hoverX && y == hoverY;

            Color color;
            if (task != null && payload.Tasks.Contains(task))
            {
                color = new Color(0.85f, 0.55f, 0.15f);          // 进行中
            }
            else if (task != null)
            {
                color = new Color(0.25f, 0.65f, 0.30f);          // 已完成
            }
            else
            {
                color = (x + y) % 2 == 0 ? new Color(0.22f, 0.24f, 0.27f) : new Color(0.18f, 0.20f, 0.23f);
            }
            if (hovered)
            {
                color = Color.Lerp(color, Color.white, 0.45f);
            }
            Widgets.DrawBoxSolid(cell, color);

            // 进度条：贴在格子下沿
            if (task != null && payload.Tasks.Contains(task) && task.Total > 0)
            {
                float frac = Mathf.Clamp01((float)(task.Work / task.Total));
                var bar = new Rect(cell.x, cell.yMax - 4f, cell.width * frac, 4f);
                Widgets.DrawBoxSolid(bar, new Color(1f, 0.85f, 0.3f));
            }
        }

        /// <summary>点击逻辑：空 → 入队；进行中 → 取消；已完成 → 提示。</summary>
        private void OnCellClicked(int x, int y)
        {
            if (selected == null)
            {
                GridLog.Info("未选择建筑，先在左侧选一个（或点击右侧格子前先选）");
                return;
            }
            GridBuildTask? existing = GridBuildQueue.Find(payload, x, y);
            if (existing == null)
            {
                if (GridBuildQueue.TryAdd(payload, x, y, selected.Type, selected.TotalWork, out _, out string? error))
                {
                    GridLog.Info("入队建造 (" + x + ", " + y + ") 类型=" + selected.Type + " 总工时=" + selected!.TotalWork);
                }
                else
                {
                    GridLog.Warn("入队失败 (" + x + ", " + y + ")：" + error);
                }
                return;
            }
            if (payload.Tasks.Contains(existing))
            {
                if (GridBuildQueue.TryCancel(payload, x, y))
                {
                    GridLog.Info("取消建造 (" + x + ", " + y + ")");
                }
                return;
            }
            GridLog.Info("该格已建成 (" + x + ", " + y + ")");
        }

        private void UpdateHover()
        {
            Vector2 mouse = Event.current.mousePosition;
            hoverCell = HitPoseCell(mouse);
            if (hoverCell != null)
            {
                hoverX = hoverCell.X;
                hoverY = hoverCell.Y;
                return;
            }
            if (poseMode)
            {
                hoverX = -1;
                hoverY = -1;
                return;
            }
            if (canvas.TryHit(mouse.x, mouse.y, out int cx, out int cy))
            {
                hoverX = cx;
                hoverY = cy;
            }
            else
            {
                hoverX = -1;
                hoverY = -1;
            }
        }
    }

    /// <summary>开发者工具入口：PFL → 网格建设窗口。</summary>
    public static class DebugActions_GridBuild
    {
        [DebugAction("PFL", "网格建设窗口（B3）", allowedGameStates = AllowedGameStates.Playing)]
        private static void OpenGridBuildWindow()
        {
            Find.WindowStack.Add(new Window_GridBuild());
        }
    }
}
