using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 离坞/对接/分离/建站入口窗口（工作项 F）。基础功能面板：选择主船/来船与模式、搜索候选、显示失败位置/原因、
    /// 执行对接/分离/离坞、创建不同尺寸空间站、评估主动扩图（固定返回不支持原因）。
    /// 不依赖其他 agent 的 UI/服务；仅调用本工作项的 public 服务 API。
    /// 注意：真实游戏内的布局/鼠标交互/滚动尚未人工验收（见交付报告未验证项）。
    /// </summary>
    public sealed class Window_CraftDocking : Window
    {
        private int hostCraftId = -1;
        private int visitorCraftId = -1;
        private DockMode mode = DockMode.Traversable;
        private bool allowMechanicalFallback;
        private bool allowJointMap;
        private Vector2 craftScroll;
        private Vector2 statusScroll;
        private string status = "选择主船/来船后搜索候选；对接可通行需要共享地图，机械对接只记录关系。";
        private string stationName = "新空间站";
        private string sizeId = "standard";
        private string posX = "7000", posY = "0", posZ = "0";
        private readonly List<string> details = new();

        public override Vector2 InitialSize => new(Mathf.Min(980f, UI.screenWidth - 32f), Mathf.Min(740f, UI.screenHeight - 32f));

        public Window_CraftDocking()
        {
            doCloseX = true;
            closeOnCancel = true;
            absorbInputAroundWindow = true;
            preventCameraMotion = true;
            draggable = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            const float pad = 4f;
            float y = 0f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, y, inRect.width, 30f), "先驱框架 · 离坞 / 对接 / 建站");
            Text.Font = GameFont.Small;
            y += 34f;

            var registry = CraftRegistry.Instance;
            IReadOnlyList<CraftRecord> crafts = registry?.Crafts ?? Array.Empty<CraftRecord>();
            CraftRecord? host = FindCraft(crafts, hostCraftId);
            CraftRecord? visitor = FindCraft(crafts, visitorCraftId);

            // ── 左列：船列表 ──
            float leftW = inRect.width * 0.42f;
            float listH = inRect.height - 300f;
            Widgets.Label(new Rect(0, y, leftW, 24f), "船籍（点“主”/“客”选择，再执行操作）");
            var listOuter = new Rect(0, y + 24f, leftW, Mathf.Max(120f, listH));
            float rowH = 30f;
            var listContent = new Rect(0, 0, listOuter.width - 18f, Mathf.Max(1f, crafts.Count) * rowH + 4f);
            Widgets.BeginScrollView(listOuter, ref craftScroll, listContent);
            float ry = 0f;
            foreach (CraftRecord c in crafts)
            {
                if (c == null) continue;
                string flags = (c.craftId == hostCraftId ? "[主] " : "") + (c.craftId == visitorCraftId ? "[客] " : "");
                string dock = c.dockedWithCraftId >= 0 ? $"  ↔#{c.dockedWithCraftId}({c.dockMode})" : "";
                string row = $"{flags}{c.name} #{c.craftId} {c.kind} 图{c.mapId} ({c.originX},{c.originZ}) yaw{c.yawSteps} {c.state}{dock}";
                Widgets.Label(new Rect(0, ry + 4f, listContent.width - 96f, 24f), row);
                if (Widgets.ButtonText(new Rect(listContent.width - 94f, ry, 44f, 26f), "主"))
                {
                    hostCraftId = c.craftId;
                    if (visitorCraftId == c.craftId) visitorCraftId = -1;
                }
                if (Widgets.ButtonText(new Rect(listContent.width - 46f, ry, 44f, 26f), "客"))
                {
                    visitorCraftId = c.craftId;
                    if (hostCraftId == c.craftId) hostCraftId = -1;
                }
                ry += rowH;
            }
            Widgets.EndScrollView();

            // ── 右列：操作 ──
            float rx = leftW + 12f;
            float rw = inRect.width - rx - pad;
            float ryy = y;

            Widgets.Label(new Rect(rx, ryy, rw, 24f),
                $"主船：{(host == null ? "未选" : host.name + " #" + host.craftId)}   来船：{(visitor == null ? "未选" : visitor.name + " #" + visitor.craftId)}");
            ryy += 28f;
            if (Widgets.ButtonText(new Rect(rx, ryy, 150f, 26f), "模式：" + (mode == DockMode.Traversable ? "可通行（共享图）" : "机械（各自图）")))
                mode = mode == DockMode.Traversable ? DockMode.Mechanical : DockMode.Traversable;
            Widgets.CheckboxLabeled(new Rect(rx + 160f, ryy, 210f, 26f), "允许显式降级机械", ref allowMechanicalFallback);
            Widgets.CheckboxLabeled(new Rect(rx + 380f, ryy, 210f, 26f), "两普通船允许新建联合图", ref allowJointMap);
            ryy += 34f;

            if (Widgets.ButtonText(new Rect(rx, ryy, 110f, 28f), "搜索候选"))
            {
                if (host == null || visitor == null) { status = "先选主船和来船。"; details.Clear(); }
                else
                {
                    CraftDockingSearchResult r = CraftDockingService.Search(host, visitor, BuildRequest());
                    details.Clear();
                    status = $"搜索：{r.message}（候选 {r.candidates.Count}，机械可行={r.mechanicalAlternativeAvailable}，已降级={r.search.usedMechanicalFallback}）";
                    if (!string.IsNullOrEmpty(r.designNote)) details.Add("设计构造：" + r.designNote);
                    for (int i = 0; i < Math.Min(6, r.candidates.Count); i++)
                    {
                        DockCandidate c = r.candidates[i];
                        details.Add($"候选{i + 1}: {(c.traversable ? "可通行" : "机械")} 接口 {c.hostInterface.key} ↔ {c.visitorInterface.key} 通道 {c.channelLength:F2}m 偏置({c.offsetX},{c.offsetZ}) yaw{c.yawSteps} 对齐={c.mapAligned} 能力={CraftDockingService.GetTransferCapabilities(c)}");
                    }
                    for (int i = 0; i < Math.Min(8, r.failures.Count); i++)
                        details.Add($"失败[{r.failures[i].code}]：{r.failures[i].message}");
                }
            }
            if (Widgets.ButtonText(new Rect(rx + 116f, ryy, 110f, 28f), "执行对接"))
            {
                if (host == null || visitor == null) { status = "先选主船和来船。"; details.Clear(); }
                else
                {
                    CraftDockResult r = CraftDockingService.Dock(host.craftId, visitor.craftId, BuildRequest(), allowJointMap);
                    details.Clear();
                    status = $"对接：{r.message}";
                    details.Add($"status={r.status} mode={r.mode} mapMode={r.mapMode} 能力={r.capabilities} 新图={r.createdMapId} op={r.operationId}");
                    for (int i = 0; i < Math.Min(8, r.failures.Count); i++) details.Add($"失败[{r.failures[i].code}]：{r.failures[i].message}");
                    for (int i = 0; i < Math.Min(8, r.migrationFailures.Count); i++) details.Add($"迁移失败[{r.migrationFailures[i].code}]：{r.migrationFailures[i].message}");
                }
            }
            if (Widgets.ButtonText(new Rect(rx + 232f, ryy, 128f, 28f), "分离/离坞：主船"))
            {
                if (host == null) status = "先选主船。";
                else { CraftDockResult r = CraftDockingService.Undock(host.craftId); details.Clear(); status = $"分离/离坞（主船）：{r.message}"; if (r.createdMapId >= 0) details.Add("新独立图 mapId=" + r.createdMapId + " op=" + r.operationId); }
            }
            if (Widgets.ButtonText(new Rect(rx + 366f, ryy, 128f, 28f), "分离/离坞：来船"))
            {
                if (visitor == null) status = "先选来船。";
                else { CraftDockResult r = CraftDockingService.Undock(visitor.craftId); details.Clear(); status = $"分离/离坞（来船）：{r.message}"; if (r.createdMapId >= 0) details.Add("新独立图 mapId=" + r.createdMapId + " op=" + r.operationId); }
            }
            ryy += 36f;

            if (Widgets.ButtonText(new Rect(rx, ryy, 150f, 26f), "核对对接/地图状态"))
            {
                CraftReconcileReport rep = CraftDockingService.Reconcile();
                details.Clear();
                status = $"核对：船 {rep.craftsChecked}，关系 {rep.relationsChecked}，问题 {rep.issues.Count}。";
                for (int i = 0; i < Math.Min(10, rep.issues.Count); i++) details.Add("问题：" + rep.issues[i]);
            }
            if (Widgets.ButtonText(new Rect(rx + 156f, ryy, 150f, 26f), "核对并修复失效关系"))
            {
                CraftReconcileReport rep = CraftDockingService.ReconcileAndRepair();
                details.Clear();
                status = $"核对并修复：清理 {rep.staleRelationsRepaired} 条失效关系/引用，剩余问题 {rep.issues.Count}。";
                for (int i = 0; i < Math.Min(10, rep.issues.Count); i++) details.Add("问题：" + rep.issues[i]);
            }
            if (Widgets.ButtonText(new Rect(rx + 312f, ryy, 168f, 26f), "评估主动扩图（主船）"))
            {
                if (host == null) status = "先选主船（空间站）。";
                else
                {
                    Map m = CraftRegistry.FindMap(host.mapId);
                    int w = (m?.Size.x ?? 60) + 20; int h = (m?.Size.z ?? 60) + 20;
                    bool ok = StationExpansionService.TryExpand(host.craftId, w, h, out StationExpansionPreview prev);
                    details.Clear();
                    status = $"主动扩图评估：可用={ok}（{prev.status}）→ {prev.reason}";
                    foreach (string a in prev.requiredAssessments) details.Add("待评估：" + a);
                }
            }
            ryy += 34f;

            // ── 建站（尺寸选择入口） ──
            Widgets.Label(new Rect(rx, ryy, rw, 24f), "创建空间站（选择初始尺寸；位置为系统系 km；上限/成本待定，不自动扩图）");
            ryy += 26f;
            float bx = rx;
            foreach (StationSizeOption opt in StationCreationService.SizeOptions)
            {
                string label = (opt.id == sizeId ? "● " : "○ ") + opt.label;
                float bw = Mathf.Min(170f, rw / Mathf.Max(1, StationCreationService.SizeOptions.Count));
                if (Widgets.ButtonText(new Rect(bx, ryy, bw - 4f, 26f), label)) sizeId = opt.id;
                bx += bw;
            }
            ryy += 30f;
            Widgets.Label(new Rect(rx, ryy, 40f, 24f), "名称");
            stationName = Widgets.TextField(new Rect(rx + 42f, ryy, 150f, 24f), stationName);
            Widgets.Label(new Rect(rx + 200f, ryy, 44f, 24f), "X km");
            posX = Widgets.TextField(new Rect(rx + 240f, ryy, 62f, 24f), posX);
            Widgets.Label(new Rect(rx + 306f, ryy, 32f, 24f), "Y");
            posY = Widgets.TextField(new Rect(rx + 330f, ryy, 62f, 24f), posY);
            Widgets.Label(new Rect(rx + 396f, ryy, 32f, 24f), "Z");
            posZ = Widgets.TextField(new Rect(rx + 420f, ryy, 62f, 24f), posZ);
            if (Widgets.ButtonText(new Rect(rx + 492f, ryy, 120f, 24f), "创建空间站"))
            {
                StationSizeOption? opt = StationCreationService.FindSize(sizeId) ?? StationCreationService.DefaultOption;
                if (!TryParseKm(posX, out double px) || !TryParseKm(posY, out double py) || !TryParseKm(posZ, out double pz))
                {
                    status = "位置坐标解析失败（km，数字）。";
                }
                else
                {
                    StationCreationResult res = StationCreationService.CreateStation(new StationCreationRequest
                    {
                        name = stationName, width = opt.width, height = opt.height,
                        position = new DVector3(px, py, pz), hasPosition = true, size = opt
                    });
                    details.Clear();
                    status = "建站：" + res.message;
                    if (res.success) details.Add($"craftId={res.craftId} entityId={res.entityId} groupId={res.groupId} mapId={res.mapId}");
                }
            }
            ryy += 32f;

            // ── 底部状态/详情 ──
            float bottomY = Mathf.Max(ryy, y + 24f + listOuter.height) + 4f;
            var statusOuter = new Rect(0, bottomY, inRect.width, Mathf.Max(80f, inRect.height - bottomY - 4f));
            float contentH = 34f + 20f * details.Count + 16f;
            var statusContent = new Rect(0, 0, statusOuter.width - 18f, contentH);
            Widgets.BeginScrollView(statusOuter, ref statusScroll, statusContent);
            Widgets.Label(new Rect(0, 0, statusContent.width, 32f), status);
            for (int i = 0; i < details.Count; i++)
                Widgets.Label(new Rect(0, 32f + i * 20f, statusContent.width, 20f), details[i]);
            Widgets.EndScrollView();
        }

        private DockRequest BuildRequest()
        {
            return new DockRequest
            {
                mode = mode,
                allowMechanicalFallback = allowMechanicalFallback,
                hostCraftKey = "host", visitorCraftKey = "visitor",
                tryFoldedConfigurations = true
            };
        }

        private static CraftRecord? FindCraft(IReadOnlyList<CraftRecord> crafts, int craftId)
            => craftId < 0 ? null : crafts.FirstOrDefault(c => c != null && c.craftId == craftId);

        private static bool TryParseKm(string text, out double meters)
        {
            meters = 0;
            if (!double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double km)) return false;
            if (double.IsNaN(km) || double.IsInfinity(km)) return false;
            meters = km * 1000.0;
            return true;
        }
    }

    /// <summary>
    /// 离坞/对接/建站窗口的公开入口（其他窗口/调试夹具/子模组统一从这里打开）。
    /// Open() 只创建窗口不自动入栈；Show() 创建并加入 WindowStack。
    /// </summary>
    public static class CraftDockingLauncher
    {
        public static Window_CraftDocking Open() => new();

        public static Window_CraftDocking Show()
        {
            Window_CraftDocking window = Open();
            if (Find.WindowStack != null) Find.WindowStack.Add(window);
            return window;
        }
    }

    /// <summary>开发者菜单入口（PFL Ships 页签）；也供子模组/调试代码直接调用。</summary>
    public static class CraftDockingDebugActions
    {
        [DebugAction("PFL Ships", "离坞 / 对接 / 建站", allowedGameStates = AllowedGameStates.Playing)]
        public static void OpenDockingPanel() => CraftDockingLauncher.Show();

        public static void Open() => CraftDockingLauncher.Show();
    }
}
