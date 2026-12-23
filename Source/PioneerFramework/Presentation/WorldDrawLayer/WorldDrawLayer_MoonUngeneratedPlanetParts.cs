// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：a0ffe86
using PioneerFramework.Rendering;
using RimWorld.Planet;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 卫星/行星「未生成部分」的遮挡球冠（原版 `WorldDrawLayer_UngeneratedPlanetParts` 的卫星版）。
    ///
    /// 2026-11-27（R1f）：改挂 PFL 统一基类 <see cref="WorldDrawLayer_Surface"/>，几何搬进
    /// <see cref="BuildGeometry"/>，材质从「按 `ShaderDatabase.WorldTerrain` 现建一份共享实例」改为本层独占实例。
    /// 队列落点 = <see cref="RenderBand.SurfaceTerrain"/>（2500，引擎的不透明分界）：原来材质没有显式队列，
    /// 走的是香草地形 shader 的队列 3500（= 原版地形/海洋/冰同一队列）；这里贴地、不透明、写深度，
    /// 落在 2500 即「原版地形之前」的不透明档，遮挡由深度测试决定，与旧观感等价。
    /// </summary>
    public class WorldDrawLayer_MoonUngeneratedPlanetParts : WorldDrawLayer_Surface
    {
        public override RenderBand Band => RenderBand.SurfaceTerrain;

        protected override void BuildGeometry(SurfaceGeometryBuilder builder)
        {
            Vector3 surfaceViewCenter = Find.WorldGrid.SurfaceViewCenter;
            float surfaceViewAngle = Find.WorldGrid.SurfaceViewAngle;
            if (surfaceViewAngle >= 180f)
            {
                return;
            }

            Shader shader = ShaderDatabase.WorldTerrain;
            var key = new MaterialKey(Band, shader.name, "moonungenerated");
            builder.Begin(in key, shader, stableId: 1, band: Band,
                configure: m => m.mainTexture = ContentFinder<Texture2D>.Get("World/Biomes/IceSheetOcean"));

            List<Vector3> collection;
            List<int> collection2;
            SphereGenerator.Generate(SubdivisionsCount, this.planetLayer.Radius + -0.16f, -surfaceViewCenter,
                180f - Mathf.Min(surfaceViewAngle, 180f) + ViewAngleOffset, out collection, out collection2);

            int baseIndex = builder.CurrentVertexCount;
            for (int i = 0; i < collection.Count; i++)
            {
                builder.AddVertex(collection[i]);
            }
            for (int i = 0; i < collection2.Count; i += 3)
            {
                builder.AddTriangle(baseIndex + collection2[i], baseIndex + collection2[i + 1],
                    baseIndex + collection2[i + 2]);
            }
        }

        private const int SubdivisionsCount = 4;

        private const float ViewAngleOffset = 10f;
    }
}
