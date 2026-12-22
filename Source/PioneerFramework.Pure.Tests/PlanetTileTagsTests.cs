using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PioneerFramework.Tiles;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// P-3（2026-12-22）：逐格 tag + 按 tag 的 averageTileSize。
    /// 覆盖：默认 tag 旧层逐位不变；不同 tag 追加不改宿主 avg；跨 tag 邻接不计入；tag avg/退化 1f；
    /// UpdateTile 改 tag；删/交换删除保留 tag；Rules 校验；hash 对 tag 敏感；EditLog v2 往返 / v1 旧日志兼容 / 坏 tag 拒绝 /
    /// Replay 保留 tag；RoundTrip 预测保留 tag。
    /// </summary>
    public class PlanetTileTagsTests
    {
        private static readonly PlanetLayerState Tetra = TileTestStates.Tetra();
        private static readonly PlanetLayerState Prism = TileTestStates.Prism();

        private static string TagOf(PlanetLayerState s, int i) => s.Cells[i].Tag;

        private static PlanetLayerState Retag(PlanetLayerState s, params (int Index, string Tag)[] changes)
        {
            TileCellState[] cells = new TileCellState[s.CellCount];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = s.Cells[i];
            }
            foreach ((int index, string tag) in changes)
            {
                TileCellState c = cells[index];
                cells[index] = new TileCellState
                {
                    TileId = c.TileId,
                    LayerId = c.LayerId,
                    BiomeShortHash = c.BiomeShortHash,
                    Elevation = c.Elevation,
                    Hilliness = c.Hilliness,
                    Temperature = c.Temperature,
                    Rainfall = c.Rainfall,
                    Swampiness = c.Swampiness,
                    Pollution = c.Pollution,
                    FeatureUniqueId = c.FeatureUniqueId,
                    Mutators = c.Mutators,
                    RiverDist = c.RiverDist,
                    PotentialRoads = c.PotentialRoads,
                    PotentialRivers = c.PotentialRivers,
                    Tag = tag,
                };
            }
            PlanetLayerState temp = TileTestStates.Copy(s, cells: cells);
            return TileTestStates.Copy(s, averageTileSize: PlanetTileGeometry.AverageTileSize(temp, PlanetTileTags.Default), cells: cells);
        }

        private static string TagOrDefault(PlanetLayerState s, int i) => s.Cells[i].Tag ?? PlanetTileTags.Default;

        /// <summary>测试侧独立镜像：只统计两端 tag 都等于 <paramref name="tag"/> 的邻居对（有向、float 距离、double 累加）。</summary>
        private static float MirrorTagAvg(PlanetLayerState s, string tag)
        {
            int n = s.CellCount;
            TileVec3[] centers = new TileVec3[n];
            for (int i = 0; i < n; i++)
            {
                TileVec3[] verts = s.CellVertices(i);
                float x = 0f, y = 0f, z = 0f;
                for (int k = 0; k < verts.Length; k++)
                {
                    x += verts[k].X;
                    y += verts[k].Y;
                    z += verts[k].Z;
                }
                centers[i] = new TileVec3(x / verts.Length, y / verts.Length, z / verts.Length);
            }
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                if (!string.Equals(TagOrDefault(s, i), tag, StringComparison.Ordinal)) continue;
                foreach (PlanetTileRef nb in s.CellNeighbors(i))
                {
                    int j = nb.TileId;
                    if (!string.Equals(TagOrDefault(s, j), tag, StringComparison.Ordinal)) continue;
                    float dx = centers[i].X - centers[j].X;
                    float dy = centers[i].Y - centers[j].Y;
                    float dz = centers[i].Z - centers[j].Z;
                    sum += (double)(float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    count++;
                }
            }
            return count == 0 ? 1f : (float)(sum / (double)count);
        }

        private static bool HasCode(IReadOnlyList<PlanetTileError> errors, string code)
            => errors.Any(e => e.Code == code);

        private static readonly TileInit DetachedInit = new TileInit();

        private static PlanetTileBatch NewBatch(PlanetLayerState s) => new PlanetTileBatch(s, 1.0);

        // ── 1. 默认值 / 规则 ──────────────────────────────────────────────

        [Fact]
        public void Defaults_AreDefaultTag_AndOldCallersUnchanged()
        {
            Assert.Equal(PlanetTileTags.Default, "");
            Assert.Equal("", new TileInit().Tag);
            Assert.Equal("", new TileCellState().Tag);
            Assert.Equal(TileTestStates.AverageTileSizeMirror(TileTestStates.TetraFaces(), TileTestStates.TetraNeighbors), Tetra.AverageTileSize);
            // 默认 tag 的 avg 与"旧 4 参数无 tag 算法"逐位相同
            Assert.Equal(PlanetTileGeometry.AverageTileSize(Tetra.Vertices, Tetra.VertexOffsets, Tetra.NeighborOffsets, Tetra.Neighbors),
                PlanetTileGeometry.AverageTileSize(Tetra, PlanetTileTags.Default));
            Assert.Equal(PlanetTileGeometry.AverageTileSize(Prism.Vertices, Prism.VertexOffsets, Prism.NeighborOffsets, Prism.Neighbors),
                PlanetTileGeometry.AverageTileSize(Prism, PlanetTileTags.Default));
        }

        [Fact]
        public void TagRules_Validate_NullLengthControl_AndAllowNormalStrings()
        {
            Assert.True(PlanetTileTags.IsValid(""));
            Assert.True(PlanetTileTags.IsValid("mega:rms-ring-1/facility"));
            Assert.True(PlanetTileTags.IsValid("宿主 表面-标签.v2"));
            Assert.True(PlanetTileTags.IsValid(new string('a', PlanetTileTags.MaxLength)));
            Assert.False(PlanetTileTags.IsValid(null));
            Assert.False(PlanetTileTags.IsValid(new string('a', PlanetTileTags.MaxLength + 1)));
            Assert.False(PlanetTileTags.IsValid("a\u0001b"));
            Assert.False(PlanetTileTags.IsValid("a\tb"));
            string reason;
            Assert.False(PlanetTileTags.TryValidate(null, out reason));
            Assert.NotEmpty(reason);
            Assert.True(PlanetTileTags.IsDefault(""));
            Assert.True(PlanetTileTags.IsDefault(null));
            Assert.False(PlanetTileTags.IsDefault("x"));
            Assert.Throws<ArgumentException>(() => PlanetTileGeometry.AverageTileSize(Tetra, null!));
            Assert.Throws<ArgumentException>(() => PlanetTileGeometry.AverageTileSize(Tetra, new string('a', PlanetTileTags.MaxLength + 1)));
        }

        [Fact]
        public void Rules_RejectBadTags_AndListAllOffenders_WithoutRelaxingGeometry()
        {
            PlanetLayerState bad = Retag(Tetra, (0, null!), (2, "bad\u0002tag"));
            IReadOnlyList<PlanetTileError> errors = PlanetTileRules.Validate(bad);
            Assert.Equal(2, errors.Count(e => e.Code == PlanetTileRules.TileTagInvalid));
            Assert.False(PlanetTileRules.IsValid(bad));
            // 合法但相邻不同 tag：允许（几何/邻接规则不放宽）
            PlanetLayerState mixed = Retag(Tetra, (0, "grp:a"));
            Assert.Empty(PlanetTileRules.Validate(mixed));
            Assert.True(PlanetTileRules.IsValid(mixed));
        }

        // ── 2. avg 语义 ───────────────────────────────────────────────────

        [Fact]
        public void AppendingDifferentTagTile_DoesNotChangeDefaultAverage_ButCountsOwnTagAsOne()
        {
            PlanetLayerState host = Prism;
            float before = host.AverageTileSize;
            string beforeGeometry = host.GeometryHash();
            string beforeState = host.StateHash();
            PlanetTileBatch batch = NewBatch(host);
            TileShape shape = new TileShape(new[]
            {
                new TileVec3(10f, 0f, 0f), new TileVec3(11f, 0f, 0f), new TileVec3(10f, 1f, 0f),
            });
            TileInit init = new TileInit { Tag = "mega:ring/facility" };
            batch.AddTile(shape, init);
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success, string.Join(" | ", draft.Errors));
            PlanetLayerState next = draft.State!;
            Assert.Equal(before, next.AverageTileSize); // 默认 tag avg 逐位不变
            Assert.Equal(before, PlanetTileGeometry.AverageTileSize(next));
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(next, "mega:ring/facility")); // 有瓦片、无同 tag 邻居对 → 1f
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(next, "absent-tag"));
            IReadOnlyDictionary<string, float> byTag = PlanetTileGeometry.AverageTileSizeByTag(next);
            Assert.Equal(before, byTag[""]);
            Assert.Equal(1f, byTag["mega:ring/facility"]);
            Assert.Equal("mega:ring/facility", next.Cells[next.CellCount - 1].Tag);
            // 默认 avg 不变，但 tag 段进入 hash ⇒ 两枚指纹都变（对 tag 敏感）
            Assert.NotEqual(beforeGeometry, next.GeometryHash());
            Assert.NotEqual(beforeState, next.StateHash());
        }

        [Fact]
        public void CrossTagAdjacentPairs_AreExcludedFromEveryTagAverage()
        {
            // Prism 5 格：把 0 涂成 mega:x（它与它的邻居都跨 tag）→ 默认 tag avg 只算默认-默认对；mega:x 无同 tag 对 → 1f
            string[] tagsOf0 = new string[5];
            PlanetLayerState tagged = Retag(Prism, (0, "mega:x"));
            float expectedDefault = MirrorTagAvg(tagged, PlanetTileTags.Default);
            float actualDefault = PlanetTileGeometry.AverageTileSize(tagged, PlanetTileTags.Default);
            Assert.Equal(expectedDefault, actualDefault);
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(tagged, "mega:x"));
            Assert.True(tagged.AverageTileSize == actualDefault);
            // 把 0 与它的一个邻居都涂成同 tag → 这一对计入 mega:x；默认 tag 少掉这两格的邻居对
            int nb = tagged.CellNeighbors(0)[0].TileId;
            PlanetLayerState pair = Retag(Prism, (0, "mega:x"), (nb, "mega:x"));
            IReadOnlyDictionary<string, float> byTag = PlanetTileGeometry.AverageTileSizeByTag(pair);
            Assert.Equal(MirrorTagAvg(pair, PlanetTileTags.Default), byTag[""]);
            Assert.Equal(MirrorTagAvg(pair, "mega:x"), byTag["mega:x"]);
            Assert.Equal(byTag[""], PlanetTileGeometry.AverageTileSize(pair));
            Assert.Equal(byTag["mega:x"], PlanetTileGeometry.AverageTileSize(pair, "mega:x"));
            Assert.Equal(2, byTag.Count);
        }

        // ── 3. Draft：Add / UpdateTile / 删除交换 ────────────────────────────

        [Fact]
        public void Draft_AddWithTag_UpdateTileTag_AndCopyConstructor()
        {
            TileInit copy = new TileInit { Tag = "mega:a", Elevation = 12.5f };
            TileInit copy2 = new TileInit(copy);
            Assert.Equal("mega:a", copy2.Tag);
            copy2.Tag = "mega:b";
            Assert.Equal("mega:a", copy.Tag);

            PlanetTileBatch batch = NewBatch(Prism);
            TileHandle added = batch.AddTile(new TileShape(new[]
            {
                new TileVec3(20f, 0f, 0f), new TileVec3(21f, 0f, 0f), new TileVec3(20f, 1f, 0f),
            }), new TileInit { Tag = "mega:add" });
            batch.UpdateTile(added, i => i.Tag = "mega:updated");
            batch.UpdateTile(batch.HandleFor(0), i => i.Tag = "mega:ring/0");
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success, string.Join(" | ", draft.Errors));
            PlanetLayerState state = draft.State!;
            Assert.Equal("mega:ring/0", state.Cells[0].Tag);
            Assert.Equal("mega:updated", state.Cells[state.CellCount - 1].Tag);
            Assert.Equal(1f, PlanetTileGeometry.AverageTileSize(state, "mega:updated"));
            // ToCellState/FromCell 保留 Tag（通过 TileInit.FromCell 的内部路径：用草稿再增删一轮验证）
            PlanetTileBatch second = new PlanetTileBatch(state, 1.0);
            PlanetTileDraftResult again = PlanetTileDraft.Apply(second);
            Assert.True(again.Success);
            Assert.Equal("mega:ring/0", again.State!.Cells[0].Tag);
            Assert.Equal("mega:updated", again.State.Cells[again.State.CellCount - 1].Tag);
            Assert.Equal(state.StateHash(), again.State.StateHash());
        }

        [Fact]
        public void Draft_SwapDelete_AndRemap_PreserveTagsOfSurvivingCells()
        {
            int n = Prism.CellCount;
            Assert.True(n >= 4);
            PlanetLayerState s = Retag(Prism, (0, "tag:a"), (1, "tag:b"), (2, "tag:c"), (n - 1, "tag:z"));
            PlanetTileBatch batch = new PlanetTileBatch(s, 1.0);
            batch.RemoveTile(batch.HandleFor(0)); // 交换删除：末格（4 号，默认 tag）搬到 0
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success, string.Join(" | ", draft.Errors));
            PlanetLayerState next = draft.State!;
            Assert.Equal(-1, draft.Remap!.MapOld(0));
            Assert.Equal(n - 1, next.CellCount);
            // 末格（tag:z）→ 新 0（tag 跟着搬）
            int moved = draft.Remap.MapOld(n - 1);
            Assert.Equal(0, moved);
            Assert.Equal("tag:z", next.Cells[moved].Tag);
            // 旧 1→新 1（tag:b）、旧 2→新 2（tag:c）保留
            Assert.Equal("tag:b", next.Cells[draft.Remap.MapOld(1)].Tag);
            Assert.Equal("tag:c", next.Cells[draft.Remap.MapOld(2)].Tag);
            for (int oldId = 1; oldId < n; oldId++)
            {
                Assert.Equal(TagOf(s, oldId), next.Cells[draft.Remap.MapOld(oldId)].Tag);
            }
            Assert.Equal(PlanetTileGeometry.AverageTileSizeByTag(next)["tag:b"], PlanetTileGeometry.AverageTileSize(next, "tag:b"));
        }

        // ── 4. hash 对 tag 敏感 / 全默认 = 旧 hash ───────────────────────────

        [Fact]
        public void Hashes_AreSensitiveToTag_AndDefaultOnlyEqualsLegacyForm()
        {
            Assert.Equal(Tetra.StateHash(), Retag(Tetra, (0, "")).StateHash());
            Assert.Equal(Tetra.GeometryHash(), Retag(Tetra, (0, "")).GeometryHash());
            PlanetLayerState a = Retag(Tetra, (0, "tag:a"));
            PlanetLayerState b = Retag(Tetra, (0, "tag:b"));
            Assert.NotEqual(Tetra.StateHash(), a.StateHash());
            Assert.NotEqual(Tetra.GeometryHash(), a.GeometryHash());
            Assert.NotEqual(a.StateHash(), b.StateHash());
            Assert.NotEqual(a.GeometryHash(), b.GeometryHash());
            // 同样的非默认 tag 确定性重复
            Assert.Equal(a.StateHash(), Retag(Tetra, (0, "tag:a")).StateHash());
            // 默认层（全默认 tag）与旧算法契约：avg 用旧 4 参数重算一致 + hash 稳定
            PlanetTileDraftResult noop = PlanetTileDraft.Apply(NewBatch(Tetra));
            Assert.True(noop.Success);
            Assert.Equal(Tetra.StateHash(), noop.State!.StateHash());
            Assert.Equal(Tetra.GeometryHash(), noop.State.GeometryHash());
        }

        // ── 5. EditLog v2 / v1 兼容 / 坏 tag ──────────────────────────────────

        private static string V1AddPayload(TileVec3[] verts)
        {
            StringBuilder sb = new StringBuilder("1|4|5|0123456789abcdef|fedcba9876543210|3F000000|1|A,a0,3");
            foreach (TileVec3 p in verts)
            {
                sb.Append(',').Append(BitConverter.SingleToInt32Bits(p.X).ToString("X8"))
                  .Append(',').Append(BitConverter.SingleToInt32Bits(p.Y).ToString("X8"))
                  .Append(',').Append(BitConverter.SingleToInt32Bits(p.Z).ToString("X8"));
            }
            return sb.ToString();
        }

        [Fact]
        public void EditLog_V1LegacyPayload_DecodesAsDefaultTag_AndReplaysLikeV2()
        {
            TileVec3[] verts = { new TileVec3(10f, 0f, 0f), new TileVec3(11f, 0f, 0f), new TileVec3(10f, 1f, 0f) };
            string v1 = V1AddPayload(verts);
            Assert.True(PlanetTileEditLogCodec.TryDecode(v1, out PlanetLayerTilesLog? log, out List<string> errors), string.Join(" | ", errors));
            Assert.Equal(1, log!.Version);
            Assert.Equal(PlanetTileRecordedOpKind.Add, log.Steps[0].Ops[0].Kind);
            Assert.Null(log.Steps[0].Ops[0].Tag); // v1 无 tag 字段 → 重放时按默认 tag
            PlanetLayerState? replayed = PlanetTileEditLog.Replay(Tetra, log.Steps, out string replayError);
            Assert.NotNull(replayed);
            Assert.Equal("", replayError);
            // 与直接草稿（默认 tag Add）逐位一致
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.AddTile(new TileShape(verts), new TileInit());
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success);
            Assert.Equal(draft.State!.StateHash(), replayed!.StateHash());
            Assert.Equal(draft.State.GeometryHash(), replayed.GeometryHash());
            Assert.Equal(draft.State.AverageTileSize, replayed.AverageTileSize);
            Assert.Equal("", replayed.Cells[replayed.CellCount - 1].Tag);
            // 编码成 v2 后重放仍同 hash（空 tag 字段）
            PlanetLayerTilesLog v2log = new PlanetLayerTilesLog
            {
                Version = PlanetLayerTilesLog.CurrentVersion, BaseCount = 4, FinalCount = 5,
                GeometryHash = draft.State.GeometryHash(), StateHash = draft.State.StateHash(), AverageTileSizeBits = BitConverter.SingleToInt32Bits(draft.State.AverageTileSize),
                Steps = log.Steps,
            };
            string encoded = PlanetTileEditLogCodec.Encode(v2log);
            Assert.StartsWith("2|", encoded);
            Assert.True(PlanetTileEditLogCodec.TryDecode(encoded, out PlanetLayerTilesLog? back, out List<string> e2), string.Join(" | ", e2));
            Assert.Equal(PlanetLayerTilesLog.CurrentVersion, back!.Version);
            PlanetLayerState? replay2 = PlanetTileEditLog.Replay(Tetra, back.Steps, out _);
            Assert.Equal(replayed.StateHash(), replay2!.StateHash());
        }

        [Fact]
        public void EditLog_V2_RoundTripsTaggedAdd_UpdateTag_AndReplaysToSameState()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.AddTile(new TileShape(new[]
            {
                new TileVec3(10f, 0f, 0f), new TileVec3(11f, 0f, 0f), new TileVec3(10f, 1f, 0f),
            }), new TileInit { Tag = "mega:ring/1" });
            batch.UpdateTile(batch.HandleFor(0), i => i.Tag = "mega:grp/0");
            batch.UpdateTile(batch.HandleFor(1), i => i.Elevation = 77f); // 只改非 tag 数据 → 不记
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success, string.Join(" | ", draft.Errors));
            PlanetTileEditStep? step = PlanetTileEditLog.RecordStep(batch, Tetra, draft.Remap, draft.State);
            Assert.NotNull(step);
            Assert.Equal(2, step!.Ops.Count);
            Assert.Equal(PlanetTileRecordedOpKind.Add, step.Ops[0].Kind);
            Assert.Equal("mega:ring/1", step.Ops[0].Tag);
            Assert.Equal(PlanetTileRecordedOpKind.UpdateTag, step.Ops[1].Kind);
            Assert.Equal("mega:grp/0", step.Ops[1].Tag);
            Assert.Equal(PlanetTileHandleRef.Existing(0), step.Ops[1].Handle);
            PlanetLayerTilesLog log = new PlanetLayerTilesLog
            {
                BaseCount = Tetra.CellCount, FinalCount = draft.State!.CellCount,
                GeometryHash = draft.State.GeometryHash(), StateHash = draft.State.StateHash(),
                AverageTileSizeBits = BitConverter.SingleToInt32Bits(draft.State.AverageTileSize),
                Steps = new List<PlanetTileEditStep> { step },
            };
            string payload = PlanetTileEditLogCodec.Encode(log);
            Assert.True(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors), string.Join(" | ", errors));
            Assert.Equal(2, decoded!.Version);
            Assert.Equal("mega:ring/1", decoded.Steps[0].Ops[0].Tag);
            Assert.Equal("mega:grp/0", decoded.Steps[0].Ops[1].Tag);
            PlanetLayerState? replayed = PlanetTileEditLog.Replay(Tetra, decoded.Steps, out string replayError);
            Assert.NotNull(replayed);
            Assert.Equal("", replayError);
            // 纯 Replay 只重放几何/tag/邻接；上面的非 tag 逐格编辑（Elevation=77）由原版数组保存、不进日志 ⇒ 比较几何与 tag 结果。
            Assert.Equal(draft.State.GeometryHash(), replayed!.GeometryHash());
            Assert.Equal(draft.State.Cells[0].Tag, replayed.Cells[0].Tag);
            Assert.Equal("mega:ring/1", replayed.Cells[replayed.CellCount - 1].Tag);
            Assert.Equal(PlanetTileGeometry.AverageTileSizeByTag(draft.State)["mega:grp/0"], PlanetTileGeometry.AverageTileSizeByTag(replayed)["mega:grp/0"]);
            Assert.Equal(draft.State.GeometryHash(), replayed.GeometryHash());
            Assert.Equal(draft.State.AverageTileSize, replayed.AverageTileSize);
            Assert.Equal("mega:grp/0", replayed.Cells[0].Tag);
            Assert.Equal("mega:ring/1", replayed.Cells[replayed.CellCount - 1].Tag);
            // 重复编码逐字相同
            Assert.Equal(payload, PlanetTileEditLogCodec.Encode(decoded));
        }

        [Fact]
        public void EditLog_PureNonTagUpdate_IsStillNotRecorded_AndLegacyRecordStepHasTagOnAdd()
        {
            PlanetTileBatch batch = NewBatch(Tetra);
            batch.UpdateTile(batch.HandleFor(0), i => i.Elevation = 42f);
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            Assert.True(draft.Success);
            Assert.Null(PlanetTileEditLog.RecordStep(batch, Tetra, draft.Remap, draft.State));
            Assert.Null(PlanetTileEditLog.RecordStep(batch));

            PlanetTileBatch add = NewBatch(Tetra);
            add.AddTile(new TileShape(new[]
            {
                new TileVec3(10f, 0f, 0f), new TileVec3(11f, 0f, 0f), new TileVec3(10f, 1f, 0f),
            }), new TileInit { Tag = "mega:t" });
            PlanetTileEditStep? legacy = PlanetTileEditLog.RecordStep(add);
            Assert.NotNull(legacy);
            Assert.Equal("mega:t", legacy!.Ops[0].Tag);
        }

        [Theory]
        [InlineData("3|4|4|0123456789abcdef|fedcba9876543210|3F000000|0|")] // 未知版本
        [InlineData("0|4|4|0123456789abcdef|fedcba9876543210|3F000000|0|")]
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0,!!!")] // tag 非 Base64
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0,AQ==")] // 控制字符 U+0001
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0,////")] // 非法 UTF-8
        [InlineData("1|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0,")] // v1 不允许 T 操作
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|A,a0,3,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000")] // v2 Add 缺 tag 字段
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|A,a0,3,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000,AAAA,AAAA")] // 多字段
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|S,e0,3,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000,00000000,")] // Reshape 不带 tag
        [InlineData("2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0")] // T 缺字段
        public void EditLog_Rejects_UnknownVersion_AndBadTags(string payload)
        {
            Assert.False(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? decoded, out List<string> errors));
            Assert.Null(decoded);
            Assert.NotEmpty(errors);
        }

        [Fact]
        public void EditLog_AcceptsEmptyTagField_AndUnicodeTag()
        {
            string payload = "2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0," + Convert.ToBase64String(Encoding.UTF8.GetBytes("巨构:星环/一"));
            Assert.True(PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? log, out List<string> errors), string.Join(" | ", errors));
            Assert.Equal("巨构:星环/一", log!.Steps[0].Ops[0].Tag);
            string empty = "2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0,";
            Assert.True(PlanetTileEditLogCodec.TryDecode(empty, out PlanetLayerTilesLog? log2, out List<string> e2), string.Join(" | ", e2));
            Assert.Equal("", log2!.Steps[0].Ops[0].Tag);
            string tooLong = "2|4|4|0123456789abcdef|fedcba9876543210|3F000000|1|T,e0," + Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('a', PlanetTileTags.MaxLength + 1)));
            Assert.False(PlanetTileEditLogCodec.TryDecode(tooLong, out _, out List<string> tooLongErrors));
            Assert.NotEmpty(tooLongErrors);
        }

        // ── 6. RoundTrip 量化态预测保留 tag ──────────────────────────────────

        [Fact]
        public void RoundTripPrediction_PreservesTags_AndStateHashMatches()
        {
            // 先用已量化的不动点层（原版往返后的形态），再改 tag
            PlanetLayerState fixedPoint = PlanetTileRoundTrip.PredictReloadedState(Tetra);
            Assert.Equal(fixedPoint.StateHash(), PlanetTileRoundTrip.PredictReloadedState(fixedPoint).StateHash());
            PlanetLayerState tagged = Retag(fixedPoint, (0, "mega:ring/1"));
            PlanetLayerState predicted = PlanetTileRoundTrip.PredictReloadedState(tagged);
            Assert.Equal("mega:ring/1", predicted.Cells[0].Tag);
            Assert.Equal(tagged.StateHash(), predicted.StateHash());
            Assert.Equal(tagged.GeometryHash(), predicted.GeometryHash());
            Assert.Equal(tagged.AverageTileSize, predicted.AverageTileSize);
            // 预测是稳定不动点
            Assert.Equal(predicted.StateHash(), PlanetTileRoundTrip.PredictReloadedState(predicted).StateHash());
        }
    }

}
