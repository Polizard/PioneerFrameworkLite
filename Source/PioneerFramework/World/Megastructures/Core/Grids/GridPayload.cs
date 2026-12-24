using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 网格拓扑的存档形态（capability payload 的内容）。
    ///
    /// 设计约束：
    /// 1. 只保存“权威状态”：格点、组号、弧角/半径、组变换；
    ///    分组结果、邻接关系、2D/3D 最终位置都由这些数据推导，不重复保存。
    /// 2. 字段名用短名（x/y/g/a/r、i/ox/…），因为 payload 有 1 MiB 上限，
    ///    15k 格时属性名开销会显著抬高体积。
    /// 3. 带版本号；版本不符直接拒绝，由上层决定迁移或报错（迁移逻辑不放在编解码里）。
    /// </summary>
    public sealed class GridPayload
    {
        /// <summary>当前 payload 结构版本。任何字段增删都必须 +1，并补迁移测试。</summary>
        public const int CurrentVersion = 1;

        [JsonPropertyName("v")] public int Version { get; set; } = CurrentVersion;

        /// <summary>全部格子（权威数据）。</summary>
        [JsonPropertyName("c")] public List<GridCellDto> Cells { get; set; } = new List<GridCellDto>();

        /// <summary>全部组（只放变换；成员由格子的 g 字段决定）。</summary>
        [JsonPropertyName("g")] public List<GridGroupDto> Groups { get; set; } = new List<GridGroupDto>();

    /// <summary>多格建筑；旧 payload 缺省为 null（视为空）。</summary>
    [JsonPropertyName("b")] public List<GridBuildingDto>? Buildings { get; set; }
    }

    /// <summary>单格的存档形态：格点 + 组号 + 可选弧角/半径。</summary>
    public sealed class GridCellDto
    {
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("g")] public int Group { get; set; } = -1;
        [JsonPropertyName("a")] public double ArcDeg { get; set; }
        [JsonPropertyName("r")] public double Radius { get; set; }
    }

    /// <summary>组的存档形态：3D 偏移/朝向/缩放 + 2D 排版位置/角度/缩放。</summary>
    public sealed class GridGroupDto
    {
        [JsonPropertyName("i")] public int Id { get; set; }
        [JsonPropertyName("ox")] public double Ox { get; set; }
        [JsonPropertyName("oy")] public double Oy { get; set; }
        [JsonPropertyName("oz")] public double Oz { get; set; }
        [JsonPropertyName("qx")] public double Qx { get; set; }
        [JsonPropertyName("qy")] public double Qy { get; set; }
        [JsonPropertyName("qz")] public double Qz { get; set; }
        [JsonPropertyName("qw")] public double Qw { get; set; } = 1.0;
        [JsonPropertyName("s")] public double Scale { get; set; } = 1.0;
        [JsonPropertyName("ux")] public double UiX { get; set; }
        [JsonPropertyName("uy")] public double UiY { get; set; }
        [JsonPropertyName("ur")] public double UiRotationDeg { get; set; }
        [JsonPropertyName("us")] public double UiScale { get; set; } = 1.0;
    }

    /// <summary>
    /// 多格建筑（存档段）。可选字段：老 payload 没有这一项时视为"无建筑"，
    /// 因此不需要升版本号，旧存档可读、新存档旧版读会忽略本段。
    /// </summary>
    public sealed class GridBuildingDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("d")] public string DefName { get; set; } = "";
        [JsonPropertyName("g")] public int Group { get; set; } = -1;
        [JsonPropertyName("ax")] public int AnchorX { get; set; }
        [JsonPropertyName("ay")] public int AnchorY { get; set; }
        [JsonPropertyName("w")] public int Width { get; set; } = 1;
        [JsonPropertyName("h")] public int Height { get; set; } = 1;
        [JsonPropertyName("q")] public int RotationQuarters { get; set; }
    }

    ///
    /// 约定：解码即校验。坏 payload 不会变成“半可用的拓扑”，
    /// 而是返回稳定的错误码字符串，由适配层记录日志。
    /// 错误码：
    /// - EmptyPayload：空字符串
    /// - MalformedPayload：JSON 解析失败
    /// - UnsupportedPayloadVersion:N：版本不符
    /// - CellGroupOutOfRange:x,y→g：格子指向未声明的组
    /// - 以及 GridTopology.Validate 返回的 DuplicateCell / AdjacentSplit / InvalidScale 等
    /// </summary>
    public static class GridPayloadCodec
    {
        /// <summary>payload 的硬上限（与 PFL 调度器一致：1 MiB）。</summary>
        public const int MaxPayloadChars = 1048576;

        /// <summary>把拓扑编码成 payload 字符串。</summary>
        public static string Encode(GridTopology topology)
        {
            return Encode(topology, null);
        }

        /// <summary>把拓扑 + 多格建筑一起编码；buildings 为 null 时不写建筑段。</summary>
        public static string Encode(GridTopology topology, IReadOnlyList<GridBuilding>? buildings)
        {
            if (topology == null)
            {
                return "{}";
            }
            var payload = new GridPayload();
            foreach (GridCell c in topology.Cells)
            {
                payload.Cells.Add(new GridCellDto
                {
                    X = c.X,
                    Y = c.Y,
                    Group = c.Group,
                    ArcDeg = c.ArcDeg,
                    Radius = c.Radius
                });
            }
            foreach (GridGroup g in topology.Groups)
            {
                payload.Groups.Add(new GridGroupDto
                {
                    Id = g.Id,
                    Ox = g.Offset.x,
                    Oy = g.Offset.y,
                    Oz = g.Offset.z,
                    Qx = g.Rotation.X,
                    Qy = g.Rotation.Y,
                    Qz = g.Rotation.Z,
                    Qw = g.Rotation.W,
                    Scale = g.Scale,
                    UiX = g.UiX,
                    UiY = g.UiY,
                    UiRotationDeg = g.UiRotationDeg,
                    UiScale = g.UiScale
                });
            }
            if (buildings != null && buildings.Count > 0)
            {
                payload.Buildings = new List<GridBuildingDto>();
                foreach (GridBuilding b in buildings)
                {
                    payload.Buildings.Add(new GridBuildingDto
                    {
                        Id = b.Id,
                        DefName = b.DefName,
                        Group = b.Group,
                        AnchorX = b.AnchorX,
                        AnchorY = b.AnchorY,
                        Width = b.Footprint != null ? b.Footprint.Width : 1,
                        Height = b.Footprint != null ? b.Footprint.Height : 1,
                        RotationQuarters = b.Footprint != null ? b.Footprint.RotationQuarters : 0
                    });
                }
            }
            return MegastructureCodec.Encode(payload);
        }

        /// <summary>解码并校验；失败时 topology 为 null，error 为稳定错误码。</summary>
        public static bool TryDecode(string json, out GridTopology? topology, out string? error)
        {
            return TryDecode(json, out topology, out _, out error);
        }

        /// <summary>解码拓扑 + 多格建筑；建筑段缺失时 buildings 为空表。</summary>
        public static bool TryDecode(string json, out GridTopology? topology,
                                     out List<GridBuilding>? buildings, out string? error)
        {
            topology = null;
            buildings = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "EmptyPayload";
                return false;
            }
            if (json.Length > MaxPayloadChars)
            {
                error = "PayloadTooLarge:" + json.Length;
                return false;
            }

            GridPayload payload;
            try
            {
                payload = MegastructureCodec.Read<GridPayload>(json);
            }
            catch (Exception)
            {
                error = "MalformedPayload";
                return false;
            }

            if (payload.Version != GridPayload.CurrentVersion)
            {
                error = "UnsupportedPayloadVersion:" + payload.Version;
                return false;
            }

            var topologyOut = new GridTopology();
            // 先把组对象建出来，保证格子的 g 能解析到具体组（也保留组的变换）
            foreach (GridGroupDto g in payload.Groups)
            {
                topologyOut.Groups.Add(new GridGroup
                {
                    Id = g.Id,
                    Offset = new DVector3(g.Ox, g.Oy, g.Oz),
                    Rotation = new RotationData(g.Qx, g.Qy, g.Qz, g.Qw),
                    Scale = g.Scale,
                    UiX = g.UiX,
                    UiY = g.UiY,
                    UiRotationDeg = g.UiRotationDeg,
                    UiScale = g.UiScale
                });
            }
            foreach (GridCellDto c in payload.Cells)
            {
                if (c.Group < 0 || topologyOut.Group(c.Group) == null)
                {
                    error = "CellGroupOutOfRange:" + c.X + "," + c.Y + "->" + c.Group;
                    return false;
                }
                topologyOut.Cells.Add(new GridCell
                {
                    X = c.X,
                    Y = c.Y,
                    Group = c.Group,
                    ArcDeg = c.ArcDeg,
                    Radius = c.Radius
                });
            }

            if (!topologyOut.Validate(out string? reason))
            {
                error = reason;
                return false;
            }
            var buildingsOut = new List<GridBuilding>();
            if (payload.Buildings != null)
            {
                foreach (GridBuildingDto b in payload.Buildings)
                {
                    buildingsOut.Add(new GridBuilding
                    {
                        Id = b.Id,
                        DefName = b.DefName,
                        Group = b.Group,
                        AnchorX = b.AnchorX,
                        AnchorY = b.AnchorY,
                        Footprint = new GridFootprint
                        {
                            Width = b.Width,
                            Height = b.Height,
                            RotationQuarters = b.RotationQuarters
                        }
                    });
                }
                // 建筑必须落在拓扑内且互不重叠；坏数据不进入运行时
                if (!GridOccupancy.Validate(topologyOut, buildingsOut, out string? occError))
                {
                    error = occError;
                    return false;
                }
            }
            topology = topologyOut;
            buildings = buildingsOut;
            return true;
        }
    }
}
