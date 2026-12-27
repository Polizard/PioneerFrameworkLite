using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 统一管理的内置章节 id（阶段二 §4「航天计划管理与子模组扩展」）。
    /// 章节只是职责分组，不规定界面布局；子模组可通过贡献者追加自定义章节。
    /// </summary>
    public static class ProgramManagementSections
    {
        public const string Craft = "craft";
        public const string Designs = "designs";
        public const string Facilities = "facilities";
        public const string Production = "production";
        public const string Launch = "launch";
        public const string Missions = "missions";
        public const string Recovery = "recovery";
        public const string Anomalies = "anomalies";
        public const string History = "history";
        /// <summary>自定义章节缺省 id（贡献者未给 section.id 时使用）。</summary>
        public const string Custom = "custom";

        /// <summary>内置章节固定顺序（自定义章节排在其后按 id 排序）。</summary>
        public static readonly string[] BuiltInOrder =
        {
            Craft, Designs, Facilities, Production, Launch, Missions, Recovery, Anomalies, History
        };

        public static bool IsBuiltIn(string? sectionId)
        {
            if (string.IsNullOrEmpty(sectionId)) return false;
            for (int i = 0; i < BuiltInOrder.Length; i++)
                if (string.Equals(BuiltInOrder[i], sectionId, StringComparison.Ordinal)) return true;
            return false;
        }

        public static string TitleOf(string? sectionId) => sectionId switch
        {
            Craft => "航天器资产",
            Designs => "设计方案",
            Facilities => "设施",
            Production => "生产",
            Launch => "发射",
            Missions => "任务",
            Recovery => "维修回收",
            Anomalies => "异常",
            History => "历史",
            _ => string.IsNullOrEmpty(sectionId) ? "自定义" : sectionId!
        };

        public static int OrderOf(string? sectionId)
        {
            if (string.IsNullOrEmpty(sectionId)) return 1000;
            for (int i = 0; i < BuiltInOrder.Length; i++)
                if (string.Equals(BuiltInOrder[i], sectionId, StringComparison.Ordinal)) return i;
            return 1000;
        }
    }

    /// <summary>统一管理指令的内置 id（由 ProgramManagementService 直接调用 CraftControlService/CraftPresenceService，不复制规则）。</summary>
    public static class ProgramManagementCommands
    {
        public const string SetInContact = "control.set-in-contact";
        public const string SetLost = "control.set-lost";
        public const string CheckRemote = "control.check-remote";
        public const string SetManagedOff = "presence.set-unmanaged";
        public const string SetManagedOn = "presence.set-managed";
        public const string ApplyPresenceSimplify = "presence.apply-simplify";
        public const string ApplyPresenceCleanup = "presence.apply-cleanup";
        public const string ApplyPresenceAll = "presence.apply-all";
    }

    /// <summary>一条指标（供概览/条目展示；纯数据）。</summary>
    public sealed class ProgramMetric
    {
        public string key = "";
        public string label = "";
        public double value;
        public string unit = "";
        public string display = "";
        public string source = "";

        public static ProgramMetric Of(string key, string label, double value, string unit = "", string display = "")
        {
            string shown = display ?? "";
            if (string.IsNullOrEmpty(shown))
                shown = value.ToString("0.##", CultureInfo.InvariantCulture) + (unit ?? "");
            return new ProgramMetric
            {
                key = key ?? "",
                label = label ?? "",
                value = value,
                unit = unit ?? "",
                display = shown
            };
        }

        public string Describe()
            => (string.IsNullOrEmpty(label) ? key : label) + "：" + (string.IsNullOrEmpty(display) ? value.ToString("0.##", CultureInfo.InvariantCulture) : display);
    }

    /// <summary>统一管理的指令入口：可用性与原因必须可读；执行由内置服务或贡献者完成。</summary>
    public sealed class ProgramManagementCommand
    {
        public string id = "";
        public string label = "";
        public string description = "";
        /// <summary>目标条目 id（如 craft:5 / mission:3）；空 = 全局指令。</summary>
        public string targetId = "";
        public int craftId = -1;
        public bool available = true;
        public string reason = "";
        /// <summary>提供者 id（内置为空或 "builtin"；贡献者指令为其 Id）。</summary>
        public string contributorId = "";

        public ProgramManagementCommand Clone()
        {
            return new ProgramManagementCommand
            {
                id = id, label = label, description = description, targetId = targetId, craftId = craftId,
                available = available, reason = reason, contributorId = contributorId
            };
        }
    }

    /// <summary>统一管理的条目（航天器/设计/设施/订单/发射/任务/回收/异常/历史/自定义内容）。</summary>
    public sealed class ProgramManagementItem
    {
        public string id = "";
        public string sectionId = "";
        /// <summary>条目种类（craft/design/facility/order/launch/mission/recovery/anomaly/history/content/自定义）。</summary>
        public string kind = "";
        public string label = "";
        public string summary = "";
        public string status = "";
        /// <summary>是否受阻（有可读受阻原因）。</summary>
        public bool blocked;
        public string blockedReason = "";
        /// <summary>是否需要关注（受阻/失联/异常等；不等于失败）。</summary>
        public bool problem;
        public int craftId = -1;
        public int mapId = -1;
        public int facilityId = -1;
        public string designId = "";
        public string missionId = "";
        public List<int> relatedCraftIds = new();
        public List<int> relatedFacilityIds = new();
        /// <summary>任意关联键（如 "craft:5"、"design:ship-design-1"、"mission:3"、"facility:42"）。</summary>
        public List<string> relatedIds = new();
        public List<ProgramMetric> metrics = new();
        public List<string> tags = new();
        public Dictionary<string, string> fields = new();
        public List<ProgramManagementCommand> commands = new();
        public string source = "";

        public string Field(string key) => fields.TryGetValue(key, out string value) ? value : "";

        public ProgramManagementItem SetField(string key, string value)
        {
            if (!string.IsNullOrEmpty(key)) fields[key] = value ?? "";
            return this;
        }

        public ProgramManagementItem AddRelated(string key)
        {
            if (!string.IsNullOrEmpty(key) && !relatedIds.Contains(key)) relatedIds.Add(key);
            return this;
        }

        public bool IsRelatedToCraft(int craftId)
        {
            if (craftId < 0) return false;
            if (this.craftId == craftId) return true;
            if (relatedCraftIds.Contains(craftId)) return true;
            return relatedIds.Contains("craft:" + craftId);
        }
    }

    /// <summary>一个管理章节（内置章节或贡献者自定义章节）。</summary>
    public sealed class ProgramManagementSection
    {
        public string id = "";
        public string title = "";
        public string description = "";
        public string source = "";
        public List<ProgramManagementItem> items = new();
    }

    /// <summary>贡献者提供的自定义独立管理内容（任意正文/字段；不强行塞进条目模型）。</summary>
    public sealed class ProgramManagementContent
    {
        public string id = "";
        public string sectionId = "";
        public string title = "";
        public string body = "";
        public int craftId = -1;
        public List<string> tags = new();
        public Dictionary<string, string> fields = new();
        public string source = "";
    }

    /// <summary>异常/历史事件（字段在纯核；Scribe 适配在 Runtime/ProgramManagementService.cs）。</summary>
    public sealed partial class ProgramManagementEvent
    {
        public int sequence;
        public int tick = -1;
        public string kind = "";
        public string sectionId = "";
        public string source = "";
        public bool anomaly;
        public bool resolved;
        public int craftId = -1;
        public string itemId = "";
        public string message = "";
        public string detail = "";

        public static ProgramManagementEvent History(string kind, string message, int craftId = -1, string detail = "", string source = "")
            => new()
            {
                kind = kind ?? "", message = message ?? "", craftId = craftId, detail = detail ?? "",
                anomaly = false, source = source ?? ""
            };

        public static ProgramManagementEvent Anomaly(string kind, string message, int craftId = -1, string detail = "", string source = "")
            => new()
            {
                kind = kind ?? "", message = message ?? "", craftId = craftId, detail = detail ?? "",
                anomaly = true, source = source ?? ""
            };
    }

    /// <summary>贡献者一次快照中提供的内容：章节、全局指标、指令、事件、自定义内容。全部可选（null 视为空）。</summary>
    public sealed class ProgramManagementContribution
    {
        public List<ProgramManagementSection> sections = new();
        public List<ProgramMetric> metrics = new();
        public List<ProgramManagementCommand> commands = new();
        public List<ProgramManagementEvent> events = new();
        public List<ProgramManagementContent> content = new();
    }

    /// <summary>快照中的航天器摘要（纯数据；由 Runtime 从 CraftRegistry/能力/联系/存在状态生成，供对象页与追溯使用）。</summary>
    public sealed class ProgramManagementCraftRef
    {
        public int craftId = -1;
        public string name = "";
        public CraftKind kind = CraftKind.Ship;
        public CraftState state = CraftState.Ready;
        public int mapId = -1;
        public string designId = "";
        public bool isBaseCraft;
        public int factionId = -1;
        public CraftCapabilities capabilities = CraftCapabilities.None;
        public string capabilityDescription = "";
        public CraftContactState contact = CraftContactState.Unknown;
        public CraftPresenceState presenceState = CraftPresenceState.Present;
        public string category = "";
        public bool managed = true;
        public bool preserved;
        public bool recoverable;
        public bool trackable = true;
        public int installedPartCount;
        public string shipyardId = "";
    }

    /// <summary>一次统一管理快照：章节 + 条目 + 指标 + 事件 + 指令 + 内容 + 说明。只读快照，不直接改世界。</summary>
    public sealed class ProgramManagementSnapshot
    {
        public int tick = -1;
        public List<ProgramManagementSection> sections = new();
        public List<ProgramManagementCraftRef> crafts = new();
        public List<ProgramMetric> metrics = new();
        public List<ProgramManagementContent> content = new();
        public List<ProgramManagementEvent> events = new();
        public List<ProgramManagementCommand> commands = new();
        public List<string> notes = new();
        public List<string> contributorIds = new();
        public List<string> failedContributorIds = new();

        public IEnumerable<ProgramManagementItem> AllItems()
        {
            for (int i = 0; i < sections.Count; i++)
            {
                ProgramManagementSection section = sections[i];
                if (section?.items == null) continue;
                for (int j = 0; j < section.items.Count; j++)
                    if (section.items[j] != null) yield return section.items[j];
            }
        }

        public ProgramManagementSection? FindSection(string sectionId)
        {
            if (string.IsNullOrEmpty(sectionId)) return null;
            for (int i = 0; i < sections.Count; i++)
                if (sections[i] != null && sections[i].id == sectionId) return sections[i];
            return null;
        }

        public ProgramManagementItem? FindItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            foreach (ProgramManagementItem item in AllItems())
                if (item.id == itemId) return item;
            return null;
        }

        public List<ProgramManagementItem> Query(ProgramManagementQuery? query)
            => ProgramManagementRules.Query(this, query);

        public ProgramManagementTrace Trace(int craftId) => ProgramManagementRules.BuildTrace(this, craftId);

        public List<ProgramManagementEvent> Anomalies => ProgramManagementRules.AnomaliesOf(events);
        public List<ProgramManagementEvent> History => ProgramManagementRules.HistoryOf(events);

        public ProgramMetric? FindMetric(string key)
        {
            for (int i = 0; i < metrics.Count; i++)
                if (metrics[i] != null && metrics[i].key == key) return metrics[i];
            return null;
        }

        public string Describe()
        {
            int items = 0;
            foreach (ProgramManagementItem _ in AllItems()) items++;
            return $"管理快照（tick {tick}）：{sections.Count} 个章节 / {items} 条目 / {crafts.Count} 航天器 / {Anomalies.Count} 异常 / {History.Count} 历史" +
                   (notes.Count > 0 ? $"；说明 {notes.Count} 条" : "");
        }
    }

    /// <summary>统一管理查询条件（对快照做过滤；不改状态）。</summary>
    public sealed class ProgramManagementQuery
    {
        public string sectionId = "";
        public string kind = "";
        public int craftId = -1;
        public int facilityId = -1;
        public bool onlyProblems;
        public bool onlyBlocked;
        public bool includeAnomalies = true;
        public bool includeHistory = true;
        /// <summary>关键词（标签/摘要/受阻原因/字段值/来源，大小写不敏感）。</summary>
        public string text = "";
        public string source = "";
    }

    /// <summary>从一个航天器出发的追溯结果：关联条目（任务/订单/设施/发射/回收）、受阻原因、异常与历史。</summary>
    public sealed class ProgramManagementTrace
    {
        public int craftId = -1;
        public bool craftExists;
        public ProgramManagementCraftRef? craft;
        public List<ProgramManagementItem> relatedItems = new();
        public List<int> relatedFacilityIds = new();
        public List<string> relatedDesignIds = new();
        public List<string> blockedReasons = new();
        public List<ProgramManagementEvent> anomalies = new();
        public List<ProgramManagementEvent> history = new();
        public List<ProgramManagementCommand> commands = new();
        public List<string> notes = new();

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"追溯航天器 #{craftId}：" + (craftExists ? (craft?.name ?? "") : "（不在快照中，可能已清理或不存在）"));
            sb.Append($"｜关联条目 {relatedItems.Count}｜关联设施 {relatedFacilityIds.Count}｜受阻原因 {blockedReasons.Count}｜异常 {anomalies.Count}｜历史 {history.Count}");
            for (int i = 0; i < blockedReasons.Count; i++) sb.Append("\n  · 受阻：" + blockedReasons[i]);
            return sb.ToString();
        }
    }

    /// <summary>指令执行结果（成功/失败 + 可读原因 + 证据）。</summary>
    public sealed class ProgramManagementCommandResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public string commandId = "";
        public string targetId = "";

        public static ProgramManagementCommandResult Ok(string commandId, string targetId, string message, string code = "ok")
            => new() { success = true, code = code ?? "ok", message = message ?? "", commandId = commandId ?? "", targetId = targetId ?? "" };

        public static ProgramManagementCommandResult Fail(string commandId, string targetId, string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? "failed" : code, message = message ?? "", commandId = commandId ?? "", targetId = targetId ?? "" };
    }

    /// <summary>统一管理纯规则：查询过滤、快照排序、航天器追溯。不依赖 Verse；运行时服务负责采集与执行。</summary>
    public static class ProgramManagementRules
    {
        public const int MaxRelatedItems = 256;

        public static List<ProgramManagementEvent> AnomaliesOf(IEnumerable<ProgramManagementEvent>? events)
        {
            var list = new List<ProgramManagementEvent>();
            if (events == null) return list;
            foreach (ProgramManagementEvent e in events)
                if (e != null && e.anomaly) list.Add(e);
            list.Sort((a, b) => b.sequence.CompareTo(a.sequence));
            return list;
        }

        public static List<ProgramManagementEvent> HistoryOf(IEnumerable<ProgramManagementEvent>? events)
        {
            var list = new List<ProgramManagementEvent>();
            if (events == null) return list;
            foreach (ProgramManagementEvent e in events)
                if (e != null) list.Add(e);
            list.Sort((a, b) => b.sequence.CompareTo(a.sequence));
            return list;
        }

        /// <summary>按查询条件过滤快照条目（章节/种类/航天器/设施/受阻/问题/关键词/来源；异常与历史章节按开关跳过）。</summary>
        public static List<ProgramManagementItem> Query(ProgramManagementSnapshot? snapshot, ProgramManagementQuery? query)
        {
            var result = new List<ProgramManagementItem>();
            if (snapshot == null) return result;
            query ??= new ProgramManagementQuery();
            string sectionFilter = query.sectionId ?? "";
            string kindFilter = query.kind ?? "";
            string sourceFilter = query.source ?? "";
            string text = (query.text ?? "").Trim();
            for (int s = 0; s < snapshot.sections.Count; s++)
            {
                ProgramManagementSection section = snapshot.sections[s];
                if (section == null) continue;
                if (!string.IsNullOrEmpty(sectionFilter))
                {
                    if (!string.Equals(section.id, sectionFilter, StringComparison.Ordinal)) continue;
                }
                else
                {
                    if (string.Equals(section.id, ProgramManagementSections.Anomalies, StringComparison.Ordinal) && !query.includeAnomalies) continue;
                    if (string.Equals(section.id, ProgramManagementSections.History, StringComparison.Ordinal) && !query.includeHistory) continue;
                }
                for (int i = 0; i < section.items.Count; i++)
                {
                    ProgramManagementItem item = section.items[i];
                    if (item == null) continue;
                    if (!string.IsNullOrEmpty(kindFilter) && !string.Equals(item.kind, kindFilter, StringComparison.OrdinalIgnoreCase)) continue;
                    if (query.craftId >= 0 && !item.IsRelatedToCraft(query.craftId)) continue;
                    if (query.facilityId >= 0 && item.facilityId != query.facilityId && !item.relatedFacilityIds.Contains(query.facilityId)) continue;
                    if (query.onlyProblems && !item.problem) continue;
                    if (query.onlyBlocked && !item.blocked) continue;
                    if (!string.IsNullOrEmpty(sourceFilter) && !string.Equals(item.source, sourceFilter, StringComparison.Ordinal)) continue;
                    if (text.Length > 0 && !MatchesText(item, text)) continue;
                    result.Add(item);
                }
            }
            return result;
        }

        private static bool MatchesText(ProgramManagementItem item, string text)
        {
            if (Contains(item.label, text) || Contains(item.summary, text) || Contains(item.status, text) ||
                Contains(item.blockedReason, text) || Contains(item.kind, text) || Contains(item.source, text) ||
                Contains(item.id, text)) return true;
            if (item.tags != null)
            {
                for (int i = 0; i < item.tags.Count; i++)
                    if (Contains(item.tags[i], text)) return true;
            }
            if (item.fields != null)
            {
                foreach (KeyValuePair<string, string> pair in item.fields)
                    if (Contains(pair.Value, text) || Contains(pair.Key, text)) return true;
            }
            return false;
        }

        private static bool Contains(string? value, string text)
            => !string.IsNullOrEmpty(value) && value!.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>快照排序与规范化：章节按内置顺序+自定义 id；条目按 id；指令去重排序；补齐缺失 id（确定性）。</summary>
        public static void SortSnapshot(ProgramManagementSnapshot? snapshot)
        {
            if (snapshot == null) return;
            snapshot.sections ??= new List<ProgramManagementSection>();
            snapshot.sections.RemoveAll(s => s == null);
            for (int i = 0; i < snapshot.sections.Count; i++)
            {
                ProgramManagementSection section = snapshot.sections[i];
                section.items ??= new List<ProgramManagementItem>();
                section.items.RemoveAll(it => it == null);
                section.items.Sort((a, b) =>
                {
                    int c = a.craftId.CompareTo(b.craftId);
                    if (c != 0) return c;
                    c = a.facilityId.CompareTo(b.facilityId);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.id, b.id);
                });
            }
            snapshot.sections.Sort((a, b) =>
            {
                int oa = ProgramManagementSections.OrderOf(a.id);
                int ob = ProgramManagementSections.OrderOf(b.id);
                if (oa != ob) return oa.CompareTo(ob);
                return string.CompareOrdinal(a.id, b.id);
            });
            snapshot.crafts ??= new List<ProgramManagementCraftRef>();
            snapshot.crafts.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            snapshot.events ??= new List<ProgramManagementEvent>();
            snapshot.events.Sort((a, b) => a.sequence.CompareTo(b.sequence));
            snapshot.commands ??= new List<ProgramManagementCommand>();
            snapshot.commands.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.id, b.id);
                if (c != 0) return c;
                return string.CompareOrdinal(a.targetId, b.targetId);
            });
            snapshot.content ??= new List<ProgramManagementContent>();
            snapshot.metrics ??= new List<ProgramMetric>();
            snapshot.notes ??= new List<string>();
        }

        /// <summary>
        /// 从航天器出发追溯：直接关联（craftId/relatedCraftIds/relatedIds 含 craft:{id}）的条目、
        /// 这些条目引用的设施条目、受阻原因、相关设计、异常/历史事件与可执行指令。
        /// </summary>
        public static ProgramManagementTrace BuildTrace(ProgramManagementSnapshot? snapshot, int craftId)
        {
            var trace = new ProgramManagementTrace { craftId = craftId };
            if (snapshot == null)
            {
                trace.notes.Add("快照不可用。");
                return trace;
            }
            if (snapshot.crafts != null)
            {
                for (int i = 0; i < snapshot.crafts.Count; i++)
                {
                    if (snapshot.crafts[i] != null && snapshot.crafts[i].craftId == craftId)
                    {
                        trace.craft = snapshot.crafts[i];
                        trace.craftExists = true;
                        break;
                    }
                }
            }
            if (!trace.craftExists) trace.notes.Add($"航天器 #{craftId} 不在当前快照中（可能已清理或不存在）；仍列出引用它的条目与事件。");

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var facilityIds = new HashSet<int>();
            foreach (ProgramManagementItem item in snapshot.AllItems())
            {
                if (item == null || !item.IsRelatedToCraft(craftId)) continue;
                if (!seenIds.Add(item.id)) continue;
                trace.relatedItems.Add(item);
                if (item.facilityId >= 0) facilityIds.Add(item.facilityId);
                if (item.relatedFacilityIds != null)
                    for (int k = 0; k < item.relatedFacilityIds.Count; k++)
                        if (item.relatedFacilityIds[k] >= 0) facilityIds.Add(item.relatedFacilityIds[k]);
                if (!string.IsNullOrEmpty(item.designId) && !trace.relatedDesignIds.Contains(item.designId))
                    trace.relatedDesignIds.Add(item.designId);
                if (item.blocked && !string.IsNullOrWhiteSpace(item.blockedReason))
                {
                    string reason = $"{item.label}（{item.id}）：{item.blockedReason}";
                    if (!trace.blockedReasons.Contains(reason)) trace.blockedReasons.Add(reason);
                }
                if (trace.relatedItems.Count >= MaxRelatedItems) break;
            }

            // 设施条目闭环：把这些条目引用的设施条目也纳入追溯（便于从任务看到设施）。
            if (facilityIds.Count > 0)
            {
                foreach (ProgramManagementItem item in snapshot.AllItems())
                {
                    if (item == null || item.kind != "facility") continue;
                    if (!facilityIds.Contains(item.facilityId)) continue;
                    if (!seenIds.Add(item.id)) continue;
                    trace.relatedItems.Add(item);
                    if (trace.relatedItems.Count >= MaxRelatedItems) break;
                }
            }
            foreach (int fid in facilityIds)
                if (!trace.relatedFacilityIds.Contains(fid)) trace.relatedFacilityIds.Add(fid);
            trace.relatedFacilityIds.Sort();

            if (snapshot.events != null)
            {
                for (int i = 0; i < snapshot.events.Count; i++)
                {
                    ProgramManagementEvent e = snapshot.events[i];
                    if (e == null || e.craftId != craftId) continue;
                    trace.history.Add(e);
                    if (e.anomaly) trace.anomalies.Add(e);
                }
                trace.history.Sort((a, b) => b.sequence.CompareTo(a.sequence));
                trace.anomalies.Sort((a, b) => b.sequence.CompareTo(a.sequence));
            }

            if (snapshot.commands != null)
            {
                for (int i = 0; i < snapshot.commands.Count; i++)
                {
                    ProgramManagementCommand command = snapshot.commands[i];
                    if (command == null) continue;
                    if (command.craftId == craftId || seenIds.Contains(command.targetId))
                        trace.commands.Add(command);
                }
            }

            trace.relatedItems.Sort((a, b) =>
            {
                int c = ProgramManagementSections.OrderOf(a.sectionId).CompareTo(ProgramManagementSections.OrderOf(b.sectionId));
                return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
            });
            return trace;
        }

        /// <summary>把事件转为历史/异常章节条目（统一展示/查询；与 events 同源，不重复记录）。</summary>
        public static ProgramManagementItem EventToItem(ProgramManagementEvent e, bool anomalySection)
        {
            if (e == null) return new ProgramManagementItem { id = "event:0", kind = "event" };
            string prefix = anomalySection ? "anomaly:" : "history:";
            var item = new ProgramManagementItem
            {
                id = prefix + e.sequence,
                sectionId = anomalySection ? ProgramManagementSections.Anomalies : ProgramManagementSections.History,
                kind = anomalySection ? "anomaly" : (e.kind ?? "history"),
                label = anomalySection ? "异常：" + e.message : e.message,
                summary = e.detail ?? "",
                status = e.resolved ? "已处理" : (anomalySection ? "待处理" : ""),
                craftId = e.craftId,
                problem = e.anomaly && !e.resolved,
                blocked = e.anomaly && !e.resolved,
                blockedReason = e.anomaly && !e.resolved ? e.message : "",
                source = e.source ?? ""
            };
            item.SetField("kind", e.kind ?? "");
            item.SetField("tick", e.tick.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(e.detail)) item.SetField("detail", e.detail);
            if (e.craftId >= 0) item.AddRelated("craft:" + e.craftId);
            return item;
        }
    }
}