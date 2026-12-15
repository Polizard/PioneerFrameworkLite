using System;
using System.IO;
using UnityEngine;
using Verse;

namespace PioneerFramework.GroundAssembly;

/// <summary>Shared map art for completed rockets, positioned at the center of the nozzle base.</summary>
internal static class RocketPadModel
{
    private const string SpritePath = "Things/Building/SpaceLaunchTechnology/Silver_Launcher_Colony";
    private const float HorizontalScale = 1.25f;
    private const float VerticalScale = 1.5f;
    private const float SpriteBaseHeight = 5.6f;
    // Rows measured from the top of the 1536-pixel sprite.
    private const float SpriteTop = 75f / 1536f;
    private const float SpriteBottom = 1424f / 1536f;
    // The projected core axis meets the pad here. The front booster extends below this point.
    private const float SpriteBaseCenter = 1307f / 1536f;
    private const string AssetFileName = "Silver_Launcher_Lowpoly.mesh";
    private const uint AssetHeader = 0x314D5250; // PRM1, little endian.
    private const float RocketLength = 6.5f;
    private static readonly Lazy<DisplaySprite?> Sprite = new(LoadSprite);
    private static readonly Lazy<DisplayModel?> Model = new(Load);

    internal static bool Draw(Thing pad)
    {
        Vector3 center = pad.OccupiedRect().CenterCell.ToVector3Shifted();
        center.y = AltitudeLayer.BuildingOnTop.AltitudeFor(1f);
        if (Sprite.Value is { } sprite)
        {
            center.z += sprite.OffsetFromBase;
            sprite.Graphic.Draw(center, Rot4.North, pad);
            return true;
        }

        if (Model.Value is not { } model) return false;
        Matrix4x4 transform = Matrix4x4.Translate(center) * model.PadTransform;
        for (int i = 0; i < model.Materials.Length; i++)
            Graphics.DrawMesh(model.Mesh, transform, model.Materials[i], 0, null, i);
        return true;
    }

    private static DisplaySprite? LoadSprite()
    {
        Texture2D? texture = ContentFinder<Texture2D>.Get(SpritePath, reportFailure: false);
        if (texture == null) return null;

        float baseHeight = SpriteBaseHeight / (SpriteBottom - SpriteTop);
        float baseWidth = baseHeight * texture.width / texture.height;
        var drawSize = new Vector2(baseWidth * HorizontalScale, baseHeight * VerticalScale);
        Graphic graphic = GraphicDatabase.Get<Graphic_Single>(SpritePath, ShaderDatabase.Cutout, drawSize, Color.white);
        return new DisplaySprite(graphic, (SpriteBaseCenter - 0.5f) * drawSize.y);
    }

    private static DisplayModel? Load()
    {
        try
        {
            var content = LoadedModManager.GetMod<PioneerFrameworkLiteMod>()?.Content;
            if (content != null)
            {
                foreach (string folder in content.foldersToLoadDescendingOrder)
                {
                    string path = Path.Combine(folder, "Models", AssetFileName);
                    if (File.Exists(path)) return ReadModel(path);
                }
            }
            throw new FileNotFoundException(AssetFileName);
        }
        catch (Exception error)
        {
            Log.Warning($"[PFL] Could not load the launch pad model: {error.Message}");
            return null;
        }
    }

    // PRM1 stores the FBX's +Z-up geometry in a unit-length +Y-up basis, with
    // one position/normal per corner and one diffuse color/index list per material.
    private static DisplayModel ReadModel(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != AssetHeader) throw new InvalidDataException("Invalid launch pad model header.");

        int vertexCount = reader.ReadInt32();
        int materialCount = reader.ReadInt32();
        if (vertexCount is <= 0 or > ushort.MaxValue || materialCount is <= 0 or > 64
            || vertexCount * 6L * sizeof(float) > file.Length - file.Position)
            throw new InvalidDataException("Invalid launch pad model counts.");

        var vertices = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = ReadVector(reader);
            normals[i] = ReadVector(reader);
        }

        var colors = new Color[materialCount];
        var triangles = new int[materialCount][];
        for (int material = 0; material < materialCount; material++)
        {
            Vector3 color = ReadVector(reader);
            colors[material] = new Color(color.x, color.y, color.z);
            int indexCount = reader.ReadInt32();
            if (indexCount <= 0 || indexCount % 3 != 0 || indexCount * (long)sizeof(ushort) > file.Length - file.Position)
                throw new InvalidDataException("Invalid launch pad model index count.");

            var indices = new int[indexCount];
            for (int i = 0; i < indexCount; i++)
            {
                int index = reader.ReadUInt16();
                if (index >= vertexCount) throw new InvalidDataException("Invalid launch pad model vertex index.");
                indices[i] = index;
            }
            triangles[material] = indices;
        }
        if (file.Position != file.Length) throw new InvalidDataException("Unexpected trailing launch pad model data.");

        Shader shader = Shader.Find("PFLit");
        if (shader == null) throw new InvalidOperationException("PFLit shader is unavailable.");

        var mesh = new Mesh { name = "PF_Silver_Launcher_Lowpoly", vertices = vertices, normals = normals };
        var materials = new Material[materialCount];
        mesh.subMeshCount = materialCount;
        for (int i = 0; i < materialCount; i++)
        {
            mesh.SetTriangles(triangles[i], i, calculateBounds: false);
            var material = new Material(shader) { mainTexture = Texture2D.whiteTexture, color = colors[i] };
            material.SetVector("_SunDir", new Vector4(-0.45f, 0.35f, -0.8f, 0f));
            material.SetColor("_SunColor", Color.white);
            materials[i] = material;
        }
        mesh.RecalculateBounds();

        // 以 43° 斜俯视展示箭身，压缩地图渲染深度使模型保持在建筑绘制层。
        Quaternion tilt = Quaternion.Euler(47f, 0f, 0f) * Quaternion.Euler(0f, 22.5f, 0f);
        Matrix4x4 projection = Matrix4x4.Scale(new Vector3(RocketLength * HorizontalScale,
                RocketLength * 0.05f, RocketLength * VerticalScale))
            * Matrix4x4.TRS(Vector3.zero, tilt, Vector3.one);
        // The FBX mesh was baked around its central axis with the nozzle plane at Y = 0.
        float lowestProjectedY = float.PositiveInfinity;
        foreach (Vector3 vertex in vertices)
            lowestProjectedY = Mathf.Min(lowestProjectedY, projection.MultiplyPoint3x4(vertex).y);
        Vector3 origin = new(0f, -lowestProjectedY, 0f);
        return new DisplayModel(mesh, materials, Matrix4x4.Translate(origin) * projection);
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        var result = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (!float.IsFinite(result.x) || !float.IsFinite(result.y) || !float.IsFinite(result.z))
            throw new InvalidDataException("Invalid launch pad model vector.");
        return result;
    }

    private sealed record DisplaySprite(Graphic Graphic, float OffsetFromBase);
    private sealed record DisplayModel(Mesh Mesh, Material[] Materials, Matrix4x4 PadTransform);
}
