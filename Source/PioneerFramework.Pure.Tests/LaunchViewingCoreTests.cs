using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 S05 观看纯状态机测试：地表跟随→PFView 过渡→跟随任务主体、分级续跟、随时退出不中止任务、不另开时钟。</summary>
    public sealed class LaunchViewingCoreTests
    {
        private static LaunchViewingSettings Settings(double altitude = 1000.0, double transitionSeconds = 2.0) => new()
        {
            transitionAltitudeMeters = altitude, transitionSeconds = transitionSeconds,
            groundAscentMaxSeconds = 20.0, autoOpenPfView = true, exitOnOrbit = true,
            followAfterStaging = true, restorePreviousTabOnExit = true
        };

        [Fact]
        public void GroundFollowTransitionsToPfViewAndFollowsMainBodyAfterStaging()
        {
            var session = new LaunchViewingSessionCore();
            List<LaunchViewingChange> start = session.Start(1, hasGroundSite: true, mainGroupId: 42, Settings());
            LaunchViewingChange first = Assert.Single(start);
            Assert.Equal(LaunchViewingStage.GroundAscent, session.stage);
            Assert.True(first.beginGroundFollow);
            Assert.Equal(42, first.followedGroupId);
            Assert.True(session.IsViewing);

            var input = new LaunchViewingInput { missionTimeSeconds = 1.0, altitudeMeters = 500.0, mainGroupId = 42 };
            Assert.Empty(session.Advance(input));

            input.missionTimeSeconds = 2.0;
            input.altitudeMeters = 1200.0;
            LaunchViewingChange transition = Assert.Single(session.Advance(input));
            Assert.Equal(LaunchViewingStage.TransitionToPfView, transition.newStage);
            Assert.True(transition.shouldOpenPfView);
            Assert.True(transition.shouldFocusGroup);
            Assert.Equal(42, transition.followedGroupId);
            Assert.Contains("过渡", transition.message);
            session.pfViewOpenedByViewing = true;                     // 运行时在打开后置位

            input.missionTimeSeconds = 3.5;                           // 过渡中（距 2.0 秒起点仅 1.5s）
            Assert.Empty(session.Advance(input));
            Assert.Equal(LaunchViewingStage.TransitionToPfView, session.stage);

            input.missionTimeSeconds = 4.0;                           // 1.5s 过渡时长已满 2.0s
            LaunchViewingChange follow = Assert.Single(session.Advance(input));
            Assert.Equal(LaunchViewingStage.PfViewFollow, follow.newStage);
            Assert.False(follow.shouldOpenPfView);
            Assert.Equal(42, session.followedGroupId);

            // 分级：主任务编队切换为新主体 → 默认继续跟随任务主体
            input.missionTimeSeconds = 5.0;
            input.stagingOccurred = true;
            input.mainGroupId = 77;
            LaunchViewingChange switched = Assert.Single(session.Advance(input));
            Assert.Equal(LaunchViewingStage.PfViewFollow, switched.newStage);
            Assert.Equal(77, switched.followedGroupId);
            Assert.True(switched.shouldFocusGroup);
            Assert.Equal(77, session.followedGroupId);

            // 实际入轨：自然结束，原因为 OrbitReached
            input.missionTimeSeconds = 6.0;
            input.hasOrbit = true;
            LaunchViewingChange done = Assert.Single(session.Advance(input));
            Assert.Equal(LaunchViewingStage.Completed, done.newStage);
            Assert.Equal(LaunchViewingExitReason.OrbitReached, done.exitReason);
            Assert.False(session.IsViewing);
            Assert.True(session.IsFinished);
            Assert.Empty(session.Advance(input));                     // 已结束不再输出变化
        }

        [Fact]
        public void TransitionHappensOnTimeoutOrStagingAndNotWithoutClockAdvance()
        {
            // 高度未知 → 按地表跟随最长秒数兜底
            var timeout = new LaunchViewingSessionCore();
            timeout.Start(2, hasGroundSite: true, mainGroupId: 5, Settings(altitude: double.NaN));
            var input = new LaunchViewingInput { missionTimeSeconds = 0.0, altitudeMeters = double.NaN, mainGroupId = 5 };
            Assert.Empty(timeout.Advance(input));
            input.missionTimeSeconds = 19.0;
            Assert.Empty(timeout.Advance(input));
            input.missionTimeSeconds = 20.0;
            LaunchViewingChange timedOut = Assert.Single(timeout.Advance(input));
            Assert.Equal(LaunchViewingStage.TransitionToPfView, timedOut.newStage);
            Assert.Contains("超时", timedOut.message);

            // 分级也能触发过渡（即使高度还没到阈值）
            var staged = new LaunchViewingSessionCore();
            staged.Start(3, hasGroundSite: true, mainGroupId: 6, Settings());
            var stagedInput = new LaunchViewingInput { missionTimeSeconds = 0.0, altitudeMeters = 100.0, mainGroupId = 6 };
            Assert.Empty(staged.Advance(stagedInput));
            stagedInput.missionTimeSeconds = 1.0;
            stagedInput.stagingOccurred = true;
            LaunchViewingChange byStaging = Assert.Single(staged.Advance(stagedInput));
            Assert.Equal(LaunchViewingStage.TransitionToPfView, byStaging.newStage);
            Assert.Contains("分级", byStaging.message);

            // 不另开模拟时钟：任务时间不前进 ⇒ 过渡不会自己走完（重复调用也无效）
            var noClock = new LaunchViewingSessionCore();
            noClock.Start(4, hasGroundSite: true, mainGroupId: 8,
                new LaunchViewingSettings { transitionSeconds = 1.5, transitionAltitudeMeters = 100.0, autoOpenPfView = true });
            var startInput = new LaunchViewingInput { missionTimeSeconds = 0.0, altitudeMeters = 200.0, mainGroupId = 8 };
            Assert.Single(noClock.Advance(startInput));               // t=0 进入过渡
            Assert.Equal(LaunchViewingStage.TransitionToPfView, noClock.stage);
            var still = new LaunchViewingInput { missionTimeSeconds = 1.0, mainGroupId = 8, altitudeMeters = 200.0 };
            for (int i = 0; i < 5; i++) Assert.Empty(noClock.Advance(still));
            Assert.Equal(LaunchViewingStage.TransitionToPfView, noClock.stage);
            var later = new LaunchViewingInput { missionTimeSeconds = 1.6, mainGroupId = 8, altitudeMeters = 200.0 };
            Assert.Single(noClock.Advance(later));                    // 只有任务时间前进才完成过渡
            Assert.Equal(LaunchViewingStage.PfViewFollow, noClock.stage);
        }

        [Fact]
        public void ExitViewingAtAnyTimeOnlyChangesViewingState()
        {
            // 地表阶段直接退出：未打开过 PFView ⇒ 不恢复页签
            var early = new LaunchViewingSessionCore();
            early.Start(10, hasGroundSite: true, mainGroupId: 50, Settings());
            LaunchViewingChange? exitGround = early.Exit();
            Assert.NotNull(exitGround);
            Assert.Equal(LaunchViewingStage.Exited, exitGround!.newStage);
            Assert.Equal(LaunchViewingExitReason.PlayerExited, exitGround.exitReason);
            Assert.False(exitGround.restorePreviousTab);
            Assert.False(early.IsViewing);
            Assert.True(early.IsFinished);
            Assert.Null(early.Exit());                                // 已退出不可重复退出
            var orbitInput = new LaunchViewingInput { missionTimeSeconds = 30.0, hasOrbit = true, mainGroupId = 50 };
            Assert.Empty(early.Advance(orbitInput));                  // 退出后不干预任务/不再驱动相机

            // PFView 阶段退出：本次观看自动打开过 PFView ⇒ 恢复页签，且仍不触碰任务状态
            var later = new LaunchViewingSessionCore();
            later.Start(11, hasGroundSite: true, mainGroupId: 51, Settings());
            var input = new LaunchViewingInput { missionTimeSeconds = 0.0, altitudeMeters = 2000.0, mainGroupId = 51 };
            Assert.Single(later.Advance(input));                      // 进入过渡并打开 PFView
            later.pfViewOpenedByViewing = true;
            LaunchViewingChange? exitPf = later.Exit();
            Assert.NotNull(exitPf);
            Assert.True(exitPf!.restorePreviousTab);
            Assert.Equal(LaunchViewingStage.Exited, later.stage);
            Assert.Equal(LaunchViewingExitReason.PlayerExited, later.exitReason);
            Assert.Empty(later.Advance(orbitInput));
            Assert.NotEqual(LaunchViewingStage.Completed, later.stage);
        }

        [Fact]
        public void NoGroundSiteStartsInPfViewFollowAndHonorsStagingFollowSetting()
        {
            var session = new LaunchViewingSessionCore();
            LaunchViewingChange open = Assert.Single(session.Start(20, hasGroundSite: false, mainGroupId: 9, Settings()));
            Assert.Equal(LaunchViewingStage.PfViewFollow, open.newStage);
            Assert.True(open.shouldOpenPfView);
            Assert.True(open.shouldFocusGroup);
            Assert.Equal(9, open.followedGroupId);
            Assert.True(session.IsViewing);

            // 设置不允许分级后切换跟随主体 ⇒ 保持原主体，不产生聚焦变化
            var noSwitch = new LaunchViewingSessionCore();
            noSwitch.Start(21, hasGroundSite: false, mainGroupId: 9, new LaunchViewingSettings { followAfterStaging = false });
            var input = new LaunchViewingInput { missionTimeSeconds = 1.0, mainGroupId = 10, stagingOccurred = true };
            Assert.Empty(noSwitch.Advance(input));
            Assert.Equal(9, noSwitch.followedGroupId);
            Assert.Contains("不切换", noSwitch.statusMessage);

            // 允许时：分级后跟随新主体
            var follow = new LaunchViewingSessionCore();
            follow.Start(22, hasGroundSite: false, mainGroupId: 9, Settings());
            var followInput = new LaunchViewingInput { missionTimeSeconds = 1.0, mainGroupId = 10, stagingOccurred = true };
            LaunchViewingChange switched = Assert.Single(follow.Advance(followInput));
            Assert.Equal(10, switched.followedGroupId);
            Assert.True(switched.shouldFocusGroup);
        }

        [Fact]
        public void OrbitOrMissionEndOrLostBodyCompletesViewingWithReasons()
        {
            // 实际入轨（exitOnOrbit）
            var orbit = new LaunchViewingSessionCore();
            orbit.Start(30, hasGroundSite: false, mainGroupId: 3, Settings());
            LaunchViewingChange done = Assert.Single(orbit.Advance(new LaunchViewingInput { missionTimeSeconds = 4.0, hasOrbit = true, mainGroupId = 3 }));
            Assert.Equal(LaunchViewingStage.Completed, done.newStage);
            Assert.Equal(LaunchViewingExitReason.OrbitReached, done.exitReason);
            Assert.False(done.restorePreviousTab);                    // 自然结束不改页签

            // 任务结束（失败/取消）
            var ended = new LaunchViewingSessionCore();
            ended.Start(31, hasGroundSite: false, mainGroupId: 3, Settings());
            LaunchViewingChange endChange = Assert.Single(ended.Advance(new LaunchViewingInput { missionTimeSeconds = 2.0, missionActive = false, mainGroupId = 3 }));
            Assert.Equal(LaunchViewingStage.Completed, endChange.newStage);
            Assert.Equal(LaunchViewingExitReason.MissionEnded, endChange.exitReason);

            // 任务主体丢失
            var lost = new LaunchViewingSessionCore();
            lost.Start(32, hasGroundSite: false, mainGroupId: 3, Settings());
            LaunchViewingChange lostChange = Assert.Single(lost.Advance(new LaunchViewingInput { missionTimeSeconds = 3.0, mainBodyAlive = false, mainGroupId = 3 }));
            Assert.Equal(LaunchViewingStage.Completed, lostChange.newStage);
            Assert.Equal(LaunchViewingExitReason.TargetLost, lostChange.exitReason);

            // 地表阶段主体暂时未出现（groundStarted=false）时不误判丢失
            var waiting = new LaunchViewingSessionCore();
            waiting.Start(33, hasGroundSite: true, mainGroupId: -1, Settings());
            Assert.Empty(waiting.Advance(new LaunchViewingInput { missionTimeSeconds = 0.5, groundStarted = false, mainGroupId = -1 }));
            Assert.Equal(LaunchViewingStage.GroundAscent, waiting.stage);
        }

        [Fact]
        public void SessionCanOptOutOfOrbitAutoExitAndKeepsFollowing()
        {
            var settings = new LaunchViewingSettings { exitOnOrbit = false, autoOpenPfView = true };
            var session = new LaunchViewingSessionCore();
            session.Start(40, hasGroundSite: false, mainGroupId: 12, settings);
            var input = new LaunchViewingInput { missionTimeSeconds = 5.0, hasOrbit = true, mainGroupId = 12 };
            Assert.Empty(session.Advance(input));
            Assert.Equal(LaunchViewingStage.PfViewFollow, session.stage);
            Assert.True(session.IsViewing);
            LaunchViewingChange? exit = session.Exit();
            Assert.NotNull(exit);
            Assert.Equal(LaunchViewingStage.Exited, exit!.newStage);
            Assert.Equal(12, session.followedGroupId);
        }
    }
}

