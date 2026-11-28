using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// 진행도의 규칙 중 UI가 구독하는 파생 상태(docs/UI_DESIGN.md 5-8, 10-6). 진짜 GameSession.
// - 해금: 저장하지 않는 파생 상태. 조건의 경계에서 열리고, 진행도가 내려가면 다시 잠긴다. 표에 행이 없으면 잠기고 에러.
// - 레드닷 조건: 업그레이드를 살 수 있음(TryUpgrade와 같은 판정), 배울 스킬이 있음(학습 조건과 같은 규칙).
// - 데이터 검사: 모든 콘텐츠에 행이 있고, 조건이 닿을 수 있는 값이다.
// - 보상(GrantReward): 진행도에 더하는 한 길. 0 이상의 유한한 값만 받고, 잘못된 보상은 통째로 주지 않는다(구조 점검 C2).
[TestFixture]
public class ProgressRulesTests
{
    private PlayerStatDatabase statDatabase;
    private PlayerUpgradeConfig upgradeConfig;
    private readonly List<Object> assets = new List<Object>();

    private static PlayerStatData MakeLevel(int level, int requiredExp) =>
        JsonConvert.DeserializeObject<PlayerStatData>(
            $"{{\"level\":{level},\"requiredExp\":{requiredExp},\"baseMaxHp\":100,\"baseAttackDamage\":10,\"baseAttackInterval\":1.0}}");

    private static ContentUnlockData Rule(GameContent content, UnlockConditionType type, int value) =>
        JsonConvert.DeserializeObject<ContentUnlockData>(
            $"{{\"content\":\"{content}\",\"conditionType\":\"{type}\",\"conditionValue\":{value}}}");

    private ContentUnlockDatabase Table(params ContentUnlockData[] rows)
    {
        var table = ScriptableObject.CreateInstance<ContentUnlockDatabase>();
        table.ReplaceRows(rows);
        assets.Add(table);
        return table;
    }

    // 지금 게임과 같은 표: 캐릭터는 처음부터, 스킬은 레벨 2부터, 상점·장비는 레벨 3부터. 모든 콘텐츠에 행이 있다.
    private static ContentUnlockData[] GameRules() => new[]
    {
        Rule(GameContent.Character, UnlockConditionType.None, 0),
        Rule(GameContent.Skill, UnlockConditionType.PlayerLevel, 2),
        Rule(GameContent.Shop, UnlockConditionType.PlayerLevel, 3),
        Rule(GameContent.Equipment, UnlockConditionType.PlayerLevel, 3),
    };

    private ContentUnlockDatabase GameTable() => Table(GameRules());

    // 지금 게임의 표에서 같은 콘텐츠의 행만 바꾼 표(한 가지씩 시험한다).
    private ContentUnlockDatabase GameTableWith(params ContentUnlockData[] replaced)
    {
        var rows = new List<ContentUnlockData>();
        foreach (ContentUnlockData rule in GameRules())
        {
            ContentUnlockData row = rule;
            foreach (ContentUnlockData r in replaced) if (r.Content == rule.Content) row = r;
            rows.Add(row);
        }
        return Table(rows.ToArray());
    }

    private ContentUnlockDatabase GameTableWithout(GameContent content)
    {
        var rows = new List<ContentUnlockData>();
        foreach (ContentUnlockData rule in GameRules()) if (rule.Content != content) rows.Add(rule);
        return Table(rows.ToArray());
    }

    [SetUp]
    public void SetUp()
    {
        statDatabase = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        var levels = new List<PlayerStatData>();
        for (int level = 1; level <= 5; level++) levels.Add(MakeLevel(level, 100));
        statDatabase.ReplaceRows(levels);

        upgradeConfig = ScriptableObject.CreateInstance<PlayerUpgradeConfig>();
        upgradeConfig.settings.hpPerUpgrade = 20;
        upgradeConfig.settings.attackPerUpgrade = 3;
        upgradeConfig.settings.attackSpeedPerUpgrade = 0.05f;
        upgradeConfig.settings.hpBaseCost = 50;
        upgradeConfig.settings.hpCostMultiplier = 2f;
        upgradeConfig.settings.attackBaseCost = 80;
        upgradeConfig.settings.attackCostMultiplier = 2f;
        upgradeConfig.settings.attackSpeedBaseCost = 120;
        upgradeConfig.settings.attackSpeedCostMultiplier = 2f;
        upgradeConfig.maxUpgradeLevel = 0;

        assets.Add(statDatabase);
        assets.Add(upgradeConfig);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object asset in assets) Object.DestroyImmediate(asset);
        assets.Clear();
    }

    private GameSession Session(ContentUnlockDatabase unlocks = null, IReadOnlyList<SkillData> skills = null, int level = 1, int stage = 1, double gold = 0)
    {
        var session = new GameSession(statDatabase, upgradeConfig, skills, unlocks);
        session.Apply(new PlayerSaveData { stats = new PlayerStatsSaveData { level = level }, currentStageNumber = stage, gold = gold });
        return session;
    }

    // ── 해금 ──

    [Test]
    public void Unlock_OpensExactlyAtTheLevel_AndRelocksWhenProgressGoesDown()
    {
        GameSession session = Session(GameTable());
        IReadOnlyReactiveProperty<bool> skill = session.Unlocks.IsUnlocked(GameContent.Skill);
        var seen = new List<bool>();
        skill.Subscribe(seen.Add);

        Assert.IsTrue(session.Unlocks.IsUnlocked(GameContent.Character).Value, "조건 없음 = 처음부터");
        Assert.IsFalse(skill.Value, "레벨 1");

        session.Stats.AddExp(100);
        session.Stats.TryLevelUp();
        Assert.IsTrue(skill.Value, "레벨 2가 된 순간");

        session.Apply(new PlayerSaveData { stats = new PlayerStatsSaveData { level = 1 } });
        Assert.IsFalse(skill.Value, "진행도를 되돌리면 다시 잠긴다(저장하지 않는 파생 상태)");
        CollectionAssert.AreEqual(new[] { false, true, false }, seen);
        Assert.AreSame(skill, session.Unlocks.IsUnlocked(GameContent.Skill), "같은 콘텐츠는 같은 상태 객체");
    }

    [Test]
    public void Unlock_ByStageReached_FollowsSavedStage()
    {
        GameSession session = Session(Table(
            Rule(GameContent.Character, UnlockConditionType.None, 0),
            Rule(GameContent.Skill, UnlockConditionType.StageReached, 3)), stage: 2);
        IReadOnlyReactiveProperty<bool> skill = session.Unlocks.IsUnlocked(GameContent.Skill);

        Assert.IsFalse(skill.Value);
        session.SetCurrentStageNumber(3);
        Assert.IsTrue(skill.Value, "스테이지 3에 들어간 순간(입장 = 저장된 스테이지)");
        session.SetCurrentStageNumber(int.MaxValue);
        Assert.IsTrue(skill.Value);
        Assert.AreEqual(new UnlockCondition(UnlockConditionType.StageReached, 3), session.Unlocks.ConditionOf(GameContent.Skill));
    }

    // 행이 빠진 콘텐츠는 조용히 열리지 않는다. 에러는 한 번만.
    [Test]
    public void MissingRow_IsLocked_AndLogsOnce()
    {
        GameSession session = Session(Table(Rule(GameContent.Character, UnlockConditionType.None, 0)), level: 5);

        LogAssert.Expect(LogType.Error, new Regex("Skill의 행이 없어"));
        Assert.IsFalse(session.Unlocks.IsUnlocked(GameContent.Skill).Value);
        session.Stats.AddExp(1); // 다시 계산할 일이 생겨도 에러를 또 내지 않는다
        session.Apply(new PlayerSaveData { stats = new PlayerStatsSaveData { level = 4 } });
        Assert.AreEqual(UnlockCondition.None, session.Unlocks.ConditionOf(GameContent.Skill));
    }

    [Test]
    public void NoTable_LocksEverythingAsked()
    {
        GameSession session = Session(null, level: 5);

        LogAssert.Expect(LogType.Error, new Regex("Character의 행이 없어"));
        Assert.IsFalse(session.Unlocks.IsUnlocked(GameContent.Character).Value);
    }

    [Test]
    public void Validate_FindsMissingRowsAndUnreachableValues()
    {
        Func<int, bool> stages = stage => stage >= 1 && stage <= 10;

        CollectionAssert.IsEmpty(ContentUnlockDatabase.Validate(GameTable(), maxLevel: 5, stages));

        // 어느 콘텐츠든 행이 빠지면 그 콘텐츠의 오류 하나(콘텐츠가 늘어도 같은 규칙).
        foreach (GameContent content in (GameContent[])Enum.GetValues(typeof(GameContent)))
        {
            List<string> missing = ContentUnlockDatabase.Validate(GameTableWithout(content), 5, stages);
            Assert.AreEqual(1, missing.Count, string.Join("\n", missing));
            StringAssert.Contains($"{content}의 행이 없습니다", missing[0]);
        }

        List<string> unreachable = ContentUnlockDatabase.Validate(GameTableWith(
            Rule(GameContent.Character, UnlockConditionType.PlayerLevel, 6),
            Rule(GameContent.Skill, UnlockConditionType.StageReached, 11)), 5, stages);
        Assert.AreEqual(2, unreachable.Count, string.Join("\n", unreachable));

        List<string> zero = ContentUnlockDatabase.Validate(GameTableWith(
            Rule(GameContent.Character, UnlockConditionType.PlayerLevel, 0)), 5, stages);
        Assert.AreEqual(1, zero.Count, "레벨 0은 표 밖");

        Assert.AreEqual(1, ContentUnlockDatabase.Validate(null, 5, stages).Count);
    }

    // ── 레드닷: 업그레이드를 살 수 있음 ──

    [Test]
    public void CanBuyUpgrade_IsTheSameRuleAsTryUpgrade()
    {
        GameSession session = Session(gold: 49);
        var seen = new List<bool>();
        session.CanBuyUpgrade.Subscribe(seen.Add);

        Assert.IsFalse(session.CanBuyUpgrade.Value, "가장 싼 업그레이드(HP 50)에 1 모자람");
        Assert.AreEqual(UpgradeResult.NotEnoughGold, session.CheckUpgrade(UpgradeStatType.Hp));

        session.Wallet.AddGold((GameNumber)1);
        Assert.IsTrue(session.CanBuyUpgrade.Value, "골드 = 비용인 경계");
        Assert.AreEqual(UpgradeResult.Success, session.TryUpgrade(UpgradeStatType.Hp));
        Assert.IsFalse(session.CanBuyUpgrade.Value, "사고 나면 골드 0");

        CollectionAssert.AreEqual(new[] { false, true, false }, seen, "값이 바뀔 때만 알린다");
    }

    [Test]
    public void CanBuyUpgrade_FalseWhenEverythingIsMaxed_EvenWithHugeGold()
    {
        upgradeConfig.maxUpgradeLevel = 1;
        GameSession session = Session(gold: 1e300);
        foreach (UpgradeStatType type in Enum.GetValues(typeof(UpgradeStatType))) session.TryUpgrade(type);

        Assert.IsFalse(session.CanBuyUpgrade.Value);
        Assert.AreEqual(UpgradeResult.MaxLevel, session.CheckUpgrade(UpgradeStatType.Attack));
    }

    [Test]
    public void CanBuyUpgrade_FollowsProgressReplacement()
    {
        GameSession session = Session(gold: 0);
        session.Apply(new PlayerSaveData { stats = new PlayerStatsSaveData { level = 1 }, gold = 1000 });
        Assert.IsTrue(session.CanBuyUpgrade.Value);
    }

    // 골드는 처치마다 바뀐다. 레드닷 판정이 그 길에 할당을 더하지 않는다.
    [Test]
    public void GoldChanges_DoNotAllocate_ThroughRedDotCondition()
    {
        GameSession session = Session(gold: 0);
        bool last = false;
        using (session.CanBuyUpgrade.Subscribe(v => last = v))
        {
            for (int i = 0; i < 100; i++) session.Wallet.AddGold((GameNumber)1); // 준비

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) session.Wallet.AddGold((GameNumber)1);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.AreEqual(0, allocated);
            Assert.IsTrue(last);
        }
    }

    // ── 레드닷: 배울 스킬이 있음 ──

    [Test]
    public void HasLearnableSkill_FollowsLevelAndLearned()
    {
        var skills = new[] { TestSkills.CreateData(id: 1, requiredLevel: 1), TestSkills.CreateData(id: 2, requiredLevel: 3) };
        GameSession session = Session(skills: skills);
        PlayerStats stats = session.Stats;

        Assert.IsTrue(stats.HasLearnableSkill.Value, "레벨 1 스킬을 아직 안 배움");
        Assert.AreEqual(LearnSkillResult.Success, stats.LearnSkill(1));
        Assert.IsFalse(stats.HasLearnableSkill.Value, "남은 스킬은 레벨 3부터");
        Assert.AreEqual(LearnSkillResult.LevelTooLow, stats.LearnSkill(2));

        session.Apply(new PlayerSaveData { stats = new PlayerStatsSaveData { level = 3, learnedSkillIds = new List<int> { 1 } } });
        Assert.IsTrue(stats.HasLearnableSkill.Value);
        Assert.AreEqual(LearnSkillResult.Success, stats.LearnSkill(2));
        Assert.IsFalse(stats.HasLearnableSkill.Value, "전부 배움");
        Assert.AreEqual(LearnSkillResult.UnknownSkill, stats.LearnSkill(99), "표에 없는 스킬");
    }

    [Test]
    public void NoSkills_NothingToLearn()
    {
        GameSession session = Session(level: 5);
        Assert.IsFalse(session.Stats.HasLearnableSkill.Value);
        Assert.AreEqual(LearnSkillResult.UnknownSkill, session.Stats.LearnSkill(1));
    }

    // ── 보상: 처치 보상과 개발자 도구의 "더하기"가 지나는 한 길 ──

    [Test]
    public void GrantReward_AddsGoldAndExp_AndZeroIsNothing()
    {
        GameSession session = Session(gold: 10);
        var golds = new List<double>();
        session.Gold.Subscribe(g => golds.Add(g.ToDouble()));

        Assert.IsTrue(session.GrantReward((GameNumber)5, 30));
        Assert.IsTrue(session.GrantReward(GameNumber.Zero, 0), "0은 잘못된 값이 아니다(아무것도 바뀌지 않음)");

        Assert.AreEqual(15d, session.Gold.Value.ToDouble());
        Assert.AreEqual(30, session.Stats.Exp.Value);
        CollectionAssert.AreEqual(new[] { 10d, 15d }, golds, "0 보상은 알리지 않는다");
    }

    // 음수는 보상이 아니고, NaN·무한대가 골드에 들어가면 저장 검사가 매번 거부해 그 뒤 진행도가 저장되지 않는다.
    [TestCase(-1d, 0)]
    [TestCase(double.NaN, 0)]
    [TestCase(double.PositiveInfinity, 0)]
    [TestCase(double.NegativeInfinity, 0)]
    [TestCase(5d, -1)]
    public void GrantReward_RejectsInvalidValues_AsAWhole(double gold, int exp)
    {
        GameSession session = Session(gold: 10);
        LogAssert.Expect(LogType.Error, new Regex("보상 값이 잘못돼"));

        Assert.IsFalse(session.GrantReward(GameNumber.FromDouble(gold), exp));
        Assert.AreEqual(10d, session.Gold.Value.ToDouble(), "골드 그대로");
        Assert.AreEqual(0, session.Stats.Exp.Value, "경험치 그대로");
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(session.ToSaveData(), false, out _, out string error), error);
    }

    // 유한한 보상이라도 더한 결과가 표현 범위를 넘으면(골드 무한대) 주지 않는다. 그래서 진행도는 항상 저장할 수 있다.
    [Test]
    public void GrantReward_ThatWouldOverflowGold_IsRejected()
    {
        GameSession session = Session(gold: 1e308);
        LogAssert.Expect(LogType.Error, new Regex("표현할 수 있는 범위"));

        Assert.IsFalse(session.GrantReward(GameNumber.FromDouble(1e308), 0), "1e308 + 1e308 = 무한대");
        Assert.AreEqual(1e308, session.Gold.Value.ToDouble());
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(session.ToSaveData(), false, out _, out string error), error);
    }

    // 레벨업이 수동이라 경험치는 계속 쌓일 수 있다. int 끝에서 멈추고 음수로 넘치지 않는다.
    [Test]
    public void GrantReward_Exp_SaturatesAtIntMax()
    {
        GameSession session = Session();
        Assert.IsTrue(session.GrantReward(GameNumber.Zero, int.MaxValue - 1));
        Assert.IsTrue(session.GrantReward(GameNumber.Zero, 100));

        Assert.AreEqual(int.MaxValue, session.Stats.Exp.Value);
        Assert.IsTrue(session.Stats.CanLevelUp.Value);
    }

    // 진행도를 바꾸는 바깥의 길은 세션의 명령이다. 명령은 PlayerStats의 규칙을 그대로 지나고 결과를 돌려준다.
    [Test]
    public void SessionCommands_ApplyTheRules_AndReturnTheReason()
    {
        var skills = new[] { TestSkills.CreateData(id: 1, requiredLevel: 1), TestSkills.CreateData(id: 2, requiredLevel: 2) };
        GameSession session = Session(skills: skills);

        Assert.AreEqual(LevelUpResult.NotEnoughExp, session.TryLevelUp());
        Assert.AreEqual(LearnSkillResult.LevelTooLow, session.LearnSkill(2));
        Assert.AreEqual(SkillSlotResult.NotLearned, session.EquipSkill(1, 0));
        Assert.AreEqual(LearnSkillResult.Success, session.LearnSkill(1));
        Assert.AreEqual(SkillSlotResult.InvalidSlot, session.EquipSkill(1, PlayerStatsSaveData.SkillSlotCount));
        Assert.AreEqual(SkillSlotResult.Success, session.EquipSkill(1, 3));
        Assert.AreEqual(SkillSlotResult.Unchanged, session.EquipSkill(1, 3));
        Assert.AreEqual(SkillSlotResult.Success, session.UnequipSkill(3));
        Assert.AreEqual(SkillSlotResult.Unchanged, session.UnequipSkill(3));

        session.GrantReward(GameNumber.Zero, 100);
        Assert.AreEqual(LevelUpResult.Success, session.TryLevelUp());
        Assert.AreEqual(2, session.Stats.Level.Value);
        Assert.AreEqual(LearnSkillResult.Success, session.LearnSkill(2));
    }
}
