using System;
using System.Collections.Generic;
using System.Numerics;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>设计器选件目录条目。只为 UI 展示服务；真实外形始终来自 <see cref="Lookup"/>（运行时 = ShipPartDef）。</summary>
    public sealed class ShipDesignerCatalogEntry
    {
        public string defName = "";
        public string label = "";
        public string category = "";
        public bool requiresSocket;
        public bool folds;
        public bool surfaceMountable = true;
        public bool hasDockingInterface;
        public float massKg;
        public Vector3 bounds;
        public string description = "";

        /// <summary>短标签（需座/折叠/对接…），避免目录里只能靠点进去才知道约束。</summary>
        public string TagText
        {
            get
            {
                var tags = new List<string>();
                if (requiresSocket) tags.Add("需座");
                if (folds) tags.Add("折叠");
                if (hasDockingInterface) tags.Add("对接");
                if (!surfaceMountable) tags.Add("不可表面");
                return tags.Count == 0 ? "" : string.Join(" ", tags);
            }
        }
    }

    /// <summary>一个可挂接接口的 UI 选项（hull 或任一已装 Part）。所有可用性都来自 ShipGeometry 的探测结果。</summary>
    public sealed class ShipDesignerInterfaceOption
    {
        public string ownerPartId = "";
        public string ownerLabel = "";
        public string interfaceId = "";
        public CraftMountKind kind;
        public bool isHull;
        public bool occupied;
        public string occupantPartId = "";
        public bool compatible;
        public bool free;
        public bool probeValid;
        public bool probeDeployedBlocked;
        public string reason = "";
        public string probeIssue = "";
        public Vector3 worldPosition;
        public Vector3 worldNormal;
        public CraftPartInterfaceDef definition = null!;

        public string KindLabel => ShipDesignerController.MountKindLabel(kind);

        public string StateLabel
        {
            get
            {
                if (occupied) return "已占用";
                if (!compatible) return "不兼容";
                if (probeDeployedBlocked) return "可收拢·展开受阻";
                if (!probeValid) return "会冲突";
                return "可安装";
            }
        }
    }

    /// <summary>
    /// 装配设计器控制器：包装一份 working <see cref="CraftDesign"/>，提供选件/接口枚举/预览/微调/折叠/级联删除/撤销重做/
    /// 保存草稿/全设计校验。这里**不重算任何几何**：放置、旋转、微调、碰撞、折叠净空、接口兼容全部走 <see cref="ShipGeometry"/>；
    /// 本类只负责“选择状态 + 历史栈 + 把核心结果翻译成 UI 可读状态”。
    ///
    /// 边界：不创建/删除船籍、不提交施工订单、不改地图。保存草稿仅调用注入的 saveDraft（运行时 = CraftDesignStore.Require().SaveDraft）。
    /// 撤销/重做只回滚设计内容（hull/parts/hullCells/name/kind），不回滚 Store 管理的 designId/revision/isCommitted。
    /// </summary>
    public sealed class ShipDesignerController
    {
        public const int MaxUndoDepth = 64;
        public const string HullCategory = "hull";

        private readonly CraftPartShapeLookup lookup;
        private readonly Func<CraftDesign, CraftDesign> saveDraft;
        private readonly List<ShipDesignerCatalogEntry> catalog = new();
        private ShipDesignerCatalogEntry[] catalogView = Array.Empty<ShipDesignerCatalogEntry>();
        private readonly List<ShipDesignerInterfaceOption> interfaceOptions = new();
        private ShipDesignerInterfaceOption[] interfaceOptionsView = Array.Empty<ShipDesignerInterfaceOption>();
        private readonly List<ShipDesignerInterfaceOption> visibleInterfaces = new();
        private ShipDesignerInterfaceOption[] visibleInterfacesView = Array.Empty<ShipDesignerInterfaceOption>();
        private readonly List<CraftDesign> undoStack = new();
        private readonly List<CraftDesign> redoStack = new();

        private CraftValidationReport validation = new();
        private PartPlacementReport selectedReport = new();
        private PartPlacement? previewGhost;
        private PartPlacementReport? previewReport;

        private string selectedPartId = "";
        private string pendingDefName = "";
        private string targetOwnerId = "";
        private string targetInterfaceId = "";
        private float previewRollDegrees;
        private Vector3 previewFineOffset;
        private float previewFineRotationDegrees;

        private string statusMessage = "";
        private bool statusIsError;
        private int revision;

        /// <summary>
        /// <paramref name="lookup"/> 为空时用 CraftPartCatalog.TryLookup；<paramref name="catalogDefNames"/> 非空时只按给定 defName 建目录
        /// （不触碰 DefDatabase，方便测试注入）；<paramref name="saveDraft"/> 为空时走 CraftDesignStore.Require().SaveDraft。
        /// </summary>
        public ShipDesignerController(CraftDesign design, CraftPartShapeLookup? lookup = null,
            IReadOnlyList<string>? catalogDefNames = null, Func<CraftDesign, CraftDesign>? saveDraft = null)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            // 工作副本必须是深拷贝：调用方常直接传 CraftDesignStore 里的草稿对象；未保存的编辑不能反向污染存档数据。
            Design = design.Clone();
            Design.hull ??= new CraftHullSpec();
            Design.parts ??= new List<PartPlacement>();
            Design.hullCells ??= new List<CraftHullCell>();
            this.lookup = lookup ?? CraftPartCatalog.TryLookup;
            this.saveDraft = saveDraft ?? (d => CraftDesignStore.Require().SaveDraft(d));
            BuildCatalog(catalogDefNames);
            statusMessage = "选择左侧零件后，在 3D 视图或接口列表中点选目标接口。";
            RefreshDerived();
        }

        // ── 只读状态（UI 每帧读取；集合均返回不可变快照，避免在遍历中因刷新而抛集合已修改）──
        public CraftDesign Design { get; }
        public CraftPartShapeLookup Lookup => lookup;
        public IReadOnlyList<ShipDesignerCatalogEntry> Catalog => catalogView;
        public IReadOnlyList<ShipDesignerInterfaceOption> InterfaceOptions => interfaceOptionsView;
        public IReadOnlyList<ShipDesignerInterfaceOption> VisibleInterfaces => visibleInterfacesView;
        public CraftValidationReport Validation => validation;
        public PartPlacementReport SelectedReport => selectedReport;
        public PartPlacement? PreviewGhost => previewGhost;
        public PartPlacementReport? PreviewReport => previewReport;
        public string SelectedPartId => selectedPartId;
        public string PendingDefName => pendingDefName;
        public string TargetOwnerId => targetOwnerId;
        public string TargetInterfaceId => targetInterfaceId;
        public float PreviewRollDegrees => previewRollDegrees;
        public Vector3 PreviewFineOffset => previewFineOffset;
        public float PreviewFineRotationDegrees => previewFineRotationDegrees;
        public string StatusMessage => statusMessage;
        public bool StatusIsError => statusIsError;
        public int Revision => revision;
        public bool CanUndo => undoStack.Count > 0;
        public bool CanRedo => redoStack.Count > 0;
        public int UndoCount => undoStack.Count;
        public int RedoCount => redoStack.Count;
        public bool HasPreviewTarget => pendingDefName.Length > 0 && targetOwnerId.Length > 0 && targetInterfaceId.Length > 0;
        public bool PreviewCanInstall => previewGhost != null && previewReport != null && previewReport.CanInstall;
        public bool PreviewFullyValid => previewGhost != null && previewReport != null && previewReport.FullyValid;
        public bool PreviewHasDeployedBlocker => previewGhost != null && previewReport != null && previewReport.HasDeployedBlocker;

        public string HullInstanceId => string.IsNullOrEmpty(Design.hull?.instanceId) ? ShipGeometry.HullPartId : Design.hull!.instanceId;

        public PartPlacement? SelectedPart => FindActivePart(selectedPartId);

        public PartPlacement? FindActivePart(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            PartPlacement? part = Design.FindPart(instanceId);
            return part != null && !part.cancelled ? part : null;
        }

        public string DisplayName(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return "";
            for (int i = 0; i < catalogView.Length; i++)
                if (catalogView[i].defName == defName) return catalogView[i].label;
            return defName;
        }

        /// <summary>目录里的类别词（radiator/reactor/structure/docking…）；未收录返回空串。UI 用它配色/分组。</summary>
        public string CategoryOf(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return "";
            for (int i = 0; i < catalogView.Length; i++)
                if (catalogView[i].defName == defName) return catalogView[i].category;
            return "";
        }

        /// <summary>给“零件实例”一个短显示名：目录 label + #短ID，便于在接口列表里区分同型多件。</summary>
        public string LabelForPart(string instanceId)
        {
            PartPlacement? part = Design.FindPart(instanceId);
            if (part == null) return instanceId ?? "";
            return DisplayName(part.defName) + "#" + ShortInstanceId(part.instanceId);
        }

        public string SelectedPartLabel => selectedPartId.Length == 0 ? "" : LabelForPart(selectedPartId);

        public static string ShortInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return "";
            int hash = instanceId.LastIndexOf('#');
            if (hash >= 0 && hash + 1 < instanceId.Length) return instanceId.Substring(hash + 1);
            return instanceId.Length <= 8 ? instanceId : instanceId.Substring(instanceId.Length - 8);
        }

        public static string MountKindLabel(CraftMountKind kind) => kind switch
        {
            CraftMountKind.Surface => "动态表面",
            CraftMountKind.Socket => "安装座",
            CraftMountKind.Docking => "对接",
            _ => kind.ToString()
        };

        /// <summary>选中件当前挂接接口（用于显示允许滚转/微调范围）。根件/缺失返回 null。</summary>
        public CraftPartInterfaceDef? SelectedParentInterface
        {
            get
            {
                PartPlacement? part = SelectedPart;
                if (part == null || part.IsRoot || string.IsNullOrEmpty(part.parentInterfaceId)) return null;
                return ShipGeometry.TryGetInterface(Design, part.parentPartId, part.parentInterfaceId, lookup, out ResolvedInterface resolved)
                    ? resolved.definition : null;
            }
        }

        /// <summary>当前预览目标接口的定义（可能不兼容/被占用；仍返回定义供 UI 显示约束）。</summary>
        public CraftPartInterfaceDef? PreviewInterface
        {
            get
            {
                if (targetOwnerId.Length == 0 || targetInterfaceId.Length == 0) return null;
                for (int i = 0; i < interfaceOptionsView.Length; i++)
                {
                    ShipDesignerInterfaceOption option = interfaceOptionsView[i];
                    if (option.ownerPartId == targetOwnerId && option.interfaceId == targetInterfaceId) return option.definition;
                }
                return null;
            }
        }

        public float SelectedFineOffsetLimit
        {
            get
            {
                PartPlacement? part = SelectedPart;
                CraftPartInterfaceDef? iface = SelectedParentInterface;
                if (part == null || iface == null) return 0f;
                CraftPartShape shape = ShipGeometry.ShapeOf(part, lookup, out _);
                return FineOffsetLimit(shape, iface);
            }
        }

        public float SelectedFineRotationLimit
        {
            get
            {
                PartPlacement? part = SelectedPart;
                CraftPartInterfaceDef? iface = SelectedParentInterface;
                if (part == null || iface == null) return 0f;
                CraftPartShape shape = ShipGeometry.ShapeOf(part, lookup, out _);
                return FineRotationLimit(shape, iface);
            }
        }

        public float PreviewFineOffsetLimit
        {
            get
            {
                CraftPartInterfaceDef? iface = PreviewInterface;
                if (iface == null || !lookup(pendingDefName, out CraftPartShape shape)) return 0f;
                return FineOffsetLimit(shape, iface);
            }
        }

        public float PreviewFineRotationLimit
        {
            get
            {
                CraftPartInterfaceDef? iface = PreviewInterface;
                if (iface == null || !lookup(pendingDefName, out CraftPartShape shape)) return 0f;
                return FineRotationLimit(shape, iface);
            }
        }

        // 与 ShipGeometry.ValidateFineTuning 同口径的显示值（不参与校验；校验只认核心）。接口显式值优先，其次零件值，再默认值。
        private static float FineOffsetLimit(CraftPartShape shape, CraftPartInterfaceDef iface)
            => iface.fineOffsetMeters > 0f ? iface.fineOffsetMeters
                : shape.fineOffsetMeters > 0f ? shape.fineOffsetMeters : ShipMath.DefaultFineOffsetMeters;

        private static float FineRotationLimit(CraftPartShape shape, CraftPartInterfaceDef iface)
            => iface.fineRotationDegrees > 0f ? iface.fineRotationDegrees
                : shape.fineRotationDegrees > 0f ? shape.fineRotationDegrees : ShipMath.DefaultFineRotationDegrees;

        // ── 选择 ──

        /// <summary>清空选件、选中件与目标接口（不改设计）。</summary>
        public void ClearSelection()
        {
            selectedPartId = "";
            pendingDefName = "";
            targetOwnerId = "";
            targetInterfaceId = "";
            ClearPreviewTuning();
            RefreshDerived();
        }

        /// <summary>选择目录里的待放置零件；空字符串 = 取消选件。会清掉已装件选中与目标接口。</summary>
        public bool SelectCatalogPart(string defName)
        {
            if (!string.IsNullOrEmpty(defName))
            {
                bool known = false;
                for (int i = 0; i < catalogView.Length; i++)
                    if (catalogView[i].defName == defName) { known = true; break; }
                if (!known)
                {
                    SetStatus("选件目录中没有 " + defName + "。", true);
                    return false;
                }
            }
            selectedPartId = "";
            pendingDefName = defName ?? "";
            targetOwnerId = "";
            targetInterfaceId = "";
            ClearPreviewTuning();
            RefreshDerived();
            if (pendingDefName.Length > 0) SetStatus("已选择零件：" + DisplayName(pendingDefName) + "。请选择目标接口。");
            else SetStatus("已取消选件。");
            return true;
        }

        /// <summary>选中已装零件以查看详情/微调/折叠/删除。会清掉待放置选件与目标接口。</summary>
        public bool SelectPart(string instanceId)
        {
            PartPlacement? part = FindActivePart(instanceId);
            if (part == null)
            {
                SetStatus("找不到可编辑的零件：" + instanceId, true);
                return false;
            }
            selectedPartId = part.instanceId;
            pendingDefName = "";
            targetOwnerId = "";
            targetInterfaceId = "";
            ClearPreviewTuning();
            RefreshDerived();
            return true;
        }

        /// <summary>
        /// 选择目标接口。若正在选件（PendingDefName 非空）：设为放置目标并刷新预览（不兼容/占用也允许选中，方便 UI 展示具体原因）；
        /// 否则等价于点选接口所属零件（船体接口不改变选中状态）。
        /// </summary>
        public bool SelectInterface(string ownerId, string interfaceId)
        {
            if (string.IsNullOrEmpty(interfaceId)) { SetStatus("接口 ID 为空。", true); return false; }
            string owner = string.IsNullOrEmpty(ownerId) ? HullInstanceId : ownerId;
            bool exists = false;
            foreach (ResolvedInterface candidate in ShipGeometry.EnumerateInterfaces(Design, owner, lookup))
                if (candidate.definition != null && candidate.definition.id == interfaceId) { exists = true; break; }
            if (!exists)
            {
                SetStatus("找不到接口：" + owner + "/" + interfaceId, true);
                return false;
            }
            if (pendingDefName.Length == 0)
            {
                if (owner != HullInstanceId && FindActivePart(owner) != null) return SelectPart(owner);
                return false;
            }
            targetOwnerId = owner;
            targetInterfaceId = interfaceId;
            ClearPreviewTuning();
            RefreshDerived();
            ShipDesignerInterfaceOption? target = FindOption(owner, interfaceId);
            SetStatus(target == null ? "已选择接口。" : "目标接口：" + target.ownerLabel + "/" + target.interfaceId + "（" + target.StateLabel + "）");
            return true;
        }

        // ── 预览放置 ──

        public bool SetPreviewRoll(float degrees)
        {
            if (!HasPreviewTarget) { SetStatus("请先选择零件与目标接口。", true); return false; }
            if (!float.IsFinite(degrees)) { SetStatus("滚转角度无效。", true); return false; }
            float previous = previewRollDegrees;
            previewRollDegrees = ShipGeometry.NormalizeDegrees(degrees);
            RefreshDerived();
            if (previewReport == null || !previewReport.CanInstall)
            {
                string reason = previewReport != null ? DescribeIssues(previewReport.issues) : "未知原因";
                previewRollDegrees = previous;
                RefreshDerived();
                SetStatus("预览滚转被拒绝：" + reason, true);
                return false;
            }
            SetStatus($"预览滚转：{previewRollDegrees:F1}°");
            return true;
        }

        public bool RotatePreview(float deltaDegrees) => SetPreviewRoll(previewRollDegrees + deltaDegrees);

        public bool SetPreviewFineOffset(Vector3 offset)
        {
            if (!HasPreviewTarget) { SetStatus("请先选择零件与目标接口。", true); return false; }
            if (!IsFinite(offset)) { SetStatus("微调平移数值无效。", true); return false; }
            Vector3 previous = previewFineOffset;
            previewFineOffset = offset;
            RefreshDerived();
            if (previewReport == null || !previewReport.CanInstall)
            {
                string reason = previewReport != null ? DescribeIssues(previewReport.issues) : "未知原因";
                previewFineOffset = previous;
                RefreshDerived();
                SetStatus("预览微调平移被拒绝：" + reason, true);
                return false;
            }
            SetStatus($"预览微调平移：({previewFineOffset.X:F2}, {previewFineOffset.Y:F2}, {previewFineOffset.Z:F2}) m");
            return true;
        }

        public bool NudgePreviewFineOffset(Vector3 delta) => SetPreviewFineOffset(previewFineOffset + delta);

        public bool SetPreviewFineRotation(float degrees)
        {
            if (!HasPreviewTarget) { SetStatus("请先选择零件与目标接口。", true); return false; }
            if (!float.IsFinite(degrees)) { SetStatus("微调旋转数值无效。", true); return false; }
            float previous = previewFineRotationDegrees;
            previewFineRotationDegrees = degrees;
            RefreshDerived();
            if (previewReport == null || !previewReport.CanInstall)
            {
                string reason = previewReport != null ? DescribeIssues(previewReport.issues) : "未知原因";
                previewFineRotationDegrees = previous;
                RefreshDerived();
                SetStatus("预览微调旋转被拒绝：" + reason, true);
                return false;
            }
            SetStatus($"预览微调旋转：{previewFineRotationDegrees:F1}°");
            return true;
        }

        public bool NudgePreviewFineRotation(float deltaDegrees) => SetPreviewFineRotation(previewFineRotationDegrees + deltaDegrees);

        /// <summary>把当前预览加入设计。只有核心判定 CanInstall（挂接 + 收拢合法）才入列；仅展开受阻会入列并给出警告。</summary>
        public bool AddPendingPart()
        {
            if (pendingDefName.Length == 0) { SetStatus("请先在左侧选件目录选择零件。", true); return false; }
            if (targetOwnerId.Length == 0 || targetInterfaceId.Length == 0) { SetStatus("请先选择目标接口。", true); return false; }
            CraftDesign before = Design.Clone();
            bool added = ShipGeometry.TryAddPart(Design, pendingDefName, targetOwnerId, targetInterfaceId, lookup,
                out PartPlacement? placement, out PartPlacementReport report,
                previewRollDegrees, previewFineOffset, previewFineRotationDegrees, instanceId: null, addEvenIfInvalid: false);
            if (!added || placement == null)
            {
                // TryAddPart 失败时不改设计；把核心报告留给 UI 展示（缺座/碰撞/接口占用等）。
                previewReport = report;
                revision++;
                SetStatus("无法放置：" + DescribeIssues(report.issues), true);
                return false;
            }
            RecordUndo(before);
            string newId = placement.instanceId;
            selectedPartId = newId;
            pendingDefName = "";
            targetOwnerId = "";
            targetInterfaceId = "";
            ClearPreviewTuning();
            RefreshDerived();
            if (report.HasDeployedBlocker)
                SetStatus("已放置 " + LabelForPart(newId) + "（收拢可装，展开受阻：" + DescribeDeployedIssues(report) + "）");
            else
                SetStatus("已放置 " + LabelForPart(newId) + "。");
            return true;
        }

        // ── 已装件：滚转 / 微调 / 折叠 ──

        public bool SetSelectedRoll(float degrees)
        {
            if (!float.IsFinite(degrees)) { SetStatus("滚转角度无效。", true); return false; }
            return TryTuneSelected(roll: degrees, fineOffset: null, fineRotation: null, foldState: null);
        }

        public bool RotateSelected(float deltaDegrees)
        {
            PartPlacement? part = SelectedPart;
            if (part == null) { SetStatus("请先选中一个已装零件。", true); return false; }
            return SetSelectedRoll(part.rollDegrees + deltaDegrees);
        }

        public bool SetSelectedFineOffset(Vector3 offset)
        {
            if (!IsFinite(offset)) { SetStatus("微调平移数值无效。", true); return false; }
            return TryTuneSelected(roll: null, fineOffset: offset, fineRotation: null, foldState: null);
        }

        public bool NudgeSelectedFineOffset(Vector3 delta)
        {
            PartPlacement? part = SelectedPart;
            if (part == null) { SetStatus("请先选中一个已装零件。", true); return false; }
            return SetSelectedFineOffset(part.fineOffset + delta);
        }

        public bool SetSelectedFineRotation(float degrees)
        {
            if (!float.IsFinite(degrees)) { SetStatus("微调旋转数值无效。", true); return false; }
            return TryTuneSelected(roll: null, fineOffset: null, fineRotation: degrees, foldState: null);
        }

        public bool NudgeSelectedFineRotation(float deltaDegrees)
        {
            PartPlacement? part = SelectedPart;
            if (part == null) { SetStatus("请先选中一个已装零件。", true); return false; }
            return SetSelectedFineRotation(part.fineRotationDegrees + deltaDegrees);
        }

        public bool SetSelectedFoldState(CraftFoldState state)
            => TryTuneSelected(roll: null, fineOffset: null, fineRotation: null, foldState: state);

        public bool ToggleSelectedFold()
        {
            PartPlacement? part = SelectedPart;
            if (part == null) { SetStatus("请先选中一个已装零件。", true); return false; }
            return SetSelectedFoldState(part.foldState == CraftFoldState.Folded ? CraftFoldState.Deployed : CraftFoldState.Folded);
        }

        // ── 删除（级联）──

        public bool DeleteSelected() => DeletePart(selectedPartId);

        /// <summary>删除零件及全部后代（ShipGeometry.RemovePartCascade 标记 cancelled）；可撤销。</summary>
        public bool DeletePart(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) { SetStatus("没有选中的零件可删除。", true); return false; }
            PartPlacement? part = FindActivePart(instanceId);
            if (part == null) { SetStatus("找不到可删除的零件：" + instanceId, true); return false; }
            CraftDesign before = Design.Clone();
            int removed = ShipGeometry.RemovePartCascade(Design, instanceId);
            if (removed <= 0) { SetStatus("没有删除任何零件。", true); return false; }
            RecordUndo(before);
            RefreshDerived();
            SetStatus(removed > 1 ? $"已删除 {removed} 件（含子件）。" : "已删除零件。");
            return true;
        }

        // ── 船体尺寸（只改 hull.bounds，不移动已装件；核心以船体原点为基准保存相对变换）──

        public bool SetHullBounds(Vector3 bounds)
        {
            if (!IsFinite(bounds)) { SetStatus("船体尺寸无效。", true); return false; }
            Vector3 clamped = new(MathF.Max(1f, bounds.X), MathF.Max(1f, bounds.Y), MathF.Max(1f, bounds.Z));
            if (clamped == Design.hull.bounds) return false;
            CraftDesign before = Design.Clone();
            Design.hull.bounds = clamped;
            RecordUndo(before);
            RefreshDerived();
            SetStatus($"船体尺寸：{clamped.X:F1} × {clamped.Y:F1} × {clamped.Z:F1} m；已装件保持原相对位置，不会静默移动。");
            return true;
        }

        /// <summary>按轴微调船体尺寸（0=X 长，1=Y 高，2=Z 宽），每次至少保留 1m；不移动已装件。</summary>
        public bool NudgeHullBounds(int axis, float delta)
        {
            Vector3 bounds = Design.hull.bounds;
            switch (axis)
            {
                case 0: bounds.X += delta; break;
                case 1: bounds.Y += delta; break;
                case 2: bounds.Z += delta; break;
                default: return false;
            }
            return SetHullBounds(bounds);
        }

        // ── 撤销 / 重做 ──

        public bool Undo()
        {
            if (undoStack.Count == 0) { SetStatus("没有可撤销的操作。", true); return false; }
            redoStack.Add(Design.Clone());
            CraftDesign snapshot = undoStack[^1];
            undoStack.RemoveAt(undoStack.Count - 1);
            ApplyContent(snapshot);
            AfterHistoryRestore();
            SetStatus("已撤销。");
            return true;
        }

        public bool Redo()
        {
            if (redoStack.Count == 0) { SetStatus("没有可重做的操作。", true); return false; }
            undoStack.Add(Design.Clone());
            CraftDesign snapshot = redoStack[^1];
            redoStack.RemoveAt(redoStack.Count - 1);
            ApplyContent(snapshot);
            AfterHistoryRestore();
            SetStatus("已重做。");
            return true;
        }

        // ── 保存草稿 ──

        /// <summary>
        /// 调用注入的保存函数（运行时 = CraftDesignStore.Require().SaveDraft）。成功返回 Store 的深拷贝并同步 working 副本的
        /// designId/revision（内容仍是窗口里的 working 副本，可继续编辑）；失败返回 null 并在状态栏说明。校验不通过也允许保存草稿。
        /// </summary>
        public CraftDesign? SaveDraft()
        {
            CraftDesign saved;
            try
            {
                saved = saveDraft(Design);
            }
            catch (Exception ex)
            {
                SetStatus("保存草稿失败：" + ex.Message, true);
                return null;
            }
            if (saved == null)
            {
                SetStatus("保存草稿失败：保存器没有返回副本。", true);
                return null;
            }
            Design.designId = saved.designId;
            Design.revision = saved.revision;
            Design.isCommitted = saved.isCommitted;
            revision++;
            int issueCount = validation.issues.Count;
            SetStatus(issueCount == 0
                ? $"草稿已保存（修订 {saved.revision}）。"
                : $"草稿已保存（修订 {saved.revision}）；设计仍有 {issueCount} 项校验问题。");
            return saved;
        }

        // ── 文案辅助（UI 与测试共用）──

        /// <summary>是否只影响“展开”状态（收拢仍可安装）。UI 用它把安装问题与展开问题分开计数/着色。</summary>
        public static bool IsDeployedIssue(CraftValidationIssue? issue)
            => issue != null && (issue.deployedOnly || issue.code == CraftValidationCode.DeployedCollision ||
                issue.code == CraftValidationCode.DeployedClearanceBlocked);

        /// <summary>问题分类短标签：把缺安装座/接口太小/滚转或微调越界/碰撞/展开受阻等分开，便于在对象附近和详情里定位。</summary>
        public static string IssueBadge(CraftValidationIssue? issue)
        {
            if (issue == null) return "问题";
            switch (issue.code)
            {
                case CraftValidationCode.DeployedClearanceBlocked:
                case CraftValidationCode.DeployedCollision:
                    return "展开受阻";
                case CraftValidationCode.Collision:
                    return "安装碰撞";
                case CraftValidationCode.InterfaceKindMismatch:
                    // 核心把“requiresSocket 装到非 Socket 接口”和“装到对接接口”都归为 InterfaceKindMismatch；
                    // 消息是当前唯一权威区分，UI 只做展示分类，判定仍以核心 code 为准。
                    return issue.message != null && issue.message.Contains("需要实体安装座") ? "缺安装座" : "接口类型不符";
                case CraftValidationCode.InterfaceTooSmall:
                    return "接口太小";
                case CraftValidationCode.RotationNotAllowed:
                    return "滚转不允许";
                case CraftValidationCode.FineOffsetOutOfRange:
                case CraftValidationCode.FineRotationOutOfRange:
                    return "微调超范围";
                case CraftValidationCode.FoldedNotSupported:
                    return "不可折叠";
                case CraftValidationCode.MissingInterface:
                    return "缺接口/接口占用";
                case CraftValidationCode.MissingParent:
                case CraftValidationCode.ParentCycle:
                    return "挂接关系";
                case CraftValidationCode.MissingPartDef:
                    return "零件未收录";
                case CraftValidationCode.OutsideHullRegion:
                    return "超出船体区域";
                case CraftValidationCode.DuplicateInstanceId:
                    return "实例重复";
                case CraftValidationCode.InvalidTransform:
                    return "变换无效";
                default:
                    return issue.deployedOnly ? "展开受阻" : "问题";
            }
        }

        public static string DescribeIssues(IEnumerable<CraftValidationIssue>? issues)
        {
            if (issues == null) return "未知原因";
            var parts = new List<string>();
            foreach (CraftValidationIssue issue in issues)
            {
                if (issue == null) continue;
                string text = "[" + IssueBadge(issue) + "] " + (string.IsNullOrEmpty(issue.message) ? issue.code.ToString() : issue.message);
                if (!parts.Contains(text)) parts.Add(text);
            }
            return parts.Count == 0 ? "未知原因" : string.Join("；", parts);
        }

        public static string FirstIssueMessage(IEnumerable<CraftValidationIssue>? issues)
        {
            if (issues != null)
                foreach (CraftValidationIssue issue in issues)
                    if (issue != null) return string.IsNullOrEmpty(issue.message) ? issue.code.ToString() : issue.message;
            return "";
        }

        public static string DescribeDeployedIssues(PartPlacementReport report)
        {
            var parts = new List<string>();
            foreach (CraftValidationIssue issue in report.issues)
            {
                if (issue == null || !(issue.deployedOnly || issue.code == CraftValidationCode.DeployedCollision ||
                    issue.code == CraftValidationCode.DeployedClearanceBlocked)) continue;
                string text = "[" + IssueBadge(issue) + "] " + (string.IsNullOrEmpty(issue.message) ? issue.code.ToString() : issue.message);
                if (!parts.Contains(text)) parts.Add(text);
            }
            return parts.Count == 0 ? "未知原因" : string.Join("；", parts);
        }

        // ── 内部：目录 ──

        private void BuildCatalog(IReadOnlyList<string>? names)
        {
            catalog.Clear();
            if (names != null)
            {
                // 测试/子模组显式给目录：只认 Lookup 能否提供外形，不触碰 DefDatabase。
                foreach (string name in names)
                {
                    if (string.IsNullOrEmpty(name) || catalog.Exists(e => e.defName == name)) continue;
                    if (!lookup(name, out CraftPartShape shape)) continue;
                    catalog.Add(CreateEntry(name, name, "", "", shape));
                }
            }
            else
            {
                foreach (ShipPartDef def in DefDatabase<ShipPartDef>.AllDefsListForReading)
                {
                    if (def == null || def.category == HullCategory) continue;
                    catalog.Add(CreateEntry(def.defName, string.IsNullOrEmpty(def.label) ? def.defName : def.label,
                        def.category, def.description ?? "", CraftPartCatalog.FromDef(def)));
                }
            }
            catalog.Sort(CompareCatalog);
            catalogView = catalog.ToArray();
        }

        private static int CompareCatalog(ShipDesignerCatalogEntry a, ShipDesignerCatalogEntry b)
        {
            int c = string.CompareOrdinal(a.category, b.category);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.label, b.label);
            return c != 0 ? c : string.CompareOrdinal(a.defName, b.defName);
        }

        private static ShipDesignerCatalogEntry CreateEntry(string defName, string label, string category, string description, CraftPartShape shape)
        {
            bool docking = false;
            if (shape.interfaces != null)
            {
                foreach (CraftPartInterfaceDef iface in shape.interfaces)
                {
                    if (iface != null && iface.kind == CraftMountKind.Docking) { docking = true; break; }
                }
            }
            return new ShipDesignerCatalogEntry
            {
                defName = defName,
                label = label,
                category = category,
                requiresSocket = shape.requiresSocket,
                folds = shape.folds,
                surfaceMountable = shape.surfaceMountable,
                hasDockingInterface = docking,
                massKg = shape.massKg,
                bounds = shape.bounds,
                description = description ?? ""
            };
        }

        // ── 内部：派生状态 ──

        /// <summary>所有状态变化后统一刷新：修正失效选择 → 重建接口选项/全设计校验/选中件报告/预览/可见接口标记，并递增 Revision。</summary>
        private void RefreshDerived()
        {
            revision++;
            if (selectedPartId.Length > 0 && FindActivePart(selectedPartId) == null) selectedPartId = "";
            BuildInterfaceOptions();
            validation = ShipGeometry.ValidateAll(Design, lookup);
            PartPlacement? selected = SelectedPart;
            selectedReport = selected != null ? ShipGeometry.ValidatePlacement(Design, selected, lookup) : new PartPlacementReport();
            RefreshPreview();
            RefreshVisibleInterfaces();
        }

        private void BuildInterfaceOptions()
        {
            interfaceOptions.Clear();
            var owners = new List<string> { HullInstanceId };
            foreach (PartPlacement part in Design.ActiveParts) owners.Add(part.instanceId);
            bool probe = pendingDefName.Length > 0;
            foreach (string owner in owners)
            {
                bool isHull = owner == HullInstanceId;
                foreach (ResolvedInterface resolved in ShipGeometry.EnumerateInterfaces(Design, owner, lookup))
                {
                    CraftPartInterfaceDef? def = resolved.definition;
                    if (def == null || string.IsNullOrEmpty(def.id)) continue;
                    var option = new ShipDesignerInterfaceOption
                    {
                        ownerPartId = owner,
                        ownerLabel = isHull ? "船体" : LabelForPart(owner),
                        interfaceId = def.id,
                        kind = def.kind,
                        isHull = isHull,
                        occupied = resolved.occupied,
                        occupantPartId = resolved.occupantPartId,
                        compatible = true,
                        free = !resolved.occupied,
                        probeValid = !resolved.occupied,
                        worldPosition = resolved.worldPosition,
                        worldNormal = resolved.worldNormal,
                        definition = def
                    };
                    if (probe)
                    {
                        if (resolved.occupied)
                        {
                            option.compatible = false;
                            option.free = false;
                            option.probeValid = false;
                            option.reason = "接口已被 " + resolved.occupantPartId + " 占用";
                        }
                        else
                        {
                            // 兼容性/可放置性以核心的 TryCreatePlacement 为准，避免 UI 另写一套接口规则。
                            bool created = ShipGeometry.TryCreatePlacement(Design, pendingDefName, owner, def.id, lookup,
                                out _, out PartPlacementReport probeReport, 0f, default, 0f);
                            option.compatible = created;
                            option.probeValid = created && probeReport.CanInstall;
                            option.probeDeployedBlocked = created && probeReport.HasDeployedBlocker;
                            option.reason = created ? "" : FirstIssueMessage(probeReport.issues);
                            option.probeIssue = created ? FirstIssueMessage(probeReport.issues) : option.reason;
                        }
                    }
                    interfaceOptions.Add(option);
                }
            }
            interfaceOptionsView = interfaceOptions.ToArray();
        }

        private void RefreshPreview()
        {
            previewGhost = null;
            previewReport = null;
            if (!HasPreviewTarget) return;
            bool created = ShipGeometry.TryCreatePlacement(Design, pendingDefName, targetOwnerId, targetInterfaceId, lookup,
                out PartPlacement ghost, out PartPlacementReport report, previewRollDegrees, previewFineOffset, previewFineRotationDegrees);
            previewReport = report;
            if (created) previewGhost = ghost;
        }

        private void RefreshVisibleInterfaces()
        {
            visibleInterfaces.Clear();
            if (pendingDefName.Length > 0)
            {
                visibleInterfaces.AddRange(interfaceOptions);
            }
            else
            {
                PartPlacement? selected = SelectedPart;
                if (selected != null)
                {
                    foreach (ShipDesignerInterfaceOption option in interfaceOptions)
                    {
                        bool own = option.ownerPartId == selected.instanceId;
                        bool parentInterface = option.ownerPartId == selected.parentPartId && option.interfaceId == selected.parentInterfaceId;
                        if (own || parentInterface) visibleInterfaces.Add(option);
                    }
                }
            }
            visibleInterfacesView = visibleInterfaces.ToArray();
        }

        private ShipDesignerInterfaceOption? FindOption(string ownerId, string interfaceId)
        {
            for (int i = 0; i < interfaceOptionsView.Length; i++)
            {
                ShipDesignerInterfaceOption option = interfaceOptionsView[i];
                if (option.ownerPartId == ownerId && option.interfaceId == interfaceId) return option;
            }
            return null;
        }

        /// <summary>UI/外部重置“放置前”的滚转与微调（只影响预览参数，不改已装件）。</summary>
        public void ResetPreviewTuning()
        {
            previewRollDegrees = 0f;
            previewFineOffset = default;
            previewFineRotationDegrees = 0f;
            RefreshDerived();
            SetStatus("已重置预览滚转与微调。");
        }

        private void ClearPreviewTuning()
        {
            previewRollDegrees = 0f;
            previewFineOffset = default;
            previewFineRotationDegrees = 0f;
        }

        // ── 内部：微调与折叠的提交/回滚 ──

        private bool TryTuneSelected(float? roll, Vector3? fineOffset, float? fineRotation, CraftFoldState? foldState)
        {
            PartPlacement? part = SelectedPart;
            if (part == null) { SetStatus("请先选中一个已装零件。", true); return false; }
            CraftPartShape shape = ShipGeometry.ShapeOf(part, lookup, out bool found);
            if (!found) { SetStatus("未收录的零件定义：" + part.defName, true); return false; }
            if (foldState.HasValue)
            {
                if (!shape.folds) { SetStatus("该零件不可折叠。", true); return false; }
                if (part.foldState == foldState.Value)
                {
                    SetStatus(foldState.Value == CraftFoldState.Folded ? "零件已经处于收拢状态。" : "零件已经处于展开状态。", true);
                    return false;
                }
            }
            bool geometryChange = roll.HasValue || fineOffset.HasValue || fineRotation.HasValue;
            if (geometryChange && (part.IsRoot || string.IsNullOrEmpty(part.parentInterfaceId)))
            {
                SetStatus("根件没有挂接接口，不能按接口滚转或微调。", true);
                return false;
            }

            CraftDesign before = Design.Clone();
            float oldRoll = part.rollDegrees;
            float oldFineRot = part.fineRotationDegrees;
            Vector3 oldOffset = part.fineOffset;
            Vector3 oldLocalPos = part.localPosition;
            Quaternion oldLocalRot = part.localRotation;
            CraftFoldState oldFold = part.foldState;

            if (geometryChange)
            {
                float newRoll = ShipGeometry.NormalizeDegrees(roll ?? part.rollDegrees);
                Vector3 newOffset = fineOffset ?? part.fineOffset;
                float newFineRot = fineRotation ?? part.fineRotationDegrees;
                // 用“把自身暂时标为 cancelled”的副本让核心按同一公式重算挂接姿态；自身不算占用，其余件/接口保持真实。
                CraftDesign temp = Design.Clone();
                foreach (PartPlacement p in temp.parts)
                    if (p != null && p.instanceId == part.instanceId) p.cancelled = true;
                if (!ShipGeometry.TryCreatePlacement(temp, part.defName, part.parentPartId, part.parentInterfaceId, lookup,
                        out PartPlacement fresh, out PartPlacementReport freshReport, newRoll, newOffset, newFineRot, part.instanceId))
                {
                    RefreshDerived();
                    SetStatus("调整被拒绝：" + DescribeIssues(freshReport.issues), true);
                    return false;
                }
                part.localPosition = fresh.localPosition;
                part.localRotation = fresh.localRotation;
                part.fineOffset = fresh.fineOffset;
                part.rollDegrees = fresh.rollDegrees;
                part.fineRotationDegrees = fresh.fineRotationDegrees;
            }
            if (foldState.HasValue) part.foldState = foldState.Value;

            // 用真实设计做最终校验：挂接/收拢必须合法；展开状态切换还要求展开净空合法。
            PartPlacementReport report = ShipGeometry.ValidatePlacement(Design, part, lookup);
            bool accepted = report.mountValid && report.foldedValid;
            if (accepted && foldState.HasValue && foldState.Value == CraftFoldState.Deployed) accepted = report.deployedValid;
            if (!accepted)
            {
                part.localPosition = oldLocalPos;
                part.localRotation = oldLocalRot;
                part.fineOffset = oldOffset;
                part.rollDegrees = oldRoll;
                part.fineRotationDegrees = oldFineRot;
                part.foldState = oldFold;
                RefreshDerived();
                string prefix = foldState.HasValue
                    ? (foldState.Value == CraftFoldState.Deployed ? "展开被拒绝：" : "收拢被拒绝：")
                    : roll.HasValue ? "滚转被拒绝：" : fineOffset.HasValue ? "微调平移被拒绝：" : "微调旋转被拒绝：";
                SetStatus(prefix + DescribeIssues(report.issues), true);
                return false;
            }

            RecordUndo(before);
            RefreshDerived();
            string message = foldState.HasValue
                ? (foldState.Value == CraftFoldState.Folded ? "已收拢 " : "已展开 ") + LabelForPart(part.instanceId)
                : "已更新 " + LabelForPart(part.instanceId) + " 的挂接参数";
            if (!report.deployedValid) message += "（注意展开受阻：" + DescribeDeployedIssues(report) + "）";
            SetStatus(message);
            return true;
        }

        private void RecordUndo(CraftDesign before)
        {
            undoStack.Add(before);
            if (undoStack.Count > MaxUndoDepth) undoStack.RemoveAt(0);
            redoStack.Clear();
        }

        private void ApplyContent(CraftDesign snapshot)
        {
            CraftDesign copy = snapshot.Clone();
            // 只回滚设计内容：designId/revision/isCommitted 是 Store 的保存身份/修订，由保存器管理，撤销不应让修订号倒退。
            Design.name = copy.name;
            Design.kind = copy.kind;
            Design.hull = copy.hull;
            Design.parts = copy.parts;
            Design.hullCells = copy.hullCells;
        }

        private void AfterHistoryRestore()
        {
            if (selectedPartId.Length > 0 && FindActivePart(selectedPartId) == null) selectedPartId = "";
            if (targetOwnerId.Length > 0 && targetOwnerId != HullInstanceId && FindActivePart(targetOwnerId) == null)
            {
                targetOwnerId = "";
                targetInterfaceId = "";
            }
            if (targetOwnerId.Length > 0 && targetInterfaceId.Length > 0)
            {
                bool exists = false;
                foreach (ResolvedInterface candidate in ShipGeometry.EnumerateInterfaces(Design, targetOwnerId, lookup))
                    if (candidate.definition != null && candidate.definition.id == targetInterfaceId) { exists = true; break; }
                if (!exists)
                {
                    targetOwnerId = "";
                    targetInterfaceId = "";
                }
            }
            RefreshDerived();
        }

        private void SetStatus(string message, bool error = false)
        {
            statusMessage = message ?? "";
            statusIsError = error;
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }
}
