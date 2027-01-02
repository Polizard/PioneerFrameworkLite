using System;
using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests;

/// <summary>
/// 地图外显示/拾取/镜头纯核测试（T05/T06 的可自动验证部分）。
/// 覆盖：图外点可见可命中、旋转件 OBB 命中、重叠按真实深度排序与循环、隐藏/剖切过滤、未命中不消费、
/// 相机仅在有可见外部件时放宽且无件回退原版、不同地图切换清理、视口裁剪、坐标/高度换算。
/// 真实渲染、鼠标注入、镜头实际移动、切图恢复与存档仍需游戏内人工验证（见交接报告“未验证项”）。
/// </summary>
public class ShipMapViewCoreTests
{
    private const int MapSize = 32;

    private static ShipExteriorPart MakePart(
        int craftId, string instanceId, Vector3 localMeters, Vector3 size,
        int originX = 16, int originZ = 16, int yaw = 0, Quaternion? localRotation = null,
        bool installed = true, string category = "thruster", float? heightOffset = null)
    {
        Vector3 local = localMeters;
        if (heightOffset.HasValue) local.Y = heightOffset.Value;
        return ShipMapViewCore.CreatePart(
            craftId, "船" + craftId, instanceId, "PF_ShipPart_Test", "测试件 " + instanceId, category,
            originX, originZ, yaw, local, localRotation ?? Quaternion.Identity, size, MapSize, MapSize,
            installed, installed ? ShipPartVisualFlags.None : ShipPartVisualFlags.Ghost);
    }

    private static Vector3 DownRayHit(float x, float z, float y = 40f) => new(x, y, z);

    private static readonly Vector3 Down = new(0f, -1f, 0f);

    private static List<ShipPickHit> Hits(IReadOnlyList<ShipExteriorPart> parts, float x, float z,
        ShipViewMode mode = ShipViewMode.Exterior, float section = 2f, int focus = -1)
    {
        var hits = new List<ShipPickHit>();
        ShipMapViewCore.PickHits(parts, DownRayHit(x, z), Down, mode, section, focus, hits);
        return hits;
    }

    private static void Near(float expected, float actual, float eps = 1e-3f)
        => Assert.True(MathF.Abs(expected - actual) <= eps, $"expected {expected}, got {actual}");

    private static void Near(Vector3 expected, Vector3 actual, float eps = 1e-3f)
    {
        Near(expected.X, actual.X, eps);
        Near(expected.Y, actual.Y, eps);
        Near(expected.Z, actual.Z, eps);
    }

    // ── 坐标与高度换算 ─────────────────────────────────────────────

    [Fact]
    public void MapPointKeepsContinuousLocalCoordinatesAndAppliesYaw()
    {
        var local = new Vector3(0.25f, 2f, 0.5f);
        Near(new Vector3(16.25f, 8.6f + 2f * 0.05f, 16.5f), ShipMapViewCore.MapPoint(16, 16, 0, local));
        // yaw 1: (x,z) -> (z,-x)，与 CraftMapMath.RotateCell 同向。
        Near(new Vector3(16.5f, 8.7f, 15.75f), ShipMapViewCore.MapPoint(16, 16, 1, local));
        Near(new Vector3(15.75f, 8.7f, 15.5f), ShipMapViewCore.MapPoint(16, 16, 2, local));
        Near(new Vector3(15.5f, 8.7f, 16.25f), ShipMapViewCore.MapPoint(16, 16, 3, local));
        // 负 yaw 等价于规范化的 0..3。
        Near(ShipMapViewCore.MapPoint(16, 16, 3, local), ShipMapViewCore.MapPoint(16, 16, -1, local));
    }

    [Fact]
    public void MapRotationMatchesYawSteps()
    {
        Quaternion q = ShipMapViewCore.MapRotation(1, Quaternion.Identity);
        Vector3 rotated = ShipMath.Rotate(Vector3.UnitX, q);
        Near(new Vector3(0f, 0f, -1f), rotated);
        // 旋转后再叠加局部旋转：yaw 90° 与局部 90° 合成 180°。
        Quaternion both = ShipMapViewCore.MapRotation(1, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f));
        Near(new Vector3(-1f, 0f, 0f), ShipMath.Rotate(Vector3.UnitX, both));
    }

    [Fact]
    public void HeightRangeUsesRotatedObbVerticalExtent()
    {
        // 侧挂件：局部 X 轴被旋到世界竖直方向（绕 Z 转 90°），竖直半高应取 size.X/2 而不是 size.Y/2。
        Quaternion sideMount = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f);
        ShipExteriorPart part = MakePart(1, "side", new Vector3(0f, 5f, 0f), new Vector3(2f, 6f, 4f), localRotation: sideMount);
        Near(5f, part.heightCenter);
        Near(4f, part.heightBottom);
        Near(6f, part.heightTop);
        // 竖直件用 size.Y。
        ShipExteriorPart upright = MakePart(1, "upright", new Vector3(0f, 5f, 0f), new Vector3(2f, 6f, 4f));
        Near(2f, upright.heightBottom);
        Near(8f, upright.heightTop);
    }

    // ── 图外可见/可命中 ───────────────────────────────────────────

    [Fact]
    public void PartOutsideMapIsVisibleAndPickableInInteriorView()
    {
        // 局部 x=30 → 世界 x=46，超出 32×32 地图（[0,32]）。
        ShipExteriorPart outside = MakePart(1, "engine", new Vector3(30f, 0f, 0f), new Vector3(4f, 2f, 4f));
        Assert.False(outside.overlapsMap);
        Assert.True(ShipMapViewCore.IsVisible(outside, ShipViewMode.Interior, 2f));
        Assert.True(ShipMapViewCore.IsPickable(outside, ShipViewMode.Interior, 2f));

        var parts = new[] { outside };
        var hits = Hits(parts, 46f, 16f, ShipViewMode.Interior);
        Assert.Single(hits);
        Assert.Equal("engine", hits[0].instanceId);

        // 未裁剪到图内：命中深度来自真实 3D 射线，而不是被夹回地图范围的点。
        Assert.InRange(hits[0].depth, 30f, 31.5f);

        // 地图内同投影点没有外部件。
        Assert.Empty(Hits(parts, 16f, 16f, ShipViewMode.Interior));
    }

    [Fact]
    public void InteriorViewHidesHighStructuresOverMapButKeepsLowAndUnderside()
    {
        ShipExteriorPart high = MakePart(1, "turret", new Vector3(0f, 5f, 0f), new Vector3(4f, 2f, 4f));
        ShipExteriorPart low = MakePart(1, "fixture", new Vector3(4f, 1f, 0f), new Vector3(2f, 1f, 2f));
        ShipExteriorPart underside = MakePart(1, "keel", new Vector3(-4f, -3f, 0f), new Vector3(2f, 2f, 2f));
        ShipExteriorPart outside = MakePart(1, "far", new Vector3(20f, 6f, 0f), new Vector3(2f, 2f, 2f));
        Assert.True(high.overlapsMap);
        Assert.False(outside.overlapsMap);

        Assert.False(ShipMapViewCore.IsVisible(high, ShipViewMode.Interior, 2f));
        Assert.True(ShipMapViewCore.IsVisible(low, ShipViewMode.Interior, 2f));
        Assert.True(ShipMapViewCore.IsVisible(underside, ShipViewMode.Interior, 2f));
        Assert.True(ShipMapViewCore.IsVisible(outside, ShipViewMode.Interior, 2f));

        // 隐藏的高层件不拦截输入：同投影点点击未命中（不消费事件，交给原版选殖民者/地图）。
        var parts = new[] { high, low, underside, outside };
        Assert.Empty(Hits(parts, 16f, 16f, ShipViewMode.Interior));
        Assert.Contains(Hits(parts, 20f, 16f, ShipViewMode.Interior), h => h.instanceId == "fixture");
        Assert.Contains(Hits(parts, 36f, 16f, ShipViewMode.Interior), h => h.instanceId == "far");

        // 外观模式可见、可命中高层件。
        Assert.True(ShipMapViewCore.IsVisible(high, ShipViewMode.Exterior, 2f));
        Assert.Contains(Hits(parts, 16f, 16f, ShipViewMode.Exterior), h => h.instanceId == "turret");
    }

    [Fact]
    public void SectionCutFiltersByTrueHeightAndDoesNotTouchState()
    {
        ShipExteriorPart top = MakePart(1, "top", new Vector3(0f, 6f, 0f), new Vector3(4f, 2f, 4f));   // 5..7
        ShipExteriorPart mid = MakePart(1, "mid", new Vector3(0f, 2f, 0f), new Vector3(4f, 2f, 4f));   // 1..3
        ShipExteriorPart bottom = MakePart(1, "bottom", new Vector3(0f, -2f, 0f), new Vector3(4f, 2f, 4f)); // -3..-1
        var parts = new[] { top, mid, bottom };

        // 剖切面 0.5：只有底部（底部 ≤ 0.5）可见/可拾取。
        Assert.False(ShipMapViewCore.IsVisible(mid, ShipViewMode.Section, 0.5f));
        Assert.True(ShipMapViewCore.IsVisible(bottom, ShipViewMode.Section, 0.5f));
        var lowHits = Hits(parts, 16f, 16f, ShipViewMode.Section, 0.5f);
        Assert.Single(lowHits);
        Assert.Equal("bottom", lowHits[0].instanceId);

        // 剖切面 2.5：中件可见（1 ≤ 2.5）并遮挡底部。
        Assert.True(ShipMapViewCore.IsVisible(mid, ShipViewMode.Section, 2.5f));
        Assert.False(ShipMapViewCore.IsVisible(top, ShipViewMode.Section, 2.5f));
        // 中件可见并遮挡底部：候选按深度为 [mid, bottom]（bottom 也在剖切面下，仍可循环选中）。
        var hits = Hits(parts, 16f, 16f, ShipViewMode.Section, 2.5f);
        Assert.Equal(2, hits.Count);
        Assert.Equal("mid", hits[0].instanceId);
        Assert.Equal("bottom", hits[1].instanceId);

        // 由低到高统一深度排序：bottom, mid, top。
        var order = new List<int>();
        ShipMapViewCore.BuildDrawOrder(parts, order);
        Assert.Equal(new[] { 2, 1, 0 }, order);

        // 默认视图下三件都不可见（都被内部视图判定为覆盖地图的高层/低层？底部 top=-1 ≤ 2 可见，mid top=3 隐藏，top top=7 隐藏）。
        Assert.True(ShipMapViewCore.IsVisible(bottom, ShipViewMode.Interior, 2f));
        Assert.False(ShipMapViewCore.IsVisible(mid, ShipViewMode.Interior, 2f));
        Assert.False(ShipMapViewCore.IsVisible(top, ShipViewMode.Interior, 2f));

        // SectionRange 覆盖真实高度并保留默认范围（默认 [-2, 8]；底部 -3 扩到 min=-3，顶部 7 未超默认 max=8）。
        ShipMapViewCore.SectionRange(parts, out float min, out float max);
        Assert.Equal(-3f, min, 3);
        Assert.Equal(8f, max, 3);
        // 高于默认上限的件会把 max 顶上去。
        ShipExteriorPart tall = MakePart(1, "tall", new Vector3(0f, 12f, 0f), new Vector3(4f, 6f, 4f));
        ShipMapViewCore.SectionRange(new[] { tall }, out _, out float tallMax);
        Assert.Equal(15f, tallMax, 3);
    }

    [Fact]
    public void GhostTargetIsDrawnAndWidensCameraButNeverPickable()
    {
        ShipExteriorPart ghost = MakePart(1, "planned", new Vector3(30f, 4f, 0f), new Vector3(4f, 2f, 4f), installed: false);
        Assert.False(ghost.installed);
        Assert.True(ShipMapViewCore.IsVisible(ghost, ShipViewMode.Interior, 2f));
        Assert.False(ShipMapViewCore.IsPickable(ghost, ShipViewMode.Interior, 2f));
        Assert.Empty(Hits(new[] { ghost }, 46f, 16f, ShipViewMode.Interior));

        ShipCameraBounds b = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, new[] { ghost }, ShipViewMode.Interior, 2f, -1, true);
        Assert.True(b.widened);
        Assert.True(b.maxX >= 46f + 2f);
    }

    // ── 旋转件 OBB 命中 ───────────────────────────────────────────

    [Fact]
    public void RotatedPartUsesObbProjectionNotAxisAlignedBounds()
    {
        Quaternion yaw45 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.25f);
        // 8×2×2（长边沿 X）绕 Y 转 45°：投影是旋转矩形，不是 ±4×±4 的 AABB。
        ShipExteriorPart part = MakePart(7, "radiator", new Vector3(0f, 1f, 0f), new Vector3(8f, 2f, 2f), localRotation: yaw45);
        var parts = new[] { part };

        Assert.Single(Hits(parts, 16f, 16f)); // 中心命中
        Assert.Single(Hits(parts, 16f + 1.5f, 16f - 1.5f)); // 沿局部长轴方向偏移（局部 |x'|=2.12<4, |z'|=0<1）
        // AABB 角落点：局部坐标 (4.24, 4.24) 超出半长 4 / 半宽 1 → 必须未命中。
        Assert.Empty(Hits(parts, 16f + 3f, 16f + 3f));
        // 沿局部短轴方向偏移 2.5m：超出半宽 1 → 未命中（AABB 会误判命中）。
        Assert.Empty(Hits(parts, 16f + 2.5f, 16f));
    }

    [Fact]
    public void TiltedPartCanBePickedAtItsTrueHeight()
    {
        // 绕 Z 转 45° 的斜置件：OBB 的投影在 XZ 上变宽；射线-OBB 在 3D 中求交。
        Quaternion tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.25f);
        ShipExteriorPart part = MakePart(3, "tilted", new Vector3(0f, 4f, 0f), new Vector3(6f, 1f, 2f), localRotation: tilt);
        var parts = new[] { part };
        // 中心命中；沿世界 X 偏移 2.5m 在旋转后的长轴投影内。
        Assert.Single(Hits(parts, 16f, 16f));
        Assert.Single(Hits(parts, 16f + 2f, 16f));
        // 竖直范围按 OBB 计算：世界竖直半高 = |6/2*sin45| + |1/2*cos45| ≈ 2.47。
        float expectedHalf = 3f * MathF.Sin(MathF.PI * 0.25f) + 0.5f * MathF.Cos(MathF.PI * 0.25f);
        Near(4f - expectedHalf, part.heightBottom, 0.01f);
        Near(4f + expectedHalf, part.heightTop, 0.01f);
    }

    // ── 重叠深度排序 / 循环 / 聚焦 ────────────────────────────────

    [Fact]
    public void OverlappingPartsAreSortedByTrueDepthAndCycleOnRepeatedClick()
    {
        ShipExteriorPart lower = MakePart(1, "low", new Vector3(0f, 1f, 0f), new Vector3(6f, 1f, 6f));
        ShipExteriorPart higher = MakePart(1, "high", new Vector3(0f, 5f, 0f), new Vector3(6f, 1f, 6f));
        var parts = new[] { lower, higher };
        var state = new ShipViewState();
        state.SwitchMap(1, MapSize, MapSize);
        state.Mode = ShipViewMode.Exterior;

        var hits = Hits(parts, 16f, 16f, ShipViewMode.Exterior);
        Assert.Equal(2, hits.Count);
        Assert.Equal("high", hits[0].instanceId); // 更高的件离俯视相机更近
        Assert.Equal("low", hits[1].instanceId);
        Assert.True(hits[0].depth < hits[1].depth);

        // 第一次点击选最近（高件），候选列表按深度排列。
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(500f, 400f)));
        Assert.Equal(new ShipPartKey(1, "high"), state.Selected);
        Assert.Equal(new[] { "high", "low" }, new[] { state.Candidates[0].instanceId, state.Candidates[1].instanceId });
        Assert.Equal(0, state.CandidateCursor);

        // 同一位置重复点击 → 循环到下一候选（低件）。
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(501f, 401f)));
        Assert.Equal(new ShipPartKey(1, "low"), state.Selected);
        Assert.Equal(1, state.CandidateCursor);

        // 再点一次 → 回到高件。
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(500f, 400f)));
        Assert.Equal(new ShipPartKey(1, "high"), state.Selected);
        Assert.Equal(0, state.CandidateCursor);

        // 换一处点击（像素明显移动）→ 重新从最近件开始，不沿用旧循环位置。
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(900f, 700f)));
        Assert.Equal(new ShipPartKey(1, "high"), state.Selected);
        Assert.Equal(0, state.CandidateCursor);

        // HUD 候选行可直接选第二项。
        Assert.True(state.SelectCandidate(parts, 1));
        Assert.Equal(new ShipPartKey(1, "low"), state.Selected);
        Assert.Equal(1, state.CandidateCursor);
    }

    [Fact]
    public void FocusPrefersFocusedCraftThenFallsBackToOtherCraft()
    {
        ShipExteriorPart otherHigh = MakePart(2, "otherHigh", new Vector3(0f, 6f, 0f), new Vector3(6f, 1f, 6f));
        ShipExteriorPart focusedLow = MakePart(1, "focusedLow", new Vector3(0f, 1f, 0f), new Vector3(6f, 1f, 6f));
        var parts = new[] { otherHigh, focusedLow };

        // 聚焦船 1：即使船 2 的件更高更近，也只返回船 1 的候选，别船不抢输入。
        var hits = Hits(parts, 16f, 16f, ShipViewMode.Exterior, focus: 1);
        Assert.Single(hits);
        Assert.Equal("focusedLow", hits[0].instanceId);

        var state = new ShipViewState();
        state.SwitchMap(1, MapSize, MapSize);
        state.Mode = ShipViewMode.Exterior;
        state.FocusCraftId = 1;
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(10f, 10f)));
        Assert.Equal(new ShipPartKey(1, "focusedLow"), state.Selected);
        Assert.False(state.SyncFocusAfterClick()); // 仍命中本船 → 聚焦保留
        Assert.Equal(1, state.FocusCraftId);

        // 点击只有别船的位置（这里用把聚焦件移走后的射线模拟）：未命中聚焦船 → 返回别船，点击后自动清聚焦。
        var onlyOther = new[] { otherHigh };
        Assert.True(state.Click(onlyOther, DownRayHit(16f, 16f), Down, new Vector2(20f, 20f)));
        Assert.Equal(new ShipPartKey(2, "otherHigh"), state.Selected);
        Assert.True(state.SyncFocusAfterClick());
        Assert.Equal(-1, state.FocusCraftId);
    }

    // ── 未命中不消费 ───────────────────────────────────────────────

    [Fact]
    public void MissDoesNotConsumeAndClearsSelectionWithoutTouchingFocus()
    {
        ShipExteriorPart part = MakePart(1, "a", new Vector3(0f, 1f, 0f), new Vector3(4f, 1f, 4f));
        var parts = new[] { part };
        var state = new ShipViewState();
        state.SwitchMap(1, MapSize, MapSize);
        state.Mode = ShipViewMode.Exterior;

        // 命中：返回 true = 运行时应当消费事件。
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(10f, 10f)));
        Assert.Equal(new ShipPartKey(1, "a"), state.Selected);
        Assert.Single(state.Candidates);

        // 未命中：返回 false = 运行时不 Use() 事件，原版 Selector/设计ator 照常处理。
        Assert.False(state.Click(parts, DownRayHit(2f, 2f), Down, new Vector2(300f, 300f)));
        Assert.Equal(ShipPartKey.None, state.Selected);
        Assert.Empty(state.Candidates);
        Assert.False(state.HasLastClick);
        Assert.False(state.Selected.IsValid);

        // 隐藏件同样不拦截输入：内部视图下高层件命中为空 → 返回 false。
        ShipExteriorPart high = MakePart(1, "high", new Vector3(0f, 6f, 0f), new Vector3(4f, 2f, 4f));
        state.Mode = ShipViewMode.Interior;
        state.Selected = new ShipPartKey(1, "kept");
        Assert.False(state.Click(new[] { high }, DownRayHit(16f, 16f), Down, new Vector2(10f, 10f)));
        Assert.Equal(ShipPartKey.None, state.Selected);
    }

    [Fact]
    public void ModeChangeThatHidesSelectionClearsIt()
    {
        ShipExteriorPart high = MakePart(1, "high", new Vector3(0f, 6f, 0f), new Vector3(4f, 2f, 4f));
        var parts = new[] { high };
        var state = new ShipViewState();
        state.SwitchMap(1, MapSize, MapSize);
        state.Mode = ShipViewMode.Exterior;
        Assert.True(state.Click(parts, DownRayHit(16f, 16f), Down, new Vector2(10f, 10f)));
        Assert.Equal(new ShipPartKey(1, "high"), state.Selected);

        state.Mode = ShipViewMode.Interior; // 高层件被内部视图隐藏
        Assert.True(state.Validate(parts));
        Assert.Equal(ShipPartKey.None, state.Selected);
        Assert.Empty(state.Candidates);
    }

    // ── 相机范围 ───────────────────────────────────────────────────

    [Fact]
    public void CameraWidensOnlyWithVisibleExteriorPartsAndRestoresVanillaWhenNone()
    {
        ShipExteriorPart outside = MakePart(1, "engine", new Vector3(30f, 0f, 0f), new Vector3(4f, 2f, 4f));
        var withParts = new[] { outside };
        var empty = Array.Empty<ShipExteriorPart>();

        // 原版 clamp 范围：32 图 → [2, 30]。
        ShipCameraBounds none = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, empty, ShipViewMode.Interior, 2f, -1, true);
        Assert.False(none.widened);
        Assert.Equal(2f, none.minX);
        Assert.Equal(30f, none.maxX);
        Assert.Equal(30f, ShipMapViewCore.WidenClampX(50f, 2f, 30f, none));
        Assert.Equal(2f, ShipMapViewCore.WidenClampX(-50f, 2f, 30f, none));
        Assert.Equal(2f, ShipMapViewCore.WidenClampZ(-50f, 2f, 30f, none));
        Assert.Equal(30f, ShipMapViewCore.WidenClampZ(50f, 2f, 30f, none));

        // 有图外件：放宽到件包围盒 + 边距（世界 x = 46，半宽 2 → maxX = 48；+8 边距 = 56）。
        ShipCameraBounds wide = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, withParts, ShipViewMode.Interior, 2f, -1, true);
        Assert.True(wide.widened);
        Assert.True(wide.maxX >= 46f + 2f + 8f - 1e-3f);
        Assert.Equal(2f, wide.minX);
        Assert.Equal(50f, ShipMapViewCore.WidenClampX(50f, 2f, 30f, wide));
        Assert.Equal(wide.maxX, ShipMapViewCore.WidenClampX(999f, 2f, 30f, wide));
        Assert.Equal(2f, ShipMapViewCore.WidenClampX(-999f, 2f, 30f, wide));
        // X 放宽不影响 Z：z 仍在原版范围内。
        Assert.Equal(30f, ShipMapViewCore.WidenClampZ(50f, 2f, 30f, wide));
        Assert.Equal(16f, ShipMapViewCore.WidenClampZ(16f, 2f, 30f, wide));

        // 关闭显示 → 不放宽，严格回退原版。
        ShipCameraBounds disabled = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, withParts, ShipViewMode.Interior, 2f, -1, false);
        Assert.False(disabled.widened);
        Assert.Equal(30f, ShipMapViewCore.WidenClampX(50f, 2f, 30f, disabled));

        // 有件但全部被当前视图隐藏（内部视图下的高层舱顶件）→ 不放宽。
        ShipExteriorPart hidden = MakePart(1, "turret", new Vector3(0f, 6f, 0f), new Vector3(4f, 2f, 4f));
        ShipCameraBounds hiddenOnly = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, new[] { hidden }, ShipViewMode.Interior, 2f, -1, true);
        Assert.False(hiddenOnly.widened);
        Assert.Equal(30f, ShipMapViewCore.WidenClampX(50f, 2f, 30f, hiddenOnly));
        // 切到外观 → 该件可见，允许放宽（仍在图内则不需要）。
        ShipCameraBounds shown = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, new[] { hidden }, ShipViewMode.Exterior, 2f, -1, true);
        Assert.False(shown.widened); // 件在图内且边距不越界 → 保持原版
        // 剖切面高于顶部 → 也不放宽。
        ShipCameraBounds cut = ShipMapViewCore.ComputeCameraBounds(MapSize, MapSize, withParts, ShipViewMode.Section, -50f, -1, true);
        Assert.False(cut.widened);
    }

    [Fact]
    public void MapSwitchClearsTransientStateButKeepsViewPreferenceAndCameraFollowsCurrentMap()
    {
        ShipExteriorPart onMapA = MakePart(1, "engine", new Vector3(30f, 0f, 0f), new Vector3(4f, 2f, 4f));
        var partsA = new[] { onMapA };
        var state = new ShipViewState();
        state.Mode = ShipViewMode.Exterior;
        state.SectionHeight = 4f;
        state.Enabled = true;
        Assert.True(state.SwitchMap(101, MapSize, MapSize));
        state.FocusCraftId = 1;
        Assert.True(state.Click(partsA, DownRayHit(46f, 16f), Down, new Vector2(10f, 10f)));
        Assert.Equal(new ShipPartKey(1, "engine"), state.Selected);
        Assert.NotEqual(-1, state.FocusCraftId);

        // 图 A：放宽。
        ShipCameraBounds boundsA = ShipMapViewCore.ComputeCameraBounds(state.MapSizeX, state.MapSizeZ, partsA, state.Mode, state.SectionHeight, state.FocusCraftId, state.Enabled);
        Assert.True(boundsA.widened);
        Assert.Equal(46f, ShipMapViewCore.WidenClampX(46f, 2f, 30f, boundsA));

        // 切到图 B（无外部件）：瞬态清空、偏好保留；相机严格回原版。
        Assert.True(state.SwitchMap(202, 24, 24));
        Assert.Equal(ShipPartKey.None, state.Selected);
        Assert.Empty(state.Candidates);
        Assert.Equal(-1, state.FocusCraftId);
        Assert.Equal(ShipViewMode.Exterior, state.Mode);
        Assert.Equal(4f, state.SectionHeight);
        Assert.True(state.Enabled);
        ShipCameraBounds boundsB = ShipMapViewCore.ComputeCameraBounds(state.MapSizeX, state.MapSizeZ, Array.Empty<ShipExteriorPart>(), state.Mode, state.SectionHeight, state.FocusCraftId, state.Enabled);
        Assert.False(boundsB.widened);
        Assert.Equal(22f, ShipMapViewCore.WidenClampX(46f, 2f, 22f, boundsB)); // 24 图外边界 = 22
        Assert.Equal(2f, ShipMapViewCore.WidenClampZ(-5f, 2f, 22f, boundsB));

        // 切回图 A：重新允许放宽（镜头由原版 rememberedCameraPos 恢复，再由 WidenClamp 约束）。
        Assert.True(state.SwitchMap(101, MapSize, MapSize));
        ShipCameraBounds again = ShipMapViewCore.ComputeCameraBounds(state.MapSizeX, state.MapSizeZ, partsA, state.Mode, state.SectionHeight, state.FocusCraftId, state.Enabled);
        Assert.True(again.widened);
        Assert.Equal(46f, ShipMapViewCore.WidenClampX(46f, 2f, 30f, again));
        // 同一张图再次 SwitchMap 不算切换，不清瞬态。
        state.Selected = new ShipPartKey(1, "engine");
        Assert.False(state.SwitchMap(101, MapSize, MapSize));
        Assert.Equal(new ShipPartKey(1, "engine"), state.Selected);
    }

    // ── 视口裁剪 ───────────────────────────────────────────────────

    [Fact]
    public void ViewportCullingUsesRotatedXzExtentsWithMargin()
    {
        ShipExteriorPart atRight = MakePart(1, "right", new Vector3(30f, 0f, 0f), new Vector3(4f, 2f, 4f)); // 世界 x 44..48, z 14..18
        // 视口 [0,32] 加 8m 余量 → x 上限 40；件 44..48 在余量外 → 剔除。
        Assert.False(ShipMapViewCore.IsInView(atRight, 0f, 32f, 0f, 32f));
        // 视口右移到 [8,40] → 40+8=48 恰好覆盖 → 保留。
        Assert.True(ShipMapViewCore.IsInView(atRight, 8f, 40f, 0f, 32f));
        // 件在视口内。
        ShipExteriorPart center = MakePart(1, "center", Vector3.Zero, new Vector3(4f, 2f, 4f));
        Assert.True(ShipMapViewCore.IsInView(center, 0f, 32f, 0f, 32f));
        // 旋转 45° 后 XZ AABB 变宽：8×2 件旋转后 X 半宽 = 4*cos45 + 1*sin45 ≈ 3.54；
        // 中心 x=36 → 32.46..39.54；视口 [0,32]+8=40 → 保留（未旋转的 AABB 只到 40 也保留，这里验证旋转后仍覆盖）。
        Quaternion yaw45 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.25f);
        ShipExteriorPart rotated = MakePart(1, "rot", new Vector3(20f, 0f, 0f), new Vector3(8f, 2f, 2f), localRotation: yaw45); // 世界 x 36
        Assert.True(ShipMapViewCore.IsInView(rotated, 0f, 32f, 0f, 32f));
        Assert.False(ShipMapViewCore.IsInView(rotated, 0f, 20f, 0f, 32f)); // 20+8=28 < 32.46 → 剔除
    }

    [Fact]
    public void RayObbRejectsParallelRaysOutsideAndHandlesOriginInside()
    {
        var obb = new Obb(new Vector3(10f, 5f, 10f), new Vector3(2f, 1f, 2f), Quaternion.Identity);
        Assert.True(ShipMapViewCore.RayObb(new Vector3(10f, 20f, 10f), Down, obb, out float depth));
        Near(14f, depth);
        Assert.False(ShipMapViewCore.RayObb(new Vector3(20f, 20f, 10f), Down, obb, out _));
        Assert.False(ShipMapViewCore.RayObb(new Vector3(10f, 20f, 10f), new Vector3(0f, 0f, 0f), obb, out _));
        // 起点在盒内：depth = 0（不返回负数）。
        Assert.True(ShipMapViewCore.RayObb(new Vector3(10f, 5f, 10f), Down, obb, out float inside));
        Assert.Equal(0f, inside);
        // 平行擦边（在盒外）：X 偏移 2.0001 → 未命中。
        Assert.False(ShipMapViewCore.RayObb(new Vector3(12.0001f, 20f, 10f), Down, obb, out _));
    }

    [Fact]
    public void UpsideDownUndersidePartsRemainVisibleInInterior()
    {
        // 底部设备：整件在甲板基准之下（顶部 ≤ InteriorCeilingHeight），内部视图保留。
        ShipExteriorPart below = MakePart(1, "truss", new Vector3(0f, -4f, 0f), new Vector3(6f, 2f, 6f));
        Assert.True(below.overlapsMap);
        Assert.True(ShipMapViewCore.IsVisible(below, ShipViewMode.Interior, 2f));
        // 剖切面 -4.5：底部 -5 ≤ -4.5 → 可见；-6：底部 -5 > -6 → 不可见。
        Assert.True(ShipMapViewCore.IsVisible(below, ShipViewMode.Section, -4.5f));
        Assert.False(ShipMapViewCore.IsVisible(below, ShipViewMode.Section, -6f));
    }
}
