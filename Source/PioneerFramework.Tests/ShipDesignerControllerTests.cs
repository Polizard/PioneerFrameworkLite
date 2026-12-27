using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// 工作项 B / T04 的设计器控制器 + CraftDesignStore 集成测试：
/// 选件 → 接口（缺座拒绝/安装座成功/折叠分报/碰撞与滚转微调越界拒绝）→ 放置 → 微调/折叠/级联删除 → 撤销重做 → 保存草稿，
/// 以及 Store 的 revision 语义与 Scribe 往返（含接口、零件相对变换、roll/fine、折叠状态）。
/// 不启动游戏、不开窗口；UI 真实画面/鼠标/布局需人工验证。
/// </summary>
public class ShipDesignerControllerTests
{
    private const string HullId = "hull";
    private static readonly float[] DiscreteRolls = { 0f, 90f };
    private const float Tol = 1e-3f;

    private sealed class Catalog
    {
        private readonly Dictionary<string, CraftPartShape> shapes = new(StringComparer.Ordinal);
        public readonly List<string> Names = new();

        public Catalog Add(CraftPartShape shape)
        {
            shapes[shape.defName] = shape;
            if (!Names.Contains(shape.defName)) Names.Add(shape.defName);
            return this;
        }

        public bool TryLookup(string defName, out CraftPartShape shape)
            => shapes.TryGetValue(defName ?? "", out shape);
    }

    private static CraftPartShape Shape(string defName, Vector3 bounds, bool requiresSocket = false, bool folds = false,
        Vector3 foldedBounds = default, Vector3 deployedClearance = default, CraftPartInterfaceDef[]? interfaces = null,
        bool surfaceMountable = true, float fineOffsetMeters = 0f, float fineRotationDegrees = 0f)
        => new()
        {
            defName = defName,
            bounds = bounds,
            foldedBounds = folds ? foldedBounds : bounds,
            deployedClearance = deployedClearance,
            folds = folds,
            requiresSocket = requiresSocket,
            surfaceMountable = surfaceMountable,
            fineOffsetMeters = fineOffsetMeters,
            fineRotationDegrees = fineRotationDegrees,
            interfaces = interfaces ?? Array.Empty<CraftPartInterfaceDef>()
        };

    private static CraftPartInterfaceDef Iface(CraftMountKind kind, string id, float x, float y, float z, Vector3 normal,
        Vector3 up, float width, float height, bool allowRotation = true, bool continuous = true, float[]? allowed = null)
        => new()
        {
            id = id,
            kind = kind,
            x = x,
            y = y,
            z = z,
            normalX = normal.X,
            normalY = normal.Y,
            normalZ = normal.Z,
            upX = up.X,
            upY = up.Y,
            upZ = up.Z,
            width = width,
            height = height,
            allowRotation = allowRotation,
            allowContinuousRotation = continuous,
            allowedRollDegrees = allowed ?? Array.Empty<float>(),
            allowFolded = true
        };

    private static CraftPartInterfaceDef Surface(string id, float x, float y, float z, Vector3 normal, Vector3 up,
        float width, float height, bool allowRotation = true, bool continuous = true)
        => Iface(CraftMountKind.Surface, id, x, y, z, normal, up, width, height, allowRotation, continuous);

    private static CraftPartInterfaceDef Socket(string id, float x, float y, float z, Vector3 normal, Vector3 up,
        float width, float height, bool allowRotation = true, bool continuous = true, float[]? allowed = null)
        => Iface(CraftMountKind.Socket, id, x, y, z, normal, up, width, height, allowRotation, continuous, allowed);

    /// <summary>与样例 XML 同尺寸的测试目录（含离散滚转的安装座、折叠件、对接端口）。</summary>
    private static Catalog ControllerCatalog()
        => new Catalog()
            .Add(Shape("radiator", new Vector3(2f, 0.4f, 1.4f), fineOffsetMeters: 0.3f, fineRotationDegrees: 10f))
            .Add(Shape("reactor", new Vector3(2.4f, 1.8f, 2.4f), requiresSocket: true, surfaceMountable: false,
                fineOffsetMeters: 0.2f, fineRotationDegrees: 10f))
            .Add(Shape("mount", new Vector3(3f, 0.6f, 3f), interfaces: new[]
            {
                // 离散滚转仅 0°/90°；微调范围留给零件自身声明（0.2m / 10°）。
                Socket("reactor_socket", 0f, 0.3f, 0f, Vector3.UnitY, Vector3.UnitZ, 2.6f, 2.6f,
                    allowRotation: true, continuous: false, allowed: DiscreteRolls)
            }))
            .Add(Shape("fold", new Vector3(2f, 0.6f, 1.8f), folds: true, foldedBounds: new Vector3(2f, 0.35f, 1.8f),
                deployedClearance: new Vector3(0.6f, 1.2f, 1.4f), fineOffsetMeters: 0.25f, fineRotationDegrees: 15f))
            .Add(Shape("docking", new Vector3(2.2f, 1.2f, 2f), interfaces: new[]
            {
                Iface(CraftMountKind.Docking, "dock", 0f, 0.6f, 0f, Vector3.UnitY, Vector3.UnitZ, 1.6f, 1.6f,
                    allowRotation: false, continuous: false)
            }));

    private static CraftDesign SampleHull()
    {
        var hull = new CraftHullSpec
        {
            instanceId = HullId,
            bounds = new Vector3(12f, 4f, 10f),
            surfaceMountable = false
        };
        hull.interfaces.AddRange(new[]
        {
            Surface("surface+y", 0f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
            Surface("top_bow", 4.5f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f),
            Surface("top_stern", -4.5f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f),
            Surface("surface+x", 6f, 0f, 0f, Vector3.UnitX, Vector3.UnitY, 4f, 3.4f),
            Surface("surface-x", -6f, 0f, 0f, -Vector3.UnitX, Vector3.UnitY, 4f, 3.4f),
            Surface("surface+z", 0f, 0f, 5f, Vector3.UnitZ, Vector3.UnitY, 4f, 3f),
            Surface("surface-z", 0f, 0f, -5f, -Vector3.UnitZ, Vector3.UnitY, 4f, 3f),
            Surface("surface-y", 0f, -2f, 0f, -Vector3.UnitY, Vector3.UnitZ, 4f, 4f)
        });
        return new CraftDesign { designId = "ship-design-test", name = "T04 设计器", kind = CraftKind.Ship, hull = hull };
    }

    private static ShipDesignerController NewController(Catalog catalog, CraftDesign? design = null,
        Func<CraftDesign, CraftDesign>? saver = null)
        => new(design ?? SampleHull(), catalog.TryLookup, catalog.Names, saver ?? (d => d.Clone()));

    private static ShipDesignerInterfaceOption FindOption(ShipDesignerController controller, string ownerId, string interfaceId)
    {
        foreach (ShipDesignerInterfaceOption option in controller.InterfaceOptions)
            if (option.ownerPartId == ownerId && option.interfaceId == interfaceId) return option;
        throw new Xunit.Sdk.XunitException($"missing interface option {ownerId}/{interfaceId}");
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = Tol)
        => Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, actual {actual}");

    [Fact]
    public void PublicEntryPoints_MatchDocumentedContract()
    {
        // 编译期契约：Launcher.Open(CraftDesign, Action<CraftDesign>?) → Window_ShipDesigner；窗口构造函数同签名。
        Func<CraftDesign, Action<CraftDesign>?, Window_ShipDesigner> open = ShipDesignerLauncher.Open;
        Func<CraftDesign, Action<CraftDesign>?, Window_ShipDesigner> show = ShipDesignerLauncher.Show;
        Func<CraftDesign, Action<CraftDesign>?, Window_ShipDesigner> ctor = (design, cb) => new Window_ShipDesigner(design, cb);
        Assert.NotNull(open);
        Assert.NotNull(show);
        Assert.NotNull(ctor);
        Assert.NotNull(typeof(ShipDesignerController).GetProperty(nameof(ShipDesignerController.Design)));
    }

    [Fact]
    public void Controller_WorksOnClone_AndRequiresInterfaceBeforeAdd()
    {
        Catalog catalog = ControllerCatalog();
        CraftDesign original = SampleHull();
        var controller = new ShipDesignerController(original, catalog.TryLookup, catalog.Names, d => d.Clone());
        Assert.NotSame(original, controller.Design);

        Assert.False(controller.AddPendingPart()); // 未选件
        Assert.False(controller.SelectInterface("hull", "no_such_interface"));
        Assert.True(controller.SelectCatalogPart("mount"));
        Assert.Equal("mount", controller.PendingDefName);
        Assert.Empty(controller.Design.ActiveParts);
        Assert.Equal(controller.InterfaceOptions.Count, controller.VisibleInterfaces.Count); // 选件后提示全部可用接口
        Assert.False(controller.AddPendingPart()); // 未选目标接口

        Assert.True(controller.SelectInterface("hull", "top_bow"));
        Assert.True(controller.HasPreviewTarget);
        Assert.True(controller.PreviewCanInstall);
        Assert.NotNull(controller.PreviewGhost);
        Assert.True(controller.AddPendingPart());

        // 编辑只落在工作副本上；调用方传入的设计（可能是 store 里的对象）不被污染。
        Assert.Single(controller.Design.ActiveParts);
        Assert.Empty(original.ActiveParts);
        Assert.Equal(1, controller.UndoCount);
        Assert.True(controller.CanUndo);
        Assert.False(controller.CanRedo);
        Assert.Equal("mount", controller.Design.FindByDef("mount")!.defName);
        AssertNear(new Vector3(4.5f, 2.32f, 0f), controller.SelectedPart!.localPosition);
        Assert.Equal(controller.SelectedPartId, controller.Design.FindByDef("mount")!.instanceId);
        Assert.Equal("问题", ShipDesignerController.IssueBadge(null));
    }

    [Fact]
    public void HeavySocketPart_PreviewAndAdd_RejectSurface_AcceptSocket_RollAndFineTuneGuardRanges()
    {
        Catalog catalog = ControllerCatalog();
        var controller = NewController(catalog);

        // 1) 缺座：选中反应堆后，船体顶面接口是不可用（核心给出“需要实体安装座”），预览不产生幽灵、放置被拒绝。
        Assert.True(controller.SelectCatalogPart("reactor"));
        ShipDesignerInterfaceOption topBow = FindOption(controller, HullId, "top_bow");
        Assert.False(topBow.compatible);
        Assert.False(topBow.probeValid);
        Assert.Equal("不兼容", topBow.StateLabel);
        Assert.Contains("需要实体安装座", topBow.reason);
        Assert.True(controller.SelectInterface(HullId, "top_bow"));
        Assert.False(controller.PreviewCanInstall);
        Assert.Null(controller.PreviewGhost);
        Assert.NotNull(controller.PreviewReport);
        CraftValidationIssue noSocketIssue = Assert.Single(controller.PreviewReport!.issues, i => i.code == CraftValidationCode.InterfaceKindMismatch);
        Assert.Equal("缺安装座", ShipDesignerController.IssueBadge(noSocketIssue));
        Assert.False(controller.AddPendingPart());
        Assert.Empty(controller.Design.ActiveParts);
        Assert.Equal(0, controller.UndoCount);

        // 2) 先装安装座：可放置。
        Assert.True(controller.SelectCatalogPart("mount"));
        Assert.True(controller.SelectInterface(HullId, "top_bow"));
        Assert.True(controller.PreviewCanInstall);
        Assert.True(controller.PreviewFullyValid);
        Assert.True(controller.AddPendingPart());
        string mountId = controller.SelectedPartId;
        Assert.Equal(CraftFoldState.Deployed, controller.SelectedPart!.foldState);

        // 3) 再把反应堆装到安装座的 Socket 接口：成功。
        Assert.True(controller.SelectCatalogPart("reactor"));
        ShipDesignerInterfaceOption socket = FindOption(controller, mountId, "reactor_socket");
        Assert.True(socket.compatible);
        Assert.True(socket.probeValid);
        Assert.Equal("可安装", socket.StateLabel);
        Assert.True(controller.SelectInterface(mountId, "reactor_socket"));
        Assert.True(controller.PreviewCanInstall);
        Assert.True(controller.PreviewFullyValid);
        Assert.True(controller.AddPendingPart());
        string reactorId = controller.SelectedPartId;
        PartPlacement reactor = controller.SelectedPart!;
        Assert.Equal(mountId, reactor.parentPartId);
        Assert.Equal("reactor_socket", reactor.parentInterfaceId);
        Assert.Equal(0.2f, controller.SelectedFineOffsetLimit, 4);
        Assert.Equal(10f, controller.SelectedFineRotationLimit, 4);
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, reactor, catalog.TryLookup, out PartWorldTransform world));
        AssertNear(new Vector3(4.5f, 3.54f, 0f), world.position);
        Assert.True(controller.Validation.IsValid);
        Assert.True(controller.SelectedReport.FullyValid);

        // 4) 滚转：安装座只允许 0°/90°；45°/180° 被拒绝且不改状态、不记撤销。
        int undoBefore = controller.UndoCount;
        Assert.False(controller.SetSelectedRoll(45f));
        Assert.True(controller.StatusIsError);
        Assert.Equal(0f, reactor.rollDegrees);
        Assert.False(controller.SetSelectedRoll(180f));
        Assert.Equal(0f, reactor.rollDegrees);
        Assert.Equal(undoBefore, controller.UndoCount);
        Assert.Contains("滚转被拒绝", controller.StatusMessage);
        Assert.Contains("允许集合", controller.StatusMessage);
        Assert.True(controller.SelectedReport.FullyValid); // 被拒绝的修改已回滚：实际零件仍是合法状态

        Assert.True(controller.SetSelectedRoll(90f));
        Assert.Equal(90f, reactor.rollDegrees);
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, reactor, catalog.TryLookup, out world));
        AssertNear(new Vector3(1f, 0f, 0f), ShipMath.Rotate(Vector3.UnitZ, world.rotation));
        Assert.True(controller.Validation.IsValid);

        // 5) 微调平移/旋转：越界被拒绝并保持原值；合法值通过。
        Assert.False(controller.SetSelectedFineOffset(new Vector3(0.2f, 0.2f, 0f))); // 长度 0.283 > 0.205
        Assert.Equal(Vector3.Zero, reactor.fineOffset);
        Assert.False(controller.SetSelectedFineRotation(15f)); // 10 + 0.05 容差外
        Assert.Equal(0f, reactor.fineRotationDegrees);
        Assert.True(controller.SetSelectedFineOffset(new Vector3(0.15f, 0f, 0f)));
        AssertNear(new Vector3(0.15f, 0f, 0f), reactor.fineOffset);
        // 注意：localPosition / fineOffset 都是“父件局部坐标”（反应堆挂在安装座上），世界位置才在船体系。
        AssertNear(new Vector3(0.15f, 1.22f, 0f), reactor.localPosition);
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, reactor, catalog.TryLookup, out world));
        AssertNear(new Vector3(4.65f, 3.54f, 0f), world.position);
        Assert.True(controller.SetSelectedFineRotation(10f));
        Assert.Equal(10f, reactor.fineRotationDegrees);
        Assert.True(controller.SelectedReport.FullyValid);

        // 6) 不可折叠件拒绝折叠切换。
        Assert.False(controller.ToggleSelectedFold());
        Assert.Equal(CraftFoldState.Deployed, reactor.foldState);

        // 7) 撤销/重做：只回滚成功的设计修改，失败尝试不入栈。
        // 撤销/重做会用快照替换 parts 列表：旧 PartPlacement 引用会过期，必须重新从 controller.SelectedPart 取当前对象（窗口每帧都是现读）。
        int undoNow = controller.UndoCount;
        Assert.True(controller.Undo());
        Assert.Equal(0f, controller.SelectedPart!.fineRotationDegrees);
        Assert.True(controller.Undo());
        Assert.Equal(Vector3.Zero, controller.SelectedPart!.fineOffset);
        Assert.True(controller.Undo());
        Assert.Equal(0f, controller.SelectedPart!.rollDegrees);
        Assert.Equal(undoNow - 3, controller.UndoCount);
        Assert.True(controller.CanRedo);
        Assert.True(controller.Redo());
        Assert.Equal(90f, controller.SelectedPart!.rollDegrees);
        Assert.True(controller.CanRedo);
        Assert.True(controller.Redo());
        Assert.True(controller.Redo());
        Assert.False(controller.CanRedo);
        Assert.Equal(10f, controller.SelectedPart!.fineRotationDegrees);
        Assert.Equal(reactorId, controller.SelectedPartId);
        Assert.True(controller.Validation.IsValid);
    }

    [Fact]
    public void FoldablePart_PreviewSeparatesFoldedAndDeployed_AndDeployToggleRejectedUntilBlockerRemoved()
    {
        Catalog catalog = ControllerCatalog();
        var controller = NewController(catalog);
        Assert.True(controller.SelectCatalogPart("mount"));
        Assert.True(controller.SelectInterface(HullId, "top_bow"));
        Assert.True(controller.AddPendingPart());
        string mountId = controller.SelectedPartId;

        // 选折叠件：surface+x 探测为“可收拢·展开受阻”；普通件能装，但展开净空会撞到 top_bow 上的安装座。
        Assert.True(controller.SelectCatalogPart("fold"));
        ShipDesignerInterfaceOption side = FindOption(controller, HullId, "surface+x");
        Assert.True(side.compatible);
        Assert.True(side.free);
        Assert.True(side.probeValid);
        Assert.True(side.probeDeployedBlocked);
        Assert.Equal("可收拢·展开受阻", side.StateLabel);
        Assert.True(controller.SelectInterface(HullId, "surface+x"));
        Assert.True(controller.PreviewCanInstall);
        Assert.False(controller.PreviewFullyValid);
        Assert.True(controller.PreviewHasDeployedBlocker);
        Assert.NotNull(controller.PreviewGhost);
        Assert.Equal(CraftFoldState.Folded, controller.PreviewGhost!.foldState);
        CraftValidationIssue deployed = Assert.Single(controller.PreviewReport!.issues, i => i.code == CraftValidationCode.DeployedClearanceBlocked);
        Assert.True(deployed.deployedOnly);
        Assert.Equal(mountId, deployed.otherPartId);
        Assert.Equal("展开受阻", ShipDesignerController.IssueBadge(deployed));
        Assert.True(ShipDesignerController.IsDeployedIssue(deployed));
        Assert.DoesNotContain(controller.PreviewReport.issues, i => i.code == CraftValidationCode.Collision);

        // 收拢可入列；入列后 3D 视口用橙色展开净空框高亮（由 SelectedReport/Validation 驱动）。
        Assert.True(controller.AddPendingPart());
        string foldId = controller.SelectedPartId;
        PartPlacement fold = controller.SelectedPart!;
        Assert.Equal(CraftFoldState.Folded, fold.foldState);
        Assert.True(controller.SelectedReport.HasDeployedBlocker);
        Assert.True(controller.SelectedReport.CanInstall);
        Assert.False(controller.SelectedReport.FullyValid);
        Assert.False(controller.Validation.IsValid);
        Assert.Contains(controller.Validation.issues, i => i.code == CraftValidationCode.DeployedClearanceBlocked && i.deployedOnly);

        // 展开被拒绝：收拢状态保持不变、不记撤销。
        int undoBefore = controller.UndoCount;
        Assert.False(controller.ToggleSelectedFold());
        Assert.Equal(CraftFoldState.Folded, fold.foldState);
        Assert.True(controller.StatusIsError);
        Assert.Contains("展开被拒绝", controller.StatusMessage);
        Assert.Equal(undoBefore, controller.UndoCount);

        // 删除阻挡的安装座后（安装座无子件，只有它自己），选中折叠件可成功展开；全设计校验恢复通过。
        Assert.True(controller.SelectPart(mountId));
        Assert.True(controller.DeleteSelected());
        Assert.Equal("", controller.SelectedPartId);
        Assert.True(controller.SelectPart(foldId));
        Assert.True(controller.ToggleSelectedFold());
        Assert.Equal(CraftFoldState.Deployed, fold.foldState);
        Assert.True(controller.SelectedReport.FullyValid);
        Assert.True(controller.Validation.IsValid);

        // 再收拢也合法。
        Assert.True(controller.SetSelectedFoldState(CraftFoldState.Folded));
        Assert.Equal(CraftFoldState.Folded, fold.foldState);
        Assert.True(controller.Validation.IsValid);
    }

    [Fact]
    public void Collision_AndOccupiedInterface_RejectedInPreview_WithNoDesignChange()
    {
        Catalog catalog = ControllerCatalog();
        CraftDesign design = SampleHull();
        design.hull.interfaces.Clear();
        design.hull.interfaces.Add(Surface("top_a", -1f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f));
        design.hull.interfaces.Add(Surface("top_b", -1.8f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f));
        var controller = NewController(catalog, design);

        Assert.True(controller.SelectCatalogPart("radiator"));
        Assert.True(controller.SelectInterface(HullId, "top_a"));
        Assert.True(controller.AddPendingPart());
        string firstId = controller.SelectedPartId;
        int undoAfterFirst = controller.UndoCount;

        // 同一接口已被占用：探测直接显示“已占用”。
        Assert.True(controller.SelectCatalogPart("radiator"));
        ShipDesignerInterfaceOption occupied = FindOption(controller, HullId, "top_a");
        Assert.True(occupied.occupied);
        Assert.Equal("已占用", occupied.StateLabel);

        // 相邻接口：预览有幽灵但安装碰撞；不能放置，设计不变、撤销栈不变。
        ShipDesignerInterfaceOption colliding = FindOption(controller, HullId, "top_b");
        Assert.True(colliding.compatible);
        Assert.False(colliding.probeValid);
        Assert.Equal("会冲突", colliding.StateLabel);
        Assert.True(controller.SelectInterface(HullId, "top_b"));
        Assert.False(controller.PreviewCanInstall);
        Assert.NotNull(controller.PreviewGhost);
        CraftValidationIssue collision = Assert.Single(controller.PreviewReport!.issues, i => i.code == CraftValidationCode.Collision);
        Assert.Equal(firstId, collision.otherPartId);
        Assert.Equal("安装碰撞", ShipDesignerController.IssueBadge(collision));
        Assert.False(controller.AddPendingPart());
        Assert.Single(controller.Design.ActiveParts);
        Assert.Equal(undoAfterFirst, controller.UndoCount);

        // 撤销第一步放置后，原接口恢复可选。
        Assert.True(controller.Undo());
        Assert.Empty(controller.Design.ActiveParts);
        Assert.True(controller.SelectCatalogPart("radiator"));
        ShipDesignerInterfaceOption freed = FindOption(controller, HullId, "top_a");
        Assert.False(freed.occupied);
        Assert.True(controller.SelectInterface(HullId, "top_a"));
        Assert.True(controller.PreviewCanInstall);
        Assert.True(controller.AddPendingPart());
    }

    [Fact]
    public void DockingInterface_IsReportedIncompatible_AndCannotReceiveParts()
    {
        Catalog catalog = ControllerCatalog();
        var controller = NewController(catalog);
        Assert.True(controller.SelectCatalogPart("docking"));
        Assert.True(controller.SelectInterface(HullId, "surface-z"));
        Assert.True(controller.AddPendingPart());
        string portId = controller.SelectedPartId;

        Assert.True(controller.SelectCatalogPart("radiator"));
        ShipDesignerInterfaceOption dock = FindOption(controller, portId, "dock");
        Assert.False(dock.compatible);
        Assert.False(dock.probeValid);
        Assert.Equal("不兼容", dock.StateLabel);
        Assert.Contains("对接接口", dock.reason);
        Assert.True(controller.SelectInterface(portId, "dock"));
        Assert.False(controller.PreviewCanInstall);
        Assert.Null(controller.PreviewGhost);
        Assert.False(controller.AddPendingPart());
        Assert.Contains(controller.PreviewReport!.issues, i => i.code == CraftValidationCode.InterfaceKindMismatch);
    }

    [Fact]
    public void DeleteCascade_UndoRedo_AndHullExpansion_DoesNotMoveMountedParts()
    {
        Catalog catalog = ControllerCatalog();
        var controller = NewController(catalog);
        Assert.True(controller.SelectCatalogPart("mount"));
        Assert.True(controller.SelectInterface(HullId, "top_bow"));
        Assert.True(controller.AddPendingPart());
        string mountId = controller.SelectedPartId;
        Assert.True(controller.SelectCatalogPart("reactor"));
        Assert.True(controller.SelectInterface(mountId, "reactor_socket"));
        Assert.True(controller.AddPendingPart());
        string reactorId = controller.SelectedPartId;

        Assert.True(controller.SelectPart(mountId));
        Assert.True(controller.DeleteSelected());
        Assert.Empty(controller.Design.ActiveParts);
        Assert.Equal("", controller.SelectedPartId);
        Assert.Equal(3, controller.UndoCount);
        Assert.True(controller.Undo());
        Assert.Equal(2, ActiveCount(controller.Design));
        Assert.NotNull(controller.Design.FindPart(mountId));
        Assert.True(controller.Design.FindPart(mountId)!.cancelled == false);
        Assert.NotNull(controller.Design.FindPart(reactorId));
        Assert.True(controller.Undo()); // 撤销反应堆放置
        Assert.Equal(1, ActiveCount(controller.Design));
        Assert.True(controller.Redo());
        Assert.Equal(2, ActiveCount(controller.Design));
        Assert.True(controller.Redo()); // 重做级联删除
        Assert.Empty(controller.Design.ActiveParts);

        // 撤销级联删除恢复两件后做船体扩建：尺寸变化不移动已装件（核心用相对变换；接口位置由船体数据决定，默认不动）。
        Assert.True(controller.Undo());
        Assert.Equal(2, ActiveCount(controller.Design));
        PartPlacement mount = controller.Design.FindPart(mountId)!;
        PartPlacement reactor = controller.Design.FindPart(reactorId)!;
        Vector3 mountLocal = mount.localPosition;
        Vector3 reactorLocal = reactor.localPosition;
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, mount, catalog.TryLookup, out PartWorldTransform mw0));
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, reactor, catalog.TryLookup, out PartWorldTransform rw0));
        Vector3 mountWorld = mw0.position;
        Vector3 reactorWorld = rw0.position;

        Assert.True(controller.NudgeHullBounds(0, 4f));
        Assert.Equal(new Vector3(16f, 4f, 10f), controller.Design.hull.bounds);
        Assert.Equal(mountLocal, mount.localPosition);
        Assert.Equal(reactorLocal, reactor.localPosition);
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, mount, catalog.TryLookup, out PartWorldTransform mw1));
        Assert.True(ShipGeometry.TryResolveWorldRaw(controller.Design, reactor, catalog.TryLookup, out PartWorldTransform rw1));
        AssertNear(mountWorld, mw1.position);
        AssertNear(reactorWorld, rw1.position);
        Assert.True(controller.Validation.IsValid);
        Assert.Contains("保持原相对位置", controller.StatusMessage);

        Assert.True(controller.Undo());
        Assert.Equal(new Vector3(12f, 4f, 10f), controller.Design.hull.bounds);
        // 最小尺寸 1m 夹取；无效数值拒绝。
        Assert.True(controller.SetHullBounds(new Vector3(0f, -2f, 0f)));
        Assert.Equal(new Vector3(1f, 1f, 1f), controller.Design.hull.bounds);
        Assert.False(controller.SetHullBounds(new Vector3(float.NaN, 4f, 10f)));
        Assert.Equal(new Vector3(1f, 1f, 1f), controller.Design.hull.bounds);
    }

    [Fact]
    public void SaveDraft_UsesInjectedSaver_AndPersistsInvalidDraftToo()
    {
        Catalog catalog = ControllerCatalog();
        int calls = 0;
        CraftDesign? lastSaved = null;
        Func<CraftDesign, CraftDesign> saver = d =>
        {
            calls++;
            CraftDesign copy = d.Clone();
            copy.designId = "saved-design-7";
            copy.revision = 7;
            lastSaved = copy;
            return copy;
        };
        var controller = NewController(catalog, SampleHull(), saver);
        Assert.True(controller.SelectCatalogPart("mount"));
        Assert.True(controller.SelectInterface(HullId, "top_bow"));
        Assert.True(controller.AddPendingPart());
        CraftDesign? saved = controller.SaveDraft();
        Assert.NotNull(saved);
        Assert.Same(lastSaved, saved);
        Assert.Equal(1, calls);
        Assert.Equal("saved-design-7", controller.Design.designId);
        Assert.Equal(7, controller.Design.revision);
        Assert.Equal(7, saved!.revision);
        Assert.Single(saved.ActiveParts);
        Assert.Contains("草稿已保存", controller.StatusMessage);
        Assert.False(controller.StatusIsError);

        // 校验不通过的草稿也允许保存（是否可施工由船坞/订单另行判定），状态里明确提示仍有问题。
        Assert.True(controller.SelectCatalogPart("fold"));
        Assert.True(controller.SelectInterface(HullId, "surface+x"));
        Assert.True(controller.AddPendingPart());
        Assert.False(controller.Validation.IsValid);
        CraftDesign? savedInvalid = controller.SaveDraft();
        Assert.NotNull(savedInvalid);
        Assert.Equal(2, calls);
        Assert.Contains("校验问题", controller.StatusMessage);
        Assert.False(controller.StatusIsError);

        // 保存器异常：返回 null、状态栏报错、不抛到 UI 线程。
        var failing = NewController(catalog, SampleHull(), _ => throw new InvalidOperationException("disk full"));
        Assert.Null(failing.SaveDraft());
        Assert.True(failing.StatusIsError);
        Assert.Contains("保存草稿失败", failing.StatusMessage);
        Assert.Contains("disk full", failing.StatusMessage);
    }

    [Fact]
    public void StoreRequire_SaveDraft_IncrementsRevision_AndScribeRoundTripsEverything()
    {
        Catalog catalog = ControllerCatalog();
        Game previous = Current.Game;
        string path = Path.Combine(Path.GetTempPath(), "pfl_shipdesign_" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            var store = new CraftDesignStore(game);
            game.components = new List<GameComponent> { store };
            Current.Game = game;
            Assert.Same(store, CraftDesignStore.Require());

            CraftDesign draft = store.CreateDraft(CraftKind.Ship, "Scribe 往返");
            draft.hull.defName = "def_hull";
            draft.hull.bounds = new Vector3(12f, 4f, 10f);
            draft.hull.mapWidth = 12;
            draft.hull.mapHeight = 10;
            draft.hull.hasMap = true;
            draft.hull.interfaces.AddRange(SampleHull().hull.interfaces);
            draft.hull.interfaces.Add(Surface("extra_top", 0f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3f, 3f));
            string draftId = draft.designId;
            Assert.False(string.IsNullOrEmpty(draftId));

            // 不传 saver：走默认 CraftDesignStore.Require().SaveDraft。
            var controller = new ShipDesignerController(draft, catalog.TryLookup, catalog.Names);
            Assert.True(controller.SelectCatalogPart("mount"));
            Assert.True(controller.SelectInterface(HullId, "top_bow"));
            Assert.True(controller.AddPendingPart());
            string mountId = controller.SelectedPartId;
            Assert.True(controller.SelectCatalogPart("reactor"));
            Assert.True(controller.SelectInterface(mountId, "reactor_socket"));
            Assert.True(controller.AddPendingPart());
            string reactorId = controller.SelectedPartId;
            Assert.True(controller.SetSelectedRoll(90f));
            Assert.True(controller.SetSelectedFineOffset(new Vector3(0.1f, 0f, 0f)));
            Assert.True(controller.SetSelectedFineRotation(5f));

            CraftDesign? saved1 = controller.SaveDraft();
            Assert.NotNull(saved1);
            Assert.NotSame(controller.Design, saved1);
            Assert.Equal(draftId, saved1!.designId);
            Assert.Equal(1, saved1.revision);
            Assert.Equal(1, controller.Design.revision);
            Assert.Equal(2, saved1.parts.Count);
            Assert.Equal(2, store.GetCopy(draftId)!.parts.Count);
            Assert.Equal(1, store.Peek(draftId)!.revision);

            // 工作副本继续编辑不会改到已保存副本；第二次保存修订号 +1。
            Assert.True(controller.SetSelectedFineRotation(0f));
            var savedCopy = store.GetCopy(draftId)!;
            PartPlacement savedReactor = savedCopy.FindPart(reactorId)!;
            Assert.Equal(5f, savedReactor.fineRotationDegrees, 4);
            CraftDesign? saved2 = controller.SaveDraft();
            Assert.NotNull(saved2);
            Assert.Equal(2, saved2!.revision);
            Assert.Equal(2, store.Peek(draftId)!.revision);
            Assert.Equal(0f, saved2.FindPart(reactorId)!.fineRotationDegrees, 4);
            Assert.Equal(0.1f, saved2.FindPart(reactorId)!.fineOffset.X, 4);

            // Scribe 往返：Store + 设计 + 接口 + 零件相对变换/微调/折叠状态。
            Scribe.saver.InitSaving(path, "store");
            store.ExposeData();
            Scribe.saver.FinalizeSaving();
            Assert.True(File.Exists(path));

            var loaded = new CraftDesignStore(null);
            // 与 AutoStageSwitchTests 同款收尾：FinalizeLoading 会走 Prefs.LogVerbose（需要完整游戏运行态），
            // 托管测试里用 ExitNode + mode=Inactive 结束根节点。
            Scribe.loader.InitLoading(path);
            loaded.ExposeData();
            Scribe.ExitNode();
            Scribe.mode = LoadSaveMode.Inactive;
            Assert.Single(loaded.AllDesigns);
            CraftDesign restored = loaded.AllDesigns[0];
            Assert.Equal(draftId, restored.designId);
            Assert.Equal("Scribe 往返", restored.name);
            Assert.Equal(CraftKind.Ship, restored.kind);
            Assert.Equal(2, restored.revision);
            Assert.Equal(new Vector3(12f, 4f, 10f), restored.hull.bounds);
            Assert.True(restored.hull.hasMap);
            Assert.Equal(12, restored.hull.mapWidth);
            Assert.Equal(10, restored.hull.mapHeight);
            Assert.Equal("def_hull", restored.hull.defName);
            Assert.Equal(9, restored.hull.interfaces.Count);
            CraftPartInterfaceDef? extra = restored.hull.interfaces.Find(i => i.id == "extra_top");
            Assert.NotNull(extra);
            Assert.Equal(CraftMountKind.Surface, extra!.kind);
            Assert.Equal(2f, extra.y, 4);
            Assert.Equal(3f, extra.width, 4);
            Assert.Equal(2, restored.parts.Count);
            PartPlacement restoredMount = restored.FindPart(mountId)!;
            PartPlacement restoredReactor = restored.FindPart(reactorId)!;
            Assert.False(restoredMount.cancelled);
            Assert.Equal(HullId, restoredMount.parentPartId);
            Assert.Equal("top_bow", restoredMount.parentInterfaceId);
            Assert.Equal(mountId, restoredReactor.parentPartId);
            Assert.Equal("reactor_socket", restoredReactor.parentInterfaceId);
            Assert.Equal(90f, restoredReactor.rollDegrees, 4);
            // 第二次保存前工作副本把微调旋转改回 0；Store 里的修订 2 才是 Scribe 写出的内容。
            Assert.Equal(0f, restoredReactor.fineRotationDegrees, 4);
            AssertNear(new Vector3(0.1f, 0f, 0f), restoredReactor.fineOffset);
            // localPosition 相对父件（安装座）：socket (0,0.3,0) + 0.92 间隙外移 + 微调 (0.1,0,0) = (0.1,1.22,0)。
            AssertNear(new Vector3(0.1f, 1.22f, 0f), restoredReactor.localPosition);
            Assert.True(ShipGeometry.TryResolveWorldRaw(restored, restoredReactor, catalog.TryLookup, out PartWorldTransform restoredWorld));
            AssertNear(new Vector3(4.6f, 3.54f, 0f), restoredWorld.position); // 安装座 (4.5,2.32,0) + (0.1,1.22,0)
            Assert.True(restoredReactor.localRotation != default);
            Assert.True(ShipGeometry.ValidateAll(restored, catalog.TryLookup).IsValid);

            // 读档后 nextDesignNumber 也恢复：新草稿不会撞已有 designId。
            CraftDesign next = loaded.CreateDraft(CraftKind.Ship, "next");
            Assert.NotEqual(draftId, next.designId);
            Assert.Equal(2, loaded.AllDesigns.Count);
        }
        finally
        {
            if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
            Current.Game = previous;
            if (File.Exists(path)) File.Delete(path);
        }
    }


    [Fact]
    public void SamplePartsXml_DeclaresAllT04Shapes_AndEveryElementBindsToCode()
    {
        string path = Path.Combine(RepoRoot(), "1.7", "Defs", "ShipParts", "ShipParts_Assembly.xml");
        XDocument doc = XDocument.Load(path);
        var baseFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "defName", "label", "labelShort", "description", "ignoreConfigErrors", "modExtensions"
        };
        List<XElement> defs = doc.Root!.Elements("ShipPartDef").ToList();
        Assert.True(defs.Count >= 6, "样例零件应至少包含 6 个 ShipPartDef（含调试船体接口布局）");
        foreach (XElement def in defs)
        {
            string name = def.Element("defName")?.Value ?? "<缺 defName>";
            Assert.StartsWith("PF_ShipPart_Debug_", name);
            Assert.False(string.IsNullOrEmpty(def.Element("category")?.Value), name + ": 缺 category");
            foreach (XElement el in def.Elements())
            {
                string field = el.Name.LocalName;
                bool declared = typeof(ShipPartDef).GetField(field, BindingFlags.Public | BindingFlags.Instance) != null ||
                    baseFields.Contains(field);
                Assert.True(declared, name + ": <" + field + "> 不是 ShipPartDef 的字段（RimWorld 会静默忽略）");
            }
            XElement? interfaces = def.Element("interfaces");
            if (interfaces == null) continue;
            foreach (XElement li in interfaces.Elements("li"))
            {
                foreach (XElement el in li.Elements())
                {
                    bool declared = typeof(CraftPartInterfaceDef).GetField(el.Name.LocalName, BindingFlags.Public | BindingFlags.Instance) != null;
                    Assert.True(declared, name + ": 接口字段 <" + el.Name.LocalName + "> 不存在（RimWorld 会静默忽略）");
                }
            }
        }
        var byName = defs.ToDictionary(d => d.Element("defName")!.Value, d => d);

        // ① 自由表面吸附件：不需要安装座，带质量/尺寸/assemblyCost/微调范围。
        XElement radiator = byName["PF_ShipPart_Debug_Radiator"];
        Assert.NotEqual("true", radiator.Element("requiresSocket")?.Value);
        Assert.NotNull(radiator.Element("assemblyCost"));
        Assert.True(float.Parse(radiator.Element("massKg")!.Value, CultureInfo.InvariantCulture) > 0f);
        Assert.Equal(2.0, ParseFloat(radiator, "boundsX"), 3);
        Assert.Equal(0.4, ParseFloat(radiator, "boundsY"), 3);
        Assert.Equal(1.4, ParseFloat(radiator, "boundsZ"), 3);

        // ② 重件：requiresSocket=true 且不能作为表面宿主；①+② 尺寸与控制器/纯测试用的测试目录一致。
        XElement reactor = byName["PF_ShipPart_Debug_ReactorUnit"];
        Assert.Equal("true", reactor.Element("requiresSocket")!.Value);
        Assert.Equal("false", reactor.Element("surfaceMountable")!.Value);
        Assert.Equal(2.4, ParseFloat(reactor, "boundsX"), 3);
        Assert.Equal(1.8, ParseFloat(reactor, "boundsY"), 3);
        Assert.Equal(2.4, ParseFloat(reactor, "boundsZ"), 3);
        Assert.NotNull(reactor.Element("assemblyCost"));

        // ③ 折叠件：收拢小、展开大且带净空。
        XElement fold = byName["PF_ShipPart_Debug_FoldRadiator"];
        Assert.Equal("true", fold.Element("folds")!.Value);
        Assert.Equal(2.0, ParseFloat(fold, "boundsX"), 3);
        Assert.Equal(0.6, ParseFloat(fold, "boundsY"), 3);
        Assert.Equal(1.8, ParseFloat(fold, "boundsZ"), 3);
        Assert.Equal(2.0, ParseFloat(fold, "foldedBoundsX"), 3);
        Assert.Equal(0.35, ParseFloat(fold, "foldedBoundsY"), 3);
        Assert.Equal(1.8, ParseFloat(fold, "foldedBoundsZ"), 3);
        Assert.Equal(0.6, ParseFloat(fold, "deployedClearanceX"), 3);
        Assert.Equal(1.2, ParseFloat(fold, "deployedClearanceY"), 3);
        Assert.Equal(1.4, ParseFloat(fold, "deployedClearanceZ"), 3);

        // ④ 对接件：提供 kind=Docking 的 dock 接口（朝外 +Y 面）。
        XElement docking = byName["PF_ShipPart_Debug_DockingPort"];
        XElement dock = docking.Element("interfaces")!.Elements("li").Single(li => li.Element("id")!.Value == "dock");
        Assert.Equal("Docking", dock.Element("kind")!.Value);
        Assert.Equal(1.6, ParseFloat(dock, "width"), 3);
        Assert.Equal(1.6, ParseFloat(dock, "height"), 3);
        Assert.Equal(0.6, ParseFloat(dock, "y"), 3);
        Assert.Equal("1", dock.Element("normalY")!.Value);
        Assert.Equal("true", dock.Element("supportsTraversable")!.Value);
        Assert.Equal("true", dock.Element("supportsMechanical")!.Value);
        Assert.Equal("0.5", dock.Element("channelMinLength")!.Value);
        Assert.Equal("8", dock.Element("channelMaxLength")!.Value);

        // ⑤ 安装座：提供 kind=Socket 的 reactor_socket，承托面 2.6x2.6 能容下 2.4x2.4 的反应堆。
        XElement mount = byName["PF_ShipPart_Debug_ReactorMount"];
        XElement socket = mount.Element("interfaces")!.Elements("li").Single(li => li.Element("id")!.Value == "reactor_socket");
        Assert.Equal("Socket", socket.Element("kind")!.Value);
        Assert.Equal(2.6, ParseFloat(socket, "width"), 3);
        Assert.Equal(2.6, ParseFloat(socket, "height"), 3);
        Assert.Equal(0.3, ParseFloat(socket, "y"), 3);
        Assert.Equal(3.0, ParseFloat(mount, "boundsX"), 3);
        Assert.Equal(0.6, ParseFloat(mount, "boundsY"), 3);
        Assert.Equal(3.0, ParseFloat(mount, "boundsZ"), 3);

        // 调试船体：12x4x10m，8 个显式表面接口（覆盖 6 个动态表面 ID + 顶面船首/船尾额外接口）。
        XElement hull = byName["PF_ShipPart_Debug_HullFrame"];
        Assert.Equal("hull", hull.Element("category")!.Value);
        Assert.Equal(12.0, ParseFloat(hull, "boundsX"), 3);
        Assert.Equal(4.0, ParseFloat(hull, "boundsY"), 3);
        Assert.Equal(10.0, ParseFloat(hull, "boundsZ"), 3);
        List<XElement> hullIfaces = hull.Element("interfaces")!.Elements("li").ToList();
        Assert.Equal(8, hullIfaces.Count);
        var hullIfaceIds = new HashSet<string>(hullIfaces.Select(li => li.Element("id")!.Value));
        foreach (string expected in new[] { "surface+y", "surface-y", "surface+x", "surface-x", "surface+z", "surface-z", "top_bow", "top_stern" })
            Assert.Contains(expected, hullIfaceIds);
        XElement topBow = hullIfaces.Single(li => li.Element("id")!.Value == "top_bow");
        Assert.Equal(4.5, ParseFloat(topBow, "x"), 3);
        Assert.Equal(2.0, ParseFloat(topBow, "y"), 3);
        Assert.Equal("Surface", topBow.Element("kind")!.Value);
        Assert.Equal("1", topBow.Element("normalY")!.Value);
    }

    private static float ParseFloat(XElement parent, string elementName)
        => float.Parse(parent.Element(elementName)?.Value ?? "0", CultureInfo.InvariantCulture);

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "1.7", "Defs")) && Directory.Exists(Path.Combine(d.FullName, "Source")))
                return d.FullName;
        throw new DirectoryNotFoundException("Repository root");
    }

    private static int ActiveCount(CraftDesign design)
    {
        int count = 0;
        foreach (PartPlacement _ in design.ActiveParts) count++;
        return count;
    }
}
