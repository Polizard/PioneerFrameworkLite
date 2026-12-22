using PioneerFramework.RingWorld;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// T4：环面瓦片声明的 Payload。
    /// 重点守住：默认值必须与旧星环专属层（已归档，见 Source/已弃置/RingWorld-20261222）里的硬编码**逐项一致**，
    /// 否则"声明驱动"改造会静默改变行为。
    /// </summary>
    public class RingTileDeclarationPayloadTests
    {
        [Fact]
        public void Defaults_MatchTheFormerHardcodedValues()
        {
            var payload = new RingTileDeclarationPayload();
            Assert.Equal("PF_RingColonyName", payload.ColonyNameKey);
            Assert.Equal(0, payload.MotionAxisX);
            Assert.Equal(-1, payload.MotionAxisY);
            Assert.Equal(0, payload.MotionAxisZ);
            Assert.Equal(60000, payload.MotionPeriodTicks);
            Assert.True(payload.ParentAxialPose);
            Assert.Equal(0, payload.Subdivisions);
            Assert.Equal(180f, payload.ViewAngle);
            Assert.Equal(256, payload.Columns);
            Assert.Equal(3, payload.Rows);
        }

        [Fact]
        public void Decode_EmptyOrBrokenFallsBackToDefaults()
        {
            RingTileDeclarationPayload empty = RingTileDeclarationPayload.Decode("{}");
            Assert.Equal(RingTileDeclarationPayload.DefaultMotionPeriodTicks, empty.MotionPeriodTicks);

            RingTileDeclarationPayload broken = RingTileDeclarationPayload.Decode("not json");
            Assert.Equal(RingTileDeclarationPayload.DefaultColonyNameKey, broken.ColonyNameKey);
            Assert.True(broken.ParentAxialPose);
        }

        [Fact]
        public void Payload_RoundTrips()
        {
            var payload = new RingTileDeclarationPayload
            {
                ParentBodyId = 3,
                Seed = 194916,
                Columns = 128,
                Rows = 5,
                ColonyNameKey = "PF_OtherColony",
                MotionAxisX = 0,
                MotionAxisY = 1,
                MotionAxisZ = 0,
                MotionPeriodTicks = 30000,
                ParentAxialPose = false,
                Subdivisions = 2,
                ViewAngle = 120f
            };
            RingTileDeclarationPayload back = RingTileDeclarationPayload.Decode(payload.Encode());
            Assert.Equal(3, back.ParentBodyId);
            Assert.Equal(128, back.Columns);
            Assert.Equal(5, back.Rows);
            Assert.Equal("PF_OtherColony", back.ColonyNameKey);
            Assert.Equal(1, back.MotionAxisY);
            Assert.Equal(30000, back.MotionPeriodTicks);
            Assert.False(back.ParentAxialPose);
            Assert.Equal(2, back.Subdivisions);
            Assert.Equal(120f, back.ViewAngle);
        }

        [Fact]
        public void Validate_ReportsStableFields()
        {
            // ParentBodyId = -1 合法（= 用节点所在天体）；比 -1 更小才是坏数据
            var payload = new RingTileDeclarationPayload { ParentBodyId = -2 };
            Assert.False(payload.Validate(1000, out string error1));
            Assert.Equal("ParentBodyId", error1);

            payload.ParentBodyId = -1;
            Assert.True(payload.Validate(0, out _));            // 0 = 按倍率算，合法
            Assert.False(payload.Validate(-1, out string error2));
            Assert.Equal("RadiusMeters", error2);
            Assert.False(payload.Validate(double.NaN, out _));

            payload.RadiusMultiplier = 0;
            Assert.False(payload.Validate(1000, out string error3));
            Assert.Equal("RadiusMultiplier", error3);

            payload.RadiusMultiplier = 3.2;
            payload.Columns = 2;   // RingTopology 要求 >= 4
            Assert.False(payload.Validate(1000, out string error4));
            Assert.Equal("Topology", error4);
        }

        [Fact]
        public void Payload_RoundTripsDynamicExpressions()
        {
            var payload = new RingTileDeclarationPayload
            {
                ParentBodyId = -1,
                RadiusMultiplier = 3.2,
                Radius = Megastructures.TileValue.FromOp("mul",
                    Megastructures.TileValue.FromRef("parent.radius"),
                    Megastructures.TileValue.FromRef("radiusMultiplier")),
                SeedExpression = Megastructures.TileValue.FromOp("add",
                    Megastructures.TileValue.FromRef("declaration.seed"),
                    Megastructures.TileValue.FromRef("parent.radius"))
            };
            RingTileDeclarationPayload back = RingTileDeclarationPayload.Decode(payload.Encode());
            Assert.NotNull(back.Radius);
            Assert.Equal("mul", back.Radius!.Op);
            Assert.Equal(2, back.Radius.Args!.Count);
            Assert.Equal("parent.radius", back.Radius.Args[0].Ref);
            Assert.Equal("radiusMultiplier", back.Radius.Args[1].Ref);
            Assert.NotNull(back.SeedExpression);
            Assert.Equal("add", back.SeedExpression!.Op);

            // 表达式按上下文求值（父天体半径 5000 km、倍率 3.2 → 16000 km）
            var context = new Megastructures.TileEvalContext()
                .Set("parent.radius", 5_000_000.0)
                .Set("radiusMultiplier", 3.2);
            Assert.True(Megastructures.TileValues.TryEvaluateNumber(back.Radius, context, out double radius, out string error),
                        error);
            Assert.Equal(16_000_000.0, radius, 3);
        }

        [Fact]
        public void ToParameters_CarriesRadiusAndTopology()
        {
            var payload = new RingTileDeclarationPayload
            {
                ParentBodyId = 2,
                Seed = 7,
                Columns = 64,
                Rows = 2
            };
            RingParameters parameters = payload.ToParameters("ring-x", 1234.5);
            Assert.Equal("ring-x", parameters.RingId);
            Assert.Equal(2, parameters.ParentBodyId);
            Assert.Equal(64, parameters.Columns);
            Assert.Equal(2, parameters.Rows);
            Assert.Equal(1234.5, parameters.RadiusMeters, 6);
            Assert.Equal(128, new RingTopology(parameters.Columns, parameters.Rows).TileCount);

            // 声明里 -1（= 用节点所在天体）时，由调用方传入解析出的天体
            var fromNode = new RingTileDeclarationPayload { ParentBodyId = -1, Columns = 8, Rows = 2 };
            RingParameters resolved = fromNode.ToParameters("ring-y", 900, 3);
            Assert.Equal(3, resolved.ParentBodyId);
        }

        /// <summary>
        /// 回归（2026-11-26 抓到的真 bug）：payload 里这六项定义了、校验了、存档了，
        /// 却没传进 RingParameters —— 声明写什么都等于旧硬编码。这条测试就是用来钉住它的。
        /// </summary>
        [Fact]
        public void ToParameters_CarriesTheSixFormerHardcodings()
        {
            var payload = new RingTileDeclarationPayload
            {
                ParentBodyId = 2, Seed = 9, Columns = 64, Rows = 2,
                ColonyNameKey = "PF_OtherColony",
                MotionAxisX = 0.5, MotionAxisY = -0.5, MotionAxisZ = 0.25,
                MotionPeriodTicks = 30000,
                ParentAxialPose = false,
                Subdivisions = 2,
                ViewAngle = 120f
            };
            RingParameters parameters = payload.ToParameters("ring-z", 1234.5);
            Assert.Equal("PF_OtherColony", parameters.ColonyNameKey);
            Assert.Equal(0.5, parameters.MotionAxis.x, 9);
            Assert.Equal(-0.5, parameters.MotionAxis.y, 9);
            Assert.Equal(0.25, parameters.MotionAxis.z, 9);
            Assert.Equal(30000, parameters.MotionPeriodTicks);
            Assert.False(parameters.ParentAxialPose);
            Assert.Equal(2, parameters.Subdivisions);
            Assert.Equal(120f, parameters.ViewAngle);

            // 默认 payload → 参数必须逐项等于改造前的硬编码（老数据行为不变）
            RingParameters plain = new RingTileDeclarationPayload().ToParameters("ring-w", 800, 3);
            Assert.Equal(RingParameters.DefaultColonyNameKey, plain.ColonyNameKey);
            Assert.Equal(-1, plain.MotionAxis.y, 9);
            Assert.Equal(RingParameters.DefaultMotionPeriodTicks, plain.MotionPeriodTicks);
            Assert.True(plain.ParentAxialPose);
            Assert.Equal(RingParameters.DefaultSubdivisions, plain.Subdivisions);
            Assert.Equal(RingParameters.DefaultViewAngle, plain.ViewAngle);

            // 声明编码 → 解码 → 参数，必须与原参数逐项相等：
            // 对账（数据体为准）就是靠"两边算出来的 RingParameters 是否相等"判一致的
            RingParameters again = RingTileDeclarationPayload.Decode(payload.Encode())
                .ToParameters("ring-z", 1234.5);
            Assert.Equal(parameters, again);
        }

        /// <summary>
        /// XML/Def 里手写的是 **camelCase**（现见 `RMS/Defs/Megastructures/RMS_RingWorld.xml`；旧 `RingWorldByDeclaration.xml` 已归档），
        /// 而 `Encode()` 写 PascalCase。System.Text.Json 默认区分大小写 ⇒ 手写 payload 的键全被静默丢弃、
        /// 全部落回默认值。实机症状：XML 写 `seed:194913`、写了半径表达式，生成出来却是 `种子=0`。
        /// 这条测试用**手写 camelCase**（不是 Encode 出来的）钉住它。
        /// </summary>
        [Fact]
        public void Decode_AcceptsCamelCaseFromXml()
        {
            const string xmlPayload =
                "{\"parentBodyId\":1,\"seed\":194913,\"columns\":256,\"rows\":3,\"radiusMultiplier\":3.2,"
                + "\"radius\":{\"op\":\"mul\",\"args\":[{\"ref\":\"parent.radius\"},{\"ref\":\"radiusMultiplier\"}]},"
                + "\"seedExpression\":{\"op\":\"add\",\"args\":[{\"ref\":\"declaration.seed\"},{\"ref\":\"parent.radius\"}]},"
                + "\"colonyNameKey\":\"PF_OtherColony\",\"motionAxisX\":0,\"motionAxisY\":1,\"motionAxisZ\":0,"
                + "\"motionPeriodTicks\":30000,\"parentAxialPose\":false,\"subdivisions\":2,\"viewAngle\":120}";
            RingTileDeclarationPayload payload = RingTileDeclarationPayload.Decode(xmlPayload);
            Assert.Equal(1, payload.ParentBodyId);
            Assert.Equal(194913, payload.Seed);              // ← 曾经是 0
            Assert.Equal("PF_OtherColony", payload.ColonyNameKey);
            Assert.Equal(30000, payload.MotionPeriodTicks);
            Assert.False(payload.ParentAxialPose);
            Assert.Equal(2, payload.Subdivisions);
            Assert.Equal(120f, payload.ViewAngle);
            Assert.NotNull(payload.Radius);                  // ← 曾经是 null（表达式整份被丢）
            Assert.Equal("mul", payload.Radius!.Op);
            Assert.NotNull(payload.SeedExpression);
            Assert.Equal("add", payload.SeedExpression!.Op);
        }

        /// <summary>
        /// 装配写回的数据体（ResolvedPayload）必须是"绝对值"，不是模板里的表达式：
        /// 从解析后的 RingParameters 逆向出来的 payload 里不能再有表达式，
        /// 且它自己就能还原出**一模一样**的参数（不再需要运行时天体）。
        /// </summary>
        [Fact]
        public void FromParameters_ProducesAbsolutePayloadThatRoundTrips()
        {
            var source = new RingParameters("tiles:inst/node/ring", parentBodyId: 3, seed: 424242,
                columns: 256, rows: 3, radiusMeters: 16_000_000.0,
                colonyNameKey: "PF_OtherColony", motionAxis: new DVector3(0, 1, 0),
                motionPeriodTicks: 30000, parentAxialPose: false, subdivisions: 2, viewAngle: 120f);

            RingTileDeclarationPayload resolved = RingTileDeclarationPayload.FromParameters(source, 3.2);
            // 1) 没有表达式残留
            Assert.NotNull(resolved.Radius);
            Assert.Equal(16_000_000.0, resolved.Radius!.Number!.Value, 3);
            Assert.Null(resolved.Radius.Op);
            Assert.Null(resolved.Radius.Ref);
            Assert.Null(resolved.SeedExpression);
            // 2) 父天体是显式 id（不是 -1）
            Assert.Equal(3, resolved.ParentBodyId);
            // 3) 编解码后仍能还原出逐项相同的参数（ringId 由调用方给）
            RingTileDeclarationPayload back = RingTileDeclarationPayload.Decode(resolved.Encode());
            RingParameters restored = back.ToParameters(source.RingId, back.Radius!.Number!.Value);
            Assert.Equal(source, restored);
        }
    }
}
