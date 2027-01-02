using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>观看阶段（阶段二 §3「观看与时间」）：地表点火跟随升空 → 过渡到 PFView → 跟随任务主体 → 入轨/退出。</summary>
    public enum LaunchViewingStage
    {
        None = 0,
        GroundAscent = 1,
        TransitionToPfView = 2,
        PfViewFollow = 3,
        /// <summary>自然结束：已实际入轨 / 任务结束 / 主体丢失（镜头可留在 PFView，由玩家决定）。</summary>
        Completed = 4,
        /// <summary>玩家主动退出观看（不中止任务、不切换飞行控制权）。</summary>
        Exited = 5
    }

    /// <summary>观看结束原因。</summary>
    public enum LaunchViewingExitReason
    {
        None = 0,
        PlayerExited = 1,
        OrbitReached = 2,
        MissionEnded = 3,
        MissionFailed = 4,
        TargetLost = 5,
        SceneUnavailable = 6
    }

    /// <summary>观看选项（观看本身可选；不另开模拟时钟，时间只用任务物理时间戳）。</summary>
    public sealed class LaunchViewingSettings
    {
        /// <summary>分级后默认继续跟随任务主体（主任务编队）。</summary>
        public bool followAfterStaging = true;
        /// <summary>过渡时自动打开 PFView 页签并聚焦跟随编队（实际调用 PFView 既有入口）。</summary>
        public bool autoOpenPfView = true;
        /// <summary>实际入轨后自动结束观看（不关闭 PFView；是否继续看由玩家决定）。</summary>
        public bool exitOnOrbit = true;
        /// <summary>地表跟随升空：高度达到该值后开始过渡到 PFView。NaN = 不用高度判据。</summary>
        public double transitionAltitudeMeters = 5000.0;
        /// <summary>地表跟随的最长物理秒数（高度未知时的兜底；<=0 = 不用）。</summary>
        public double groundAscentMaxSeconds = 20.0;
        /// <summary>过渡阶段时长（物理秒）；PFView 自身也有相机过渡。</summary>
        public double transitionSeconds = 1.5;
        /// <summary>退出观看时，若本次观看自动打开了 PFView，则恢复观看前的页签。</summary>
        public bool restorePreviousTabOnExit = true;
        /// <summary>是否先走地表镜头跟随（无地表发射点时直接从 PFView 跟随开始）。</summary>
        public bool groundFollow = true;

        public LaunchViewingSettings Clone() => (LaunchViewingSettings)MemberwiseClone();
    }

    /// <summary>观看状态机输入（由运行时从任务运行态与真实飞行状态填充；纯测试直接构造）。</summary>
    public sealed class LaunchViewingInput
    {
        public bool missionActive = true;
        public bool groundStarted = true;
        public double missionTimeSeconds;
        public double altitudeMeters = double.NaN;
        public bool hasOrbit;
        public bool missionEnded;
        public bool missionSucceeded;
        public bool mainBodyAlive = true;
        public int mainGroupId = -1;
        public bool stagingOccurred;
    }

    /// <summary>观看状态变化（运行时据此调用相机/PFView 适配器；不改变任务或飞行控制权）。</summary>
    public sealed class LaunchViewingChange
    {
        public LaunchViewingStage previousStage = LaunchViewingStage.None;
        public LaunchViewingStage newStage = LaunchViewingStage.None;
        public LaunchViewingExitReason exitReason = LaunchViewingExitReason.None;
        public int followedGroupId = -1;
        public double missionTimeSeconds;
        public bool beginGroundFollow;
        public bool shouldOpenPfView;
        public bool shouldFocusGroup;
        public bool restorePreviousTab;
        public string message = "";
    }

    /// <summary>
    /// 观看纯状态机（阶段二 §3）。只由现有任务物理时间驱动，不持有时钟、不修改任务/控制状态：
    /// · 地表点火后先跟随升空；高度达到阈值/超时/发生分级后过渡到 PFView；
    /// · 过渡结束后跟随任务主体；分级后默认继续跟随任务主体（不跟随被抛级）；
    /// · 实际入轨/任务结束/主体丢失则自然结束；玩家可随时 Exit，此后状态机不再输出任何相机动作。
    /// </summary>
    public sealed class LaunchViewingSessionCore
    {
        public int missionId = -1;
        public LaunchViewingSettings settings = new();
        public LaunchViewingStage stage = LaunchViewingStage.None;
        public LaunchViewingExitReason exitReason = LaunchViewingExitReason.None;
        public double stageEnteredAtSeconds = -1;
        public double transitionStartedAtSeconds = -1;
        public int followedGroupId = -1;
        public bool hasGroundSite;
        public bool pfViewOpenedByViewing;
        public bool pfViewOpenRequested;
        public bool followRequested;
        public bool groundFollowRequested;
        public double lastMissionTimeSeconds = -1;
        public string statusMessage = "";

        public bool IsViewing => stage == LaunchViewingStage.GroundAscent || stage == LaunchViewingStage.TransitionToPfView
            || stage == LaunchViewingStage.PfViewFollow;
        public bool IsFinished => stage == LaunchViewingStage.Completed || stage == LaunchViewingStage.Exited;

        /// <summary>开始观看：有地表发射点则先 GroundAscent，否则直接 PfViewFollow 跟随主体。</summary>
        public List<LaunchViewingChange> Start(int missionId, bool hasGroundSite, int mainGroupId, LaunchViewingSettings? settings = null)
        {
            this.missionId = missionId;
            this.settings = settings?.Clone() ?? new LaunchViewingSettings();
            this.hasGroundSite = hasGroundSite && this.settings.groundFollow;
            exitReason = LaunchViewingExitReason.None;
            stageEnteredAtSeconds = -1;
            transitionStartedAtSeconds = -1;
            followedGroupId = mainGroupId;
            pfViewOpenedByViewing = false;
            pfViewOpenRequested = false;
            followRequested = false;
            groundFollowRequested = false;
            lastMissionTimeSeconds = -1;
            var changes = new List<LaunchViewingChange>();
            if (this.hasGroundSite)
            {
                stage = LaunchViewingStage.GroundAscent;
                statusMessage = "观看开始：地表点火，镜头先跟随升空。";
                groundFollowRequested = true;
                changes.Add(new LaunchViewingChange
                {
                    previousStage = LaunchViewingStage.None, newStage = LaunchViewingStage.GroundAscent,
                    followedGroupId = followedGroupId, beginGroundFollow = true, message = statusMessage
                });
            }
            else
            {
                stage = LaunchViewingStage.PfViewFollow;
                statusMessage = "观看开始：无地表升空段，直接跟随任务主体。";
                bool open = this.settings.autoOpenPfView;
                bool focus = followedGroupId >= 0;
                pfViewOpenRequested = open;
                followRequested = focus;
                changes.Add(new LaunchViewingChange
                {
                    previousStage = LaunchViewingStage.None, newStage = LaunchViewingStage.PfViewFollow,
                    followedGroupId = followedGroupId, shouldOpenPfView = open, shouldFocusGroup = focus,
                    message = statusMessage
                });
            }
            return changes;
        }

        /// <summary>推进一物理步（同一任务时间重复调用是幂等的；时间不前进则不会发生基于时间的过渡）。</summary>
        public List<LaunchViewingChange> Advance(LaunchViewingInput? input)
        {
            var changes = new List<LaunchViewingChange>();
            if (input == null || IsFinished || stage == LaunchViewingStage.None) return changes;
            lastMissionTimeSeconds = input.missionTimeSeconds;
            if (stageEnteredAtSeconds < 0) stageEnteredAtSeconds = input.missionTimeSeconds;

            // 1) 自然结束判据（实际入轨 / 任务结束 / 主体丢失）。
            if (!input.missionActive)
            {
                Finish(input, LaunchViewingStage.Completed, LaunchViewingExitReason.MissionEnded, false, "任务已结束，观看结束。", changes);
                return changes;
            }
            if (input.hasOrbit && settings.exitOnOrbit)
            {
                Finish(input, LaunchViewingStage.Completed, LaunchViewingExitReason.OrbitReached, false, "任务主体已实际入轨，观看结束。", changes);
                return changes;
            }
            if (!input.mainBodyAlive || input.mainGroupId < 0)
            {
                if (stage == LaunchViewingStage.GroundAscent && !input.groundStarted) { }
                else
                {
                    Finish(input, LaunchViewingStage.Completed, LaunchViewingExitReason.TargetLost, false, "任务主体已丢失，观看结束。", changes);
                    return changes;
                }
            }

            // 2) 阶段推进。
            switch (stage)
            {
                case LaunchViewingStage.GroundAscent:
                {
                    if (!input.groundStarted) break;
                    if (input.mainGroupId >= 0) followedGroupId = input.mainGroupId;
                    double elapsed = input.missionTimeSeconds - stageEnteredAtSeconds;
                    bool altitudeReached = !double.IsNaN(input.altitudeMeters) && !double.IsNaN(settings.transitionAltitudeMeters)
                        && input.altitudeMeters >= settings.transitionAltitudeMeters;
                    bool timedOut = settings.groundAscentMaxSeconds > 0.0 && elapsed >= settings.groundAscentMaxSeconds;
                    if (!altitudeReached && !timedOut && !input.stagingOccurred) break;
                    LaunchViewingStage prev = stage;
                    stage = LaunchViewingStage.TransitionToPfView;
                    stageEnteredAtSeconds = input.missionTimeSeconds;
                    transitionStartedAtSeconds = input.missionTimeSeconds;
                    followedGroupId = input.mainGroupId >= 0 ? input.mainGroupId : followedGroupId;
                    bool open = settings.autoOpenPfView && !pfViewOpenRequested;
                    bool focus = followedGroupId >= 0 && !followRequested;
                    pfViewOpenRequested |= open;
                    followRequested |= focus;
                    statusMessage = altitudeReached ? "已升空到过渡高度：平滑过渡到 PFView。"
                        : input.stagingOccurred ? "已发生分级：平滑过渡到 PFView 并继续跟随任务主体。"
                        : "地表跟随超时：平滑过渡到 PFView。";
                    changes.Add(new LaunchViewingChange
                    {
                        previousStage = prev, newStage = stage, followedGroupId = followedGroupId,
                        missionTimeSeconds = input.missionTimeSeconds, shouldOpenPfView = open, shouldFocusGroup = focus,
                        message = statusMessage
                    });
                    break;
                }
                case LaunchViewingStage.TransitionToPfView:
                {
                    if (input.mainGroupId >= 0 && input.mainGroupId != followedGroupId)
                    {
                        LaunchViewingStage prev = stage;
                        followedGroupId = input.mainGroupId;
                        followRequested = true;
                        changes.Add(new LaunchViewingChange
                        {
                            previousStage = prev, newStage = stage, followedGroupId = followedGroupId,
                            missionTimeSeconds = input.missionTimeSeconds, shouldFocusGroup = true,
                            message = $"过渡中主体切换为 G{followedGroupId}：继续跟随任务主体。"
                        });
                    }
                    double elapsed = input.missionTimeSeconds - transitionStartedAtSeconds;
                    if (elapsed < settings.transitionSeconds) break;
                    LaunchViewingStage prevStage = stage;
                    stage = LaunchViewingStage.PfViewFollow;
                    stageEnteredAtSeconds = input.missionTimeSeconds;
                    statusMessage = "过渡完成：PFView 跟随任务主体。";
                    changes.Add(new LaunchViewingChange
                    {
                        previousStage = prevStage, newStage = stage, followedGroupId = followedGroupId,
                        missionTimeSeconds = input.missionTimeSeconds, message = statusMessage
                    });
                    break;
                }
                case LaunchViewingStage.PfViewFollow:
                {
                    if (input.mainGroupId >= 0 && input.mainGroupId != followedGroupId)
                    {
                        if (!input.stagingOccurred || settings.followAfterStaging)
                        {
                            LaunchViewingStage prev = stage;
                            followedGroupId = input.mainGroupId;
                            followRequested = true;
                            statusMessage = $"继续跟随任务主体 G{followedGroupId}。";
                            changes.Add(new LaunchViewingChange
                            {
                                previousStage = prev, newStage = stage, followedGroupId = followedGroupId,
                                missionTimeSeconds = input.missionTimeSeconds, shouldFocusGroup = true, message = statusMessage
                            });
                        }
                        else
                        {
                            statusMessage = "已发生分级：按观看设置不切换跟随主体。";
                        }
                    }
                    break;
                }
            }
            return changes;
        }

        /// <summary>玩家退出观看（任意时刻）：只改变观看状态；不中止任务、不切换飞行控制权。</summary>
        public LaunchViewingChange? Exit(LaunchViewingExitReason reason = LaunchViewingExitReason.PlayerExited)
        {
            if (IsFinished || stage == LaunchViewingStage.None) return null;
            LaunchViewingStage prev = stage;
            stage = LaunchViewingStage.Exited;
            exitReason = reason;
            bool restore = reason == LaunchViewingExitReason.PlayerExited && settings.restorePreviousTabOnExit && pfViewOpenedByViewing;
            statusMessage = reason == LaunchViewingExitReason.PlayerExited
                ? "已退出观看（任务继续运行，飞行控制权未改变）。"
                : $"观看结束（{DescribeExitReason(reason)}）。";
            return new LaunchViewingChange
            {
                previousStage = prev, newStage = LaunchViewingStage.Exited, exitReason = reason,
                followedGroupId = followedGroupId, missionTimeSeconds = lastMissionTimeSeconds,
                restorePreviousTab = restore, message = statusMessage
            };
        }

        private void Finish(LaunchViewingInput input, LaunchViewingStage next, LaunchViewingExitReason reason, bool restoreTab,
            string message, List<LaunchViewingChange> changes)
        {
            LaunchViewingStage prev = stage;
            stage = next;
            exitReason = reason;
            stageEnteredAtSeconds = input.missionTimeSeconds;
            statusMessage = message;
            changes.Add(new LaunchViewingChange
            {
                previousStage = prev, newStage = next, exitReason = reason, followedGroupId = followedGroupId,
                missionTimeSeconds = input.missionTimeSeconds, restorePreviousTab = restoreTab, message = message
            });
        }

        public static string DescribeStage(LaunchViewingStage stage) => stage switch
        {
            LaunchViewingStage.None => "未开始",
            LaunchViewingStage.GroundAscent => "地表跟随升空",
            LaunchViewingStage.TransitionToPfView => "过渡到 PFView",
            LaunchViewingStage.PfViewFollow => "PFView 跟随任务主体",
            LaunchViewingStage.Completed => "观看完成",
            LaunchViewingStage.Exited => "已退出观看",
            _ => stage.ToString()
        };

        public static string DescribeExitReason(LaunchViewingExitReason reason) => reason switch
        {
            LaunchViewingExitReason.PlayerExited => "玩家退出",
            LaunchViewingExitReason.OrbitReached => "已实际入轨",
            LaunchViewingExitReason.MissionEnded => "任务结束",
            LaunchViewingExitReason.MissionFailed => "任务失败",
            LaunchViewingExitReason.TargetLost => "任务主体丢失",
            LaunchViewingExitReason.SceneUnavailable => "场景不可用",
            _ => "无"
        };

        public string Describe()
        {
            return $"观看 M{missionId}：{DescribeStage(stage)}；跟随 G{followedGroupId}；"
                + (exitReason == LaunchViewingExitReason.None ? "" : $"结束原因={DescribeExitReason(exitReason)}；")
                + $"使命时间={lastMissionTimeSeconds:F1}s；{(IsViewing ? "在观看中" : IsFinished ? "已结束" : "未开始")}";
        }
    }
}

