using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using PioneerFramework.Ships.Presentation;
using NVec = System.Numerics.Vector3;
using NQuat = System.Numerics.Quaternion;
using NVec2 = System.Numerics.Vector2;
using UVec = UnityEngine.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 子模组/订单/施工系统 → 外部件显示反馈的扩展点。返回 Conflict/Working 等位即可让地图上的件出现对应轮廓；
    /// 返回变化后调用 <see cref="ShipMapViewService.Refresh"/> 让快照立即重读（否则每 15 帧自动重扫一次）。
    /// 必须主线程、快速、不抛异常（异常会被吞并只记一次日志）。
    /// </summary>
    public interface IShipExteriorStateProvider
    {
        ShipPartVisualFlags GetVisualFlags(int craftId, PartPlacement part);
    }

    /// <summary>
    /// 地图外显示/镜头/拾取/聚焦的统一运行时入口（GameComponent 驱动；UI/订单/调试菜单只调这里）。
    ///
    /// 边界（交接稿 §4.2 / 本工作项要求）：
    /// · 只处理当前地图上 CraftRecord.installedParts；不创建 Thing、不扩 Map、不加可走格、不建额外 Map。
    /// · 镜头放宽只发生在当前地图存在“当前视图下可见的外部件”时；其余情况严格返回原版 CameraDriver clamps。
    /// · 拾取只命中当前视图可见的已安装件；未命中绝不消费事件；隐藏件/施工目标不拦截输入。
    /// · 所有入口对 Current.Game / Find.CurrentMap / CameraDriver 判空并吞异常记日志，禁止把异常抛进原版循环。
    /// · 切图/回主菜单/读档时由 SyncMap 清快照与瞬态；地图切换后若新图不放宽镜头，会把越界 rootPos 夹回地图内。
    /// </summary>
    public static class ShipMapViewService
    {
        internal static readonly ShipViewState State = new();
        internal static readonly List<ShipExteriorPart> Parts = new();
        internal static readonly List<int> DrawOrder = new();

        internal static int SnapshotMapSizeX;
        internal static int SnapshotMapSizeZ;

        private static Game? boundGame;
        private static Map? boundMap;
        private static bool snapshotDirty = true;
        private static int lastCheckFrame = -999;
        private static bool hasFingerprint;
        private static int lastFingerprint;

        private static ShipPartKey lastNotifiedSelection = ShipPartKey.None;

        private static readonly List<IShipExteriorStateProvider> providers = new();
        private static bool providerErrorLogged;

        // 切图恢复相机时读 rootPos 本体（而非 camera.transform：SetRootPosAndSize 的 Apply 可能延后一帧，transform 还是旧图位置）。
        private static AccessTools.FieldRef<CameraDriver, UVec>? rootPosRef;
        private static bool rootPosRefFailed;

        // 订单定位用的设计目标（未安装件）：只显示轮廓、不可拾取；随聚焦清除/安装完成自动消失。
        private static bool ghostActive;
        private static int ghostCraftId = -1;
        private static string ghostInstanceId = "";

        private static readonly CraftPartShapeLookup ShapeLookup = CraftPartCatalog.TryLookup;

        // ── 公开状态 ───────────────────────────────────────────────

        /// <summary>当前地图的外部件快照（含当前视图下隐藏的件与施工目标；只读）。</summary>
        public static IReadOnlyList<ShipExteriorPart> CurrentParts => Parts;

        public static ShipViewMode Mode => State.Mode;
        public static bool IsEnabled => State.Enabled;
        public static int FocusCraftId => State.FocusCraftId;
        public static float SectionHeight => State.SectionHeight;
        public static ShipPartKey SelectedKey => State.Selected;
        public static ShipPartKey HoveredKey => State.Hovered;
        public static ShipPartKey HudHoveredKey => State.HudHovered;
        public static IReadOnlyList<ShipPartKey> CandidateKeys => State.Candidates;
        public static int CandidateCursor => State.CandidateCursor;
        public static bool HasExteriorParts => Parts.Count > 0;

        /// <summary>当前选中的外部件（未安装的设计目标 installed=false）。选中件被移除/隐藏/切图后为 null。</summary>
        public static ShipPartSelection? SelectedPart
        {
            get
            {
                EnsureBoundMap();
                int index = FindPartIndex(State.Selected.craftId, State.Selected.instanceId);
                if (index < 0) return null;
                return ShipPartSelection.FromPart(Parts[index]);
            }
        }

        /// <summary>选择变化回调（点击/循环/HUD/订单定位/切图清空都会触发）。参数为 null 表示取消选择。</summary>
        public static event Action<ShipPartSelection?>? SelectionChanged;

        /// <summary>视图模式变化回调（供子模组 HUD/调试面板同步）。</summary>
        public static event Action<ShipViewMode>? ModeChanged;

        /// <summary>注册显示反馈提供器（Conflict/Working 等）。可重复注册；同一实例只保留一份。</summary>
        public static void RegisterStateProvider(IShipExteriorStateProvider? provider)
        {
            if (provider == null || providers.Contains(provider)) return;
            providers.Add(provider);
        }

        public static void UnregisterStateProvider(IShipExteriorStateProvider? provider)
        {
            if (provider != null) providers.Remove(provider);
        }

        public static void ClearStateProviders()
        {
            providers.Clear();
            Refresh();
        }

        // ── 公开 API（UI / 订单 / 调试）──────────────────────────────

        /// <summary>强制重读 CraftRegistry（安装/卸载/归属变化后调用）；不改视图模式与聚焦。</summary>
        public static void Refresh()
        {
            try
            {
                SyncMap();
                snapshotDirty = true;
                hasFingerprint = false;
                if (boundMap != null && Current.Game != null) RebuildSnapshot();
                RaiseSelectionChanged();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.Refresh failed: " + ex, 0x5E1101);
            }
        }

        /// <summary>切换视图模式。只影响显示与拾取，不改物理/碰撞/设备运行。</summary>
        public static void SetMode(ShipViewMode mode)
        {
            try
            {
                SyncMap();
                if (State.Mode == mode) return;
                State.Mode = mode;
                State.Hovered = ShipPartKey.None;
                State.HudHovered = ShipPartKey.None;
                bool changed = State.Validate(Parts);
                RestoreCameraRootIfVanilla();
                if (changed) RaiseSelectionChanged();
                try { ModeChanged?.Invoke(mode); } catch (Exception ex) { Log.ErrorOnce("[PFL Ships] ModeChanged handler failed: " + ex, 0x5E1102); }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.SetMode failed: " + ex, 0x5E1103);
            }
        }

        public static ShipViewMode GetMode() => State.Mode;

        /// <summary>隐藏/显示外部件（关闭视图）。关闭后不绘制、不拾取、不放宽镜头，并把越界相机夹回地图内。</summary>
        public static void SetEnabled(bool enabled)
        {
            try
            {
                SyncMap();
                if (State.Enabled == enabled) return;
                State.Enabled = enabled;
                if (!enabled)
                {
                    State.ClearSelection();
                    State.Hovered = ShipPartKey.None;
                    State.HudHovered = ShipPartKey.None;
                    DropGhostAndRebuild();
                    RaiseSelectionChanged();
                    RestoreCameraRootIfVanilla();
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.SetEnabled failed: " + ex, 0x5E1104);
            }
        }

        /// <summary>剖切高度（米，相对甲板基准）。只影响 Section 模式的显示/拾取过滤。</summary>
        public static void SetSectionHeight(float height)
        {
            try
            {
                SyncMap();
                ShipMapViewCore.SectionRange(Parts, out float min, out float max);
                float clamped = Mathf.Clamp(height, min, max);
                if (Mathf.Abs(State.SectionHeight - clamped) < 0.0001f) return;
                State.SectionHeight = clamped;
                State.Hovered = ShipPartKey.None;
                if (State.Validate(Parts)) RaiseSelectionChanged();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.SetSectionHeight failed: " + ex, 0x5E1105);
            }
        }

        public static void GetSectionRange(out float min, out float max)
        {
            EnsureBoundMap();
            ShipMapViewCore.SectionRange(Parts, out min, out max);
        }

        /// <summary>聚焦某艘船：淡化别船遮挡部分；拾取优先本船，点别船则自动切换聚焦。返回 false = 该船不在当前地图/没有外部件。</summary>
        public static bool FocusCraft(int craftId)
        {
            try
            {
                SyncMap();
                EnsureForInteraction();
                if (boundMap == null || craftId < 0) return false;
                CraftRecord? record = CraftRegistry.Instance?.Get(craftId);
                if (record == null || record.mapId != boundMap.uniqueID) return false;
                if (!HasPartsForCraft(craftId)) return false;

                DropGhostAndRebuild();
                State.FocusCraftId = craftId;
                State.Hovered = ShipPartKey.None;
                // 当前模式下本船全部不可见时切到完整外观，保证聚焦能看见目标。
                bool anyVisible = false;
                for (int i = 0; i < Parts.Count; i++)
                {
                    if (Parts[i].craftId == craftId && ShipMapViewCore.IsVisible(Parts[i], State.Mode, State.SectionHeight))
                    {
                        anyVisible = true;
                        break;
                    }
                }
                if (!anyVisible) State.Mode = ShipViewMode.Exterior;

                // 把镜头移到该船外部件包围盒中心（没有件时回到船体原点）。
                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
                for (int i = 0; i < Parts.Count; i++)
                {
                    if (Parts[i].craftId != craftId) continue;
                    if (Parts[i].center.X < minX) minX = Parts[i].center.X;
                    if (Parts[i].center.X > maxX) maxX = Parts[i].center.X;
                    if (Parts[i].center.Z < minZ) minZ = Parts[i].center.Z;
                    if (Parts[i].center.Z > maxZ) maxZ = Parts[i].center.Z;
                }
                if (!float.IsInfinity(minX))
                    JumpCameraTo((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
                else
                    JumpCameraTo(record.originX, record.originZ);

                State.Validate(Parts);
                RaiseSelectionChanged();
                try { ModeChanged?.Invoke(State.Mode); } catch { /* 子模组回调异常不影响主流程 */ }
                return State.FocusCraftId == craftId;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.FocusCraft failed: " + ex, 0x5E1106);
                return false;
            }
        }

        /// <summary>清除聚焦（保留选择）。</summary>
        public static void ClearFocus()
        {
            try
            {
                SyncMap();
                if (State.FocusCraftId < 0 && !ghostActive) return;
                State.FocusCraftId = -1;
                DropGhostAndRebuild();
                State.Hovered = ShipPartKey.None;
                State.Validate(Parts);
                RaiseSelectionChanged();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.ClearFocus failed: " + ex, 0x5E1107);
            }
        }

        /// <summary>
        /// 订单/船坞“定位目标”：已安装件直接选中并移镜头；未安装的设计件用施工目标轮廓显示（不可拾取）并移镜头。
        /// 目标在当前模式下不可见时自动切到完整外观。返回 false = 当前地图找不到该船/该件。
        /// </summary>
        public static bool FocusOrderItem(int craftId, string partInstanceId)
        {
            try
            {
                SyncMap();
                EnsureForInteraction();
                if (boundMap == null || craftId < 0 || string.IsNullOrEmpty(partInstanceId)) return false;
                CraftRecord? record = CraftRegistry.Instance?.Get(craftId);
                if (record == null || record.mapId != boundMap.uniqueID) return false;

                // 旧施工目标若指向别处：先清掉并重建，避免残留轮廓。
                if (ghostActive && (ghostCraftId != craftId || !string.Equals(ghostInstanceId, partInstanceId, StringComparison.Ordinal)))
                {
                    ClearGhost();
                    RebuildSnapshot();
                }

                int index = FindPartIndex(craftId, partInstanceId);
                if (index < 0)
                {
                    // AppendGhost 要求 FocusCraftId 已指向目标船；先建施工目标，成功后再设聚焦并重建。
                    if (!ActivateGhost(record, partInstanceId)) return false;
                    State.FocusCraftId = craftId;
                    RebuildSnapshot();
                    index = FindPartIndex(craftId, partInstanceId);
                    if (index < 0)
                    {
                        ClearGhost();
                        return false;
                    }
                }
                ShipExteriorPart part = Parts[index];
                State.FocusCraftId = craftId;
                State.Hovered = ShipPartKey.None;
                State.HudHovered = ShipPartKey.None;
                // 目标被当前模式/剖切隐藏 → 切到完整外观（施工目标恒可见，不改模式）。
                if (part.installed && !ShipMapViewCore.IsVisible(part, State.Mode, State.SectionHeight))
                    State.Mode = ShipViewMode.Exterior;
                State.Selected = new ShipPartKey(craftId, part.instanceId);
                State.Candidates.Clear();
                State.CandidateCursor = -1;
                State.HasLastClick = false;
                State.Validate(Parts);
                JumpCameraTo(part.center.X, part.center.Z);
                RaiseSelectionChanged();
                try { ModeChanged?.Invoke(State.Mode); } catch { /* ignore */ }
                return State.Selected == new ShipPartKey(craftId, part.instanceId);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.FocusOrderItem failed: " + ex, 0x5E1108);
                return false;
            }
        }

        /// <summary>脚本/UI 选中某个外部件（不移动镜头）。隐藏件会被切到可见模式；返回 false = 当前地图没有该件。</summary>
        public static bool SelectPart(int craftId, string partInstanceId)
        {
            try
            {
                SyncMap();
                EnsureForInteraction();
                int index = FindPartIndex(craftId, partInstanceId);
                if (index < 0) return false;
                ShipExteriorPart part = Parts[index];
                if (part.installed && !ShipMapViewCore.IsVisible(part, State.Mode, State.SectionHeight))
                    State.Mode = ShipViewMode.Exterior;
                State.Selected = new ShipPartKey(craftId, part.instanceId);
                State.Candidates.Clear();
                State.CandidateCursor = -1;
                State.HasLastClick = false;
                State.Validate(Parts);
                RaiseSelectionChanged();
                return State.Selected == new ShipPartKey(craftId, part.instanceId);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.SelectPart failed: " + ex, 0x5E1109);
                return false;
            }
        }

        /// <summary>取消外部件选择（不影响原版选择器/设计ator）。</summary>
        public static void ClearSelection()
        {
            try
            {
                if (!State.Selected.IsValid && State.Candidates.Count == 0) return;
                State.ClearSelection();
                State.HudHovered = ShipPartKey.None;
                RaiseSelectionChanged();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.ClearSelection failed: " + ex, 0x5E110A);
            }
        }

        /// <summary>HUD 候选行点击：直接选中该候选。</summary>
        public static bool SelectCandidate(int index)
        {
            try
            {
                SyncMap();
                if (!State.SelectCandidate(Parts, index)) return false;
                State.HudHovered = ShipPartKey.None;
                RaiseSelectionChanged();
                return true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.SelectCandidate failed: " + ex, 0x5E110B);
                return false;
            }
        }

        /// <summary>HUD 候选行悬停高亮（index &lt; 0 清除）。</summary>
        public static void SetHudHover(int index)
        {
            if (index >= 0 && index < State.Candidates.Count) State.HudHovered = State.Candidates[index];
            else State.HudHovered = ShipPartKey.None;
        }

        /// <summary>按 (craftId, instanceId) 取当前快照中的外部件（含施工目标）。</summary>
        public static bool TryGetPart(int craftId, string instanceId, out ShipExteriorPart part)
        {
            int index = FindPartIndex(craftId, instanceId);
            if (index < 0)
            {
                part = default;
                return false;
            }
            part = Parts[index];
            return true;
        }

        /// <summary>调试菜单/验收用状态摘要（不分配大量对象）。</summary>
        public static string DescribeState()
        {
            try
            {
                SyncMap();
                ShipCameraBounds b = ComputeBounds();
                return $"ShipMapView mode={State.Mode} enabled={State.Enabled} parts={Parts.Count} visible={b.visibleParts} "
                    + $"widened={b.widened} focus={State.FocusCraftId} selected={State.Selected} candidates={State.Candidates.Count} "
                    + $"section={State.SectionHeight:F2} map={(boundMap != null ? boundMap.uniqueID : -1)}";
            }
            catch (Exception ex)
            {
                return "ShipMapView <error: " + ex.Message + ">";
            }
        }

        public static ShipCameraBounds GetCameraBounds()
        {
            try
            {
                SyncMap();
                return ComputeBounds();
            }
            catch
            {
                return default;
            }
        }

        // ── 帧循环/输入/镜头入口（由 GameComponent 与 Harmony 补丁调用）─────

        /// <summary>每帧由 ShipExteriorViewComponent.GameComponentUpdate 调用：切图同步、按需重建快照。</summary>
        public static void OnFrameUpdate()
        {
            bool changed = SyncMap();
            if (changed) RestoreCameraRootIfVanilla();
            TickSnapshot();
            RaiseSelectionChanged();
        }

        /// <summary>原版 MapInterface.HandleLowPriorityInput 的 prefix 调用：处理 HUD 之外的地图点击拾取。</summary>
        public static void HandleLowPriorityInput()
        {
            try
            {
                if (!State.Enabled || Parts.Count == 0 || !CanRender()) return;
                Event? e = Event.current;
                if (e == null || e.type != EventType.MouseDown || e.button != 0) return;
                if (e.clickCount < 1) return;
                if (Find.DesignatorManager?.SelectedDesignator != null) return;
                if (Find.Targeter != null && Find.Targeter.IsTargeting) return;
                if (Find.WindowStack != null && Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted) != null) return;
                // 鼠标在 HUD 面板上：属于 HUD 的点击（按钮/滑块/候选行已在 GameComponentOnGUI 处理），不透传到地图拾取。
                if (ShipExteriorHud.PanelRect.Contains(e.mousePosition)) return;
                if (Find.UIRoot?.screenshotMode?.FiltersCurrentEvent == true) return;
                // 只在真正可能命中时才检查快照新鲜度（避免每次 OnGUI 事件都扫注册表）。
                EnsureForInteraction();
                CameraDriver? driver = Find.CameraDriver;
                Camera? cam = driver?.MyCamera;
                if (cam == null) return;

                // GUI 坐标（左上原点、已乘 UIScale）→ 屏幕像素（左下原点，ScreenPointToRay 口径）。
                float uiScale = Prefs.UIScale > 0f ? Prefs.UIScale : 1f;
                Vector2 gui = e.mousePosition;
                var screenPixel = new UVec(gui.x * uiScale, Screen.height - gui.y * uiScale, 0f);
                Ray ray = cam.ScreenPointToRay(screenPixel);
                int oldFocus = State.FocusCraftId;
                bool consumed = State.Click(Parts, ToN(ray.origin), ToN(ray.direction), new NVec2(gui.x, gui.y));
                bool focusCleared = State.SyncFocusAfterClick() || State.FocusCraftId != oldFocus;
                if (focusCleared) DropGhostAndRebuild();
                if (consumed) e.Use(); // 未命中绝不 Use：让原版 Selector/设计ator 正常处理。
                RaiseSelectionChanged();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.HandleLowPriorityInput failed: " + ex, 0x5E110C);
            }
        }

        /// <summary>每帧/HUD 事件更新场景悬停高亮（由 ShipExteriorViewComponent.GameComponentOnGUI 调用）。</summary>
        public static void UpdateHover()
        {
            try
            {
                if (!State.Enabled || Parts.Count == 0 || !CanRender())
                {
                    State.Hovered = ShipPartKey.None;
                    return;
                }
                Event? e = Event.current;
                if (e != null && e.type != EventType.Repaint && e.type != EventType.MouseMove && e.type != EventType.MouseDrag) return;
                if (Find.WindowStack != null && Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted) != null)
                {
                    State.Hovered = ShipPartKey.None;
                    return;
                }
                if (ShipExteriorHud.PanelRect.Contains(UI.MousePositionOnUIInverted))
                {
                    State.Hovered = ShipPartKey.None;
                    return;
                }
                if (Find.DesignatorManager?.SelectedDesignator != null || (Find.Targeter != null && Find.Targeter.IsTargeting))
                {
                    State.Hovered = ShipPartKey.None;
                    return;
                }
                CameraDriver? driver = Find.CameraDriver;
                Camera? cam = driver?.MyCamera;
                if (cam == null)
                {
                    State.Hovered = ShipPartKey.None;
                    return;
                }
                Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                State.UpdateHover(Parts, ToN(ray.origin), ToN(ray.direction));
            }
            catch (Exception ex)
            {
                State.Hovered = ShipPartKey.None;
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.UpdateHover failed: " + ex, 0x5E110D);
            }
        }

        /// <summary>替换 CameraDriver.Update 的 rootPos.x clamp（见 ShipMapCameraPatches 的 transpiler）。</summary>
        public static float WidenX(float value, float vanillaMin, float vanillaMax)
        {
            try
            {
                SyncMap();
                ShipCameraBounds bounds = ComputeBounds();
                return ShipMapViewCore.WidenClampX(value, vanillaMin, vanillaMax, bounds);
            }
            catch
            {
                return Mathf.Clamp(value, vanillaMin, vanillaMax);
            }
        }

        /// <summary>替换 CameraDriver.Update 的 rootPos.z clamp。</summary>
        public static float WidenZ(float value, float vanillaMin, float vanillaMax)
        {
            try
            {
                SyncMap();
                ShipCameraBounds bounds = ComputeBounds();
                return ShipMapViewCore.WidenClampZ(value, vanillaMin, vanillaMax, bounds);
            }
            catch
            {
                return Mathf.Clamp(value, vanillaMin, vanillaMax);
            }
        }

        /// <summary>MapInterface.Notify_SwitchedMap 的 postfix：切图后重同步；新图不放宽镜头时立即把越界 rootPos 夹回地图内。</summary>
        public static void OnMapSwitched()
        {
            try
            {
                SyncMap();
                RestoreCameraRootIfVanilla();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] ShipMapViewService.OnMapSwitched failed: " + ex, 0x5E110E);
            }
        }

        /// <summary>主菜单/读档清理：丢弃快照与瞬态（GameComponent 的 FinalizeInit/LoadedGame 调用）。</summary>
        public static void ResetForGameLoad()
        {
            try
            {
                boundGame = null;
                boundMap = null;
                State.MapId = -1;
                State.ResetTransient();
                Parts.Clear();
                DrawOrder.Clear();
                snapshotDirty = true;
                hasFingerprint = false;
                lastCheckFrame = -999;
                ClearGhost();
                lastNotifiedSelection = ShipPartKey.None;
                SnapshotMapSizeX = SnapshotMapSizeZ = 0;
            }
            catch
            {
                // 读档/退出期清理失败不阻断游戏。
            }
        }

        // ── 内部：地图同步与快照 ────────────────────────────────────

        private static void EnsureBoundMap()
        {
            if (!ReferenceEquals(boundMap, Find.CurrentMap) || !ReferenceEquals(boundGame, Current.Game)) SyncMap();
        }

        internal static bool SyncMap()
        {
            Game? game = Current.Game;
            Map? map = Find.CurrentMap;
            bool changed = !ReferenceEquals(game, boundGame) || !ReferenceEquals(map, boundMap);
            if (changed)
            {
                boundGame = game;
                boundMap = map;
                // 同一个 uniqueID 的图在“读档/换 Game 实例”时也必须清瞬态（SwitchMap 只按 id/尺寸判重）。
                State.SwitchMap(map?.uniqueID ?? -1, map?.Size.x ?? 0, map?.Size.z ?? 0);
                State.ResetTransient();
                SnapshotMapSizeX = map?.Size.x ?? 0;
                SnapshotMapSizeZ = map?.Size.z ?? 0;
                snapshotDirty = true;
                hasFingerprint = false;
                lastCheckFrame = -999;
                ClearGhost();
                Parts.Clear();
                DrawOrder.Clear();
            }
            if (game == null || map == null)
            {
                if (Parts.Count > 0) { Parts.Clear(); DrawOrder.Clear(); }
                RaiseSelectionChanged();
                return changed;
            }
            if (snapshotDirty) RebuildSnapshot();
            return changed;
        }

        private static void TickSnapshot()
        {
            if (boundGame == null || boundMap == null) return;
            if (snapshotDirty)
            {
                RebuildSnapshot();
                return;
            }
            if (Time.frameCount - lastCheckFrame < ShipMapViewTuning.SnapshotCheckFrames) return;
            lastCheckFrame = Time.frameCount;
            int fingerprint = ComputeFingerprint();
            if (!hasFingerprint || fingerprint != lastFingerprint) RebuildSnapshot();
        }

        private static void EnsureForInteraction()
        {
            SyncMap();
            if (snapshotDirty || Time.frameCount - lastCheckFrame > 2)
            {
                lastCheckFrame = Time.frameCount;
                int fingerprint = ComputeFingerprint();
                if (snapshotDirty || !hasFingerprint || fingerprint != lastFingerprint) RebuildSnapshot();
            }
        }

        private static int ComputeFingerprint()
        {
            Map? map = boundMap;
            if (map == null || boundGame == null) return 0;
            var hash = new HashCode();
            hash.Add(map.uniqueID);
            hash.Add(map.Size.x);
            hash.Add(map.Size.z);
            hash.Add(ghostActive);
            hash.Add(ghostCraftId);
            hash.Add(ghostInstanceId ?? "", StringComparer.Ordinal);
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry != null)
            {
                IReadOnlyList<CraftRecord> crafts = registry.Crafts;
                for (int c = 0; c < crafts.Count; c++)
                {
                    CraftRecord? record = crafts[c];
                    if (record == null || record.mapId != map.uniqueID) continue;
                    hash.Add(record.craftId);
                    hash.Add(record.name ?? "", StringComparer.Ordinal);
                    hash.Add(record.originX);
                    hash.Add(record.originZ);
                    hash.Add(record.yawSteps);
                    hash.Add(record.designId ?? "", StringComparer.Ordinal);
                    List<PartPlacement>? installed = record.installedParts;
                    if (installed == null) continue;
                    hash.Add(installed.Count);
                    for (int i = 0; i < installed.Count; i++)
                    {
                        PartPlacement? p = installed[i];
                        if (p == null) { hash.Add(-1); continue; }
                        hash.Add(p.instanceId ?? "", StringComparer.Ordinal);
                        hash.Add(p.defName ?? "", StringComparer.Ordinal);
                        hash.Add(p.parentPartId ?? "", StringComparer.Ordinal);
                        hash.Add(p.parentInterfaceId ?? "", StringComparer.Ordinal);
                        hash.Add(p.localPosition.X);
                        hash.Add(p.localPosition.Y);
                        hash.Add(p.localPosition.Z);
                        hash.Add(p.localRotation.X);
                        hash.Add(p.localRotation.Y);
                        hash.Add(p.localRotation.Z);
                        hash.Add(p.localRotation.W);
                        hash.Add((int)p.foldState);
                        hash.Add(p.cancelled);
                    }
                }
            }
            return hash.ToHashCode();
        }

        private static void RebuildSnapshot()
        {
            lastCheckFrame = Time.frameCount;
            Parts.Clear();
            Map? map = boundMap;
            if (map == null || boundGame == null)
            {
                DrawOrder.Clear();
                snapshotDirty = false;
                hasFingerprint = true;
                lastFingerprint = 0;
                return;
            }
            SnapshotMapSizeX = map.Size.x;
            SnapshotMapSizeZ = map.Size.z;
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftDesignStore? designs = CraftDesignStore.Instance;
            if (registry != null)
            {
                IReadOnlyList<CraftRecord> crafts = registry.Crafts;
                for (int c = 0; c < crafts.Count; c++)
                {
                    CraftRecord? record = crafts[c];
                    if (record == null || record.mapId != map.uniqueID) continue;
                    List<PartPlacement>? installed = record.installedParts;
                    if (installed == null || installed.Count == 0) continue;
                    BuildCraftParts(record, installed, designs, map);
                }
            }
            AppendGhost(designs, map);
            ShipMapViewCore.BuildDrawOrder(Parts, DrawOrder);
            bool selectionChanged = State.Validate(Parts);
            if (ghostActive && State.FocusCraftId != ghostCraftId)
            {
                ClearGhost();
            }
            snapshotDirty = false;
            int fingerprint = ComputeFingerprint();
            lastFingerprint = fingerprint;
            hasFingerprint = true;
            if (selectionChanged) RaiseSelectionChanged();
        }

        private static void BuildCraftParts(CraftRecord record, List<PartPlacement> installed, CraftDesignStore? designs, Map map)
        {
            CraftDesign? design = null;
            if (designs != null && !string.IsNullOrEmpty(record.designId)) design = designs.Peek(record.designId);
            string hullId = ResolveHullId(record, installed, design);
            var synthetic = new CraftDesign
            {
                designId = record.designId ?? "",
                kind = record.kind,
                name = record.name ?? "",
                hull = new CraftHullSpec { instanceId = hullId, bounds = new NVec(1f, 1f, 1f) },
                parts = installed
            };
            for (int i = 0; i < installed.Count; i++)
            {
                PartPlacement? placement = installed[i];
                if (placement == null || placement.cancelled) continue;
                if (!CraftPartCatalog.TryLookup(placement.defName, out CraftPartShape shape))
                {
                    shape = CraftPartCatalog.LookupOrDefault(placement.defName);
                    AddPart(record, placement, shape, "missing", placement.defName, synthetic, map);
                    continue;
                }
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(placement.defName);
                string category = def?.category ?? "";
                string label = def != null && !string.IsNullOrEmpty(def.label) ? def.label : placement.defName;
                AddPart(record, placement, shape, category, label, synthetic, map);
            }
        }

        private static void AddPart(CraftRecord record, PartPlacement placement, CraftPartShape shape, string category, string label,
            CraftDesign design, Map map)
        {
            if (!ShipGeometry.TryResolveWorldRaw(design, placement, ShapeLookup, out PartWorldTransform world)) return;
            NVec size = placement.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
            ShipPartVisualFlags flags = GetProviderFlags(record.craftId, placement);
            ShipExteriorPart part = ShipMapViewCore.CreatePart(
                record.craftId, record.name, placement.instanceId, placement.defName, label, category,
                record.originX, record.originZ, record.yawSteps,
                world.position, world.rotation, size, map.Size.x, map.Size.z, true, flags);
            Parts.Add(part);
        }

        private static string ResolveHullId(CraftRecord record, List<PartPlacement> installed, CraftDesign? design)
        {
            if (design?.hull != null && !string.IsNullOrEmpty(design.hull.instanceId)) return design.hull.instanceId;
            // 设计草稿不在库里时（读档/被移除），从已装件的父引用找一个“不是任何已装件实例”的父 ID，视为船体 ID。
            for (int i = 0; i < installed.Count; i++)
            {
                PartPlacement? p = installed[i];
                if (p == null || string.IsNullOrEmpty(p.parentPartId)) continue;
                bool isPart = false;
                for (int j = 0; j < installed.Count; j++)
                {
                    if (installed[j] != null && installed[j].instanceId == p.parentPartId) { isPart = true; break; }
                }
                if (!isPart) return p.parentPartId;
            }
            return ShipGeometry.HullPartId;
        }

        private static ShipPartVisualFlags GetProviderFlags(int craftId, PartPlacement placement)
        {
            if (providers.Count == 0) return ShipPartVisualFlags.None;
            ShipPartVisualFlags flags = ShipPartVisualFlags.None;
            for (int i = 0; i < providers.Count; i++)
            {
                try
                {
                    flags |= providers[i].GetVisualFlags(craftId, placement);
                }
                catch (Exception ex)
                {
                    if (!providerErrorLogged)
                    {
                        providerErrorLogged = true;
                        Log.ErrorOnce("[PFL Ships] IShipExteriorStateProvider threw: " + ex, 0x5E110F);
                    }
                }
            }
            return flags;
        }

        private static void AppendGhost(CraftDesignStore? designs, Map map)
        {
            if (!ghostActive || ghostCraftId < 0 || string.IsNullOrEmpty(ghostInstanceId)) return;
            if (State.FocusCraftId != ghostCraftId) { ClearGhost(); return; }
            CraftRecord? record = CraftRegistry.Instance?.Get(ghostCraftId);
            if (record == null || record.mapId != map.uniqueID) { ClearGhost(); return; }
            if (record.FindInstalledPart(ghostInstanceId) != null) { ClearGhost(); return; }
            CraftDesign? design = designs != null && !string.IsNullOrEmpty(record.designId) ? designs.Peek(record.designId) : null;
            if (design == null) { ClearGhost(); return; }
            PartPlacement? placement = design.FindPart(ghostInstanceId);
            if (placement == null || placement.cancelled) { ClearGhost(); return; }
            if (!CraftPartCatalog.TryLookup(placement.defName, out CraftPartShape shape)) shape = CraftPartCatalog.LookupOrDefault(placement.defName);
            if (!ShipGeometry.TryResolveWorldRaw(design, placement, ShapeLookup, out PartWorldTransform world)) { ClearGhost(); return; }
            ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(placement.defName);
            string category = def?.category ?? "";
            string label = def != null && !string.IsNullOrEmpty(def.label) ? def.label : placement.defName;
            NVec size = placement.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
            ShipPartVisualFlags flags = ShipPartVisualFlags.Ghost | GetProviderFlags(record.craftId, placement);
            ShipExteriorPart part = ShipMapViewCore.CreatePart(
                record.craftId, record.name, placement.instanceId, placement.defName, label, category,
                record.originX, record.originZ, record.yawSteps,
                world.position, world.rotation, size, map.Size.x, map.Size.z, false, flags);
            Parts.Add(part);
        }

        private static bool ActivateGhost(CraftRecord record, string instanceId)
        {
            if (string.IsNullOrEmpty(record.designId)) return false;
            CraftDesign? design = CraftDesignStore.Instance?.Peek(record.designId);
            if (design == null) return false;
            PartPlacement? placement = design.FindPart(instanceId);
            if (placement == null || placement.cancelled) return false;
            ghostActive = true;
            ghostCraftId = record.craftId;
            ghostInstanceId = instanceId;
            return true;
        }

        /// <summary>清掉施工目标轮廓并立即重建快照（聚焦/选择/显隐变化时用；AppendGhost 内部只调 ClearGhost 防递归）。</summary>
        private static void DropGhostAndRebuild()
        {
            if (!ghostActive) return;
            ClearGhost();
            if (boundMap != null && Current.Game != null) RebuildSnapshot();
            else snapshotDirty = true;
        }

        private static void ClearGhost()
        {
            ghostActive = false;
            ghostCraftId = -1;
            ghostInstanceId = "";
        }

        // ── 内部：查询/镜头/选择通知 ───────────────────────────────

        private static int FindPartIndex(int craftId, string? instanceId)
        {
            if (craftId < 0 || string.IsNullOrEmpty(instanceId)) return -1;
            for (int i = 0; i < Parts.Count; i++)
            {
                ShipExteriorPart p = Parts[i];
                if (p.craftId == craftId && string.Equals(p.instanceId, instanceId, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private static bool HasPartsForCraft(int craftId)
        {
            for (int i = 0; i < Parts.Count; i++)
                if (Parts[i].craftId == craftId) return true;
            return false;
        }

        internal static ShipCameraBounds ComputeBounds()
        {
            return ShipMapViewCore.ComputeCameraBounds(
                SnapshotMapSizeX, SnapshotMapSizeZ, Parts, State.Mode, State.SectionHeight, State.FocusCraftId, State.Enabled);
        }

        /// <summary>当前地图没有放宽镜头时，把越界 rootPos 夹回原版地图范围（切图/关闭显示后调用）。</summary>
        internal static void RestoreCameraRootIfVanilla()
        {
            try
            {
                Map? map = boundMap;
                if (map == null || boundGame == null) return;
                ShipCameraBounds bounds = ComputeBounds();
                if (bounds.widened) return;
                CameraDriver? driver = Find.CameraDriver;
                Camera? cam = driver?.MyCamera;
                if (driver == null || cam == null) return;
                UVec pos = ReadRootPos(driver);
                float cx = Mathf.Clamp(pos.x, bounds.vanillaMinX, bounds.vanillaMaxX);
                float cz = Mathf.Clamp(pos.z, bounds.vanillaMinZ, bounds.vanillaMaxZ);
                if (Mathf.Abs(cx - pos.x) > 0.01f || Mathf.Abs(cz - pos.z) > 0.01f)
                    driver.JumpToCurrentMapLoc(new UVec(cx, 0f, cz));
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] RestoreCameraRootIfVanilla failed: " + ex, 0x5E1110);
            }
        }

        private static void JumpCameraTo(float x, float z)
        {
            CameraDriver? driver = Find.CameraDriver;
            if (driver?.MyCamera == null) return;
            driver.JumpToCurrentMapLoc(new UVec(x, 0f, z));
        }

        /// <summary>读 CameraDriver.rootPos（与 transpiler 同一字段）；字段缺失时退回相机 transform，任何情况下不抛。</summary>
        private static UVec ReadRootPos(CameraDriver driver)
        {
            if (rootPosRef == null && !rootPosRefFailed)
            {
                try { rootPosRef = AccessTools.FieldRefAccess<CameraDriver, UVec>("rootPos"); }
                catch { rootPosRefFailed = true; }
            }
            if (rootPosRef != null)
            {
                try { return rootPosRef(driver); } catch { /* fallthrough */ }
            }
            Camera? cam = driver.MyCamera;
            return cam != null ? cam.transform.position : default;
        }

        internal static bool CanRender()
        {
            if (!State.Enabled || Parts.Count == 0) return false;
            if (Current.Game == null) return false;
            Map? map = Find.CurrentMap;
            if (map == null || !ReferenceEquals(map, boundMap)) return false;
            if (!WorldRendererUtility.DrawingMap) return false;
            if (LongEventHandler.ShouldWaitForEvent) return false;
            CameraDriver? driver = Find.CameraDriver;
            if (driver == null || driver.MyCamera == null) return false;
            return true;
        }

        /// <summary>HUD 显示条件：当前地图有外部件（或关闭显示后仍有件可再打开），且确实在画地图。</summary>
        internal static bool CanShowHud()
        {
            if (Parts.Count == 0 && !ghostActive) return false;
            if (Current.Game == null) return false;
            Map? map = Find.CurrentMap;
            if (map == null || !ReferenceEquals(map, boundMap)) return false;
            if (!WorldRendererUtility.DrawingMap) return false;
            if (LongEventHandler.ShouldWaitForEvent) return false;
            CameraDriver? driver = Find.CameraDriver;
            if (driver == null || driver.MyCamera == null) return false;
            if (Find.UIRoot?.screenshotMode?.FiltersCurrentEvent == true) return false;
            return true;
        }

        private static void RaiseSelectionChanged()
        {
            ShipPartKey current = State.Selected;
            if (current == lastNotifiedSelection) return;
            // 选中件若已不存在（未安装 ghost 被清、快照重建）按取消选择通知。
            ShipPartSelection? selection = SelectedPart;
            current = selection.HasValue ? State.Selected : ShipPartKey.None;
            if (current == lastNotifiedSelection) return;
            lastNotifiedSelection = current;
            try
            {
                SelectionChanged?.Invoke(selection);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[PFL Ships] SelectionChanged handler failed: " + ex, 0x5E1111);
            }
        }

        private static NVec ToN(UVec v) => new(v.x, v.y, v.z);
    }
}
