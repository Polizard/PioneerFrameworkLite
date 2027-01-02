using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 预计完工性能窗口的打开入口（供船坞/设计器/调试菜单/子模组统一调用）。
    /// 只解析船号并打开窗口；没有地图/没有船时给出清晰提示，不抛异常。
    /// </summary>
    public static class CraftPerformanceWindowLauncher
    {
        public static void Open(int craftId)
        {
            if (Current.Game == null)
            {
                Messages.Message("当前没有进行中的游戏，无法打开性能面板。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!CraftPerformanceService.TryResolveCraft(craftId, out CraftRecord? craft, out _, out string reason))
            {
                Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (Find.WindowStack == null)
            {
                Messages.Message("窗口系统不可用，无法打开性能面板。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            Find.WindowStack.Add(new Window_CraftPerformance(craftId));
        }
    }

    /// <summary>
    /// 工作项 E 的玩家窗口：对某艘 craft 展示“当前（只计实物）”与“预计完工”两列指标、来源明细、
    /// 被替换项、假设与不可算原因。只在打开和点击刷新时读取（按需读取，不逐帧扫地图）。
    /// 只读：不提供施工/取消/付款按钮，不改写地图、设计或归属；未承重处设备仍由原版放置规则拒绝。
    /// 文本直接使用中文（本窗口未新增 Keyed XML，避免与其他工作项的 Defs/Languages 文件互相覆盖）。
    /// </summary>
    public class Window_CraftPerformance : Window
    {
        private const float WindowWidth = 1040f;
        private const float WindowHeight = 780f;
        private const float MetricRowH = 24f;
        private const float SourceRowH = 20f;

        private static readonly Color HeaderColor = new(0.78f, 0.9f, 1f, 1f);
        private static readonly Color MutedColor = new(0.68f, 0.7f, 0.74f, 1f);
        private static readonly Color WarnColor = new(1f, 0.82f, 0.42f, 1f);
        private static readonly Color ErrorColor = new(1f, 0.55f, 0.45f, 1f);
        private static readonly Color ProjectedColor = new(0.74f, 0.95f, 0.82f, 1f);
        private static readonly Color GoodColor = new(0.74f, 0.95f, 0.82f, 1f);
        private static readonly Color RowTint = new(1f, 1f, 1f, 0.03f);

        private static readonly PerformanceSourceKind[] SourceOrder =
        {
            PerformanceSourceKind.InstalledBuilding,
            PerformanceSourceKind.InstalledPart,
            PerformanceSourceKind.Frame,
            PerformanceSourceKind.Blueprint,
            PerformanceSourceKind.PlannedExternalPart
        };

        private sealed class SourceGroup
        {
            public PerformanceSourceKind kind;
            public string title = "";
            public readonly List<PerformanceContribution> items = new();
        }

        private readonly int craftId;
        private readonly List<string> refreshNotes = new();
        private readonly List<string> cachedAssumptions = new();
        private readonly List<string> cachedBlockers = new();
        private readonly List<string> cachedExtraKeys = new();
        private readonly List<SourceGroup> cachedGroups = new();
        private CraftPerformanceForecast? forecast;
        private CraftKind craftKind = CraftKind.Ship;
        private string craftName = "";
        private int mapId = -1;
        private string statusMessage = "";
        private bool statusIsError;
        private string lastRefreshClock = "—";
        private float lastContentHeight = 1400f;
        private Vector2 scroll;
        private bool hasLoaded;
        private Game? boundGame;

        public Window_CraftPerformance(int craftId)
        {
            this.craftId = craftId;
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            doCloseX = true;
            absorbInputAroundWindow = true;
            preventCameraMotion = true;
            resizeable = false;
        }

        public override Vector2 InitialSize =>
            new(Mathf.Min(WindowWidth, UI.screenWidth - 32f), Mathf.Min(WindowHeight, UI.screenHeight - 32f));

        public override void PreOpen()
        {
            base.PreOpen();
            Refresh();
        }

        private void Refresh()
        {
            boundGame = Current.Game;
            hasLoaded = true;
            forecast = null;
            refreshNotes.Clear();
            cachedAssumptions.Clear();
            cachedBlockers.Clear();
            cachedExtraKeys.Clear();
            cachedGroups.Clear();
            statusMessage = "";
            statusIsError = false;
            lastContentHeight = 1400f;
            lastRefreshClock = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            craftName = "";
            mapId = -1;
            if (Current.Game == null)
            {
                statusMessage = "当前没有进行中的游戏。";
                statusIsError = true;
                return;
            }
            if (!CraftPerformanceService.TryResolveCraft(craftId, out CraftRecord? craft, out _, out string reason))
            {
                statusMessage = reason;
                statusIsError = true;
                return;
            }
            craftName = string.IsNullOrEmpty(craft!.name) ? "未命名舰船" : craft.name;
            craftKind = craft.kind;
            mapId = craft.mapId;
            forecast = CraftPerformanceService.Forecast(craftId, null, refreshNotes);
            if (forecast == null)
            {
                statusMessage = "性能汇总未返回结果。";
                statusIsError = true;
                return;
            }
            RebuildCaches(forecast);
        }

        private void RebuildCaches(CraftPerformanceForecast data)
        {
            // 假设/不可算原因：两张快照各自汇总；服务层的读取说明已追加在 assumptions 里，这里统一去重。
            AddUniqueRange(cachedAssumptions, data.current.assumptions);
            AddUniqueRange(cachedAssumptions, data.projected.assumptions);
            AddUniqueRange(cachedBlockers, data.current.blockers);
            AddUniqueRange(cachedBlockers, data.projected.blockers);
            if (data.current.available && !string.IsNullOrEmpty(data.current.deltaVAssumption))
                AddUnique(cachedAssumptions, "Δv 口径（当前）：" + data.current.deltaVAssumption);
            if (data.projected.available && !string.IsNullOrEmpty(data.projected.deltaVAssumption))
                AddUnique(cachedAssumptions, "Δv 口径（预计）：" + data.projected.deltaVAssumption);

            foreach (KeyValuePair<string, double> kv in data.current.extraMetrics) AddUnique(cachedExtraKeys, kv.Key);
            foreach (KeyValuePair<string, double> kv in data.projected.extraMetrics) AddUnique(cachedExtraKeys, kv.Key);
            cachedExtraKeys.Sort(StringComparer.Ordinal);

            for (int i = 0; i < SourceOrder.Length; i++)
            {
                PerformanceSourceKind kind = SourceOrder[i];
                SourceGroup? group = null;
                for (int j = 0; j < data.selected.Count; j++)
                {
                    PerformanceContribution? c = data.selected[j];
                    if (c == null || c.kind != kind) continue;
                    if (group == null)
                    {
                        group = new SourceGroup { kind = kind, title = SourceKindLabel(kind) };
                        cachedGroups.Add(group);
                    }
                    group.items.Add(c);
                }
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            // Text.* 是全局静态状态：本窗口画完必须还原，否则帧末会触发
            // “Word wrap was false at end of frame.”（Text.StartOfOnGUI 的检查）。
            bool previousWordWrap = Text.WordWrap;
            GameFont previousFont = Text.Font;
            TextAnchor previousAnchor = Text.Anchor;
            try
            {
                DoWindowContentsCore(inRect);
            }
            finally
            {
                Text.WordWrap = previousWordWrap;
                Text.Font = previousFont;
                Text.Anchor = previousAnchor;
            }
        }

        private void DoWindowContentsCore(Rect inRect)
        {
            if (!hasLoaded || !ReferenceEquals(boundGame, Current.Game)) Refresh();
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = false;
            GUI.color = Color.white;

            float y = 0f;
            Text.Font = GameFont.Medium;
            string title = string.IsNullOrEmpty(craftName)
                ? "预计完工性能 — #" + craftId
                : "预计完工性能 — " + craftName + " #" + craftId;
            Widgets.Label(new Rect(0f, y, inRect.width - 220f, 30f), title);
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(inRect.width - 200f, y + 2f, 90f, 26f), "刷新")) Refresh();
            if (Widgets.ButtonText(new Rect(inRect.width - 104f, y + 2f, 90f, 26f), "关闭"))
            {
                Close();
                return;
            }
            y += 32f;

            string meta = StatusIsErrorOrMissing()
                ? "船号 #" + craftId + " · 上次刷新 " + lastRefreshClock
                : "船号 #" + craftId + " · " + KindLabel(craftKind) + " · 地图 #" + mapId + " · 上次刷新 " + lastRefreshClock;
            DrawTextLine(new Rect(0f, y, inRect.width, 20f), meta, MutedColor);
            y += 24f;

            if (statusIsError || forecast == null)
            {
                float wrapW = Mathf.Max(120f, inRect.width - 16f);
                DrawWrapped(new Rect(0f, y, inRect.width, 0f), ref y, statusMessage, ErrorColor, wrapW);
                DrawWrapped(new Rect(0f, y, inRect.width, 0f), ref y,
                    "舰船尚未进入已加载的地图。入图后可刷新。", MutedColor, wrapW);
                return;
            }

            float viewHeight = Mathf.Max(80f, inRect.height - y - 4f);
            float contentWidth = Mathf.Max(200f, inRect.width - 18f);
            Widgets.BeginScrollView(new Rect(0f, y, inRect.width, viewHeight), ref scroll,
                new Rect(0f, 0f, contentWidth, Mathf.Max(lastContentHeight, 120f)));
            float cy = 0f;
            DrawContent(contentWidth, ref cy);
            lastContentHeight = Mathf.Max(cy + 8f, 120f);
            Widgets.EndScrollView();
        }

        private bool StatusIsErrorOrMissing() => statusIsError || forecast == null;

        private void DrawContent(float width, ref float y)
        {
            CraftPerformanceForecast data = forecast!;
            PerformanceSnapshot current = data.current;
            PerformanceSnapshot projected = data.projected;

            // ── 可用性/不可算提示 ──
            if (!current.available)
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "当前（只计已完工实物）：" + SafeText(current.unavailableReason, "尚无可汇总的实物输入。"), WarnColor, width);
            if (!projected.available)
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "预计完工：" + SafeText(projected.unavailableReason, "尚无可汇总的蓝图/设计输入。"), WarnColor, width);
            DrawWrapped(new Rect(0f, y, width, 0f), ref y,
                "只读预测：不消耗材料、不生成蓝图/物品、不激活设备、不修改归属；未承重处设备仍由原版放置规则拒绝。", MutedColor, width);

            // ── 指标表：当前 vs 预计完工 ──
            DrawSectionTitle(width, ref y, "性能指标（当前 vs 预计完工）");
            DrawMetricHeader(width, ref y);
            DrawMetricRow(width, ref y, "总质量", current, projected, s => FormatMass(s.totalMassKg));
            DrawMetricRow(width, ref y, "· 干质量", current, projected, s => FormatMass(s.dryMassKg));
            DrawMetricRow(width, ref y, "· 推进剂", current, projected, s => FormatMass(s.propellantMassKg));
            DrawMetricRow(width, ref y, "推力", current, projected, s => FormatForce(s.thrustNewtons));
            DrawMetricRow(width, ref y, "加速度", current, projected, s => FormatAccel(s.accelerationMps2));
            DrawMetricRow(width, ref y, "Δv", current, projected, s => s.deltaVAvailable ? FormatDeltaV(s.deltaV) : "不可算");
            DrawMetricRow(width, ref y, "供电", current, projected, s => FormatPower(s.powerSupplyWatts));
            DrawMetricRow(width, ref y, "耗电", current, projected, s => FormatPower(s.powerDrawWatts));
            DrawMetricRow(width, ref y, "电力余额", current, projected, s => FormatPower(s.powerBalanceWatts), s => s.powerBalanceWatts < -1e-3f ? ErrorColor : (s.powerBalanceWatts > 1e-3f ? GoodColor : Color.white));
            DrawMetricRow(width, ref y, "乘员容量", current, projected, s => s.crewCapacity.ToString("0.#", CultureInfo.InvariantCulture) + " 人");
            for (int i = 0; i < cachedExtraKeys.Count; i++)
            {
                string key = cachedExtraKeys[i];
                DrawMetricRow(width, ref y, "扩展：" + key, current, projected, s =>
                {
                    if (s.extraMetrics.TryGetValue(key, out double value)) return value.ToString("0.###", CultureInfo.InvariantCulture);
                    return "—";
                });
            }
            if (cachedExtraKeys.Count == 0)
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "扩展指标：暂无子模组注册（可通过 CraftPerformanceRegistry.RegisterExtension / RegisterProvider 添加）。", MutedColor, width);

            // ── 假设与不可算原因 ──
            DrawSectionTitle(width, ref y, "假设与不可算原因");
            if (cachedBlockers.Count > 0)
            {
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "不可算/阻塞原因：", ErrorColor, width);
                DrawWrappedList(new Rect(0f, y, width, 0f), ref y, cachedBlockers, ErrorColor, width);
            }
            if (cachedAssumptions.Count > 0)
            {
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "假设与说明：", WarnColor, width);
                DrawWrappedList(new Rect(0f, y, width, 0f), ref y, cachedAssumptions, Color.white, width);
            }
            if (cachedBlockers.Count == 0 && cachedAssumptions.Count == 0)
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "（无额外假设或不可算原因）", MutedColor, width);

            // ── 来源明细 ──
            DrawSectionTitle(width, ref y, "来源明细（计入 " + data.selected.Count + " 项；被更高确定性来源替换 " + data.suppressed.Count + " 项）");
            if (data.selected.Count == 0)
                DrawWrapped(new Rect(0f, y, width, 0f), ref y, "（没有可计入的实物、蓝图、框架或外部 Part）", MutedColor, width);
            else
            {
                DrawSourceHeader(width, ref y);
                for (int g = 0; g < cachedGroups.Count; g++)
                {
                    SourceGroup group = cachedGroups[g];
                    DrawTextLine(new Rect(0f, y, width, 20f), group.title + "（" + group.items.Count + "）", HeaderColor);
                    y += 21f;
                    for (int i = 0; i < group.items.Count; i++)
                        DrawSourceRow(width, ref y, group.items[i]);
                }
            }
            if (data.suppressed.Count > 0)
            {
                DrawTextLine(new Rect(0f, y + 4f, width, 20f), "被替换（同一计划键只计最确定项，未重复计入）：", MutedColor);
                y += 24f;
                for (int i = 0; i < data.suppressed.Count; i++)
                {
                    PerformanceContribution? c = data.suppressed[i];
                    if (c == null) continue;
                    string line = "· " + SourceKindLabel(c.kind) + " · " + SafeText(c.label, c.defName) + " · " + c.planKey;
                    DrawTextLine(new Rect(0f, y, width, 18f), line, MutedColor, GameFont.Tiny);
                    y += 18f;
                }
            }
            y += 8f;
        }

        private static void DrawMetricHeader(float width, ref float y)
        {
            float h = 22f;
            var col1 = width * 0.32f;
            var col2 = width * 0.34f;
            var col3 = width - col1 - col2;
            Widgets.DrawBoxSolid(new Rect(0f, y, width, h), new Color(1f, 1f, 1f, 0.07f));
            DrawTextLine(new Rect(4f, y + 2f, col1 - 8f, h), "指标", MutedColor);
            DrawTextLine(new Rect(col1, y + 2f, col2 - 8f, h), "当前（已完工实物）", MutedColor);
            DrawTextLine(new Rect(col1 + col2, y + 2f, col3 - 8f, h), "预计完工", MutedColor);
            y += h;
        }

        private static void DrawMetricRow(float width, ref float y, string label, PerformanceSnapshot current,
            PerformanceSnapshot projected, Func<PerformanceSnapshot, string> format, Func<PerformanceSnapshot, Color>? colorForProjected = null)
        {
            float h = MetricRowH;
            var col1 = width * 0.32f;
            var col2 = width * 0.34f;
            var col3 = width - col1 - col2;
            if (((int)(y / h)) % 2 == 0) Widgets.DrawBoxSolid(new Rect(0f, y, width, h), RowTint);
            DrawTextLine(new Rect(4f, y + 2f, col1 - 8f, h), label, Color.white);
            string currentText = current.available ? format(current) : "—";
            string projectedText = projected.available ? format(projected) : "—";
            DrawTextLine(new Rect(col1, y + 2f, col2 - 8f, h), currentText, Color.white);
            Color projectedColor = colorForProjected != null ? colorForProjected(projected) : ProjectedColor;
            if (!projected.available) projectedColor = MutedColor;
            DrawTextLine(new Rect(col1 + col2, y + 2f, col3 - 8f, h), projectedText, projectedColor);
            y += h;
        }

        private static void DrawSourceHeader(float width, ref float y)
        {
            float h = 20f;
            Widgets.DrawBoxSolid(new Rect(0f, y, width, h), new Color(1f, 1f, 1f, 0.07f));
            float[] cols = SourceColumns(width);
            string[] headers = { "名称", "计划键", "干重 kg", "推进剂 kg", "推力 N", "供电/耗电 W", "乘员", "标记" };
            for (int i = 0; i < headers.Length && i < cols.Length; i++)
                DrawTextLine(new Rect(cols[i], y + 2f, colWidth(width, cols, i) - 4f, h), headers[i], MutedColor, GameFont.Tiny);
            y += h;
        }

        private static void DrawSourceRow(float width, ref float y, PerformanceContribution c)
        {
            float h = SourceRowH;
            if (((int)(y / h)) % 2 == 0) Widgets.DrawBoxSolid(new Rect(0f, y, width, h), RowTint);
            float[] cols = SourceColumns(width);
            string power = c.powerSupplyWatts > 0f || c.powerDrawWatts > 0f
                ? FormatWatts(c.powerSupplyWatts) + "/" + FormatWatts(c.powerDrawWatts)
                : "—";
            string flags = "";
            if (c.blockers != null && c.blockers.Count > 0) flags = "缺输入";
            else if (c.incomplete) flags = "假设";
            string[] cells =
            {
                SafeText(c.label, c.defName),
                c.planKey,
                c.dryMassKg.ToString("0.#", CultureInfo.InvariantCulture),
                c.propellantMassKg > 0f ? c.propellantMassKg.ToString("0.#", CultureInfo.InvariantCulture) : "—",
                c.thrustNewtons > 0f ? c.thrustNewtons.ToString("0.#", CultureInfo.InvariantCulture) : "—",
                power,
                c.crewCapacity > 0f ? c.crewCapacity.ToString("0.#", CultureInfo.InvariantCulture) : "—",
                flags
            };
            for (int i = 0; i < cells.Length && i < cols.Length; i++)
            {
                Color color = i == 7 && flags == "缺输入" ? ErrorColor : (i == 7 && flags == "假设" ? WarnColor : Color.white);
                DrawTextLine(new Rect(cols[i], y + 2f, colWidth(width, cols, i) - 4f, h), cells[i], color, GameFont.Tiny);
            }
            y += h;
        }

        /// <summary>来源表列左边界（比例 × 宽度）；与 SourceHeader/DrawSourceRow 共用，避免两处漂移。</summary>
        private static float[] SourceColumns(float width)
        {
            float[] fractions = { 0f, 0.24f, 0.46f, 0.55f, 0.64f, 0.73f, 0.87f, 0.92f };
            var cols = new float[fractions.Length];
            for (int i = 0; i < fractions.Length; i++) cols[i] = width * fractions[i];
            return cols;
        }

        private static float colWidth(float width, float[] cols, int index)
        {
            float start = cols[index];
            float end = index + 1 < cols.Length ? cols[index + 1] : width;
            return end - start;
        }

        private static void DrawSectionTitle(float width, ref float y, string text)
        {
            y += 6f;
            DrawTextLine(new Rect(0f, y, width, 22f), text, HeaderColor);
            y += 22f;
            Widgets.DrawLineHorizontal(0f, y, width);
            y += 4f;
        }

        private static void DrawTextLine(Rect rect, string text, Color color, GameFont font = GameFont.Small)
        {
            if (string.IsNullOrEmpty(text)) return;
            Color old = GUI.color;
            GameFont oldFont = Text.Font;
            bool oldWrap = Text.WordWrap;
            GUI.color = color;
            Text.Font = font;
            Text.WordWrap = false;
            Widgets.Label(rect, text);
            Text.WordWrap = oldWrap;
            Text.Font = oldFont;
            GUI.color = old;
        }

        private static void DrawWrapped(Rect area, ref float y, string text, Color color, float width)
        {
            if (string.IsNullOrEmpty(text)) return;
            Color old = GUI.color;
            GameFont oldFont = Text.Font;
            bool oldWrap = Text.WordWrap;
            GUI.color = color;
            Text.Font = GameFont.Small;
            Text.WordWrap = true;
            float h = Mathf.Max(18f, Text.CalcHeight(text, Mathf.Max(60f, width - 8f)));
            Widgets.Label(new Rect(area.x + 4f, y, Mathf.Max(60f, width - 8f), h), text);
            Text.WordWrap = oldWrap;
            Text.Font = oldFont;
            GUI.color = old;
            y += h + 4f;
        }

        private static void DrawWrappedList(Rect area, ref float y, List<string> items, Color color, float width)
        {
            for (int i = 0; i < items.Count; i++)
                DrawWrapped(area, ref y, "· " + items[i], color, width);
        }

        private static void AddUnique(List<string> list, string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < list.Count; i++) if (list[i] == text) return;
            list.Add(text!);
        }

        private static void AddUniqueRange(List<string> target, List<string>? source)
        {
            if (source == null) return;
            for (int i = 0; i < source.Count; i++) AddUnique(target, source[i]);
        }

        private static string SafeText(string? text, string fallback)
            => string.IsNullOrEmpty(text) ? (fallback ?? "") : text!;

        private static string SourceKindLabel(PerformanceSourceKind kind) => kind switch
        {
            PerformanceSourceKind.InstalledBuilding => "已建成建筑",
            PerformanceSourceKind.InstalledPart => "已安装 Part",
            PerformanceSourceKind.Frame => "施工框架",
            PerformanceSourceKind.Blueprint => "蓝图",
            PerformanceSourceKind.PlannedExternalPart => "外部设计 Part",
            _ => kind.ToString()
        };

        private static string KindLabel(CraftKind kind) => kind switch
        {
            CraftKind.Station => "空间站",
            CraftKind.Ship => "飞船",
            CraftKind.LaunchVehicle => "运载器",
            CraftKind.Payload => "载荷",
            CraftKind.RocketStack => "整箭",
            _ => kind.ToString()
        };

        private static string FormatMass(float kg)
        {
            if (Mathf.Abs(kg) >= 1000f) return (kg / 1000f).ToString("0.##", CultureInfo.InvariantCulture) + " t";
            return kg.ToString("0.#", CultureInfo.InvariantCulture) + " kg";
        }

        private static string FormatForce(float newtons)
        {
            float abs = Mathf.Abs(newtons);
            if (abs >= 1e6f) return (newtons / 1e6f).ToString("0.##", CultureInfo.InvariantCulture) + " MN";
            if (abs >= 1e3f) return (newtons / 1e3f).ToString("0.##", CultureInfo.InvariantCulture) + " kN";
            return newtons.ToString("0.#", CultureInfo.InvariantCulture) + " N";
        }

        private static string FormatAccel(float accel)
            => accel.ToString("0.###", CultureInfo.InvariantCulture) + " m/s²";

        private static string FormatDeltaV(float dv)
        {
            if (Mathf.Abs(dv) >= 1000f) return (dv / 1000f).ToString("0.##", CultureInfo.InvariantCulture) + " km/s";
            return dv.ToString("0.#", CultureInfo.InvariantCulture) + " m/s";
        }

        private static string FormatPower(float watts)
        {
            float abs = Mathf.Abs(watts);
            if (abs >= 1e6f) return (watts / 1e6f).ToString("0.##", CultureInfo.InvariantCulture) + " MW";
            if (abs >= 1e3f) return (watts / 1e3f).ToString("0.##", CultureInfo.InvariantCulture) + " kW";
            return watts.ToString("0.#", CultureInfo.InvariantCulture) + " W";
        }

        private static string FormatWatts(float watts)
        {
            float abs = Mathf.Abs(watts);
            if (abs >= 1e6f) return (watts / 1e6f).ToString("0.##", CultureInfo.InvariantCulture) + "M";
            if (abs >= 1e3f) return (watts / 1e3f).ToString("0.##", CultureInfo.InvariantCulture) + "k";
            return watts.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
