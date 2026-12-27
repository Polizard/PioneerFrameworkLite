using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 S08 纯核存在策略：三件事分离、默认全部保留、清理硬门槛、示例策略仅按类别/标记。</summary>
    public sealed class CraftPresenceCoreTests
    {
        private static CraftPresenceFacts Facts(string category = "", bool eligible = false, bool preserved = false,
            bool recoverable = false, CraftPresenceState state = CraftPresenceState.Present, bool isBase = false,
            CraftCapabilities caps = CraftCapabilities.None, bool exists = true, bool managed = true,
            CraftContactState contact = CraftContactState.Unknown, List<string>? tags = null)
        {
            return new CraftPresenceFacts
            {
                craftId = 1,
                name = "测试对象",
                exists = exists,
                kind = CraftKind.Ship,
                craftState = CraftState.Ready,
                category = category,
                tags = tags ?? new List<string>(),
                managed = managed,
                state = state,
                preserved = preserved,
                recoverable = recoverable,
                cleanupEligible = eligible,
                isBaseCraft = isBase,
                capabilities = caps,
                contact = contact
            };
        }

        private sealed class ThrowingPolicy : ICraftPresencePolicy
        {
            public string Id => "test.throwing";
            public string Label => "抛异常策略";
            public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts) => throw new System.InvalidOperationException("policy boom");
        }

        private sealed class FixedPolicy : ICraftPresencePolicy
        {
            public string Id { get; set; } = "test.fixed";
            public string Label => Id;
            public CraftPresenceDecision? Decision { get; set; }
            public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts) => Decision;
        }

        [Fact]
        public void NoPolicyNeverSimplifiesOrCleansEvenWhenEligibleLostAndUnmanaged()
        {
            CraftPresenceFacts facts = Facts(eligible: true, managed: false, contact: CraftContactState.Lost);
            CraftPresencePlan plan = CraftPresenceRules.Evaluate(facts, null);
            Assert.False(plan.policyMatched);
            Assert.False(plan.shouldSimplify);
            Assert.False(plan.canClean);
            Assert.False(plan.cleanBlocked);
            Assert.True(plan.trackable);
            Assert.False(plan.preserved);
            Assert.False(plan.recoverable);
            Assert.Contains("默认保留", plan.actionReason);

            CraftPresencePlan empty = CraftPresenceRules.Evaluate(facts, new List<ICraftPresencePolicy>());
            Assert.False(empty.canClean);
            Assert.False(empty.shouldSimplify);
            Assert.True(empty.trackable);
        }

        [Fact]
        public void SamplePoliciesMatchOnlyByCategoryOrTag()
        {
            CraftPresenceCategoryPolicy satellitePolicy = CraftPresenceSamplePolicies.AbandonedSatellite();
            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            var policies = new ICraftPresencePolicy[] { satellitePolicy, fairingPolicy };

            CraftPresencePlan sat = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.AbandonedSatellite), policies);
            Assert.True(sat.policyMatched);
            Assert.True(sat.preserved);
            Assert.True(sat.trackable);
            Assert.False(sat.shouldSimplify);
            Assert.False(sat.canClean);
            Assert.Equal(new[] { satellitePolicy.Id }, sat.policyIds);

            CraftPresencePlan fairing = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: true), policies);
            Assert.True(fairing.policyMatched);
            Assert.True(fairing.shouldSimplify);
            Assert.True(fairing.canClean);
            Assert.False(fairing.preserved);
            Assert.False(fairing.trackable);
            Assert.Equal(new[] { fairingPolicy.Id }, fairing.policyIds);

            // 未匹配的类别：示例策略不产生全局规则。
            CraftPresencePlan other = CraftPresenceRules.Evaluate(Facts("mystery-object", eligible: true), policies);
            Assert.False(other.policyMatched);
            Assert.False(other.shouldSimplify);
            Assert.False(other.canClean);
            Assert.True(other.trackable);

            // 按标记匹配（大小写不敏感；只影响匹配不伪造类别）。
            var tagPolicy = new CraftPresenceCategoryPolicy { id = "test.tag", requiredTags = { "derelict" }, preserved = true, trackable = true };
            Assert.True(tagPolicy.Matches(Facts(tags: new List<string> { "Derelict" })));
            Assert.False(tagPolicy.Matches(Facts(tags: new List<string> { "other" })));
            Assert.Null(tagPolicy.Evaluate(Facts(tags: new List<string> { "other" })));
            CraftPresenceDecision? matched = tagPolicy.Evaluate(Facts(tags: new List<string> { "derelict" }));
            Assert.NotNull(matched);
            Assert.True(matched!.preserved);
        }

        [Fact]
        public void CleanupRequiresExplicitEligibilityAndSafetyGates()
        {
            var fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            var policies = new ICraftPresencePolicy[] { fairingPolicy };

            CraftPresencePlan eligible = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: true), policies);
            Assert.True(eligible.canClean);
            Assert.False(eligible.cleanBlocked);

            CraftPresencePlan notEligible = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: false), policies);
            Assert.False(notEligible.canClean);
            Assert.True(notEligible.cleanBlocked);
            Assert.Contains("cleanupEligible", notEligible.cleanBlockedReason);

            CraftPresencePlan preserved = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: true, preserved: true), policies);
            Assert.False(preserved.canClean);
            Assert.Contains("preserved", preserved.cleanBlockedReason);

            CraftPresencePlan recoverable = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: true, recoverable: true), policies);
            Assert.False(recoverable.canClean);
            Assert.Contains("recoverable", recoverable.cleanBlockedReason);

            CraftPresencePlan baseCraft = CraftPresenceRules.Evaluate(Facts(CraftPresenceCategories.Fairing, eligible: true, isBase: true), policies);
            Assert.False(baseCraft.canClean);
            Assert.Contains("基准船", baseCraft.cleanBlockedReason);

            CraftPresencePlan keeper = CraftPresenceRules.Evaluate(
                Facts(CraftPresenceCategories.Fairing, eligible: true, caps: CraftCapabilities.PrimaryMapKeeper), policies);
            Assert.False(keeper.canClean);
            Assert.Contains("PrimaryMapKeeper", keeper.cleanBlockedReason);

            CraftPresencePlan cleaned = CraftPresenceRules.Evaluate(
                Facts(CraftPresenceCategories.Fairing, eligible: true, state: CraftPresenceState.Cleaned), policies);
            Assert.False(cleaned.canClean);
            Assert.False(cleaned.shouldSimplify);
            Assert.False(cleaned.trackable);
        }

        [Fact]
        public void PoliciesAggregateAndPreservedOrRecoverableBlocksCleanup()
        {
            var cleanPolicy = new FixedPolicy { Id = "test.clean", Decision = CraftPresenceDecision.Clean("清理") };
            var preservePolicy = new FixedPolicy { Id = "test.preserve", Decision = CraftPresenceDecision.Preserve("保留") };
            CraftPresenceFacts facts = Facts(eligible: true);

            CraftPresencePlan blocked = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { cleanPolicy, preservePolicy });
            Assert.False(blocked.canClean);
            Assert.True(blocked.cleanBlocked);
            Assert.True(blocked.preserved);
            Assert.Contains("策略要求保留", blocked.cleanBlockedReason);
            Assert.Contains(cleanPolicy.Id, blocked.policyIds);
            Assert.Contains(preservePolicy.Id, blocked.policyIds);

            var simplifyPolicy = new FixedPolicy { Id = "test.simplify", Decision = CraftPresenceDecision.Simplify("简化", clean: false) };
            CraftPresencePlan separate = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { simplifyPolicy, cleanPolicy });
            Assert.True(separate.canClean);   // 策略 clean
            Assert.True(separate.shouldSimplify); // 策略 simplify（与 clean 独立）

            // 清理被保留阻止，但简化仍独立成立（记录保留实体、状态简化）。
            CraftPresencePlan keptSimplified = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { simplifyPolicy, cleanPolicy, preservePolicy });
            Assert.False(keptSimplified.canClean);
            Assert.True(keptSimplified.shouldSimplify);

            // 可回收标记同样阻止清理。
            var recoverPolicy = new FixedPolicy { Id = "test.recover", Decision = new CraftPresenceDecision { recoverable = true, reason = "有回收价值" } };
            CraftPresencePlan recover = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { cleanPolicy, recoverPolicy });
            Assert.False(recover.canClean);
            Assert.True(recover.recoverable);
            Assert.Contains("recoverable", recover.cleanBlockedReason);
        }

        [Fact]
        public void TrackableFollowsPolicyButPreservedObjectsStayTrackable()
        {
            var untrackable = new FixedPolicy { Id = "test.untrackable", Decision = new CraftPresenceDecision { trackable = false, reason = "低价值不追踪" } };
            CraftPresencePlan p = CraftPresenceRules.Evaluate(Facts(), new ICraftPresencePolicy[] { untrackable });
            Assert.False(p.trackable);
            Assert.False(p.canClean);

            // 记录 preserved（保留）→ 仍可追踪，即使策略说不可追踪。
            CraftPresencePlan kept = CraftPresenceRules.Evaluate(Facts(preserved: true), new ICraftPresencePolicy[] { untrackable });
            Assert.True(kept.trackable);
            Assert.True(kept.preserved);

            // 策略 preserved 同理。
            var preserve = new FixedPolicy { Id = "test.preserve2", Decision = CraftPresenceDecision.Preserve("保留") };
            CraftPresencePlan keptByPolicy = CraftPresenceRules.Evaluate(Facts(), new ICraftPresencePolicy[] { untrackable, preserve });
            Assert.True(keptByPolicy.trackable);
            Assert.True(keptByPolicy.preserved);

            // 清理后不可追踪。
            CraftPresencePlan cleaned = CraftPresenceRules.Evaluate(Facts(state: CraftPresenceState.Cleaned), null);
            Assert.False(cleaned.trackable);
        }

        [Fact]
        public void ThrowingPolicyIsIsolatedAndNeverGrantsCleanup()
        {
            var cleanPolicy = new FixedPolicy { Id = "test.clean2", Decision = CraftPresenceDecision.Clean("清理") };
            CraftPresenceFacts facts = Facts(eligible: true);

            CraftPresencePlan onlyThrow = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { new ThrowingPolicy() });
            Assert.False(onlyThrow.policyMatched);
            Assert.False(onlyThrow.canClean);
            Assert.False(onlyThrow.shouldSimplify);
            Assert.True(onlyThrow.trackable);
            Assert.Contains(onlyThrow.notes, n => n.Contains("policy boom"));

            CraftPresencePlan mixed = CraftPresenceRules.Evaluate(facts, new ICraftPresencePolicy[] { new ThrowingPolicy(), cleanPolicy });
            Assert.True(mixed.canClean); // 其它正常策略仍生效
            Assert.Contains(mixed.notes, n => n.Contains("已隔离"));
            Assert.Contains(cleanPolicy.Id, mixed.policyIds);
        }

        [Fact]
        public void NullFactsAndHelpersAreSafe()
        {
            CraftPresencePlan plan = CraftPresenceRules.Evaluate(null, new ICraftPresencePolicy[] { CraftPresenceSamplePolicies.Fairing() });
            Assert.False(plan.canClean);
            Assert.False(plan.shouldSimplify);
            Assert.False(plan.trackable);
            Assert.Contains("缺少存在事实", plan.actionReason);

            Assert.Contains("整流罩", CraftPresenceCategories.Describe(CraftPresenceCategories.Fairing));
            Assert.Contains("废弃卫星", CraftPresenceCategories.Describe(CraftPresenceCategories.AbandonedSatellite));
            Assert.Equal("未分类", CraftPresenceCategories.Describe(""));
            Assert.Contains("简化", CraftPresenceRules.DescribeState(CraftPresenceState.Simplified));
            Assert.Contains("已清理", CraftPresenceRules.DescribeState(CraftPresenceState.Cleaned));
        }
    }
}
