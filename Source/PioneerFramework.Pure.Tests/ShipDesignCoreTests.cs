using System;
using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests;

/// <summary>
/// 工作项 B / T04 的纯核验收：不规则船体上的自由吸附件、必需安装座的重件、折叠件收拢可装但展开净空受阻分报、
/// 接口滚转/微调越界与真实碰撞拒绝、合法微调通过、船首扩建不漂移、对接接口不可挂件、级联删除与重复 ID。
/// 全部只经 ShipGeometry（与设计器/施工/太空共用同一份几何），不另写判据。
/// </summary>
public class ShipDesignCoreTests
{
    private const string HullId = "hull";
    private const float Tol = 1e-3f;
    private static readonly float[] DiscreteRolls = { 0f, 90f };

    private sealed class Catalog
    {
        private readonly Dictionary<string, CraftPartShape> shapes = new(StringComparer.Ordinal);

        public Catalog Add(CraftPartShape shape)
        {
            shapes[shape.defName] = shape;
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
        Vector3 up, float width, float height, bool allowRotation = true, bool continuous = true, float[]? allowed = null,
        float fineOffset = 0f, float fineRotation = 0f, bool allowFolded = true)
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
            fineOffsetMeters = fineOffset,
            fineRotationDegrees = fineRotation,
            allowFolded = allowFolded
        };

    private static CraftPartInterfaceDef Surface(string id, float x, float y, float z, Vector3 normal, Vector3 up,
        float width, float height, bool allowRotation = true, bool continuous = true, float[]? allowed = null,
        float fineOffset = 0f, float fineRotation = 0f, bool allowFolded = true)
        => Iface(CraftMountKind.Surface, id, x, y, z, normal, up, width, height, allowRotation, continuous, allowed,
            fineOffset, fineRotation, allowFolded);

    private static CraftPartInterfaceDef Socket(string id, float x, float y, float z, Vector3 normal, Vector3 up,
        float width, float height, bool allowRotation = true, bool continuous = true, float[]? allowed = null,
        float fineOffset = 0f, float fineRotation = 0f, bool allowFolded = true)
        => Iface(CraftMountKind.Socket, id, x, y, z, normal, up, width, height, allowRotation, continuous, allowed,
            fineOffset, fineRotation, allowFolded);

    private static CraftDesign Design(Vector3 hullBounds, params CraftPartInterfaceDef[] interfaces)
    {
        var hull = new CraftHullSpec
        {
            instanceId = HullId,
            bounds = hullBounds,
            // 测试船体只暴露显式接口，避免动态表面在同面额外生成节点干扰断言。
            surfaceMountable = false
        };
        hull.interfaces.AddRange(interfaces);
        return new CraftDesign { designId = "ship-design-test", name = "T04", kind = CraftKind.Ship, hull = hull };
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = Tol)
    {
        Assert.True(Vector3.Distance(expected, actual) <= tolerance,
            $"expected {expected}, actual {actual}, tolerance {tolerance}");
    }

    private static bool TryAdd(CraftDesign design, string defName, string parent, string iface, Catalog catalog,
        out PartPlacement? placement, out PartPlacementReport report, float roll = 0f, Vector3 fineOffset = default,
        float fineRotation = 0f, string? instanceId = null)
        => ShipGeometry.TryAddPart(design, defName, parent, iface, catalog.TryLookup, out placement, out report,
            roll, fineOffset, fineRotation, instanceId);

    private static bool ContainsCode(IEnumerable<CraftValidationIssue> issues, CraftValidationCode code, string? messagePart = null)
    {
        foreach (CraftValidationIssue issue in issues)
        {
            if (issue.code != code) continue;
            if (messagePart == null || (issue.message != null && issue.message.Contains(messagePart, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    // 样例外形（与 1.7/Defs/ShipParts/ShipParts_Assembly.xml 同尺寸）：
    // 散热器 2x0.4x1.4；反应堆机组 2.4x1.8x2.4（requiresSocket）；安装座 3x0.6x3（Socket 2.6x2.6）；
    // 折叠散热板 2x0.6x1.8 / 收拢 2x0.35x1.8 / 展开净空 (0.6,1.2,1.4)；对接端口 2.2x1.2x2.0。
    private static Catalog SampleCatalog()
    {
        var mount = Shape("mount", new Vector3(3f, 0.6f, 3f), interfaces:
            new[] { Socket("reactor_socket", 0f, 0.3f, 0f, Vector3.UnitY, Vector3.UnitZ, 2.6f, 2.6f, fineOffset: 0.2f, fineRotation: 15f) });
        return new Catalog()
            .Add(Shape("radiator", new Vector3(2f, 0.4f, 1.4f), fineOffsetMeters: 0.3f, fineRotationDegrees: 10f))
            .Add(Shape("reactor", new Vector3(2.4f, 1.8f, 2.4f), requiresSocket: true, surfaceMountable: false,
                fineOffsetMeters: 0.2f, fineRotationDegrees: 10f))
            .Add(mount)
            .Add(Shape("fold", new Vector3(2f, 0.6f, 1.8f), folds: true, foldedBounds: new Vector3(2f, 0.35f, 1.8f),
                deployedClearance: new Vector3(0.6f, 1.2f, 1.4f), fineOffsetMeters: 0.25f, fineRotationDegrees: 15f))
            .Add(Shape("docking", new Vector3(2.2f, 1.2f, 2f), interfaces: new[]
            {
                Iface(CraftMountKind.Docking, "dock", 0f, 0.6f, 0f, Vector3.UnitY, Vector3.UnitZ, 1.6f, 1.6f,
                    allowRotation: false, continuous: false)
            }));
    }

    /// <summary>样例船体接口布局（与 XML 的 PF_ShipPart_Debug_HullFrame 一致，12x4x10m）。</summary>
    private static CraftDesign SampleHull() => Design(new Vector3(12f, 4f, 10f),
        Surface("surface+y", 0f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
        Surface("top_bow", 4.5f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f),
        Surface("top_stern", -4.5f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f),
        Surface("surface+x", 6f, 0f, 0f, Vector3.UnitX, Vector3.UnitY, 4f, 3.4f),
        Surface("surface-x", -6f, 0f, 0f, -Vector3.UnitX, Vector3.UnitY, 4f, 3.4f),
        Surface("surface+z", 0f, 0f, 5f, Vector3.UnitZ, Vector3.UnitY, 4f, 3f),
        Surface("surface-z", 0f, 0f, -5f, -Vector3.UnitZ, Vector3.UnitY, 4f, 3f),
        Surface("surface-y", 0f, -2f, 0f, -Vector3.UnitY, Vector3.UnitZ, 4f, 4f));

    [Fact]
    public void FreeSurfaceParts_OnIrregularHull_StayStableAcrossBowExpansion()
    {
        Catalog catalog = SampleCatalog();
        var hull = new CraftHullSpec { instanceId = HullId, bounds = new Vector3(12f, 4f, 10f), surfaceMountable = false };
        hull.interfaces.AddRange(new[]
        {
            Surface("top_stern", -4.5f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f),
            Surface("surface+x", 6f, 0f, 0f, Vector3.UnitX, Vector3.UnitY, 4f, 3.4f),
            Surface("surface+z", 0f, 0f, 5f, Vector3.UnitZ, Vector3.UnitY, 4f, 3f)
        });
        var design = new CraftDesign { designId = "irregular", kind = CraftKind.Ship, hull = hull };
        // 不规则甲板轮廓：中段宽、船首收窄（只用于预览/定位，不参与校验几何）。
        for (int x = -5; x <= 3; x++)
            for (int z = -2; z <= 2; z++)
                design.hullCells.Add(new CraftHullCell(x, z));
        for (int x = 4; x <= 5; x++)
            for (int z = -1; z <= 1; z++)
                design.hullCells.Add(new CraftHullCell(x, z));

        Assert.True(TryAdd(design, "radiator", HullId, "top_stern", catalog, out PartPlacement? top, out PartPlacementReport topReport));
        Assert.True(TryAdd(design, "radiator", HullId, "surface+x", catalog, out PartPlacement? side, out _));
        Assert.True(TryAdd(design, "radiator", HullId, "surface+z", catalog, out PartPlacement? bow, out _));
        Assert.True(topReport.CanInstall);
        Assert.NotNull(top);
        Assert.NotNull(side);
        Assert.NotNull(bow);
        AssertNear(new Vector3(-4.5f, 2.22f, 0f), top!.localPosition);
        AssertNear(new Vector3(6.22f, 0f, 0f), side!.localPosition);
        AssertNear(new Vector3(0f, 0f, 5.22f), bow!.localPosition);
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);

        // 记录扩建前已装件的相对位置与世界变换。
        var ids = new[] { top.instanceId, side.instanceId, bow.instanceId };
        var localBefore = new Vector3[ids.Length];
        var worldBefore = new Vector3[ids.Length];
        var rotBefore = new Quaternion[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            PartPlacement part = design.FindPart(ids[i])!;
            localBefore[i] = part.localPosition;
            Assert.True(ShipGeometry.TryResolveWorldRaw(design, part, catalog.TryLookup, out PartWorldTransform world));
            worldBefore[i] = world.position;
            rotBefore[i] = world.rotation;
        }

        // 船首扩建：船体包围盒中心仍在原点，船首接口/甲板格随之延长，并新增一个顶面接口。
        design.hull.bounds = new Vector3(16f, 4f, 10f);
        for (int x = 6; x <= 7; x++)
            for (int z = -1; z <= 1; z++)
                design.hullCells.Add(new CraftHullCell(x, z));
        CraftPartInterfaceDef bowFace = hull.interfaces.Find(i => i.id == "surface+z")!;
        bowFace.z = 7f; // 新船首面（原 5m 处）——模拟船体重建后接口外移。
        hull.interfaces.Add(Surface("top_bow", 6f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 3.2f, 3.2f));

        Assert.True(ShipGeometry.TryAddPart(design, "radiator", HullId, "top_bow", catalog.TryLookup,
            out PartPlacement? added, out PartPlacementReport addedReport));
        Assert.NotNull(added);
        Assert.True(addedReport.CanInstall);

        // 关键：改 hull.bounds / 移动接口 / 新增甲板格都不会重算已装件的相对变换，更不会跟着包围盒中心漂移。
        for (int i = 0; i < ids.Length; i++)
        {
            PartPlacement part = design.FindPart(ids[i])!;
            Assert.Equal(localBefore[i], part.localPosition);
            Assert.True(ShipGeometry.TryResolveWorldRaw(design, part, catalog.TryLookup, out PartWorldTransform world));
            Assert.Equal(worldBefore[i], world.position);
            Assert.Equal(rotBefore[i], world.rotation);
        }
        Assert.Equal(new Vector3(16f, 4f, 10f), design.hull.bounds);
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);
    }

    [Fact]
    public void HeavySocketPart_RejectedOnSurface_AcceptedOnSocket_AndSmallSocketRejected()
    {
        Catalog catalog = SampleCatalog();
        Catalog narrowCatalog = SampleCatalog()
            .Add(Shape("narrow_mount", new Vector3(3f, 0.6f, 3f), interfaces: new[]
            {
                Socket("reactor_socket", 0f, 0.3f, 0f, Vector3.UnitY, Vector3.UnitZ, 2.0f, 2.0f)
            }));
        CraftDesign design = SampleHull();

        // 缺座：反应堆直接装船体表面 → 核心拒绝（requiresSocket 只能上 Socket 接口）。
        bool created = ShipGeometry.TryCreatePlacement(design, "reactor", HullId, "top_bow", catalog.TryLookup,
            out _, out PartPlacementReport surfaceReport);
        Assert.False(created);
        Assert.Contains(surfaceReport.issues, i => i.code == CraftValidationCode.InterfaceKindMismatch);
        Assert.True(ContainsCode(surfaceReport.issues, CraftValidationCode.InterfaceKindMismatch, "需要实体安装座"));
        Assert.False(TryAdd(design, "reactor", HullId, "top_bow", catalog, out _, out PartPlacementReport addReport));
        Assert.Contains(addReport.issues, i => i.code == CraftValidationCode.InterfaceKindMismatch);
        Assert.Empty(design.ActiveParts);

        // 先装安装座，再把反应堆装到 reactor_socket。
        Assert.True(TryAdd(design, "mount", HullId, "top_bow", catalog, out PartPlacement? mount, out _));
        Assert.NotNull(mount);
        Assert.True(TryAdd(design, "reactor", mount!.instanceId, "reactor_socket", catalog, out PartPlacement? reactor, out PartPlacementReport reactorReport));
        Assert.NotNull(reactor);
        Assert.True(reactorReport.CanInstall);
        Assert.Equal(mount.instanceId, reactor!.parentPartId);
        Assert.Equal("reactor_socket", reactor.parentInterfaceId);
        Assert.True(ShipGeometry.TryResolveWorldRaw(design, reactor, catalog.TryLookup, out PartWorldTransform reactorWorld));
        AssertNear(new Vector3(4.5f, 3.54f, 0f), reactorWorld.position);
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);

        // 安装座承托面太小（2.0m < 2.4m）→ 单独报 InterfaceTooSmall，而不是笼统“接口不符”。
        Assert.True(TryAdd(design, "narrow_mount", HullId, "surface+y", narrowCatalog, out PartPlacement? narrow, out _));
        Assert.NotNull(narrow);
        Assert.False(TryAdd(design, "reactor", narrow!.instanceId, "reactor_socket", narrowCatalog, out _, out PartPlacementReport smallReport));
        Assert.True(ContainsCode(smallReport.issues, CraftValidationCode.InterfaceTooSmall));
        Assert.Equal(3, CountActive(design)); // 安装座 + 反应堆 + 第二个（窄口）安装座；窄口上的反应堆没有入列。
    }

    [Fact]
    public void FoldablePart_FoldedInstallOk_DeployedClearanceBlocked_ReportedSeparately()
    {
        Catalog catalog = SampleCatalog();
        CraftDesign design = SampleHull();
        Assert.True(TryAdd(design, "mount", HullId, "top_bow", catalog, out PartPlacement? mount, out _));
        Assert.NotNull(mount);

        // 收拢状态：挂接 + 收拢体积不碰安装座；但展开净空（更大且外扩）会撞到安装座。
        Assert.True(ShipGeometry.TryCreatePlacement(design, "fold", HullId, "surface+x", catalog.TryLookup,
            out PartPlacement? preview, out PartPlacementReport previewReport));
        Assert.NotNull(preview);
        Assert.Equal(CraftFoldState.Folded, preview!.foldState);
        Assert.True(previewReport.mountValid);
        Assert.True(previewReport.foldedValid);
        Assert.False(previewReport.deployedValid);
        Assert.True(previewReport.CanInstall);
        Assert.False(previewReport.FullyValid);
        Assert.True(previewReport.HasDeployedBlocker);
        Assert.False(ContainsCode(previewReport.issues, CraftValidationCode.Collision)); // 安装状态不碰撞
        CraftValidationIssue deployedIssue = Assert.Single(previewReport.issues, i => i.code == CraftValidationCode.DeployedClearanceBlocked);
        Assert.True(deployedIssue.deployedOnly);
        Assert.Equal(mount!.instanceId, deployedIssue.otherPartId);

        // 折叠件默认收拢安装：可入列，但全设计校验仍指出展开受阻，二者分开反馈。
        Assert.True(TryAdd(design, "fold", HullId, "surface+x", catalog, out PartPlacement? fold, out PartPlacementReport foldReport));
        Assert.NotNull(fold);
        Assert.Equal(CraftFoldState.Folded, fold!.foldState);
        Assert.True(foldReport.HasDeployedBlocker);
        CraftValidationReport all = ShipGeometry.ValidateAll(design, catalog.TryLookup);
        Assert.False(all.IsValid);
        CraftValidationIssue blocked = Assert.Single(all.issues, i =>
            i.code == CraftValidationCode.DeployedClearanceBlocked || i.code == CraftValidationCode.DeployedCollision);
        Assert.True(blocked.deployedOnly);

        // 尝试展开：只有展开校验失败；若上层据此拒绝展开，收拢状态仍应保持合法。
        fold.foldState = CraftFoldState.Deployed;
        PartPlacementReport deployedReport = ShipGeometry.ValidatePlacement(design, fold, catalog.TryLookup);
        Assert.True(deployedReport.mountValid);
        Assert.True(deployedReport.foldedValid);
        Assert.False(deployedReport.deployedValid);
        Assert.True(deployedReport.HasDeployedBlocker);
        fold.foldState = CraftFoldState.Folded;

        // 移除阻挡的安装座后，展开净空恢复合法 → 证明受阻原因确实来自该安装座。
        Assert.Equal(1, ShipGeometry.RemovePartCascade(design, mount.instanceId));
        PartPlacementReport clearReport = ShipGeometry.ValidatePlacement(design, fold, catalog.TryLookup);
        Assert.True(clearReport.FullyValid, ShipGeometry.ValidatePlacement(design, fold, catalog.TryLookup).issues.Count > 0
            ? string.Join("; ", clearReport.issues.ConvertAll(i => i.message)) : "");
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);
    }

    [Fact]
    public void RotationAndFineTuning_OutOfRangeRejected_LegalAccepted()
    {
        var catalog = new Catalog().Add(Shape("plate", new Vector3(2f, 0.4f, 1.4f), fineOffsetMeters: 0.2f, fineRotationDegrees: 10f));
        CraftDesign design = Design(new Vector3(10f, 4f, 10f),
            // 离散滚转：仅 0°/90°；微调范围由接口显式给定（0.25m / 15°）。
            Surface("discrete", 0f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f,
                allowRotation: true, continuous: false, allowed: DiscreteRolls, fineOffset: 0.25f, fineRotation: 15f),
            // 允许旋转但禁止任何滚转。
            Surface("locked", 0f, -2f, 0f, -Vector3.UnitY, Vector3.UnitZ, 4f, 4f, allowRotation: false, continuous: false),
            // 连续滚转；微调范围回退到零件自身（0.2m / 10°）。
            Surface("continuous", 5f, 0f, 0f, Vector3.UnitX, Vector3.UnitY, 4f, 3.4f, allowRotation: true, continuous: true));

        // 所有“空设计”上的创建/拒绝检查先做，再做成功入列（接口一旦被占就不能再用于预览，这是核心的占用规则）。
        // 离散接口：45° 不在允许集合 → 拒绝并报 RotationNotAllowed；0°/90° 才是合法角。
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out PartPlacement? p45, out PartPlacementReport r45, 45f));
        Assert.NotNull(p45);
        Assert.False(r45.CanInstall);
        Assert.True(ContainsCode(r45.issues, CraftValidationCode.RotationNotAllowed));
        Assert.False(TryAdd(design, "plate", HullId, "discrete", catalog, out _, out _, roll: 45f));

        // 不支持滚转的接口：任意非 0 滚转都拒绝。
        Assert.False(TryAdd(design, "plate", HullId, "locked", catalog, out _, out PartPlacementReport lockedReport, roll: 90f));
        Assert.True(ContainsCode(lockedReport.issues, CraftValidationCode.RotationNotAllowed));

        // 微调越界：角度/平移向量长度分别报 FineRotationOutOfRange / FineOffsetOutOfRange，且不能入列。
        Assert.False(TryAdd(design, "plate", HullId, "discrete", catalog, out _, out _, fineRotation: 20f));
        Assert.False(TryAdd(design, "plate", HullId, "discrete", catalog, out _, out PartPlacementReport fineRotAddReport, fineRotation: 20f));
        Assert.True(ContainsCode(fineRotAddReport.issues, CraftValidationCode.FineRotationOutOfRange));
        Assert.False(TryAdd(design, "plate", HullId, "discrete", catalog, out _, out PartPlacementReport offsetAddReport,
            fineOffset: new Vector3(0.2f, 0.2f, 0f)));
        Assert.True(ContainsCode(offsetAddReport.issues, CraftValidationCode.FineOffsetOutOfRange));
        Assert.Empty(design.ActiveParts);

        // 微调合法：离散接口允许 0.25m / 15°；平移 (0.25,0,0) 与旋转 12° 同时给也通过（向量长度 0.25 ≤ 0.255）。
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out PartPlacement? fineOk, out PartPlacementReport fineOkReport, 0f, new Vector3(0.25f, 0f, 0f), 12f));
        Assert.NotNull(fineOk);
        Assert.True(fineOkReport.FullyValid);
        AssertNear(new Vector3(0.25f, 2.22f, 0f), fineOk!.localPosition);

        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out PartPlacement? fineRotBad, out PartPlacementReport fineRotReport, 0f, new Vector3(0.1f, 0f, 0f), 20f));
        Assert.NotNull(fineRotBad);
        Assert.False(fineRotReport.CanInstall);
        Assert.True(ContainsCode(fineRotReport.issues, CraftValidationCode.FineRotationOutOfRange));

        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out PartPlacement? offsetBad, out PartPlacementReport offsetReport, 0f, new Vector3(0.2f, 0.2f, 0f), 0f));
        Assert.NotNull(offsetBad);
        Assert.False(offsetReport.CanInstall);
        Assert.True(ContainsCode(offsetReport.issues, CraftValidationCode.FineOffsetOutOfRange));

        // 微调区间的容差边界（0.25m/15° 接口）：0.269m 与 15.5° 必须拒绝，恰好 0.25m / 15° 通过。
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out _, out PartPlacementReport edgeOk, 0f, new Vector3(0.25f, 0f, 0f), 15f));
        Assert.True(edgeOk.CanInstall);
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "discrete", catalog.TryLookup,
            out _, out PartPlacementReport edgeBad, 0f, new Vector3(0.25f, 0.1f, 0f), 15.5f));
        Assert.False(edgeBad.CanInstall);
        Assert.True(ContainsCode(edgeBad.issues, CraftValidationCode.FineOffsetOutOfRange));
        Assert.True(ContainsCode(edgeBad.issues, CraftValidationCode.FineRotationOutOfRange));

        // 连续接口回退到零件自身范围：0.2m / 10° —— 0.2m 与 10° 合法，0.25m 与 11° 拒绝。
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "continuous", catalog.TryLookup,
            out _, out PartPlacementReport partLimitOk, 0f, new Vector3(0f, 0f, 0.2f), 10f));
        Assert.True(partLimitOk.CanInstall);
        Assert.True(ShipGeometry.TryCreatePlacement(design, "plate", HullId, "continuous", catalog.TryLookup,
            out _, out PartPlacementReport partLimitBad, 0f, new Vector3(0.25f, 0f, 0f), 11f));
        Assert.False(partLimitBad.CanInstall);
        Assert.True(ContainsCode(partLimitBad.issues, CraftValidationCode.FineOffsetOutOfRange));
        Assert.True(ContainsCode(partLimitBad.issues, CraftValidationCode.FineRotationOutOfRange));

        // 成功入列：离散 90°、禁止旋转接口 0°、连续接口 37.5° 都合法，且互不碰撞。
        Assert.True(TryAdd(design, "plate", HullId, "discrete", catalog, out PartPlacement? discrete, out PartPlacementReport discreteReport, roll: 90f));
        Assert.NotNull(discrete);
        Assert.True(discreteReport.FullyValid);
        Assert.True(ShipGeometry.TryResolveWorldRaw(design, discrete!, catalog.TryLookup, out PartWorldTransform dw));
        AssertNear(new Vector3(1f, 0f, 0f), ShipMath.Rotate(Vector3.UnitZ, dw.rotation)); // 绕 +Y 滚 90°：局部 Z → 世界 +X

        Assert.True(TryAdd(design, "plate", HullId, "locked", catalog, out PartPlacement? locked, out _));
        Assert.NotNull(locked);
        Assert.True(TryAdd(design, "plate", HullId, "continuous", catalog, out PartPlacement? continuous, out PartPlacementReport continuousReport, roll: 37.5f));
        Assert.NotNull(continuous);
        Assert.True(continuousReport.FullyValid);

        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);
    }

    [Fact]
    public void InstallCollision_Rejected_ForRigidAndFoldedParts_AndOccupiedInterfaceRejected()
    {
        var catalog = new Catalog()
            .Add(Shape("radiator", new Vector3(2f, 0.4f, 1.4f)))
            .Add(Shape("fold", new Vector3(2f, 0.6f, 1.8f), folds: true, foldedBounds: new Vector3(2f, 0.35f, 1.8f),
                deployedClearance: new Vector3(0.6f, 1.2f, 1.4f)));
        CraftDesign design = Design(new Vector3(10f, 4f, 10f),
            Surface("top_a", -1f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
            Surface("top_b", -1.8f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
            Surface("top_c", 3f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f));

        Assert.True(TryAdd(design, "radiator", HullId, "top_a", catalog, out PartPlacement? a, out _));
        Assert.NotNull(a);
        // 刚体安装碰撞：第二个散热器与前一个重叠 → Collision，且不入列。
        Assert.False(TryAdd(design, "radiator", HullId, "top_b", catalog, out _, out PartPlacementReport collisionReport));
        Assert.True(ContainsCode(collisionReport.issues, CraftValidationCode.Collision, "安装碰撞"));
        CraftValidationIssue collision = Assert.Single(collisionReport.issues, i => i.code == CraftValidationCode.Collision);
        Assert.Equal(a!.instanceId, collision.otherPartId);
        Assert.False(collisionReport.CanInstall);
        Assert.Single(design.ActiveParts);

        // 同一接口被占用 → 第二个件不能复用（MissingInterface，附带占用者）。
        Assert.False(TryAdd(design, "radiator", HullId, "top_a", catalog, out _, out PartPlacementReport occupiedReport));
        Assert.True(ContainsCode(occupiedReport.issues, CraftValidationCode.MissingInterface, "占用"));
        Assert.Single(design.ActiveParts);

        // 折叠件收拢体积也会真实碰撞：先放刚体在 top_b，再把折叠件装到 top_a（收拢 2x0.35x1.8）→ 安装碰撞拒绝。
        Assert.True(TryAdd(design, "radiator", HullId, "top_c", catalog, out PartPlacement? c, out _));
        Assert.NotNull(c);
        CraftDesign overlapDesign = Design(new Vector3(10f, 4f, 10f),
            Surface("top_a", -1f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
            Surface("top_b", -1.8f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f));
        Assert.True(TryAdd(overlapDesign, "radiator", HullId, "top_b", catalog, out PartPlacement? blocker, out _));
        Assert.NotNull(blocker);
        Assert.False(TryAdd(overlapDesign, "fold", HullId, "top_a", catalog, out _, out PartPlacementReport foldCollision));
        Assert.True(ContainsCode(foldCollision.issues, CraftValidationCode.Collision));
        Assert.False(foldCollision.CanInstall);
        Assert.Single(overlapDesign.ActiveParts);
    }

    [Fact]
    public void DockingPort_ExposesDockingInterface_ButDockingInterfaceRejectsChildParts()
    {
        Catalog catalog = SampleCatalog();
        CraftDesign design = SampleHull();
        Assert.True(TryAdd(design, "docking", HullId, "surface-z", catalog, out PartPlacement? port, out _));
        Assert.NotNull(port);

        List<DockInterface> docks = DockPlanner.EnumerateDockingInterfaces(design, "ship", catalog.TryLookup);
        DockInterface dock = Assert.Single(docks);
        Assert.Equal(port!.instanceId, dock.ownerPartId);
        Assert.Equal("dock", dock.interfaceId);
        Assert.Equal(CraftMountKind.Docking, dock.definition.kind);
        // 对接端口装船体 -Z 面：零件中心 (0,0,-5.62)，局部朝外端口在 (0,0.6,0) → 世界 (0,0,-6.22)（朝 -Z 外侧）。
        AssertNear(new Vector3(0f, 0f, -6.22f), dock.localPosition);
        AssertNear(-Vector3.UnitZ, dock.localNormal);

        // 对接接口不能挂外部零件（核心 InterfaceKindMismatch）。
        Assert.False(TryAdd(design, "radiator", port.instanceId, "dock", catalog, out _, out PartPlacementReport report));
        Assert.True(ContainsCode(report.issues, CraftValidationCode.InterfaceKindMismatch, "对接接口"));
        Assert.Single(design.ActiveParts);
    }

    [Fact]
    public void CascadeDelete_RemovesDescendants_AndDuplicateInstanceIdsAreReported()
    {
        // 三层挂接：安装座（带两个 Socket：反应堆座 + 侧向辅助座）→ 反应堆 / 散热器。
        var catalog = new Catalog()
            .Add(Shape("mount", new Vector3(3f, 0.6f, 3f), interfaces: new[]
            {
                Socket("reactor_socket", 0f, 0.3f, 0f, Vector3.UnitY, Vector3.UnitZ, 2.6f, 2.6f),
                Socket("aux_socket", 1.5f, 0f, 0f, Vector3.UnitX, Vector3.UnitY, 3f, 3f)
            }))
            .Add(Shape("reactor", new Vector3(2.4f, 1.8f, 2.4f), requiresSocket: true, surfaceMountable: false))
            .Add(Shape("radiator", new Vector3(2f, 0.4f, 1.4f)));
        CraftDesign design = SampleHull();
        Assert.True(TryAdd(design, "mount", HullId, "top_bow", catalog, out PartPlacement? mount, out _));
        Assert.NotNull(mount);
        Assert.True(TryAdd(design, "reactor", mount!.instanceId, "reactor_socket", catalog, out PartPlacement? reactor, out _));
        Assert.NotNull(reactor);
        // 安装座的侧向辅助座再挂一个散热器（父子孙三层）。
        Assert.True(TryAdd(design, "radiator", mount.instanceId, "aux_socket", catalog, out PartPlacement? child, out PartPlacementReport childReport));
        Assert.NotNull(child);
        Assert.True(childReport.CanInstall);
        Assert.Equal(3, CountActive(design));
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid);

        Assert.Equal(3, ShipGeometry.RemovePartCascade(design, mount.instanceId));
        Assert.Empty(design.ActiveParts);
        Assert.All(design.parts, p => Assert.True(p.cancelled));
        Assert.Equal(0, ShipGeometry.RemovePartCascade(design, "missing"));
        Assert.True(ShipGeometry.ValidateAll(design, catalog.TryLookup).IsValid); // 已取消件不再参与校验

        // 重复实例 ID：核心全设计校验必须指出，而不是静默覆盖。
        CraftDesign duplicate = Design(new Vector3(10f, 4f, 10f),
            Surface("top_a", 0f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f),
            Surface("top_b", 4f, 2f, 0f, Vector3.UnitY, Vector3.UnitZ, 4f, 4f));
        Assert.True(TryAdd(duplicate, "radiator", HullId, "top_a", catalog, out _, out _, instanceId: "dup"));
        Assert.True(TryAdd(duplicate, "radiator", HullId, "top_b", catalog, out _, out _, instanceId: "dup"));
        CraftValidationReport dupReport = ShipGeometry.ValidateAll(duplicate, catalog.TryLookup);
        Assert.False(dupReport.IsValid);
        Assert.Contains(dupReport.issues, i => i.code == CraftValidationCode.DuplicateInstanceId);
    }

    private static int CountActive(CraftDesign design)
    {
        int count = 0;
        foreach (PartPlacement _ in design.ActiveParts) count++;
        return count;
    }
}
