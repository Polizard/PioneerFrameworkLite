using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Verse;

namespace NFexp.Debugging
{
    /// <summary>
    /// 追踪链的一条记录（交接稿 §4.3 / 跟踪链）：同一次运行用 runId 串起来；
    /// 每条含来源/场景、地图、设施、设计版本、订单、craft/mission/launch/group/entity ID、载荷/清单、
    /// 发生项、活动、前后状态、首失败原因。没有原生 ID 时由 NFexp 分配关联号并写 note 注明。
    /// 这里只做诊断日志（有界环形缓冲），**不是**权威结算记录——结算防重以 AerospaceProgram 收据为准。
    /// </summary>
    public sealed class FlightTraceEntry
    {
        public long seq;
        public int runId;
        public double gameTick;
        public string scene = "";
        public string source = "";
        public int mapId = -1;
        public string facility = "";
        public string designVersion = "";
        public int orderId = -1;
        public int craftId = -1;
        public int missionId = -1;
        public int launchId = -1;
        public int groupId = -1;
        public int entityId = -1;
        public string payload = "";
        public string manifest = "";
        public string occurrence = "";
        public string activity = "";
        public string before = "";
        public string after = "";
        public string firstFailure = "";
        public bool debug;
        public string note = "";

        public FlightTraceEntry Clone() => (FlightTraceEntry)MemberwiseClone();
    }

    /// <summary>有界环形缓冲：只保留最近 Capacity 条；溢出丢最旧。纯数据结构（可在托管测试里直接构造）。</summary>
    public sealed class FlightTraceBuffer
    {
        private readonly List<FlightTraceEntry> entries = new();
        private long nextSeq = 1;

        public int Capacity { get; }
        public int Count => entries.Count;
        public long TotalRecorded { get; private set; }
        public long DroppedCount => Math.Max(0L, TotalRecorded - entries.Count);

        public FlightTraceBuffer(int capacity = 256)
        {
            Capacity = Math.Max(1, capacity);
        }

        public FlightTraceEntry Add(FlightTraceEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            FlightTraceEntry stored = entry.Clone();
            stored.seq = nextSeq++;
            entries.Add(stored);
            TotalRecorded++;
            while (entries.Count > Capacity) entries.RemoveAt(0);
            return stored;
        }

        /// <summary>按写入顺序（旧→新）复制快照。</summary>
        public List<FlightTraceEntry> Snapshot()
        {
            var copy = new List<FlightTraceEntry>(entries.Count);
            for (int i = 0; i < entries.Count; i++) copy.Add(entries[i].Clone());
            return copy;
        }

        /// <summary>最近 max 条（旧→新）。</summary>
        public List<FlightTraceEntry> Recent(int max)
        {
            if (max <= 0) return new List<FlightTraceEntry>();
            int start = Math.Max(0, entries.Count - max);
            var list = new List<FlightTraceEntry>(entries.Count - start);
            for (int i = start; i < entries.Count; i++) list.Add(entries[i].Clone());
            return list;
        }

        public List<FlightTraceEntry> Where(Func<FlightTraceEntry, bool> predicate)
        {
            var list = new List<FlightTraceEntry>();
            if (predicate == null) return list;
            for (int i = 0; i < entries.Count; i++)
                if (predicate(entries[i])) list.Add(entries[i].Clone());
            return list;
        }

        /// <summary>最早一条带 firstFailure 的记录（没有则 false）。</summary>
        public bool TryFirstFailure(out FlightTraceEntry? entry)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrEmpty(entries[i].firstFailure))
                {
                    entry = entries[i].Clone();
                    return true;
                }
            }
            entry = null;
            return false;
        }

        public void Clear()
        {
            entries.Clear();
            nextSeq = 1;
            TotalRecorded = 0;
        }
    }

    /// <summary>追踪条目的格式化（纯函数，便于测试）。</summary>
    public static class FlightTraceFormat
    {
        private static string Inv(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        public static string Ids(FlightTraceEntry e)
        {
            if (e == null) return "";
            var sb = new StringBuilder();
            if (e.orderId >= 0) sb.Append("O#").Append(e.orderId);
            if (e.craftId >= 0) sb.Append(" C#").Append(e.craftId);
            if (e.missionId >= 0) sb.Append(" M#").Append(e.missionId);
            if (e.launchId >= 0) sb.Append(" L#").Append(e.launchId);
            if (e.groupId >= 0) sb.Append(" G#").Append(e.groupId);
            if (e.entityId >= 0) sb.Append(" E#").Append(e.entityId);
            string s = sb.ToString().Trim();
            return s.Length == 0 ? "（无原生 ID，NF 关联号 seq=" + e.seq + "）" : s;
        }

        public static string FormatEntry(FlightTraceEntry e, bool verbose = true)
        {
            if (e == null) return "";
            var sb = new StringBuilder();
            sb.Append("#").Append(e.seq).Append(" [run ").Append(e.runId).Append("] t=").Append(Inv(e.gameTick));
            sb.Append(" | ").Append(e.scene.Length > 0 ? e.scene : "scene?");
            if (!string.IsNullOrEmpty(e.source)) sb.Append(" / ").Append(e.source);
            if (!string.IsNullOrEmpty(e.facility)) sb.Append(" | 设施=").Append(e.facility);
            if (!string.IsNullOrEmpty(e.designVersion)) sb.Append(" | 设计=").Append(e.designVersion);
            if (e.mapId >= 0) sb.Append(" | map=").Append(e.mapId);
            sb.Append(" | ").Append(Ids(e));
            if (!string.IsNullOrEmpty(e.occurrence)) sb.Append(" | 发生=").Append(e.occurrence);
            if (!string.IsNullOrEmpty(e.activity)) sb.Append(" | 活动=").Append(e.activity);
            if (!string.IsNullOrEmpty(e.payload)) sb.Append(" | 载荷=").Append(e.payload);
            if (!string.IsNullOrEmpty(e.manifest)) sb.Append(" | 清单=").Append(e.manifest);
            if (!string.IsNullOrEmpty(e.before) || !string.IsNullOrEmpty(e.after))
                sb.Append(" | 前=").Append(e.before).Append(" → 后=").Append(e.after);
            if (!string.IsNullOrEmpty(e.firstFailure)) sb.Append(" | 首失败=").Append(e.firstFailure);
            if (e.debug) sb.Append(" | [调试/隔离]");
            if (verbose && !string.IsNullOrEmpty(e.note)) sb.Append(" | 注=").Append(e.note);
            return sb.ToString();
        }

        public static string FormatList(IEnumerable<FlightTraceEntry> entries, int max = 128)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (FlightTraceEntry e in entries ?? Array.Empty<FlightTraceEntry>())
            {
                if (n >= max) { sb.Append("…（更多记录省略）\n"); break; }
                sb.Append(FormatEntry(e)).Append('\n');
                n++;
            }
            return sb.ToString();
        }

        /// <summary>可粘贴的单行摘要（不含用户路径/殖民者姓名）。</summary>
        public static string Header(int runId, string scene, double tick, int count, int capacity, long total, long dropped)
            => "NFexp 追踪链 | run=" + runId + " | 场景=" + scene + " | tick=" + Inv(tick)
               + " | 缓冲 " + count + "/" + capacity + "（累计 " + total + "，轮换丢弃 " + dropped + "）";
    }

    /// <summary>遥测限频：同一 key 在 minIntervalTicks 内只放行一次（纯逻辑）。</summary>
    public sealed class FlightTraceThrottle
    {
        private readonly Dictionary<string, double> lastTick = new(StringComparer.Ordinal);
        public bool Allow(string key, double tick, double minIntervalTicks)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (minIntervalTicks <= 0) { lastTick[key] = tick; return true; }
            if (lastTick.TryGetValue(key, out double last) && tick - last < minIntervalTicks) return false;
            lastTick[key] = tick;
            return true;
        }
        public void Reset() => lastTick.Clear();
    }

    /// <summary>
    /// 运行时追踪链（唯一静态入口）。所有写入都包 try/catch：诊断代码绝不能把游戏/菜单弄崩。
    /// 有界缓冲默认 256 条；权威结算防重不在这里，读 AerospaceProgram 收据。
    /// </summary>
    public static class FlightTrace
    {
        public const int DefaultCapacity = 256;
        public const int DefaultMaxText = 128;
        private static readonly object Gate = new object();
        private static readonly FlightTraceBuffer buffer = new(DefaultCapacity);
        private static readonly FlightTraceThrottle throttle = new();

        public static FlightTraceBuffer Buffer => buffer;
        public static int RunId { get; private set; }
        public static string Scene { get; private set; } = "";

        public static double NowTick
        {
            get
            {
                try { return Find.TickManager != null ? Find.TickManager.TicksGame : 0.0; }
                catch { return 0.0; }
            }
        }

        public static int BeginRun(string scene)
        {
            lock (Gate)
            {
                RunId++;
                Scene = scene ?? "";
                throttle.Reset();
                return RunId;
            }
        }

        public static void EndRun()
        {
            lock (Gate) { Scene = ""; }
        }

        /// <summary>记录一条追踪（runId/gameTick/scene 缺省自动补齐）。永不抛出。</summary>
        public static FlightTraceEntry? Record(FlightTraceEntry entry)
        {
            if (entry == null) return null;
            try
            {
                lock (Gate)
                {
                    if (entry.runId <= 0 && RunId > 0) entry.runId = RunId;
                    if (string.IsNullOrEmpty(entry.scene) && !string.IsNullOrEmpty(Scene)) entry.scene = Scene;
                    if (entry.gameTick <= 0) entry.gameTick = NowTick;
                    return buffer.Add(entry);
                }
            }
            catch (Exception e)
            {
                try { Log.Warning("[NFexp·追踪] 写入追踪失败（已忽略）：" + e.Message); } catch { }
                return null;
            }
        }

        /// <summary>限频记录：返回 true 表示确实写入了。</summary>
        public static bool RecordThrottled(string throttleKey, double minIntervalTicks, FlightTraceEntry entry)
        {
            try
            {
                double tick = entry != null && entry.gameTick > 0 ? entry.gameTick : NowTick;
                lock (Gate)
                {
                    if (!throttle.Allow(throttleKey, tick, minIntervalTicks)) return false;
                }
                return Record(entry) != null;
            }
            catch { return false; }
        }

        public static string RecentText(int max = DefaultMaxText)
        {
            try
            {
                lock (Gate)
                {
                    string header = FlightTraceFormat.Header(RunId, Scene.Length > 0 ? Scene : "（未开始）", NowTick,
                        buffer.Count, buffer.Capacity, buffer.TotalRecorded, buffer.DroppedCount);
                    string body = FlightTraceFormat.FormatList(buffer.Recent(max), max);
                    return header + "\n" + body;
                }
            }
            catch (Exception e) { return "读取追踪链失败：" + e.Message; }
        }

        public static List<FlightTraceEntry> Snapshot()
        {
            try { lock (Gate) return buffer.Snapshot(); }
            catch { return new List<FlightTraceEntry>(); }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                buffer.Clear();
                throttle.Reset();
                RunId = 0;
                Scene = "";
            }
        }
    }
}
