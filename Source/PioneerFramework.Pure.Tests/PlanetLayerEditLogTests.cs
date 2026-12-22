using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>P4b 纯逻辑：编辑日志（记录/重放/编解码）与原版存档往返量化镜像。</summary>
    public class PlanetLayerEditLogTests
    {
        private static PlanetTileBatch NewBatch(PlanetLayerState s, double unitsPerMeter = 1.0) => new PlanetTileBatch(s, unitsPerMeter);

        private static TileVec3[] QuadX(float x0, float y0, float z0, float side)
            => new[]
            {
                new TileVec3(x0, y0, z0), new TileVec3(x0 + side, y0, z0),
                new TileVec3(x0 + side, y0 + side, z0), new TileVec3(x0, y0 + side, z0),
            };

        // ── 编解码 ──

        [Fact]
        public void Codec_RoundTrip_PreservesBitsAndStructure()
        {
            float negZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            PlanetLayerTilesLog log = new PlanetLayerTilesLog
            {
                BaseCount = 4,
                FinalCount = 5,
                GeometryHash = "0123456789abcdef",
                StateHash = "fedcba9876543210",
                AverageTileSizeBits = BitConverter.SingleToInt32Bits(2.3145957f),
                Steps = new List<PlanetTileEditStep>
                {
                    new PlanetTileEditStep
                    {
                        Ops =
                        {
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Remove, Handle = PlanetTileHandleRef.Existing(2) },
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Add, Handle = PlanetTileHandleRef.Added(0), Vertices = new[] { new TileVec3(1.5f, negZero, -3.25f), new TileVec3(0f, 1f, 2f), new TileVec3(7f, 8f, 9f) } },
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Reshape, Handle = PlanetTileHandleRef.Added(0), Vertices = new[] { new TileVec3(-1f, -2f, -3f), new TileVec3(4f, 5f, 6f), new TileVec3(7f, 8f, 9f), new TileVec3(10f, 11f, 12f) } },
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.SetNeighbors, Handle = PlanetTileHandleRef.Existing(0), Neighbors = new[] { PlanetTileHandleRef.Added(0), PlanetTileHandleRef.Existing(1) } },
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.SetNeighbors, Handle = PlanetTileHandleRef.Existing(1), Neighbors = null },
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.SetNeighbors, Handle = PlanetTileHandleRef.Existing(3), Neighbors = Array.Empty<PlanetTileHandleRef>() },
                        },
                    },
                    new PlanetTileEditStep
                    {
                        Ops =
                        {
                            new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Remove, Handle = PlanetTileHandleRef.Added(0) },
                        },
                    },
                },
            };
            string payload = PlanetTileEditLogCodec.Encode(log);
            Assert.True(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors), string.Join(" | ", errors));
            Assert.NotNull(decoded);
        // P-3：保存一律写 v2（Add 带 tag 字段；v1 旧日志仍可读 = 全默认 tag）
        Assert.Equal(PlanetLayerTilesLog.CurrentVersion, decoded!.Version);
        Assert.Equal(2, decoded.Version);
            Assert.Equal(4, decoded.BaseCount);
            Assert.Equal(5, decoded.FinalCount);
            Assert.Equal("0123456789abcdef", decoded.GeometryHash);
            Assert.Equal("fedcba9876543210", decoded.StateHash);
            Assert.Equal(BitConverter.SingleToInt32Bits(2.3145957f), decoded.AverageTileSizeBits);
            Assert.Equal(2, decoded.Steps.Count);
            Assert.Equal(6, decoded.Steps[0].Ops.Count);
            Assert.Equal(PlanetTileRecordedOpKind.Remove, decoded.Steps[0].Ops[0].Kind);
            Assert.Equal(PlanetTileHandleRef.Existing(2), decoded.Steps[0].Ops[0].Handle);
            // 位模式原样（含 -0）
            TileVec3 v = decoded.Steps[0].Ops[1].Vertices![0];
            Assert.Equal(BitConverter.SingleToInt32Bits(1.5f), BitConverter.SingleToInt32Bits(v.X));
            Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(v.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(-3.25f), BitConverter.SingleToInt32Bits(v.Z));
            Assert.Equal(PlanetTileHandleRef.Added(0), decoded.Steps[0].Ops[1].Handle);
            Assert.Equal(4, decoded.Steps[0].Ops[2].Vertices!.Count);
            Assert.Equal(new[] { PlanetTileHandleRef.Added(0), PlanetTileHandleRef.Existing(1) }, decoded.Steps[0].Ops[3].Neighbors!.ToArray());
            Assert.Null(decoded.Steps[0].Ops[4].Neighbors);
            Assert.Empty(decoded.Steps[0].Ops[5].Neighbors!);
            Assert.Equal(PlanetTileHandleRef.Added(0), decoded.Steps[1].Ops[0].Handle);
            // 再编码逐字相同
            Assert.Equal(payload, PlanetTileEditLogCodec.Encode(decoded));
        }

        [Fact]
        public void Codec_EmptySteps_RoundTrips()
        {
            PlanetLayerTilesLog log = new PlanetLayerTilesLog { BaseCount = 3, FinalCount = 3, GeometryHash = "aaaaaaaaaaaaaaaa", StateHash = "bbbbbbbbbbbbbbbb", AverageTileSizeBits = 0 };
            string payload = PlanetTileEditLogCodec.Encode(log);
            Assert.True(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors), string.Join(" | ", errors));
            Assert.Empty(decoded!.Steps);
            Assert.Equal("aaaaaaaaaaaaaaaa", decoded.GeometryHash);
        }

        [Theory]
        [InlineData("")]
        // P-3：v2 已合法；未知版本用 3 验证响亮拒绝
        [InlineData("3|4|4|0123456789abcdef|fedcba9876543210|3F000000|0|")]
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|")]
        [InlineData("1|x|4|0123456789abcdef|fedcba9876543210|3F000000|0|")]
        [InlineData("1|4|4|ZZ23456789abcdef|fedcba9876543210|3F000000|0|")]
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|Q,e0")]
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|A,e0,3,00000000,00000000")]
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|N,e0,list,1")]
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|0|A,e0,1,00000000,00000000,00000000")]
        public void Codec_Rejects_CorruptPayloads(string payload)
        {
            Assert.False(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors));
            Assert.Null(decoded);
            Assert.NotEmpty(errors);
        }

        // ── 记录 ──

        [Fact]
        public void RecordStep_RecordsWorldUnitVertices_Handles_AndSkipsUpdateOnly()
        {
            PlanetLayerState s = TileTestStates.Tetra();
            // 纯改属性：不记任何几何操作
            PlanetTileBatch updateOnly = NewBatch(s);
            updateOnly.UpdateTile(updateOnly.HandleFor(0), init => init.Elevation = 999f);
            Assert.Null(PlanetTileEditLog.RecordStep(updateOnly));

            // UnitsPerMeter=2：米制顶点 (1,2,3) → 世界单位 (2,4,6)
            PlanetTileBatch batch = NewBatch(s, 2.0);
            batch.RemoveTile(batch.HandleFor(1));
            TileHandle addedHandle = batch.AddTile(new TileShape(new[] { new TileVec3(1f, 2f, 3f), new TileVec3(4f, 5f, 6f), new TileVec3(7f, 8f, 9f) }));
            batch.ReshapeTile(batch.HandleFor(0), new TileShape(new[] { new TileVec3(-1f, 0f, 0f), new TileVec3(0f, -1f, 0f), new TileVec3(1f, 1f, 1f) }));
            batch.SetNeighbors(addedHandle, Array.Empty<TileHandle>());
            batch.SetNeighbors(batch.HandleFor(2), null);
            batch.UpdateTile(addedHandle, init => init.Elevation = 5f); // 不记
            PlanetTileEditStep? step = PlanetTileEditLog.RecordStep(batch);
            Assert.NotNull(step);
            Assert.Equal(5, step!.Ops.Count);
            Assert.Equal(PlanetTileRecordedOpKind.Remove, step.Ops[0].Kind);
            Assert.Equal(PlanetTileHandleRef.Existing(1), step.Ops[0].Handle);
            Assert.Equal(PlanetTileRecordedOpKind.Add, step.Ops[1].Kind);
            Assert.Equal(PlanetTileHandleRef.Added(0), step.Ops[1].Handle);
            Assert.Equal(new TileVec3(2f, 4f, 6f), step.Ops[1].Vertices![0]);
            Assert.Equal(new TileVec3(14f, 16f, 18f), step.Ops[1].Vertices![2]);
            Assert.Equal(PlanetTileRecordedOpKind.Reshape, step.Ops[2].Kind);
            Assert.Equal(PlanetTileHandleRef.Existing(0), step.Ops[2].Handle);
            Assert.Equal(new TileVec3(-2f, 0f, 0f), step.Ops[2].Vertices![0]);
            Assert.Equal(PlanetTileRecordedOpKind.SetNeighbors, step.Ops[3].Kind);
            Assert.Equal(PlanetTileHandleRef.Added(0), step.Ops[3].Handle);
            Assert.Empty(step.Ops[3].Neighbors!);
            Assert.Equal(PlanetTileRecordedOpKind.SetNeighbors, step.Ops[4].Kind);
            Assert.Equal(PlanetTileHandleRef.Existing(2), step.Ops[4].Handle);
            Assert.Null(step.Ops[4].Neighbors);
        }

        // ── 重放 ──

        [Fact]
        public void Replay_MultipleSteps_OnBaseline_ReproducesFinalGeometry_BitExact()
        {
            PlanetLayerState baseline = TileTestStates.TwoTetrahedra();
            List<PlanetTileEditStep> steps = new List<PlanetTileEditStep>();
            PlanetLayerState current = baseline;

            // 第 1 步：删 id 2（交换删除：末格 7 搬到 2）
            PlanetTileBatch b1 = NewBatch(current);
            b1.RemoveTile(b1.HandleFor(2));
            PlanetTileDraftResult d1 = PlanetTileDraft.Apply(b1);
            Assert.True(d1.Success);
            steps.Add(PlanetTileEditLog.RecordStep(b1)!);
            current = d1.State!;

            // 第 2 步：加 1 个孤立四边形（init 用默认值：重放时不记逐格数据） + 改形 0 号格（反向绕序）
            PlanetTileBatch b2 = NewBatch(current);
            b2.AddTile(new TileShape(QuadX(20f, 0f, 0f, 1f)));
            TileVec3[] c0 = current.CellVertices(0);
            b2.ReshapeTile(b2.HandleFor(0), new TileShape(new[] { c0[0], c0[2], c0[1] }));
            PlanetTileDraftResult d2 = PlanetTileDraft.Apply(b2);
            Assert.True(d2.Success);
            steps.Add(PlanetTileEditLog.RecordStep(b2)!);
            current = d2.State!;

            // 第 3 步：删 1 个 + 添 1 个 + 删掉刚加的那格（同批新增句柄的 Remove/Add 映射）
            PlanetTileBatch b3 = NewBatch(current);
            b3.RemoveTile(b3.HandleFor(4));
            TileHandle temp = b3.AddTile(new TileShape(QuadX(30f, 0f, 0f, 1f)));
            b3.RemoveTile(temp);
            TileHandle keep = b3.AddTile(new TileShape(QuadX(40f, 0f, 0f, 1f)));
            b3.SetNeighbors(keep, Array.Empty<TileHandle>());
            PlanetTileDraftResult d3 = PlanetTileDraft.Apply(b3);
            Assert.True(d3.Success);
            steps.Add(PlanetTileEditLog.RecordStep(b3)!);
            current = d3.State!;

            PlanetLayerState? replayed = PlanetTileEditLog.Replay(baseline, steps, out string error);
            Assert.True(replayed != null, error);
            Assert.Equal(current.GeometryHash(), replayed!.GeometryHash());
            Assert.Equal(current.StateHash(), replayed.StateHash()); // 数据也是源的拷贝（add 默认 init）→ 整状态一致
            Assert.Equal(BitConverter.SingleToInt32Bits(current.AverageTileSize), BitConverter.SingleToInt32Bits(replayed.AverageTileSize));
            Assert.Equal(current.CellCount, replayed.CellCount);
            Assert.Equal(current.Vertices.ToArray(), replayed.Vertices.ToArray());
            Assert.Equal(current.VertexOffsets.ToArray(), replayed.VertexOffsets.ToArray());
            Assert.Equal(current.NeighborOffsets.ToArray(), replayed.NeighborOffsets.ToArray());
            Assert.Equal(current.Neighbors.ToArray(), replayed.Neighbors.ToArray());
            for (int i = 0; i < current.CellCount; i++)
            {
                Assert.Equal(current.CellNeighbors(i), replayed.CellNeighbors(i));
                Assert.Equal(current.CellVertices(i), replayed.CellVertices(i));
            }
            // 源基线未被改
            Assert.Equal(TileTestStates.TwoTetrahedra().StateHash(), baseline.StateHash());
            // 编解码往返后重放结果不变（日志真的能跨存档文本）
            PlanetLayerTilesLog log = new PlanetLayerTilesLog { BaseCount = baseline.CellCount, FinalCount = current.CellCount, GeometryHash = current.GeometryHash(), StateHash = current.StateHash(), AverageTileSizeBits = BitConverter.SingleToInt32Bits(current.AverageTileSize), Steps = steps };
            string payload = PlanetTileEditLogCodec.Encode(log);
            Assert.True(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors), string.Join(" | ", errors));
            PlanetLayerState? replayed2 = PlanetTileEditLog.Replay(baseline, decoded!.Steps, out string error2);
            Assert.True(replayed2 != null, error2);
            Assert.Equal(current.GeometryHash(), replayed2!.GeometryHash());
            Assert.Equal(BitConverter.SingleToInt32Bits(current.AverageTileSize), BitConverter.SingleToInt32Bits(replayed2.AverageTileSize));
        }

        [Fact]
        public void Replay_OnDivergedBaseline_ReturnsNullWithError()
        {
            PlanetLayerState baseline = TileTestStates.TwoTetrahedra();
            // 坏记录（改形只给 2 个顶点）：草稿校验失败 ⇒ 重放返回 null + 原因（不抛、不产出半个状态）
            PlanetTileEditStep badStep = new PlanetTileEditStep
            {
                Ops =
                {
                    new PlanetTileOpRecord
                    {
                        Kind = PlanetTileRecordedOpKind.Reshape,
                        Handle = PlanetTileHandleRef.Existing(0),
                        Vertices = new[] { new TileVec3(0f, 0f, 0f), new TileVec3(1f, 0f, 0f) },
                    },
                },
            };
            PlanetLayerState? replayed = PlanetTileEditLog.Replay(TileTestStates.Tetra(), new[] { badStep }, out string error);
            Assert.Null(replayed);
            Assert.Contains("重放失败", error);
            // 基线几何被改过（顶点移了一点）⇒ 重放能跑但几何指纹不符（调用方用 GeometryHash 拒绝）
            PlanetTileBatch batch = NewBatch(baseline);
            batch.RemoveTile(batch.HandleFor(2));
            PlanetTileEditStep step = PlanetTileEditLog.RecordStep(batch)!;
            // 合法但不同的基线（整体平移 0.5，共享边仍完整）：重放能跑，几何指纹却不同 ⇒ 调用方用 GeometryHash 拒绝
            TileVec3[] movedVertices = baseline.Vertices.Select(v => new TileVec3(v.X + 0.5f, v.Y, v.Z)).ToArray();
            PlanetLayerState shifted = TileTestStates.Copy(baseline, vertices: movedVertices);
            PlanetLayerState? onShifted = PlanetTileEditLog.Replay(shifted, new[] { step }, out string error3);
            Assert.True(onShifted != null, error3);
            PlanetTileDraftResult live = PlanetTileDraft.Apply(batch);
            Assert.NotEqual(live.State!.GeometryHash(), onShifted!.GeometryHash());
        }

        // ── 原版存档往返量化镜像 ──

        [Fact]
        public void RoundTrip_QuantizesCellsLikeVanilla_AndKeepsGeometry()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            tetra = TileTestStates.WithCell(tetra, 0, TileTestStates.CopyCell(tetra.Cells[0], elevation: 123.45f, hilliness: 3, temperature: 123.456f, rainfall: 2.5f, swampiness: 0.3f, pollution: 0.12345f, feature: 42, riverDist: 255));
            tetra = TileTestStates.WithCell(tetra, 1, TileTestStates.CopyCell(tetra.Cells[1], elevation: -5.2f, hilliness: 255, temperature: -60.04f, rainfall: 3.5f, swampiness: 1.0f, pollution: 1.5f, feature: -1, riverDist: 256));
            tetra = TileTestStates.WithCell(tetra, 2, TileTestStates.CopyCell(tetra.Cells[2], elevation: 0.3f, hilliness: 0, temperature: 0f, rainfall: 12.6f, swampiness: -0.1f, pollution: 0.5f, feature: 65535, riverDist: -1));
            tetra = TileTestStates.WithCell(tetra, 3, TileTestStates.CopyCell(tetra.Cells[3], elevation: 1.0f, hilliness: 2, temperature: -300f, rainfall: 0f, swampiness: 0.5f, pollution: 0f, feature: 0, riverDist: 7));
            // 道路：0→1/3/2 与 1→0（对称对只存低端）；河流：1↔2 对称；3→0 只有高端一侧（不会被序列化 ⇒ 读回丢失）
            tetra = TileTestStates.WithCell(tetra, 0, TileTestStates.CopyCell(tetra.Cells[0], roads: new[] { new TileLink(1, 5), new TileLink(3, 7), new TileLink(2, 9) }));
            tetra = TileTestStates.WithCell(tetra, 1, TileTestStates.CopyCell(tetra.Cells[1], roads: new[] { new TileLink(0, 5) }, rivers: new[] { new TileLink(2, 21) }));
            tetra = TileTestStates.WithCell(tetra, 2, TileTestStates.CopyCell(tetra.Cells[2], rivers: new[] { new TileLink(1, 21) }));
            tetra = TileTestStates.WithCell(tetra, 3, TileTestStates.CopyCell(tetra.Cells[3], rivers: new[] { new TileLink(0, 31) }));

            PlanetLayerState p = PlanetTileRoundTrip.PredictReloadedState(tetra);
            // 几何 / 身份原样
            Assert.Equal(tetra.GeometryHash(), p.GeometryHash());
            Assert.Equal(tetra.LayerId, p.LayerId);
            Assert.Equal(tetra.DefName, p.DefName);
            Assert.Equal(tetra.Radius, p.Radius);
            Assert.Equal(tetra.ViewAngle, p.ViewAngle);
            Assert.Equal(tetra.AverageTileSize, p.AverageTileSize);
            Assert.Equal(tetra.Vertices.ToArray(), p.Vertices.ToArray());
            Assert.Equal(tetra.Neighbors.ToArray(), p.Neighbors.ToArray());
            // 逐格量化
            Assert.Equal(123f, p.Cells[0].Elevation);          // 123.45 → 123
            Assert.Equal(-5f, p.Cells[1].Elevation);           // 水覆盖(elev<=0)：-5.2 → round(8186.8)=8187 → -5
            Assert.Equal(1f, p.Cells[2].Elevation);            // 0.3 → 非水 → max(0.3,1)=1 → 1
            Assert.Equal(1f, p.Cells[3].Elevation);
            Assert.Equal(3, p.Cells[0].Hilliness);
            Assert.Equal(2, p.Cells[3].Hilliness);
            Assert.Equal((float)4235 / 10f - 300f, p.Cells[0].Temperature); // 123.456 → round(4234.56)=4235
            Assert.Equal(-60f, p.Cells[1].Temperature);                      // -60.04 → round(2399.6)=2400 → 240-300
            Assert.Equal(0f, p.Cells[2].Temperature);
            Assert.Equal(2f, p.Cells[0].Rainfall);             // 2.5 → 银行家舍入 2
            Assert.Equal(4f, p.Cells[1].Rainfall);             // 3.5 → 4
            Assert.Equal(13f, p.Cells[2].Rainfall);
            Assert.Equal((float)76 / 255f, p.Cells[0].Swampiness);   // 0.3*255=76.5 → 76（偶数）
            Assert.Equal(1f, p.Cells[1].Swampiness);
            Assert.Equal(0f, p.Cells[2].Swampiness);
            Assert.Equal((float)128 / 255f, p.Cells[3].Swampiness);  // 127.5 → 128（偶数）
            Assert.Equal((float)8090 / 65535f, p.Cells[0].Pollution);
            Assert.Equal(1f, p.Cells[1].Pollution);
            Assert.Equal((float)32768 / 65535f, p.Cells[2].Pollution); // 32767.5 → 32768（偶数）
            Assert.Equal(255, p.Cells[0].RiverDist);
            Assert.Equal(0, p.Cells[1].RiverDist);             // (byte)256 = 0
            Assert.Equal(255, p.Cells[2].RiverDist);           // (byte)-1 = 255
            Assert.Equal(7, p.Cells[3].RiverDist);
            Assert.Equal(42, p.Cells[0].FeatureUniqueId);
            Assert.Equal(-1, p.Cells[1].FeatureUniqueId);
            Assert.Equal(-1, p.Cells[2].FeatureUniqueId);     // 65535 = 无 feature 哨兵
            Assert.Equal(0, p.Cells[3].FeatureUniqueId);
            Assert.Equal(tetra.Cells[0].BiomeShortHash, p.Cells[0].BiomeShortHash);
            // 链接：只保留低端 entry，读回两端各追加一条（顺序 = entry 顺序）
            Assert.Equal(new[] { new TileLink(1, 5), new TileLink(3, 7), new TileLink(2, 9) }, p.Cells[0].PotentialRoads.ToArray());
            Assert.Equal(new[] { new TileLink(0, 5) }, p.Cells[1].PotentialRoads.ToArray());
            Assert.Equal(new[] { new TileLink(0, 9) }, p.Cells[2].PotentialRoads.ToArray()); // 0→2 的 entry 读回时给另一端 2 追加 (0,9)
            Assert.Equal(new[] { new TileLink(0, 7) }, p.Cells[3].PotentialRoads.ToArray()); // 0→3 的 entry 读回时给另一端 3 追加 (0,7)
            Assert.Equal(new[] { new TileLink(2, 21) }, p.Cells[1].PotentialRivers.ToArray());
            Assert.Equal(new[] { new TileLink(1, 21) }, p.Cells[2].PotentialRivers.ToArray());
            Assert.Empty(p.Cells[3].PotentialRivers);          // 3→0 只有高端一侧：原版不序列化 ⇒ 读回丢失
            Assert.Empty(p.Cells[0].PotentialRivers);
            // 与内存态指纹不同（证明确实做了量化预言），但预测状态是往返不动点
            Assert.NotEqual(tetra.StateHash(), p.StateHash());
            PlanetLayerState p2 = PlanetTileRoundTrip.PredictReloadedState(p);
            Assert.Equal(p.StateHash(), p2.StateHash());
            Assert.Equal(p.GeometryHash(), p2.GeometryHash());
        }

        [Fact]
        public void RoundTrip_DefaultTetraCells_AreStable()
        {
            PlanetLayerState tetra = TileTestStates.Tetra();
            PlanetLayerState p = PlanetTileRoundTrip.PredictReloadedState(tetra);
            // 几何/身份原样；逐格量化后是往返不动点（默认格里的 swampiness=0.1*i 等会被量化 ⇒ 与内存态 StateHash 不同）
            Assert.Equal(tetra.GeometryHash(), p.GeometryHash());
            PlanetLayerState p2 = PlanetTileRoundTrip.PredictReloadedState(p);
            Assert.Equal(p.StateHash(), p2.StateHash());
            Assert.Equal(p.GeometryHash(), p2.GeometryHash());
        }
    }
}
