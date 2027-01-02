using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 S07 纯核判权：四类判定分开、失联不锁本地、远程需能力/在联/策略。</summary>
    public sealed class CraftControlCoreTests
    {
        private static CraftControlFacts CrewedShip(CraftContactState contact)
        {
            return new CraftControlFacts
            {
                craftId = 10,
                exists = true,
                state = CraftState.Ready,
                playerOwned = true,
                hasLocalMap = true,
                localMapAccessible = true,
                hasCrew = true,
                hasLocalSteering = true,
                capabilities = CraftCapabilities.Mobility | CraftCapabilities.Crew |
                               CraftCapabilities.Communication | CraftCapabilities.RemoteControl,
                contact = contact
            };
        }

        private static CraftControlFacts Satellite(CraftContactState contact)
        {
            return new CraftControlFacts
            {
                craftId = 20,
                exists = true,
                state = CraftState.Ready,
                playerOwned = true,
                hasLocalMap = false,
                hasCrew = false,
                hasLocalSteering = false,
                capabilities = CraftCapabilities.Communication | CraftCapabilities.RemoteControl | CraftCapabilities.Autonomous,
                contact = contact
            };
        }

        [Fact]
        public void LocalManipulationDoesNotDependOnContactOrRemotePolicies()
        {
            CraftControlFacts facts = CrewedShip(CraftContactState.Lost);
            facts.remotePolicyAllowed = false;
            facts.remotePolicyReasons.Add("子模组限制远程遥控");
            facts.trackingPolicyAllowed = false;
            facts.trackingPolicyReasons.Add("追踪策略禁止");
            facts.autonomousPolicyAllowed = false;
            facts.autonomousPolicyReasons.Add("自主策略禁止");

            CraftControlAuthority authority = CraftControlRules.Evaluate(facts);

            Assert.True(authority.CanAccessLocalMap);
            Assert.True(authority.CanCommandLocal);
            Assert.True(authority.CanSteerLocal);
            Assert.True(authority.localManipulation.allowed);
            Assert.True((authority.AllowedAspects & CraftControlAspects.LocalManipulation) != 0);
            Assert.All(authority.localMapAccess.reasons, r => Assert.DoesNotContain("通信", r));
            Assert.Contains("失联", authority.localMapAccess.summary);

            // 远程/追踪/自主被分别拒绝，且原因能区分“失联/策略/能力”。
            Assert.False(authority.CanIssueRemote);
            Assert.Contains(authority.remoteCommand.reasons, r => r.Contains("失联"));
            Assert.Contains(authority.remoteCommand.reasons, r => r.Contains("子模组限制远程遥控"));
            Assert.False(authority.CanTrack);
            Assert.Contains(authority.tracking.reasons, r => r.Contains("追踪策略禁止"));
            Assert.False(authority.CanExecuteAutonomous);
            Assert.Contains(authority.autonomousExecution.reasons, r => r.Contains("自主策略禁止"));
            Assert.Equal(CraftControlAspects.LocalManipulation, authority.AllowedAspects);
        }

        [Fact]
        public void RemoteRequiresCapabilitiesContactPolicyOwnershipAndEntity()
        {
            CraftControlFacts sat = Satellite(CraftContactState.InContact);
            CraftControlAuthority ok = CraftControlRules.Evaluate(sat);
            Assert.True(ok.CanIssueRemote);
            Assert.Contains("在联", ok.remoteCommand.summary);

            // 缺 Communication：远程需要 RemoteControl + Communication。
            CraftControlFacts noComm = Satellite(CraftContactState.InContact);
            noComm.capabilities = CraftCapabilities.RemoteControl;
            CraftControlAuthority denied = CraftControlRules.Evaluate(noComm);
            Assert.False(denied.CanIssueRemote);
            Assert.True((denied.remoteCommand.missingCapabilities & CraftCapabilities.Communication) != 0);
            Assert.Contains(denied.remoteCommand.reasons, r => r.Contains("通信"));

            // 联系状态 Unknown / Lost 均不允许远程；原因可区分。
            CraftControlAuthority unknown = CraftControlRules.Evaluate(Satellite(CraftContactState.Unknown));
            Assert.False(unknown.CanIssueRemote);
            Assert.Contains(unknown.remoteCommand.reasons, r => r.Contains("未知"));
            CraftControlAuthority lost = CraftControlRules.Evaluate(Satellite(CraftContactState.Lost));
            Assert.False(lost.CanIssueRemote);
            Assert.Contains(lost.remoteCommand.reasons, r => r.Contains("失联"));

            // 策略限制（可非全局，按阶段由运行时策略给出）。
            CraftControlFacts policyDenied = Satellite(CraftContactState.InContact);
            policyDenied.remotePolicyAllowed = false;
            policyDenied.remotePolicyReasons.Add("策略限制：对接阶段禁止远程指令");
            CraftControlAuthority policy = CraftControlRules.Evaluate(policyDenied);
            Assert.False(policy.CanIssueRemote);
            Assert.Contains(policy.remoteCommand.reasons, r => r.Contains("对接阶段禁止远程指令"));

            // 非玩家所属与未成形/已销毁/已并入。
            CraftControlFacts foreign = Satellite(CraftContactState.InContact);
            foreign.playerOwned = false;
            Assert.False(CraftControlRules.Evaluate(foreign).CanIssueRemote);

            CraftControlFacts designing = Satellite(CraftContactState.InContact);
            designing.state = CraftState.Designing;
            CraftControlAuthority d = CraftControlRules.Evaluate(designing);
            Assert.False(d.CanIssueRemote);
            Assert.Contains(d.remoteCommand.reasons, r => r.Contains("Designing"));
            Assert.False(d.CanTrack);
            Assert.False(d.CanExecuteAutonomous);

            foreach (CraftState gone in new[] { CraftState.Destroyed, CraftState.Merged })
            {
                CraftControlFacts f = Satellite(CraftContactState.InContact);
                f.state = gone;
                CraftControlAuthority a = CraftControlRules.Evaluate(f);
                Assert.False(a.CanIssueRemote);
                Assert.False(a.CanTrack);
                Assert.False(a.CanAccessLocalMap);
                Assert.False(a.CanExecuteAutonomous);
            }
        }

        [Fact]
        public void TrackingNeedsCommunicationButLostContactDoesNotRemoveIt()
        {
            CraftControlAuthority lost = CraftControlRules.Evaluate(Satellite(CraftContactState.Lost));
            Assert.True(lost.CanTrack);
            Assert.Contains("失联", lost.tracking.summary);

            CraftControlFacts noComm = Satellite(CraftContactState.InContact);
            noComm.capabilities = CraftCapabilities.RemoteControl;
            CraftControlAuthority denied = CraftControlRules.Evaluate(noComm);
            Assert.False(denied.CanTrack);
            Assert.True((denied.tracking.missingCapabilities & CraftCapabilities.Communication) != 0);
            Assert.Contains(denied.tracking.reasons, r => r.Contains("Communication"));

            CraftControlFacts policyDenied = Satellite(CraftContactState.InContact);
            policyDenied.trackingPolicyAllowed = false;
            policyDenied.trackingPolicyReasons.Add("追踪被策略限制");
            CraftControlAuthority p = CraftControlRules.Evaluate(policyDenied);
            Assert.False(p.CanTrack);
            Assert.Contains(p.tracking.reasons, r => r.Contains("追踪被策略限制"));
        }

        [Fact]
        public void AutonomousNeedsCapabilityAndPolicyButNotContact()
        {
            // 失联时船载自主程序仍可执行（只要能力/策略允许）。
            CraftControlAuthority lost = CraftControlRules.Evaluate(Satellite(CraftContactState.Lost));
            Assert.True(lost.CanExecuteAutonomous);
            Assert.Contains("失联不影响", lost.autonomousExecution.summary);

            CraftControlFacts noAuto = Satellite(CraftContactState.InContact);
            noAuto.capabilities = CraftCapabilities.Communication;
            CraftControlAuthority denied = CraftControlRules.Evaluate(noAuto);
            Assert.False(denied.CanExecuteAutonomous);
            Assert.True((denied.autonomousExecution.missingCapabilities & CraftCapabilities.Autonomous) != 0);

            CraftControlFacts policyDenied = Satellite(CraftContactState.InContact);
            policyDenied.autonomousPolicyAllowed = false;
            policyDenied.autonomousPolicyReasons.Add("策略不允许自主执行");
            CraftControlAuthority p = CraftControlRules.Evaluate(policyDenied);
            Assert.False(p.CanExecuteAutonomous);
            Assert.Contains(p.autonomousExecution.reasons, r => r.Contains("策略不允许自主执行"));

            CraftControlFacts foreign = Satellite(CraftContactState.InContact);
            foreign.playerOwned = false;
            Assert.False(CraftControlRules.Evaluate(foreign).CanExecuteAutonomous);
        }

        [Fact]
        public void LocalMapAccessHasSpecificReasonsAndIgnoresConstructionState()
        {
            CraftControlFacts noMap = CrewedShip(CraftContactState.Lost);
            noMap.hasLocalMap = false;
            CraftControlAuthority a = CraftControlRules.Evaluate(noMap);
            Assert.False(a.CanAccessLocalMap);
            Assert.Contains(a.localMapAccess.reasons, r => r.Contains("没有独立 Map"));
            Assert.False(a.CanCommandLocal);
            Assert.False(a.CanSteerLocal);
            Assert.False(a.localManipulation.allowed);

            CraftControlFacts blockedEntry = CrewedShip(CraftContactState.InContact);
            blockedEntry.localMapAccessible = false;
            CraftControlAuthority b = CraftControlRules.Evaluate(blockedEntry);
            Assert.False(b.CanAccessLocalMap);
            Assert.Contains(b.localMapAccess.reasons, r => r.Contains("不可进入"));

            CraftControlFacts foreign = CrewedShip(CraftContactState.InContact);
            foreign.playerOwned = false;
            Assert.False(CraftControlRules.Evaluate(foreign).CanAccessLocalMap);

            // 在建/停靠/在途/着陆都不应锁本地 Map；只有销毁/并入/不存在拒绝。
            foreach (CraftState state in new[] { CraftState.UnderConstruction, CraftState.Ready, CraftState.Docked, CraftState.InTransit, CraftState.Landed })
            {
                CraftControlFacts f = CrewedShip(CraftContactState.Lost);
                f.state = state;
                Assert.True(CraftControlRules.Evaluate(f).CanAccessLocalMap, state.ToString());
            }
            foreach (CraftState state in new[] { CraftState.Destroyed, CraftState.Merged })
            {
                CraftControlFacts f = CrewedShip(CraftContactState.Lost);
                f.state = state;
                Assert.False(CraftControlRules.Evaluate(f).CanAccessLocalMap, state.ToString());
            }
            CraftControlFacts missing = CrewedShip(CraftContactState.Lost);
            missing.exists = false;
            Assert.False(CraftControlRules.Evaluate(missing).CanAccessLocalMap);
        }

        [Fact]
        public void LocalSteeringNeedsEquipmentButNotSignal()
        {
            CraftControlFacts noEquipment = CrewedShip(CraftContactState.Lost);
            noEquipment.hasLocalSteering = false;
            CraftControlAuthority denied = CraftControlRules.Evaluate(noEquipment);
            Assert.False(denied.CanSteerLocal);
            Assert.Contains(denied.localSteering.reasons, r => r.Contains("操船设备"));
            Assert.True(denied.CanCommandLocal); // 指挥/活动不需要操船设备
            Assert.True(denied.localManipulation.allowed);

            CraftControlAuthority ok = CraftControlRules.Evaluate(CrewedShip(CraftContactState.Lost));
            Assert.True(ok.CanSteerLocal);
            Assert.Contains("不依赖外部通信", ok.localSteering.summary);
        }

        [Fact]
        public void NullFactsDenyEverythingWithReasonAndHelpersDescribe()
        {
            CraftControlAuthority none = CraftControlRules.Evaluate(null);
            Assert.False(none.CanAccessLocalMap);
            Assert.False(none.CanIssueRemote);
            Assert.False(none.CanTrack);
            Assert.False(none.CanExecuteAutonomous);
            Assert.Equal(CraftControlAspects.None, none.AllowedAspects);
            Assert.Contains("缺少判权输入", none.localMapAccess.summary);

            Assert.Equal(CraftControlAspects.RemoteCommand, CraftControlRules.AspectOf(CraftControlChannel.Remote));
            Assert.Equal(CraftControlAspects.LocalManipulation, CraftControlRules.AspectOf(CraftControlChannel.Local));
            Assert.Equal(CraftControlAspects.AutonomousExecution, CraftControlRules.AspectOf(CraftControlChannel.Autonomous));
            string all = CraftControlRules.DescribeAspects(CraftControlAspects.Tracking | CraftControlAspects.RemoteCommand |
                CraftControlAspects.LocalManipulation | CraftControlAspects.AutonomousExecution);
            Assert.Contains("信息/追踪", all);
            Assert.Contains("远程指令", all);
            Assert.Contains("直接操纵", all);
            Assert.Contains("自主执行", all);
            Assert.Equal("无", CraftControlRules.DescribeAspects(CraftControlAspects.None));
            Assert.Contains("在联", CraftControlRules.DescribeContact(CraftContactState.InContact));
            Assert.Contains("失联", CraftControlRules.DescribeContact(CraftContactState.Lost));
            Assert.Contains("未知", CraftControlRules.DescribeContact(CraftContactState.Unknown));

            string text = CraftControlRules.Evaluate(CrewedShip(CraftContactState.Lost)).Describe();
            Assert.Contains("航天器 #10", text);
            Assert.Contains("本地操船", text);
            Assert.Contains("远程指令", text);
        }
    }
}
