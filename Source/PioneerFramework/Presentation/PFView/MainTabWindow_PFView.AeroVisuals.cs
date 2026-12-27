using System.Collections.Generic;
using UnityEngine;

namespace PioneerFramework;

/// <summary>
/// B5a/B6a（2026-12-21）：单 part 翼面飞机的可见机体。
/// 只读 `SpacePart.aeroDef`（AeroPartDef.surfaces）与 part 尺寸；画机身、座舱、翼面、尾翼、发动机/螺旋桨、起落架。
/// 不参与物理/气动表/命中；机体盒被隐藏，仅用于有 aeroDef 的飞机。
/// </summary>
public partial class MainTabWindow_PFView
{
    private static Mesh? aeroWingQuad;
    private static Mesh? aeroFuselageMesh;
    private static readonly Color AeroWingColor = new(0.72f, 0.78f, 0.86f);
    private static readonly Color AeroControlColor = new(0.36f, 0.46f, 0.62f);
    private static readonly Color AeroFuselageColor = new(0.80f, 0.83f, 0.88f);
    private static readonly Color AeroCanopyColor = new(0.12f, 0.22f, 0.34f);
    private static readonly Color AeroPropColor = new(0.18f, 0.20f, 0.24f);
    private static readonly Color AeroGearColor = new(0.22f, 0.24f, 0.28f);

    private readonly HashSet<int> aeroPartIdsScratch = new();

    /// <summary>给 DrawGroupParts 的 part 盒跳过列表；有 aeroDef 的件由本文件的机体/翼面替代。</summary>
    private HashSet<int>? CollectAeroPartIds(SpaceEntity liveEntity)
    {
        aeroPartIdsScratch.Clear();
        for (int i = 0; i < liveEntity.Parts.Count; i++)
        {
            var part = liveEntity.Parts[i];
            if (part != null && part.aeroDef != null) aeroPartIdsScratch.Add(part.partId);
        }
        return aeroPartIdsScratch.Count > 0 ? aeroPartIdsScratch : null;
    }

    private void DrawAeroSurfaces(SpaceEntity liveEntity, SpaceEntityGroup liveGroup, Vector3 eVp,
        Quaternion gRot, float scale)
    {
        if (liveEntity == null || liveGroup == null) return;
        Material? material = ToonMat ?? renderMat;
        if (material == null) return;
        DQuaternion groupRot = liveGroup.CurrentOrbit.rotation;
        bool drew = false;
        for (int pi = 0; pi < liveEntity.Parts.Count; pi++)
        {
            var part = liveEntity.Parts[pi];
            if (part == null || part.isDestroyed) continue;
            AeroPartDef? aero = part.aeroDef;
            if (aero?.surfaces == null || aero.surfaces.Count == 0) continue;
            DVector3 partGroupPos = PartWorld.PartGroupLocalPos(liveEntity, groupRot, part);
            DVector3 partRelEntity = partGroupPos - liveEntity.Position;
            Vector3 partPosView = eVp + gRot * ((Vector3)partRelEntity * MetersToView * scale);
            DQuaternion partRotGroup = PartWorld.PartGroupLocalRotation(liveEntity, groupRot, part);
            Quaternion partRotView = gRot * partRotGroup.ToQuaternion();
            Matrix4x4 partToView = Matrix4x4.TRS(partPosView, partRotView, Vector3.one * (MetersToView * scale));
            DVector3 bounds = part.boundsSizeShip;
            float halfZ = (float)bounds.z * 0.5f;

            // 机身（原 part 盒由 CollectAeroPartIds 跳过）；座舱/起落架/螺旋桨都是程序化几何。
            if (bounds.x > 0f && bounds.y > 0f && bounds.z > 0f && cubeMesh != null)
            {
                Matrix4x4 body = partToView * Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                    new Vector3((float)bounds.x, (float)bounds.y, (float)bounds.z));
                DrawAeroMesh(GetAeroFuselageMesh(), body, material, AeroFuselageColor);
                Matrix4x4 canopy = partToView * Matrix4x4.TRS(new Vector3(0f, 0.80f, 1.0f),
                    Quaternion.identity, new Vector3(0.75f, 0.35f, 1.30f));
                DrawAeroMesh(cubeMesh, canopy, material, AeroCanopyColor);
                Matrix4x4 gearL = partToView * Matrix4x4.TRS(new Vector3(-0.75f, -1.05f, -0.55f),
                    Quaternion.identity, new Vector3(0.10f, 0.55f, 0.10f));
                Matrix4x4 gearR = partToView * Matrix4x4.TRS(new Vector3(0.75f, -1.05f, -0.55f),
                    Quaternion.identity, new Vector3(0.10f, 0.55f, 0.10f));
                Matrix4x4 wheelL = partToView * Matrix4x4.TRS(new Vector3(-0.75f, -1.40f, -0.55f),
                    Quaternion.identity, new Vector3(0.34f, 0.34f, 0.42f));
                Matrix4x4 wheelR = partToView * Matrix4x4.TRS(new Vector3(0.75f, -1.40f, -0.55f),
                    Quaternion.identity, new Vector3(0.34f, 0.34f, 0.42f));
                DrawAeroMesh(cubeMesh, gearL, material, AeroGearColor);
                DrawAeroMesh(cubeMesh, gearR, material, AeroGearColor);
                DrawAeroMesh(cubeMesh, wheelL, material, AeroPropColor);
                DrawAeroMesh(cubeMesh, wheelR, material, AeroPropColor);
            }

            // 翼面/操纵面（气动数据同口径）
            for (int si = 0; si < aero.surfaces.Count; si++)
            {
                AeroSurfaceDef? surface = aero.surfaces[si];
                if (surface == null || !(surface.spanMeters > 0f) || !(surface.areaSquareMeters > 0f)) continue;
                float chord = surface.areaSquareMeters / surface.spanMeters;
                DQuaternion surfaceRot = DQuaternion.AngleAxis(surface.yawDeg * AeroMath.Deg2Rad, DVector3.up)
                    * DQuaternion.AngleAxis(surface.pitchDeg * AeroMath.Deg2Rad, DVector3.right)
                    * DQuaternion.AngleAxis(surface.rollDeg * AeroMath.Deg2Rad, DVector3.forward);
                bool isControl = surface.kind == AeroSurfaceKind.ControlSurface;
                if (isControl)
                {
                    double actual = surface.channel == AeroControlChannel.Pitch
                        ? liveGroup.flightControlActual.x
                        : surface.channel == AeroControlChannel.Roll
                            ? liveGroup.flightControlActual.y
                            : surface.channel == AeroControlChannel.Yaw
                                ? liveGroup.flightControlActual.z
                                : 0.0;
                    double deflectionRad = actual * surface.controlSign * surface.maxDeflectionDeg * AeroMath.Deg2Rad;
                    if (deflectionRad != 0.0)
                        surfaceRot = surfaceRot * DQuaternion.AngleAxis(deflectionRad, DVector3.right);
                }
                Vector3 localPos = new(surface.positionX, surface.positionY, surface.positionZ);
                Matrix4x4 wing = partToView * Matrix4x4.TRS(localPos,
                    surfaceRot.ToQuaternion(), new Vector3(surface.spanMeters, 1f, chord));
                DrawAeroMesh(GetAeroWingQuad(), wing, material, isControl ? AeroControlColor : AeroWingColor);
            }

            // 机头螺旋桨（可视装饰；物理仍用 EngineComponentData 前向推力）。
            if (bounds.z > 0f && cubeMesh != null)
            {
                float noseZ = halfZ + 0.15f;
                Matrix4x4 hub = partToView * Matrix4x4.TRS(new Vector3(0f, 0f, noseZ),
                    Quaternion.identity, new Vector3(0.32f, 0.32f, 0.36f));
                DrawAeroMesh(cubeMesh!, hub, material, AeroPropColor);
                for (int b = 0; b < 3; b++)
                {
                    Quaternion bladeRot = Quaternion.AngleAxis(120f * b, Vector3.forward)
                        * Quaternion.AngleAxis(90f, Vector3.right);
                    Matrix4x4 blade = partToView * Matrix4x4.TRS(new Vector3(0f, 0f, noseZ + 0.10f),
                        bladeRot, new Vector3(2.3f, 1f, 0.18f));
                    DrawAeroMesh(GetAeroWingQuad(), blade, material, AeroPropColor);
                }
            }
            drew = true;
        }
        if (drew)
        {
            matBlock.SetColor("_Color", ShipModelRenderer.PartColor);
            if (ToonMat != null) matBlock.SetFloat("_OutlineWidth", ShipModelRenderer.PartOutlineWidth);
        }
    }

    private void DrawAeroMesh(Mesh? mesh, Matrix4x4 matrix, Material material, Color color)
    {
        if (mesh == null) return;
        matBlock.SetColor("_Color", color);
        if (ToonMat != null) matBlock.SetFloat("_OutlineWidth", .012f);
        Graphics.DrawMesh(mesh, matrix, material, SceneLayer, null, 0, matBlock);
    }

    /// <summary>单位翼面：XZ 平面、展向 X、弦向 Z；正反两面各一组三角，避免单面剔除。</summary>
    private static Mesh GetAeroWingQuad()
    {
        if (aeroWingQuad != null) return aeroWingQuad;
        var vertices = new List<Vector3>
        {
            new(-0.5f, 0f, -0.5f), new(0.5f, 0f, -0.5f), new(0.5f, 0f, 0.5f), new(-0.5f, 0f, 0.5f),
            new(-0.5f, 0f, -0.5f), new(0.5f, 0f, -0.5f), new(0.5f, 0f, 0.5f), new(-0.5f, 0f, 0.5f),
        };
        var normals = new List<Vector3>
        {
            Vector3.up, Vector3.up, Vector3.up, Vector3.up,
            Vector3.down, Vector3.down, Vector3.down, Vector3.down,
        };
        var uvs = new List<Vector2>
        {
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
        };
        var triangles = new List<int>
        {
            0, 1, 2, 0, 2, 3,
            4, 6, 5, 4, 7, 6,
        };
        var mesh = new Mesh();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        aeroWingQuad = mesh;
        return mesh;
    }

    /// <summary>单位机身：Z 上下端收窄的十边管（半径 0.5、长 1），由 part.boundsSizeShip 缩放；正反双面。</summary>
    private static Mesh GetAeroFuselageMesh()
    {
        if (aeroFuselageMesh != null) return aeroFuselageMesh;
        const int sides = 10;
        float[] zs = { -0.5f, -0.34f, -0.12f, 0.22f, 0.45f, 0.5f };
        float[] rs = { 0.10f, 0.30f, 0.46f, 0.46f, 0.30f, 0.14f };
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        for (int r = 0; r < zs.Length; r++)
        {
            for (int s = 0; s < sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides;
                float cx = Mathf.Cos(a), cy = Mathf.Sin(a);
                vertices.Add(new Vector3(cx * rs[r], cy * rs[r], zs[r]));
                normals.Add(new Vector3(cx, cy, 0f));
            }
        }
        int rearCenter = vertices.Count;
        vertices.Add(new Vector3(0f, 0f, zs[0]));
        normals.Add(Vector3.back);
        int frontCenter = vertices.Count;
        vertices.Add(new Vector3(0f, 0f, zs[zs.Length - 1]));
        normals.Add(Vector3.forward);
        var triangles = new List<int>();
        for (int r = 0; r < zs.Length - 1; r++)
        {
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                int a = r * sides + s, b = r * sides + s1;
                int c = (r + 1) * sides + s, d = (r + 1) * sides + s1;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(a); triangles.Add(d); triangles.Add(c);
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(a); triangles.Add(c); triangles.Add(d);
            }
        }
        for (int s = 0; s < sides; s++)
        {
            int s1 = (s + 1) % sides;
            triangles.Add(rearCenter); triangles.Add(s); triangles.Add(s1);
            triangles.Add(rearCenter); triangles.Add(s1); triangles.Add(s);
            int last = (zs.Length - 1) * sides;
            triangles.Add(frontCenter); triangles.Add(last + s1); triangles.Add(last + s);
            triangles.Add(frontCenter); triangles.Add(last + s); triangles.Add(last + s1);
        }
        var mesh = new Mesh();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        aeroFuselageMesh = mesh;
        return mesh;
    }
}
