using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using NVector3 = System.Numerics.Vector3;
using NQuaternion = System.Numerics.Quaternion;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 装配设计器的 3D 视口（自包含软件光栅）：轨道相机 + 透视投影 + 深度缓冲盒体渲染 + 标记/拾取。
    ///
    /// 为什么不用场景相机 / GL：RimWorld 1.7 窗口 OnGUI 阶段没有可靠的即时网格绘制，而且设计器不能碰游戏相机、
    /// 光照和地图层；这里把投影结果画进一张有界 Texture2D（Repaint 时按需重绘），输入只走 Event.current。
    /// 为什么自己算而不是复用 RocketAssemblyViewport：那个视口按火箭圆柱剖面生成几何，且属于并行移植中的
    /// GroundAssembly 文件；设计器要画任意 OBB、接口标记、可折叠展开净空与拾取，独立实现可避免跨工作项耦合。
    ///
    /// 设计坐标 = 船体局部系（米，+Y 朝上/朝外），零件位姿只读 ShipGeometry.TryResolveWorldRaw；
    /// 视口不写任何设计数据，也不按包围盒中心重算已装件位置（相机绕原点/场景中心只是观察变换）。
    /// </summary>
    internal sealed class ShipDesignerViewport : IDisposable
    {
        private const float OrbitSpeed = 0.009f;
        private const float MinZoom = 0.35f;
        private const float MaxZoom = 6f;
        private const float MaxPitch = 1.45f;
        private const float MarkerPickRadius = 14f;

        private static readonly Color32 BackgroundColor = new(14, 22, 30, 255);
        private static readonly Color32 GridColor = new(30, 46, 58, 255);
        private static readonly Color32 HullColor = new(84, 116, 138, 255);
        private static readonly Color32 HullCellColor = new(88, 148, 130, 255);
        private static readonly Color32 SelectedFill = new(96, 208, 222, 255);
        private static readonly Color32 SelectedEdge = new(206, 250, 255, 255);
        private static readonly Color32 MountConflictFill = new(204, 82, 78, 255);
        private static readonly Color32 MountConflictEdge = new(255, 142, 132, 255);
        private static readonly Color32 DeployedConflictFill = new(210, 150, 68, 255);
        private static readonly Color32 DeployedConflictEdge = new(255, 202, 118, 255);
        private static readonly Color32 DeployedOutline = new(248, 186, 96, 255);
        private static readonly Color32 GhostOkFill = new(92, 216, 150, 255);
        private static readonly Color32 GhostOkEdge = new(170, 255, 206, 255);
        private static readonly Color32 GhostWarnFill = new(232, 186, 82, 255);
        private static readonly Color32 GhostWarnEdge = new(255, 226, 148, 255);
        private static readonly Color32 GhostBadFill = new(228, 92, 88, 255);
        private static readonly Color32 GhostBadEdge = new(255, 154, 146, 255);
        private static readonly Color32 ParentLinkColor = new(124, 192, 232, 255);
        private static readonly Color32 DefaultPartColor = new(128, 158, 148, 255);

        private static readonly int[,] BoxEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }
        };

        private readonly ShipDesignerController controller;
        private readonly Surface surface = new();

        private float yaw = 0.72f;
        private float pitch = 0.5f;
        private float zoom = 1f;
        private Vector2 pan;
        private NVector3 fitCenter;
        private float fitRadius = 8f;
        private bool fitPending = true;
        private int lastRevision = -1;
        private int lastCameraRevision = -1;
        private int cameraRevision;
        private int gestureControl;
        private int gestureButton;
        private Vector2 dragPoint;

        internal ShipDesignerViewport(ShipDesignerController controller)
        {
            this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        }

        public void Dispose()
        {
            ReleaseGesture();
            surface.Dispose();
        }

        /// <summary>重置视角（默认斜俯视）。</summary>
        internal void ResetView()
        {
            yaw = 0.72f;
            pitch = 0.5f;
            zoom = 1f;
            pan = Vector2.zero;
            Fit();
        }

        /// <summary>按当前船体 + 已装件（含折叠件展开净空）重新取景；不改任何零件相对变换。</summary>
        internal void Fit()
        {
            fitPending = false;
            var min = new NVector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new NVector3(float.MinValue, float.MinValue, float.MinValue);
            void Include(in NVector3 p)
            {
                min = NVector3.Min(min, p);
                max = NVector3.Max(max, p);
            }
            void IncludeBox(NVector3 center, NVector3 half, NQuaternion rotation)
            {
                if (half.LengthSquared() < 1e-8f) return;
                for (int i = 0; i < 8; i++)
                {
                    var local = new NVector3((i & 1) != 0 ? half.X : -half.X, (i & 2) != 0 ? half.Y : -half.Y,
                        (i & 4) != 0 ? half.Z : -half.Z);
                    Include(center + ShipMath.Rotate(local, rotation));
                }
            }

            CraftDesign design = controller.Design;
            NVector3 hullHalf = (design.hull?.bounds ?? new NVector3(10f, 4f, 10f)) * 0.5f;
            if (hullHalf.LengthSquared() < 1e-6f) hullHalf = new NVector3(1f, 1f, 1f);
            IncludeBox(NVector3.Zero, hullHalf, NQuaternion.Identity);
            foreach (PartPlacement part in design.ActiveParts)
            {
                if (!controller.Lookup(part.defName, out CraftPartShape shape)) continue;
                if (!ShipGeometry.TryResolveWorldRaw(design, part, controller.Lookup, out PartWorldTransform world)) continue;
                NVector3 size = part.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
                IncludeBox(world.position, size * 0.5f, world.rotation);
                if (shape.folds)
                    IncludeBox(world.position, (shape.bounds + shape.deployedClearance * 2f) * 0.5f, world.rotation);
            }
            fitCenter = (min + max) * 0.5f;
            float radius = 2f;
            for (int i = 0; i < 8; i++)
            {
                var corner = new NVector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
                radius = MathF.Max(radius, NVector3.Distance(corner, fitCenter));
            }
            fitRadius = radius * 1.02f;
            zoom = 1f;
            pan = Vector2.zero;
            cameraRevision++;
        }

        // ── 输入 ──

        /// <summary>
        /// 处理视口内鼠标：左键点选接口/零件（双击已选目标接口 = 放置）、右键拖动旋转视角、中键拖动平移、滚轮缩放。
        /// 返回 true 表示事件已被视口消费。只处理 rect 内事件，不影响窗口按钮和地图输入。
        /// </summary>
        internal bool HandleInput(Rect rect)
        {
            Event e = Event.current;
            if (e == null) return false;
            if (gestureControl != 0 && GUIUtility.hotControl != gestureControl) gestureControl = 0;
            if (e.type == EventType.MouseLeaveWindow)
            {
                ReleaseGesture();
                return false;
            }
            if (gestureControl != 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    Vector2 delta = e.mousePosition - dragPoint;
                    dragPoint = e.mousePosition;
                    if (gestureButton == 2)
                    {
                        pan += delta;
                    }
                    else
                    {
                        yaw -= delta.x * OrbitSpeed;
                        pitch = Mathf.Clamp(pitch + delta.y * OrbitSpeed, -MaxPitch, MaxPitch);
                    }
                    cameraRevision++;
                    e.Use();
                    return true;
                }
                if (e.type == EventType.MouseUp && e.button == gestureButton)
                {
                    ReleaseGesture();
                    e.Use();
                    return true;
                }
                if (e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.ScrollWheel)
                {
                    e.Use();
                    return true;
                }
                return false;
            }
            if (!rect.Contains(e.mousePosition) || GUIUtility.hotControl != 0) return false;
            if (e.type == EventType.ScrollWheel)
            {
                zoom = Mathf.Clamp(zoom * Mathf.Exp(-e.delta.y * 0.08f), MinZoom, MaxZoom);
                cameraRevision++;
                e.Use();
                return true;
            }
            if (e.type == EventType.MouseDown && (e.button == 1 || e.button == 2))
            {
                gestureControl = GUIUtility.GetControlID(FocusType.Passive);
                GUIUtility.hotControl = gestureControl;
                gestureButton = e.button;
                dragPoint = e.mousePosition;
                e.Use();
                return true;
            }
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (TryPickInterface(rect, e.mousePosition, out ShipDesignerInterfaceOption? option))
                {
                    ShipDesignerInterfaceOption pickedOption = option!;
                    bool isTarget = controller.PendingDefName.Length > 0 && pickedOption.ownerPartId == controller.TargetOwnerId &&
                        pickedOption.interfaceId == controller.TargetInterfaceId;
                    if (e.clickCount >= 2 && isTarget && controller.PreviewCanInstall && controller.AddPendingPart())
                    {
                        e.Use();
                        return true;
                    }
                    controller.SelectInterface(pickedOption.ownerPartId, pickedOption.interfaceId);
                    e.Use();
                    return true;
                }
                if (TryPickPart(rect, e.mousePosition, out string partId))
                {
                    controller.SelectPart(partId);
                    e.Use();
                    return true;
                }
                if (controller.PendingDefName.Length == 0 && controller.SelectedPartId.Length > 0)
                    controller.ClearSelection();
                e.Use();
                return true;
            }
            return false;
        }

        internal void ReleaseGesture()
        {
            if (gestureControl != 0 && GUIUtility.hotControl == gestureControl) GUIUtility.hotControl = 0;
            gestureControl = 0;
        }

        private bool TryPickInterface(Rect rect, Vector2 screenPoint, out ShipDesignerInterfaceOption? picked)
        {
            picked = null;
            EnsureFit();
            Projection projection = GetProjection(rect);
            Vector2 local = screenPoint - rect.position;
            float best = MarkerPickRadius * MarkerPickRadius;
            foreach (ShipDesignerInterfaceOption option in controller.VisibleInterfaces)
            {
                Projected p = projection.Project(option.worldPosition);
                if (!p.Valid) continue;
                float d = (p.Point - local).sqrMagnitude;
                if (d > best) continue;
                best = d;
                picked = option;
            }
            return picked != null;
        }

        private bool TryPickPart(Rect rect, Vector2 screenPoint, out string partId)
        {
            partId = "";
            EnsureFit();
            Projection projection = GetProjection(rect);
            Vector2 local = screenPoint - rect.position;
            if (!projection.TryRay(local, out NVector3 origin, out NVector3 direction)) return false;
            float nearest = float.MaxValue;
            CraftDesign design = controller.Design;
            foreach (PartPlacement part in design.ActiveParts)
            {
                if (!controller.Lookup(part.defName, out CraftPartShape shape)) continue;
                if (!ShipGeometry.TryResolveWorldRaw(design, part, controller.Lookup, out PartWorldTransform world)) continue;
                NVector3 size = part.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
                if (!TryRayObb(origin, direction, world.position, size * 0.5f, world.rotation, out float distance)) continue;
                if (distance >= nearest) continue;
                nearest = distance;
                partId = part.instanceId;
            }
            return partId.Length > 0;
        }

        private static bool TryRayObb(NVector3 origin, NVector3 direction, NVector3 center, NVector3 half, NQuaternion rotation,
            out float distance)
        {
            distance = 0f;
            NQuaternion inverse = NQuaternion.Inverse(rotation);
            NVector3 o = ShipMath.Rotate(origin - center, inverse);
            NVector3 d = ShipMath.Rotate(direction, inverse);
            float tMin = 0f;
            float tMax = float.MaxValue;
            for (int axis = 0; axis < 3; axis++)
            {
                float oa = axis == 0 ? o.X : axis == 1 ? o.Y : o.Z;
                float da = axis == 0 ? d.X : axis == 1 ? d.Y : d.Z;
                float ha = axis == 0 ? half.X : axis == 1 ? half.Y : half.Z;
                if (MathF.Abs(da) < 1e-8f)
                {
                    if (oa < -ha || oa > ha) return false;
                    continue;
                }
                float t1 = (-ha - oa) / da;
                float t2 = (ha - oa) / da;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tMin = MathF.Max(tMin, t1);
                tMax = MathF.Min(tMax, t2);
                if (tMin > tMax) return false;
            }
            distance = tMin;
            return tMax >= 0f;
        }

        // ── 渲染入口 ──

        internal void Draw(Rect rect)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (rect.width < 16f || rect.height < 16f) return;
            EnsureFit();
            if (surface.Texture == null || surface.Size != rect.size || lastRevision != controller.Revision ||
                lastCameraRevision != cameraRevision)
            {
                Render(rect);
                lastRevision = controller.Revision;
                lastCameraRevision = cameraRevision;
            }
            if (surface.Texture == null) return;
            Color oldColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(rect, surface.Texture, ScaleMode.StretchToFill, false);
            GUI.color = oldColor;
            DrawOverlay(rect);
        }

        private void EnsureFit()
        {
            if (fitPending) Fit();
        }

        private void ComputeBasis(out NVector3 eyeDir, out NVector3 right, out NVector3 up)
        {
            float cosPitch = MathF.Cos(pitch);
            eyeDir = new NVector3(MathF.Cos(yaw) * cosPitch, MathF.Sin(pitch), MathF.Sin(yaw) * cosPitch);
            NVector3 r = NVector3.Cross(NVector3.UnitY, eyeDir);
            if (r.LengthSquared() < 1e-6f) r = NVector3.UnitX;
            right = NVector3.Normalize(r);
            up = NVector3.Normalize(NVector3.Cross(eyeDir, right));
        }

        private Projection GetProjection(Rect rect)
        {
            EnsureFit();
            ComputeBasis(out NVector3 eyeDir, out NVector3 right, out NVector3 up);
            float minSide = MathF.Max(1f, MathF.Min(rect.width, rect.height));
            float distance = fitRadius * 3.2f;
            float scale = minSide / (2.8f * fitRadius) * zoom;
            var origin = new Vector2(rect.width * 0.5f + pan.x, rect.height * 0.5f + pan.y);
            return new Projection(fitCenter, right, up, eyeDir, origin, scale, distance);
        }

        private void Render(Rect rect)
        {
            CraftDesign design = controller.Design;
            surface.Begin(rect.size);
            Projection projection = GetProjection(rect);
            ComputeBasis(out NVector3 eyeDir, out NVector3 right, out _);
            NVector3 lightDir = NVector3.Normalize(NVector3.UnitY * 0.85f - eyeDir * 0.45f - right * 0.35f);
            NVector3 hullHalf = (design.hull?.bounds ?? new NVector3(10f, 4f, 10f)) * 0.5f;
            if (hullHalf.LengthSquared() < 1e-6f) hullHalf = new NVector3(1f, 1f, 1f);

            DrawGroundGrid(projection, hullHalf);
            // 船体用半透明面（不写深度）：远侧外部件仍可见，方便设计器绕到背面检查。
            DrawBoxFaces(projection, NVector3.Zero, hullHalf, NQuaternion.Identity, HullColor, 0.34f, false, false, lightDir);
            DrawHullCells(projection, hullHalf);

            var mountBad = new HashSet<string>(StringComparer.Ordinal);
            var deployedBad = new HashSet<string>(StringComparer.Ordinal);
            CollectHighlights(mountBad, deployedBad);

            // 第一遍只画面（深度缓冲）；第二遍再画高亮/冲突/展开净空边线，保证边线不会被后续件的面盖住。
            foreach (PartPlacement part in design.ActiveParts)
            {
                if (!controller.Lookup(part.defName, out CraftPartShape shape)) continue;
                if (!ShipGeometry.TryResolveWorldRaw(design, part, controller.Lookup, out PartWorldTransform world)) continue;
                NVector3 size = part.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
                bool selected = part.instanceId == controller.SelectedPartId;
                bool mountConflict = mountBad.Contains(part.instanceId);
                bool deployedConflict = deployedBad.Contains(part.instanceId);
                Color32 fill = selected ? SelectedFill
                    : mountConflict ? MountConflictFill
                    : deployedConflict ? DeployedConflictFill
                    : BaseColor(controller.CategoryOf(part.defName));
                DrawBoxFaces(projection, world.position, size * 0.5f, world.rotation, fill, 1f, true, true, lightDir);
            }
            foreach (PartPlacement part in design.ActiveParts)
            {
                if (!controller.Lookup(part.defName, out CraftPartShape shape)) continue;
                if (!ShipGeometry.TryResolveWorldRaw(design, part, controller.Lookup, out PartWorldTransform world)) continue;
                NVector3 size = part.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
                bool selected = part.instanceId == controller.SelectedPartId;
                bool mountConflict = mountBad.Contains(part.instanceId);
                bool deployedConflict = deployedBad.Contains(part.instanceId);
                if (selected || mountConflict || deployedConflict)
                    DrawBoxEdges(projection, world.position, size * 0.5f, world.rotation,
                        selected ? SelectedEdge : mountConflict ? MountConflictEdge : DeployedConflictEdge, false);
                if (shape.folds && (selected || deployedConflict) && part.foldState == CraftFoldState.Folded)
                {
                    NVector3 deployed = shape.bounds + shape.deployedClearance * 2f;
                    DrawBoxEdges(projection, world.position, deployed * 0.5f, world.rotation, DeployedOutline, true);
                }
            }

            DrawSelectedParentLink(projection);

            // 放置幽灵：面按深度测试混合（被已有件挡住的部分不抢眼），边线总在最上层，保证能看到实际占位。
            PartPlacement? ghost = controller.PreviewGhost;
            if (ghost != null && controller.Lookup(ghost.defName, out CraftPartShape ghostShape) &&
                ShipGeometry.TryResolveWorldRaw(design, ghost, controller.Lookup, out PartWorldTransform ghostWorld))
            {
                NVector3 size = ghost.foldState == CraftFoldState.Folded ? ghostShape.FoldedBounds : ghostShape.bounds;
                bool ok = controller.PreviewCanInstall && controller.PreviewFullyValid;
                bool warn = controller.PreviewCanInstall && controller.PreviewHasDeployedBlocker;
                Color32 fill = ok ? GhostOkFill : warn ? GhostWarnFill : GhostBadFill;
                Color32 edge = ok ? GhostOkEdge : warn ? GhostWarnEdge : GhostBadEdge;
                DrawBoxFaces(projection, ghostWorld.position, size * 0.5f, ghostWorld.rotation, fill, 0.42f, true, false, lightDir);
                DrawBoxEdges(projection, ghostWorld.position, size * 0.5f, ghostWorld.rotation, edge, true);
                if (ghostShape.folds)
                {
                    NVector3 deployed = ghostShape.bounds + ghostShape.deployedClearance * 2f;
                    DrawBoxEdges(projection, ghostWorld.position, deployed * 0.5f, ghostWorld.rotation, DeployedOutline, true);
                }
            }

            surface.Upload();
        }

        private void CollectHighlights(HashSet<string> mountBad, HashSet<string> deployedBad)
        {
            AddHighlights(controller.Validation.issues, mountBad, deployedBad);
            AddHighlights(controller.SelectedReport.issues, mountBad, deployedBad);
            if (controller.PreviewReport != null) AddHighlights(controller.PreviewReport.issues, mountBad, deployedBad);
        }

        private void AddHighlights(List<CraftValidationIssue> issues, HashSet<string> mountBad, HashSet<string> deployedBad)
        {
            string hullId = controller.HullInstanceId;
            foreach (CraftValidationIssue issue in issues)
            {
                if (issue == null) continue;
                bool deployed = ShipDesignerController.IsDeployedIssue(issue);
                if (!string.IsNullOrEmpty(issue.partId)) (deployed ? deployedBad : mountBad).Add(issue.partId);
                if (!string.IsNullOrEmpty(issue.otherPartId) && issue.otherPartId != ShipGeometry.HullPartId &&
                    issue.otherPartId != hullId)
                    (deployed ? deployedBad : mountBad).Add(issue.otherPartId);
            }
        }

        private void DrawSelectedParentLink(Projection projection)
        {
            PartPlacement? selected = controller.SelectedPart;
            if (selected == null || selected.IsRoot || string.IsNullOrEmpty(selected.parentInterfaceId)) return;
            if (!ShipGeometry.TryResolveWorldRaw(controller.Design, selected, controller.Lookup, out PartWorldTransform world)) return;
            foreach (ShipDesignerInterfaceOption option in controller.InterfaceOptions)
            {
                if (option.ownerPartId != selected.parentPartId || option.interfaceId != selected.parentInterfaceId) continue;
                DrawWorldLine(projection, world.position, option.worldPosition, ParentLinkColor, true);
                return;
            }
        }

        private void DrawGroundGrid(Projection projection, NVector3 hullHalf)
        {
            // 地面参考网格：只是观察辅助，位置在设计坐标下方，不参与任何碰撞/校验。
            float ground = -hullHalf.Y - 0.8f;
            float radius = MathF.Max(hullHalf.X, hullHalf.Z) + 4f;
            const int steps = 8;
            for (int i = -steps; i <= steps; i++)
            {
                float offset = radius * i / steps;
                DrawWorldLine(projection, new NVector3(-radius, ground, offset), new NVector3(radius, ground, offset), GridColor);
                DrawWorldLine(projection, new NVector3(offset, ground, -radius), new NVector3(offset, ground, radius), GridColor);
            }
        }

        private void DrawHullCells(Projection projection, NVector3 hullHalf)
        {
            List<CraftHullCell> cells = controller.Design.hullCells;
            if (cells == null || cells.Count == 0) return;
            // 预览口径：本地格坐标 (x,z) 视为格子中心，在船体顶面画 1m x 1m 的甲板格边框（仅预览，不参与归属/碰撞）。
            float y = hullHalf.Y + 0.04f;
            for (int i = 0; i < cells.Count; i++)
            {
                CraftHullCell cell = cells[i];
                if (cell == null) continue;
                float x = cell.x;
                float z = cell.z;
                NVector3 a = new(x - 0.5f, y, z - 0.5f);
                NVector3 b = new(x + 0.5f, y, z - 0.5f);
                NVector3 c = new(x + 0.5f, y, z + 0.5f);
                NVector3 d = new(x - 0.5f, y, z + 0.5f);
                DrawWorldLine(projection, a, b, HullCellColor);
                DrawWorldLine(projection, b, c, HullCellColor);
                DrawWorldLine(projection, c, d, HullCellColor);
                DrawWorldLine(projection, d, a, HullCellColor);
            }
        }

        // ── 盒体/线段光栅 ──

        private void DrawBoxFaces(Projection projection, NVector3 center, NVector3 half, NQuaternion rotation, Color32 color,
            float alpha, bool depthTest, bool depthWrite, NVector3 lightDir)
        {
            if (half.LengthSquared() < 1e-8f) return;
            for (int axis = 0; axis < 3; axis++)
            {
                int axisBit = 1 << axis;
                int b = (axis + 1) % 3;
                int c = (axis + 2) % 3;
                int bitB = 1 << b;
                int bitC = 1 << c;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int signBit = sign > 0 ? axisBit : 0;
                    NVector3 p0 = BoxCorner(center, half, rotation, signBit);
                    NVector3 p1 = BoxCorner(center, half, rotation, signBit | bitB);
                    NVector3 p2 = BoxCorner(center, half, rotation, signBit | bitB | bitC);
                    NVector3 p3 = BoxCorner(center, half, rotation, signBit | bitC);
                    NVector3 localNormal = axis == 0 ? new NVector3(sign, 0f, 0f)
                        : axis == 1 ? new NVector3(0f, sign, 0f) : new NVector3(0f, 0f, sign);
                    NVector3 worldNormal = ShipMath.Rotate(localNormal, rotation);
                    if (!projection.IsVisible(worldNormal, p0)) continue;
                    if (NVector3.Dot(NVector3.Cross(p1 - p0, p2 - p0), worldNormal) < 0f) (p1, p3) = (p3, p1);
                    Projected v0 = ProjectToSurface(projection, p0);
                    Projected v1 = ProjectToSurface(projection, p1);
                    Projected v2 = ProjectToSurface(projection, p2);
                    Projected v3 = ProjectToSurface(projection, p3);
                    if (!v0.Valid || !v1.Valid || !v2.Valid || !v3.Valid) continue;
                    float lit = MathF.Max(0f, NVector3.Dot(worldNormal, lightDir));
                    Color32 paint = ShadeColor(color, 0.40f + 0.60f * lit);
                    surface.Fill(v0, v1, v2, paint, alpha, depthTest, depthWrite);
                    surface.Fill(v0, v2, v3, paint, alpha, depthTest, depthWrite);
                }
            }
        }

        private void DrawBoxEdges(Projection projection, NVector3 center, NVector3 half, NQuaternion rotation, Color32 color,
            bool dashed)
        {
            if (half.LengthSquared() < 1e-8f) return;
            for (int e = 0; e < BoxEdges.GetLength(0); e++)
            {
                NVector3 a = BoxCorner(center, half, rotation, BoxEdges[e, 0]);
                NVector3 b = BoxCorner(center, half, rotation, BoxEdges[e, 1]);
                DrawWorldLine(projection, a, b, color, dashed);
            }
        }

        private void DrawWorldLine(Projection projection, NVector3 a, NVector3 b, Color32 color, bool dashed = false)
        {
            Projected pa = projection.Project(a);
            Projected pb = projection.Project(b);
            if (!pa.Valid || !pb.Valid) return;
            surface.Line(ToPixels(pa), ToPixels(pb), color, dashed);
        }

        private static NVector3 BoxCorner(NVector3 center, NVector3 half, NQuaternion rotation, int index)
        {
            var local = new NVector3((index & 1) != 0 ? half.X : -half.X, (index & 2) != 0 ? half.Y : -half.Y,
                (index & 4) != 0 ? half.Z : -half.Z);
            return center + ShipMath.Rotate(local, rotation);
        }

        private static Color32 BaseColor(string category) => category switch
        {
            "radiator" => new Color32(108, 164, 190, 255),
            "reactor" => new Color32(198, 128, 92, 255),
            "structure" => new Color32(156, 144, 124, 255),
            "docking" => new Color32(176, 138, 186, 255),
            "thruster" => new Color32(188, 150, 112, 255),
            "tank" => new Color32(140, 170, 185, 255),
            _ => DefaultPartColor
        };

        private static Color32 ShadeColor(Color32 color, float shade)
            => new((byte)Mathf.Clamp(Mathf.RoundToInt(color.r * shade), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * shade), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * shade), 0, 255), color.a);

        private Projected ProjectToSurface(Projection projection, NVector3 position)
        {
            Projected p = projection.Project(position);
            if (!p.Valid) return p;
            return new Projected(ToPixels(p), p.Depth, true);
        }

        private Vector2 ToPixels(Projected p) => new(p.Point.x * surface.PixelScale.x, p.Point.y * surface.PixelScale.y);

        // ── 2D 叠加层：接口标记、图例、原因标注 ──

        private void DrawOverlay(Rect rect)
        {
            Projection projection = GetProjection(rect);
            bool pending = controller.PendingDefName.Length > 0;
            PartPlacement? selected = controller.SelectedPart; // 无待选件时用于接口颜色/标注

            // 接口标记：未选件时不铺满；选件时铺全部候选接口，选中件时只显示其自身接口 + 当前挂接接口。
            foreach (ShipDesignerInterfaceOption option in controller.VisibleInterfaces)
            {
                Projected p = projection.Project(option.worldPosition);
                if (!p.Valid) continue;
                Vector2 point = rect.position + p.Point;
                if (point.x < rect.x - 12f || point.x > rect.xMax + 12f || point.y < rect.y - 12f || point.y > rect.yMax + 12f) continue;
                bool isTarget = pending && option.ownerPartId == controller.TargetOwnerId && option.interfaceId == controller.TargetInterfaceId;
                bool isParent = !pending && selected != null && option.ownerPartId == selected.parentPartId &&
                    option.interfaceId == selected.parentInterfaceId;
                Color color = MarkerColor(option, isTarget, isParent);
                Projected tip = projection.Project(option.worldPosition + option.worldNormal * 0.7f);
                if (tip.Valid)
                    Widgets.DrawLine(point, rect.position + tip.Point, color, 1.5f);
                float size = isTarget ? 13f : 9f;
                var marker = new Rect(point.x - size * 0.5f, point.y - size * 0.5f, size, size);
                Widgets.DrawBoxSolid(new Rect(marker.x - 1.5f, marker.y - 1.5f, marker.width + 3f, marker.height + 3f),
                    new Color(0.03f, 0.05f, 0.07f, 0.95f));
                Widgets.DrawBoxSolid(marker, color);
            }

            DrawLegend(rect);

            // 选中件原因标注（详情面板另有完整列表；这里在对象附近给分类短标签）。
            if (selected != null && controller.SelectedReport.issues.Count > 0 &&
                ShipGeometry.TryResolveWorldRaw(controller.Design, selected, controller.Lookup, out PartWorldTransform sw))
            {
                Projected sp = projection.Project(sw.position);
                if (sp.Valid)
                {
                    bool allDeployed = true;
                    foreach (CraftValidationIssue issue in controller.SelectedReport.issues)
                        if (!ShipDesignerController.IsDeployedIssue(issue)) { allDeployed = false; break; }
                    CraftValidationIssue first = controller.SelectedReport.issues[0];
                    string badge = ShipDesignerController.IssueBadge(first);
                    string text = controller.SelectedReport.issues.Count > 1 ? badge + " +" + (controller.SelectedReport.issues.Count - 1) : badge;
                    DrawCallout(rect, rect.position + sp.Point, text,
                        allDeployed ? new Color(0.98f, 0.78f, 0.42f, 1f) : new Color(1f, 0.56f, 0.52f, 1f));
                }
            }

            // 放置幽灵原因标注。
            PartPlacement? ghost = controller.PreviewGhost;
            if (ghost != null && ShipGeometry.TryResolveWorldRaw(controller.Design, ghost, controller.Lookup, out PartWorldTransform gw))
            {
                Projected gp = projection.Project(gw.position);
                if (gp.Valid)
                {
                    string text;
                    Color color;
                    if (controller.PreviewCanInstall && controller.PreviewHasDeployedBlocker)
                    {
                        text = "可收拢放置 · 展开受阻";
                        color = new Color(0.98f, 0.8f, 0.42f, 1f);
                    }
                    else if (controller.PreviewCanInstall)
                    {
                        text = "可放置";
                        color = new Color(0.58f, 0.94f, 0.68f, 1f);
                    }
                    else
                    {
                        CraftValidationIssue? firstIssue = controller.PreviewReport != null && controller.PreviewReport.issues.Count > 0
                            ? controller.PreviewReport.issues[0] : null;
                        text = "不可放置：" + ShipDesignerController.IssueBadge(firstIssue);
                        color = new Color(1f, 0.56f, 0.52f, 1f);
                    }
                    DrawCallout(rect, rect.position + gp.Point, text, color);
                }
            }
            else if (pending && controller.HasPreviewTarget && controller.PreviewReport != null && !controller.PreviewCanInstall)
            {
                // 目标接口不兼容/被占用时没有幽灵：把原因标在目标接口标记旁。
                foreach (ShipDesignerInterfaceOption option in controller.VisibleInterfaces)
                {
                    if (option.ownerPartId != controller.TargetOwnerId || option.interfaceId != controller.TargetInterfaceId) continue;
                    Projected p = projection.Project(option.worldPosition);
                    if (!p.Valid) break;
                    CraftValidationIssue? firstIssue = controller.PreviewReport.issues.Count > 0 ? controller.PreviewReport.issues[0] : null;
                    DrawCallout(rect, rect.position + p.Point, "不可放置：" + ShipDesignerController.IssueBadge(firstIssue),
                        new Color(1f, 0.56f, 0.52f, 1f));
                    break;
                }
            }
        }

        private Color MarkerColor(ShipDesignerInterfaceOption option, bool isTarget, bool isParent)
        {
            if (isTarget) return new Color(1f, 0.92f, 0.55f, 1f);
            if (controller.PendingDefName.Length == 0)
            {
                if (isParent) return new Color(0.46f, 0.74f, 0.98f, 1f);
                if (option.occupied) return new Color(0.56f, 0.6f, 0.64f, 1f);
                return new Color(0.48f, 0.86f, 0.58f, 1f);
            }
            if (option.occupied) return new Color(0.56f, 0.6f, 0.64f, 1f);
            if (!option.compatible) return new Color(0.94f, 0.38f, 0.36f, 1f);
            if (option.probeDeployedBlocked) return new Color(0.96f, 0.74f, 0.34f, 1f);
            if (option.probeValid) return new Color(0.46f, 0.88f, 0.58f, 1f);
            return new Color(0.92f, 0.52f, 0.34f, 1f);
        }

        private static void DrawLegend(Rect rect)
        {
            const string legend = "绿=可安装  黄=可收拢·展开受阻  红=不可用  灰=已占用  蓝=当前挂接接口";
            GameFont oldFont = Text.Font;
            Color oldColor = GUI.color;
            Text.Font = GameFont.Tiny;
            Vector2 textSize = Text.CalcSize(legend);
            float width = Mathf.Min(rect.width - 16f, textSize.x + 16f);
            var box = new Rect(rect.x + 8f, rect.y + 8f, width, textSize.y + 8f);
            Widgets.DrawBoxSolid(box, new Color(0.03f, 0.05f, 0.07f, 0.74f));
            GUI.color = new Color(0.84f, 0.9f, 0.94f, 1f);
            Widgets.Label(new Rect(box.x + 8f, box.y + 4f, box.width - 16f, box.height - 8f), legend);
            GUI.color = oldColor;
            Text.Font = oldFont;
        }

        private static void DrawCallout(Rect rect, Vector2 anchor, string text, Color color)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            Vector2 size = Text.CalcSize(text);
            float width = size.x + 14f;
            float height = size.y + 7f;
            float x = Mathf.Clamp(anchor.x - width * 0.5f, rect.x + 4f, Mathf.Max(rect.x + 4f, rect.xMax - width - 4f));
            float y = Mathf.Clamp(anchor.y - height - 14f, rect.y + 4f, Mathf.Max(rect.y + 4f, rect.yMax - height - 4f));
            var box = new Rect(x, y, width, height);
            Widgets.DrawBoxSolid(box, new Color(0.03f, 0.05f, 0.07f, 0.88f));
            Widgets.DrawBoxSolid(new Rect(box.x, box.yMax - 2f, box.width, 2f), color);
            GUI.color = color;
            Widgets.Label(box, text);
            GUI.color = oldColor;
            Text.Anchor = oldAnchor;
            Text.Font = oldFont;
        }

        // ── 投影/光栅数据结构 ──

        private readonly struct Projected
        {
            internal readonly Vector2 Point;
            internal readonly float Depth;
            internal readonly bool Valid;

            internal Projected(Vector2 point, float depth, bool valid)
            {
                Point = point;
                Depth = depth;
                Valid = valid;
            }
        }

        private readonly struct Projection
        {
            private readonly NVector3 center;
            private readonly NVector3 right;
            private readonly NVector3 up;
            private readonly NVector3 towardEye;
            private readonly Vector2 origin;
            private readonly float scale;
            private readonly float distance;

            internal Projection(NVector3 center, NVector3 right, NVector3 up, NVector3 towardEye, Vector2 origin,
                float scale, float distance)
            {
                this.center = center;
                this.right = right;
                this.up = up;
                this.towardEye = towardEye;
                this.origin = origin;
                this.scale = scale;
                this.distance = distance;
            }

            internal Projected Project(NVector3 position)
            {
                NVector3 relative = position - center;
                float depth = NVector3.Dot(relative, towardEye);
                float separation = distance - depth;
                if (separation <= 0.01f) return default;
                float factor = scale * distance / separation;
                var point = new Vector2(origin.x + NVector3.Dot(relative, right) * factor,
                    origin.y - NVector3.Dot(relative, up) * factor);
                return new Projected(point, 1f / separation, float.IsFinite(point.x) && float.IsFinite(point.y));
            }

            internal bool IsVisible(NVector3 normal, NVector3 position)
            {
                NVector3 viewer = center + towardEye * distance;
                return NVector3.Dot(normal, viewer - position) > 0f;
            }

            internal bool TryRay(Vector2 localPoint, out NVector3 rayOrigin, out NVector3 rayDirection)
            {
                NVector3 eye = center + towardEye * distance;
                float u = localPoint.x - origin.x;
                float v = -(localPoint.y - origin.y);
                NVector3 direction = -towardEye * distance + right * (u / scale) + up * (v / scale);
                float length = direction.Length();
                if (length < 1e-6f || !float.IsFinite(length))
                {
                    rayOrigin = eye;
                    rayDirection = -towardEye;
                    return false;
                }
                rayOrigin = eye;
                rayDirection = direction / length;
                return true;
            }
        }

        private readonly struct TriangleSample
        {
            private readonly Projected a;
            private readonly Vector2 ab;
            private readonly Vector2 ac;
            private readonly float depthAb;
            private readonly float depthAc;
            private readonly float inverseArea;

            internal TriangleSample(Projected a, Projected b, Projected c)
            {
                this.a = a;
                ab = b.Point - a.Point;
                ac = c.Point - a.Point;
                depthAb = b.Depth - a.Depth;
                depthAc = c.Depth - a.Depth;
                float area = Cross(ab, ac);
                inverseArea = Mathf.Abs(area) > 1e-5f ? 1f / area : 0f;
            }

            internal bool TryDepth(Vector2 point, out float depth)
            {
                Vector2 relative = point - a.Point;
                float bWeight = Cross(relative, ac) * inverseArea;
                float cWeight = Cross(ab, relative) * inverseArea;
                depth = a.Depth + bWeight * depthAb + cWeight * depthAc;
                return inverseArea != 0f && bWeight >= 0f && cWeight >= 0f && bWeight + cWeight <= 1f;
            }

            private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        /// <summary>有界纹理 + 深度缓冲。屏幕坐标 y 向下，纹理首行在底部，Index() 负责翻转。</summary>
        private sealed class Surface : IDisposable
        {
            private const int MaxTextureSize = 1024;
            private Color32[] pixels = Array.Empty<Color32>();
            private float[] depth = Array.Empty<float>();

            internal Texture2D? Texture { get; private set; }
            internal int Width { get; private set; }
            internal int Height { get; private set; }
            internal Vector2 Size { get; private set; }
            internal Vector2 PixelScale { get; private set; }

            internal void Begin(Vector2 requestedSize)
            {
                Size = requestedSize;
                float requestedScale = Mathf.Min(Mathf.Max(0.75f, Prefs.UIScale) * 1.2f,
                    MaxTextureSize / Mathf.Max(1f, Mathf.Max(requestedSize.x, requestedSize.y)));
                int width = Mathf.Max(1, Mathf.RoundToInt(requestedSize.x * requestedScale));
                int height = Mathf.Max(1, Mathf.RoundToInt(requestedSize.y * requestedScale));
                if (Texture == null || width != Width || height != Height)
                {
                    if (Texture != null) UnityEngine.Object.Destroy(Texture);
                    Width = width;
                    Height = height;
                    pixels = new Color32[width * height];
                    depth = new float[width * height];
                    Texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                    {
                        name = "PF_ShipDesignerViewport",
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp
                    };
                }
                PixelScale = new Vector2(width / Mathf.Max(1f, requestedSize.x), height / Mathf.Max(1f, requestedSize.y));
                Array.Fill(pixels, BackgroundColor);
                Array.Fill(depth, float.NegativeInfinity);
            }

            internal void Fill(Projected a, Projected b, Projected c, Color32 color, float alpha, bool depthTest, bool depthWrite)
            {
                float left = MathF.Min(a.Point.x, MathF.Min(b.Point.x, c.Point.x));
                float rightEdge = MathF.Max(a.Point.x, MathF.Max(b.Point.x, c.Point.x));
                float top = MathF.Min(a.Point.y, MathF.Min(b.Point.y, c.Point.y));
                float bottom = MathF.Max(a.Point.y, MathF.Max(b.Point.y, c.Point.y));
                if (left >= Width || rightEdge < 0f || top >= Height || bottom < 0f) return;
                int minX = Mathf.FloorToInt(Mathf.Max(0f, left));
                int maxX = Mathf.CeilToInt(Mathf.Min(Width - 1, rightEdge));
                int minY = Mathf.FloorToInt(Mathf.Max(0f, top));
                int maxY = Mathf.CeilToInt(Mathf.Min(Height - 1, bottom));
                var sample = new TriangleSample(a, b, c);
                bool blend = alpha < 0.999f;
                for (int y = minY; y <= maxY; y++)
                {
                    int index = Index(minX, y);
                    for (int x = minX; x <= maxX; x++, index++)
                    {
                        if (!sample.TryDepth(new Vector2(x + 0.5f, y + 0.5f), out float z)) continue;
                        if (depthTest && z <= depth[index]) continue;
                        if (blend)
                        {
                            Color32 dst = pixels[index];
                            pixels[index] = new Color32(
                                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.r + (color.r - dst.r) * alpha), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.g + (color.g - dst.g) * alpha), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.b + (color.b - dst.b) * alpha), 0, 255),
                                255);
                        }
                        else
                        {
                            pixels[index] = color;
                        }
                        if (depthWrite) depth[index] = z;
                    }
                }
            }

            internal void Line(Vector2 start, Vector2 end, Color32 color, bool dashed = false)
            {
                // 采样前裁剪：平移/缩放不会造成长线遍历或写到视口之外。
                Vector2 delta = end - start;
                float enter = 0f;
                float leave = 1f;
                if (!Clip(-delta.x, start.x, ref enter, ref leave)
                    || !Clip(delta.x, Width - 1 - start.x, ref enter, ref leave)
                    || !Clip(-delta.y, start.y, ref enter, ref leave)
                    || !Clip(delta.y, Height - 1 - start.y, ref enter, ref leave)) return;
                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) * (leave - enter)));
                int dashLength = Mathf.Max(2, Mathf.RoundToInt(3.5f * PixelScale.x));
                for (int i = 0; i <= steps; i++)
                {
                    if (dashed && i / dashLength % 2 != 0) continue;
                    Vector2 point = start + delta * Mathf.Lerp(enter, leave, (float)i / steps);
                    int x = Mathf.Clamp(Mathf.RoundToInt(point.x), 0, Width - 1);
                    int y = Mathf.Clamp(Mathf.RoundToInt(point.y), 0, Height - 1);
                    pixels[Index(x, y)] = color;
                }
            }

            private static bool Clip(float direction, float distance, ref float enter, ref float leave)
            {
                if (direction == 0f) return distance >= 0f;
                float intersection = distance / direction;
                if (direction < 0f) enter = Mathf.Max(enter, intersection);
                else leave = Mathf.Min(leave, intersection);
                return enter <= leave;
            }

            private int Index(int x, int y) => (Height - y - 1) * Width + x;

            internal void Upload()
            {
                if (Texture == null) return;
                Texture.SetPixels32(pixels);
                Texture.Apply(false, false);
            }

            public void Dispose()
            {
                if (Texture != null) UnityEngine.Object.Destroy(Texture);
                Texture = null;
                pixels = Array.Empty<Color32>();
                depth = Array.Empty<float>();
            }
        }
    }
}
