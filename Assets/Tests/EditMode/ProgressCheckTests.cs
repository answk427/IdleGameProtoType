using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 진행도 이상치 검사(docs/SERVER_DESIGN.md 2장, 8-18, S1b). 지금 수치가 아니라 규칙, 경계, 불변식을 본다.
// - 장부(ProgressLedger): 업그레이드·레벨업·스킬 학습은 "번" 골드·경험치를 바꾸지 않고 보상은 그만큼 늘린다(게임 명령으로 확인),
//   업그레이드 종류마다 세이브의 칸이 맞다, 끝없는 비용 합은 무한대에서 멈춘다, 데이터 밖의 세이브를 잡는다.
// - 검사(ProgressCheck): 기준이 없으면 범위만, 상한에 딱 맞으면 받고 그 위는 거절, 감소는 받고 기준은 내려가지 않음, 더 높아진 것만 그 시각으로
//   올림, 시계가 거꾸로 가면 경과 0, 처치 보상은 기준과 세이브 중 높은 스테이지의 것, 큰 값·무한대·NaN.
// - 가짜 서버: 거절에 마지막으로 받은 세이브, 보관한 것이 없으면 InvalidSave, 받으면 기준을 올림(파일에, 초기화가 지움), 늦게 온 옛 세이브가
//   기준을 끌어내리지 않음, 관리 명령의 검사. 계정 세이브 형식 v1 → v2(옛 원문 → 결과), v2의 모양과 값.
// - 끝에서 끝까지: 로컬 파일 + 서버 사본 + 가짜 서버로 거절 → 기기에 보관 → 되돌리기. 개발자 도구는 기준을 맞춰 되돌려지지 않는다.
// - 불변식: 데이터가 허락하는 가장 빠른 정상 플레이(최대 레벨·업그레이드·스킬, 보스 도전)도 처치 속도가 상한의 절반 아래이고, 처치 하나의
//   보상은 MaxRewardPerKill을 넘지 않고, 절반의 상한·여유 0으로도 검사를 통과한다. 밸런스를 바꿔 이것이 깨지면 상한(엑셀)을 올린다.
[TestFixture]
public class ProgressCheckTests
{
    private const long T0 = TestServer.StartUtc;
    // 지금 기준으로는 받을 수 없는 골드(처치 상한을 아득히 넘는다).
    private const double Impossible = 1e30;

    private TestServer kit;
    private GameData data;
    private ProgressCheck check;

    [SetUp]
    public void SetUp()
    {
        kit = new TestServer();
        data = kit.Data;
        check = new ProgressCheck(data, kit.CheckRules);
    }

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static PlayerSaveData Save(double gold = 0d, int level = 1, int exp = 0, int stage = 1)
    {
        var save = new PlayerSaveData { gold = gold, currentStageNumber = stage };
        save.stats.level = level;
        save.stats.currentExp = exp;
        return save;
    }

    private static string Json(PlayerSaveData save)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(save, prettyPrint: false, out string json, out string error), error);
        return json;
    }

    // x 바로 위의 double(x > 0).
    private static double NextUp(double x) => BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x) + 1);

    private int LastStage
    {
        get
        {
            int stage = 1;
            while (data.Stage(stage + 1) != null) stage++;
            return stage;
        }
    }

    // 플레이에 쓸 가장 높은 업그레이드 단계. 최대 단계가 없으면(0) 1000: 처치 속도의 한도는 구조(공격 간격 하한, 등장·정리 시간)라 큰 값이면 된다.
    private int TopUpgradeLevel(UpgradeStatType type)
    {
        PlayerUpgradeData row = data.Upgrades.Get(type);
        return row.MaxLevel > 0 ? row.MaxLevel : 1000;
    }

    // 범위 검사의 한도(ProgressLedger와 같은 규칙).
    private int UpgradeCheckLimit(UpgradeStatType type)
    {
        PlayerUpgradeData row = data.Upgrades.Get(type);
        return row.MaxLevel > 0 ? row.MaxLevel : ProgressLedger.UnlimitedUpgradeCheckLimit;
    }

    // 데이터가 허락하는 끝: 최대 레벨, 모든 업그레이드 최대, 배울 수 있는 스킬 전부(앞에서부터 슬롯에 장착).
    private PlayerSaveData TopSave(int stage)
    {
        int maxLevel = data.PlayerStats.MaxLevel;
        PlayerSaveData save = Save(level: maxLevel, stage: stage);
        save.stats.hpUpgradeLevel = TopUpgradeLevel(UpgradeStatType.Hp);
        save.stats.attackUpgradeLevel = TopUpgradeLevel(UpgradeStatType.Attack);
        save.stats.attackSpeedUpgradeLevel = TopUpgradeLevel(UpgradeStatType.AttackSpeed);
        int slot = 0;
        foreach (SkillData skill in data.SkillRows)
        {
            if (skill.RequiredLevel > maxLevel) continue;
            save.stats.learnedSkillIds.Add(skill.Id);
            if (slot < PlayerStatsSaveData.SkillSlotCount) save.stats.equippedSkillSlotIds[slot++] = skill.Id;
        }
        return save;
    }

    // 검사와 같은 식(SERVER_DESIGN 8-18): 기준 + 초당 상한 × (기준 뒤 경과 + 여유) × 처치 하나의 최대 보상(기준과 세이브 중 높은 스테이지까지).
    private double GoldCap(FakeServerCheckBase b, int saveStage, long now, ProgressCheckRules rules)
    {
        ProgressLedger.MaxRewardPerKill(data, Math.Max(b.maxStage, saveStage), out double gold, out _);
        double elapsed = Math.Max(0d, (now - b.maxEarnedGoldAt) / 1000d);
        return b.maxEarnedGold + rules.MaxKillsPerSecond * (elapsed + rules.SlackSeconds) * gold;
    }

    private double ExpCap(FakeServerCheckBase b, int saveStage, long now, ProgressCheckRules rules)
    {
        ProgressLedger.MaxRewardPerKill(data, Math.Max(b.maxStage, saveStage), out _, out int exp);
        double elapsed = Math.Max(0d, (now - b.maxEarnedExpAt) / 1000d);
        return b.maxEarnedExp + rules.MaxKillsPerSecond * (elapsed + rules.SlackSeconds) * exp;
    }

    private static Game NewGame(PlayerSaveData save) => new HeadlessGame(save, challengeBosses: false, record: false).Game;

    private static double EarnedGold(Game game) => ProgressLedger.EarnedGold(game.CreateSaveData(), game.Data.Upgrades);
    private static double EarnedExp(Game game) => ProgressLedger.EarnedExp(game.CreateSaveData(), game.Data.PlayerStats);

    // ── 장부 ──

    [Test]
    public void Spending_DoesNotChangeWhatWasEarned_AndRewardsAddExactly()
    {
        Game game = NewGame(new PlayerSaveData());
        try
        {
            GameSession session = game.Session;
            Assert.IsTrue(session.GrantReward(GameNumber.FromDouble(1e9), 0));
            Assert.AreEqual(1e9, EarnedGold(game), "보상 골드만큼");

            double gold = EarnedGold(game);
            foreach (UpgradeStatType type in ProgressLedger.UpgradeTypes)
            {
                for (int i = 0; i < 5; i++)
                {
                    Assert.AreEqual(UpgradeResult.Success, session.TryUpgrade(type));
                    Assert.AreEqual(gold, EarnedGold(game), $"{type} 업그레이드는 골드를 단계로 바꿀 뿐이다");
                }
            }

            double exp = EarnedExp(game);
            Assert.AreEqual(0d, exp);
            while (!session.Stats.IsMaxLevel.Value)
            {
                int required = session.Stats.RequiredExp.Value;
                Assert.IsTrue(session.GrantReward(GameNumber.Zero, required + 7));
                Assert.AreEqual(exp + required + 7, EarnedExp(game), "보상 경험치만큼");
                exp = EarnedExp(game);
                Assert.AreEqual(LevelUpResult.Success, session.TryLevelUp());
                Assert.AreEqual(exp, EarnedExp(game), $"Lv.{session.Stats.Level.Value} 레벨업은 경험치를 레벨로 바꿀 뿐이다");
            }

            foreach (SkillData skill in data.SkillRows)
            {
                if (skill.RequiredLevel > session.Stats.MaxLevel) continue;
                Assert.AreEqual(LearnSkillResult.Success, session.LearnSkill(skill.Id));
                Assert.AreEqual(gold, EarnedGold(game), "스킬 학습은 골드를 쓰지 않는다");
            }
        }
        finally
        {
            game.Dispose();
        }
    }

    [Test]
    public void UpgradeLevelOf_ReadsTheSlotTheSessionWrites_ForEveryUpgrade()
    {
        CollectionAssert.AreEquivalent((UpgradeStatType[])Enum.GetValues(typeof(UpgradeStatType)), ProgressLedger.UpgradeTypes);
        foreach (UpgradeStatType type in ProgressLedger.UpgradeTypes)
        {
            Game game = NewGame(new PlayerSaveData());
            try
            {
                Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(1e9), 0));
                Assert.AreEqual(UpgradeResult.Success, game.Session.TryUpgrade(type));
                PlayerSaveData save = game.CreateSaveData();
                foreach (UpgradeStatType other in ProgressLedger.UpgradeTypes)
                    Assert.AreEqual(other == type ? 1 : 0, ProgressLedger.UpgradeLevelOf(save.stats, other), $"{type}을(를) 올린 뒤 {other}의 칸");
            }
            finally
            {
                game.Dispose();
            }
        }
    }

    [Test]
    public void EarnedGold_OfAnEndlessCostSum_IsInfinite_AndStops()
    {
        PlayerUpgradeDatabase upgrades = TestTables.Upgrades(hp: (1f, int.MaxValue, 1000f));
        try
        {
            var save = new PlayerSaveData();
            save.stats.hpUpgradeLevel = ProgressLedger.UnlimitedUpgradeCheckLimit;
            Assert.IsTrue(double.IsPositiveInfinity(ProgressLedger.EarnedGold(save, upgrades)));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(upgrades);
        }
    }

    // 손상된 서버 DB의 큰 기준 스테이지도 표의 크기만큼만 센다(예전에는 1부터 그 수까지 돌아 멈출 수 있었다).
    [Test]
    public void MaxRewardPerKill_OfAHugeStage_IsThatOfTheLastStage_AndCostsTheTableSize()
    {
        ProgressLedger.MaxRewardPerKill(data, LastStage, out double lastGold, out int lastExp);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        ProgressLedger.MaxRewardPerKill(data, int.MaxValue, out double gold, out int exp);
        watch.Stop();

        Assert.AreEqual(lastGold, gold);
        Assert.AreEqual(lastExp, exp);
        Assert.Less(watch.ElapsedMilliseconds, 1000, "스테이지 번호만큼 돌지 않는다");
        ProgressLedger.MaxRewardPerKill(data, 0, out gold, out exp);
        Assert.AreEqual(0d, gold, "스테이지 0까지는 처치가 없다");
        Assert.AreEqual(0, exp);
    }

    [Test]
    public void FindRangeError_TakesTheEdgesOfTheData_AndRefusesWhatIsOutside()
    {
        Assert.IsNull(ProgressLedger.FindRangeError(data, new PlayerSaveData()), "처음 세이브");
        Assert.IsNull(ProgressLedger.FindRangeError(data, TopSave(LastStage)), "데이터의 끝(최대 레벨·업그레이드·스킬, 마지막 스테이지)");

        int maxLevel = data.PlayerStats.MaxLevel;
        var cases = new List<(string, Action<PlayerSaveData>)>
        {
            ("레벨 0", s => s.stats.level = 0),
            ("최대 레벨 + 1", s => s.stats.level = maxLevel + 1),
            ("경험치 음수", s => s.stats.currentExp = -1),
            ("골드 음수", s => s.gold = -1d),
            ("골드 NaN", s => s.gold = double.NaN),
            ("골드 무한대", s => s.gold = double.PositiveInfinity),
            ("업그레이드 음수", s => s.stats.attackUpgradeLevel = -1),
            ("업그레이드 한도 + 1", s => s.stats.hpUpgradeLevel = UpgradeCheckLimit(UpgradeStatType.Hp) + 1),
            ("없는 스킬", s => s.stats.learnedSkillIds.Add(int.MaxValue)),
            ("두 번 배운 스킬", s => s.stats.learnedSkillIds.Add(s.stats.learnedSkillIds[0])),
            ("배우지 않은 스킬을 장착", s => s.stats.learnedSkillIds.Remove(s.stats.equippedSkillSlotIds[0])),
            ("한 스킬을 두 슬롯에", s => s.stats.equippedSkillSlotIds[1] = s.stats.equippedSkillSlotIds[0]),
            ("스테이지 0", s => s.currentStageNumber = 0),
            ("없는 스테이지", s => s.currentStageNumber = LastStage + 1),
        };
        foreach (SkillData skill in data.SkillRows)
        {
            if (skill.RequiredLevel <= 1) continue;
            cases.Add(("레벨이 모자란 스킬", s =>
            {
                s.stats.level = skill.RequiredLevel - 1;
                s.stats.learnedSkillIds = new List<int> { skill.Id };
                for (int i = 0; i < s.stats.equippedSkillSlotIds.Length; i++) s.stats.equippedSkillSlotIds[i] = PlayerStatsSaveData.EmptySlot;
            }));
            break;
        }

        foreach ((string name, Action<PlayerSaveData> change) in cases)
        {
            PlayerSaveData save = TopSave(LastStage);
            change(save);
            Assert.IsNotNull(ProgressLedger.FindRangeError(data, save), name);
            Assert.IsNotNull(check.FindRejection(null, save, T0), $"{name}: 기준이 없어도 범위는 본다");
        }
    }

    // ── 검사 ──

    [Test]
    public void WithoutABase_AnythingInRangeIsTaken()
    {
        Assert.IsNull(check.FindRejection(null, Save(gold: Impossible, level: data.PlayerStats.MaxLevel), T0));
        Assert.IsNull(check.FindRejection(new FakeServerCheckBase(), Save(gold: Impossible), T0), "기준 없음(hasBase false)");
    }

    [TestCase(0L)]
    [TestCase(1_000L)]
    [TestCase(3_600_000L)]
    public void Gold_AtTheCapIsTaken_JustAboveIsRefused(long afterMilliseconds)
    {
        FakeServerCheckBase b = check.Raise(null, Save(gold: 500d), T0);
        long now = T0 + afterMilliseconds;
        double cap = GoldCap(b, 1, now, kit.CheckRules);

        Assert.IsNull(check.FindRejection(b, Save(gold: cap), now), "상한에 딱 맞으면 받는다");
        StringAssert.Contains("번 골드", check.FindRejection(b, Save(gold: NextUp(cap)), now));
    }

    [Test]
    public void Exp_AtTheCapIsTaken_JustAboveIsRefused()
    {
        FakeServerCheckBase b = check.Raise(null, Save(exp: 10), T0);
        long now = T0 + 60_000;
        int atCap = (int)Math.Floor(ExpCap(b, 1, now, kit.CheckRules));

        Assert.IsNull(check.FindRejection(b, Save(exp: atCap), now));
        StringAssert.Contains("번 경험치", check.FindRejection(b, Save(exp: atCap + 1), now));
    }

    [Test]
    public void Decreases_AreTaken_AndTheBaseNeverGoesDown()
    {
        FakeServerCheckBase high = check.Raise(null, Save(gold: 1e6, level: 5, exp: 3, stage: LastStage), T0);
        PlayerSaveData fresh = new PlayerSaveData();

        Assert.IsNull(check.FindRejection(high, fresh, T0 + 1), "새로 시작·백업 복구");
        FakeServerCheckBase after = check.Raise(high, fresh, T0 + 1);

        Assert.AreEqual(JsonUtility.ToJson(high), JsonUtility.ToJson(after), "값과 시각 그대로");
        Assert.AreNotSame(high, after, "넘긴 기준은 바꾸지 않는다(새 기준)");
    }

    [Test]
    public void TheBase_RisesOnlyWhereItGrew_WithThatTime()
    {
        FakeServerCheckBase b = check.Raise(null, Save(gold: 100d, exp: 50, stage: 2), T0);
        FakeServerCheckBase next = check.Raise(b, Save(gold: 200d, exp: 10, stage: 1), T0 + 5000);

        Assert.IsTrue(next.hasBase);
        Assert.AreEqual(200d, next.maxEarnedGold);
        Assert.AreEqual(T0 + 5000, next.maxEarnedGoldAt);
        Assert.AreEqual(50d, next.maxEarnedExp, "경험치는 줄었으니 그대로");
        Assert.AreEqual(T0, next.maxEarnedExpAt, "그 시각도 그대로(늘어난 상한이 줄지 않는다)");
        Assert.AreEqual(2, next.maxStage, "닿은 가장 높은 스테이지");
        Assert.AreEqual(100d, b.maxEarnedGold, "넘긴 기준은 그대로");
    }

    [Test]
    public void AClockGoingBackwards_CountsNoElapsedTime()
    {
        FakeServerCheckBase b = check.Raise(null, Save(gold: 500d), T0);
        long earlier = T0 - 3_600_000;
        double cap = GoldCap(b, 1, earlier, kit.CheckRules);

        Assert.AreEqual(GoldCap(b, 1, T0, kit.CheckRules), cap, "경과 0: 여유만큼");
        Assert.IsNull(check.FindRejection(b, Save(gold: cap), earlier));
        Assert.IsNotNull(check.FindRejection(b, Save(gold: NextUp(cap)), earlier));
    }

    [Test]
    public void TheRewardPerKill_IsThatOfTheHigherStage_OfTheBaseAndTheSave()
    {
        int last = LastStage;
        long now = T0 + 10_000;
        FakeServerCheckBase lowBase = check.Raise(null, Save(stage: 1), T0);
        FakeServerCheckBase highBase = check.Raise(null, Save(stage: last), T0);
        double cap = GoldCap(highBase, 1, now, kit.CheckRules);

        Assert.IsNull(check.FindRejection(lowBase, Save(gold: cap, stage: last), now), "세이브의 스테이지");
        Assert.IsNull(check.FindRejection(highBase, Save(gold: cap, stage: 1), now), "기준의 스테이지(낮은 스테이지로 돌아가도)");
        Assert.IsNotNull(check.FindRejection(lowBase, Save(gold: NextUp(cap), stage: last), now));
    }

    [Test]
    public void HugeOrUnrepresentableEarnings_AreRefused()
    {
        FakeServerCheckBase b = check.Raise(null, new PlayerSaveData(), T0);
        Assert.IsNotNull(check.FindRejection(b, Save(gold: double.MaxValue), T0 + 1000));
        Assert.IsNotNull(check.FindRejection(b, Save(gold: double.PositiveInfinity), T0));
        Assert.IsNotNull(check.FindRejection(b, Save(gold: double.NaN), T0));
    }

    // ── 가짜 서버 ──

    // baseNumber: 그 세이브가 이어진 서버 세이브의 번호(8-19). 보관한 세이브 위에 올릴 때는 그 번호여야 기준 번호 비교를 지나 검사에 닿는다.
    private static ServerRequest Upload(string id, PlayerSaveData save, long baseNumber = 0) =>
        new ServerRequest(id, ServerRequestKind.UploadSave, saveJson: Json(save), baseSaveNumber: baseNumber);

    private ServerResponse Call(FakeGameServer server, ServerRequest request)
    {
        (ServerResponse response, bool failed) = kit.Call(server, request);
        Assert.IsFalse(failed);
        Assert.IsNotNull(response, $"{request}의 응답이 없다");
        return response;
    }

    private string SaveFilePath => Path.Combine(kit.Folder, FakeServerDatabase.SaveFileName);

    [Test]
    // 받지 않은 세이브는 거절 기록에만 남는다(8-20). 지금 세이브·기록·기준은 그대로다.
    public void Rejected_AnswersWithTheLastKeptSave_AndOnlyRecordsTheRejection()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(Call(server, Upload("a", Save(gold: 10d))).accepted);
        FakeServerSaveRecord before = server.CreateSaveSnapshot();

        ServerResponse rejected = Call(server, Upload("b", Save(gold: Impossible), baseNumber: 1));

        Assert.IsFalse(rejected.accepted);
        Assert.AreEqual(ServerRejectReason.ProgressRejected, rejected.reason);
        Assert.AreEqual(1, rejected.saveNumber, "지금 보관한 번호");
        Assert.AreEqual(Json(Save(gold: 10d)), rejected.serverSaveJson, "마지막으로 받은 세이브 그대로");
        Assert.AreEqual(server.CreateSaveSnapshot().savedAt, rejected.serverSavedAt, "그것을 받은 서버 시각");
        Assert.IsTrue(rejected.hasState, "다른 응답처럼 서버 소유 상태가 실린다");

        FakeServerSaveRecord after = server.CreateSaveSnapshot();
        Assert.AreEqual(1, after.rejected.Length);
        Assert.AreEqual(Json(Save(gold: Impossible)), after.rejected[0].saveJson, "받지 않은 세이브 그대로");
        after.rejected = before.rejected;
        Assert.AreEqual(JsonUtility.ToJson(before), JsonUtility.ToJson(after), "세이브·기록·기준 그대로");
        Assert.AreEqual(ServerRejectReason.ProgressRejected, Call(server, Upload("b", Save(gold: Impossible), baseNumber: 1)).reason, "같은 ID는 같은 답");
    }

    [Test]
    public void Rejected_WithNothingKept_IsInvalidSave()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(server.TryRaiseCheckBase(Save(gold: 10d), out string error), error);
        Assert.IsFalse(server.CreateSaveSnapshot().hasSave);

        ServerResponse response = Call(server, Upload("a", Save(gold: Impossible)));

        Assert.AreEqual(ServerRejectReason.InvalidSave, response.reason, "되돌릴 세이브가 없다");
        Assert.AreEqual("", response.serverSaveJson);
    }

    [Test]
    public void Accepted_RaisesTheBase_WhichIsKeptInTheFile_AndResetClearsIt()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsFalse(server.CreateSaveSnapshot().checkBase.hasBase, "처음에는 기준이 없다");

        Call(server, Upload("a", Save(gold: 10d, stage: 2)));

        FakeServerCheckBase b = server.CreateSaveSnapshot().checkBase;
        Assert.IsTrue(b.hasBase);
        Assert.AreEqual(10d, b.maxEarnedGold);
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds, b.maxEarnedGoldAt, "받은 서버 시각");
        Assert.AreEqual(2, b.maxStage);
        Assert.AreEqual(JsonUtility.ToJson(b), JsonUtility.ToJson(kit.NewServer().CreateSaveSnapshot().checkBase), "다시 켜도 남는다(파일)");

        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "r.json"), out string error), error);
        Assert.IsFalse(server.CreateSaveSnapshot().checkBase.hasBase, "초기화는 기준도 지운다");
        Assert.IsTrue(Call(server, Upload("b", Save(gold: Impossible))).accepted, "기준이 없으면 범위만 본다");
    }

    // 개발자 도구가 진행도를 크게 바꾸고 기준을 올린 뒤(관리 명령), 그 전에 보낸 옛 세이브가 늦게 도착해도 기준은 내려가지 않아 지금 세이브를 받는다.
    [Test]
    public void ALateOldSave_DoesNotLowerTheBase()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Save(gold: 10d)));
        Assert.AreEqual(ServerRejectReason.ProgressRejected, Call(server, Upload("jump", Save(gold: Impossible), baseNumber: 1)).reason, "관리 명령 없이는 거절");

        kit.Advance(5);
        Assert.IsTrue(server.TryRaiseCheckBase(Save(gold: Impossible), out string error), error);
        Assert.IsTrue(Call(server, Upload("old", Save(gold: 20d), baseNumber: 1)).accepted, "늦게 온 옛 세이브(감소)도 받는다");
        Assert.AreEqual(Impossible, server.CreateSaveSnapshot().checkBase.maxEarnedGold, "기준은 그대로");
        Assert.IsTrue(Call(server, Upload("now", Save(gold: Impossible), baseNumber: 2)).accepted, "지금 세이브");
    }

    [Test]
    public void TheAdminRaise_RefusesOutOfRangeProgress_AndABrokenServer()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsFalse(server.TryRaiseCheckBase(Save(level: 0), out string error));
        StringAssert.Contains("범위", error);
        Assert.IsFalse(server.TryRaiseCheckBase(null, out _));
        Assert.IsFalse(server.CreateSaveSnapshot().checkBase.hasBase, "바꾸지 않았다");

        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(SaveFilePath, "{");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        Assert.IsFalse(kit.NewServer().TryRaiseCheckBase(Save(gold: 1d), out error));
        StringAssert.Contains("고장", error);
    }

    // ── 계정 세이브 형식 v2 ──

    // S1a가 쓴 원문 그대로(v1: 기준 없음).
    [Test]
    public void Format_V1_IsReadAsV2_WithoutABase_AndTheServerTrustsTheNextSave()
    {
        string save1 = Json(Save(gold: 1d)), save2 = Json(Save(gold: 2d));
        string v1 = "{\"version\":1,\"saveNumber\":2,\"hasSave\":true,\"savedAt\":20,\"saveJson\":" + JsonConvert.ToString(save2) +
                    ",\"history\":[{\"saveNumber\":1,\"savedAt\":10,\"saveJson\":" + JsonConvert.ToString(save1) + "}]}";

        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(v1, out FakeServerSaveRecord read, out string error), error);
        Assert.AreEqual(FakeServerSaveFormat.CurrentVersion, read.version);
        Assert.AreEqual(0, read.rejected.Length, "v3의 거절 기록은 빈 목록");
        Assert.AreEqual(2, read.saveNumber);
        Assert.IsTrue(read.hasSave);
        Assert.AreEqual(20, read.savedAt);
        Assert.AreEqual(save2, read.saveJson);
        Assert.AreEqual(1, read.history.Length);
        Assert.AreEqual(save1, read.history[0].saveJson);
        Assert.AreEqual(JsonUtility.ToJson(new FakeServerCheckBase()), JsonUtility.ToJson(read.checkBase), "기준 없음(옛 기록에는 기준을 만들 재료가 없다)");

        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(SaveFilePath, v1);
        FakeGameServer server = kit.NewServer();
        Assert.IsFalse(server.IsBroken);
        Assert.IsTrue(Call(server, Upload("a", Save(gold: Impossible), baseNumber: 2)).accepted, "기준이 없으니 범위만 보고 받는다");
        Assert.AreEqual(Impossible, server.CreateSaveSnapshot().checkBase.maxEarnedGold, "받은 세이브로 기준이 생긴다");
        Assert.AreEqual(FakeServerSaveFormat.CurrentVersion, JObject.Parse(File.ReadAllText(SaveFilePath))["version"].Value<int>(), "다음 쓰기는 지금 형식");
    }

    // v2 → v3(8-20): 거절한 세이브의 목록이 빈 목록으로 생긴다. v3은 그 목록과 항목의 모양을 요구한다.
    [Test]
    public void Format_V2_IsReadAsV3_WithNoRejectedSaves_AndV3RequiresTheList()
    {
        string v2 = V2Head + ",\"checkBase\":{" + GoodBase + "}}";
        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(v2, out FakeServerSaveRecord read, out string error), error);
        Assert.AreEqual(3, read.version);
        Assert.AreEqual(0, read.rejected.Length);
        Assert.AreEqual(1.5d, read.checkBase.maxEarnedGold, "앞 단계의 값은 그대로");

        string v3Head = V2Head.Replace("\"version\":2", "\"version\":3") + ",\"checkBase\":{" + GoodBase + "}";
        string entry = "{\"saveNumber\":1,\"savedAt\":5,\"saveJson\":" + JsonConvert.ToString(Json(Save(gold: 9d))) + "}";
        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(v3Head + ",\"rejected\":[" + entry + "]}", out FakeServerSaveRecord ok, out error), error);
        Assert.AreEqual(1, ok.rejected.Length);

        string[] broken =
        {
            v3Head + "}",
            v3Head + ",\"rejected\":1}",
            v3Head + ",\"rejected\":[1]}",
            v3Head + ",\"rejected\":[" + entry.Replace("\"savedAt\":5", "\"savedAt\":\"5\"") + "]}",
            v3Head + ",\"rejected\":[" + entry.Replace("\"saveNumber\":1", "\"saveNumber\":-1") + "]}",
            v3Head + ",\"rejected\":[" + string.Join(",", System.Linq.Enumerable.Repeat(entry, FakeServerSaveRecord.RejectedCapacity + 1)) + "]}",
        };
        foreach (string text in broken)
            Assert.AreEqual(SaveReadStatus.Corrupt, FakeServerSaveFormat.TryRead(text, out _, out _), text);
    }

    private const string V2Head = "{\"version\":2,\"saveNumber\":0,\"hasSave\":false,\"savedAt\":0,\"saveJson\":\"\",\"history\":[]";
    private const string GoodBase = "\"hasBase\":true,\"maxEarnedGold\":1.5,\"maxEarnedGoldAt\":10,\"maxEarnedExp\":3,\"maxEarnedExpAt\":10,\"maxStage\":2";

    [Test]
    public void Format_V2_RequiresTheBaseInItsShape()
    {
        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(V2Head + ",\"checkBase\":{" + GoodBase + "}}", out FakeServerSaveRecord ok, out string error), error);
        Assert.AreEqual(1.5d, ok.checkBase.maxEarnedGold);
        Assert.AreEqual(2, ok.checkBase.maxStage);

        string[] broken =
        {
            V2Head + "}",
            V2Head + ",\"checkBase\":1}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"hasBase\":true", "\"hasBase\":\"yes\"") + "}}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxEarnedGold\":1.5", "\"maxEarnedGold\":\"1.5\"") + "}}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxEarnedGoldAt\":10", "\"maxEarnedGoldAt\":10.5") + "}}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxEarnedExp\":3,", "") + "}}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxStage\":2", "\"maxStage\":true") + "}}",
            // int를 넘는 값: JsonUtility는 알리지 않고 감아 읽는다(4294967298 → 2, 그럴듯한 값이 된다).
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxStage\":2", "\"maxStage\":4294967298") + "}}",
            V2Head + ",\"checkBase\":{" + GoodBase.Replace("\"maxEarnedGold\":1.5", "\"maxEarnedGold\":-1") + "}}",
        };
        foreach (string text in broken)
            Assert.AreEqual(SaveReadStatus.Corrupt, FakeServerSaveFormat.TryRead(text, out _, out _), text);
    }

    [Test]
    public void Format_RejectsUnusableBaseValues()
    {
        var good = new FakeServerSaveRecord();
        Assert.IsNull(FakeServerSaveFormat.FindValueError(good));

        var changes = new Action<FakeServerCheckBase>[]
        {
            b => b.maxEarnedGold = -1d,
            b => b.maxEarnedGold = double.NaN,
            b => b.maxEarnedGold = double.PositiveInfinity,
            b => b.maxEarnedExp = -1d,
            b => b.maxEarnedExp = double.NaN,
            b => b.maxEarnedGoldAt = -1,
            b => b.maxEarnedExpAt = -1,
            b => b.maxStage = -1,
        };
        foreach (Action<FakeServerCheckBase> change in changes)
        {
            FakeServerSaveRecord copy = good.Clone();
            change(copy.checkBase);
            Assert.IsNotNull(FakeServerSaveFormat.FindValueError(copy), JsonUtility.ToJson(copy.checkBase));
        }

        FakeServerSaveRecord missing = good.Clone();
        missing.checkBase = null;
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(missing));
    }

    // ── 끝에서 끝까지 ──

    private void RunUntil(ServerCommandService service, ServerSaveStorage storage, double until)
    {
        while (kit.Now < until)
        {
            kit.Advance(0.02);
            service.Tick();
            storage.Tick();
        }
    }

    [Test]
    public void EndToEnd_ARejectedSave_IsKeptOnTheServer_AndTheServersSaveComesBack()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        var progress = new FakeProgressAccess { Current = Save(gold: 10d) };
        var storage = new ServerSaveStorage(service, progress, () => kit.Now, 30d, new PlayerSaveData(), false, 0);
        try
        {
            storage.Save(Save(gold: 10d));
            RunUntil(service, storage, 1d);
            Assert.AreEqual(1, storage.LastSavedNumber);

            progress.Current = Save(gold: Impossible);
            storage.Save(Save(gold: Impossible));
            RunUntil(service, storage, 31d);

            Assert.AreEqual(1, progress.Restored.Count, "되돌렸다");
            Assert.AreEqual(10d, progress.Restored[0].gold, "서버가 마지막으로 받은 세이브로");
            Assert.AreEqual(1, progress.Notified);
            Assert.AreEqual(1, server.SavedNumber, "서버는 받지 않았다");
            Assert.IsFalse(storage.HasPending);

            FakeServerSaveRecord record = server.CreateSaveSnapshot();
            Assert.AreEqual(1, record.rejected.Length, "받지 않은 세이브는 서버의 계정 기록에 남는다(기기에는 세이브 폴더가 없다)");
            Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(record.rejected[0].saveJson, out PlayerSaveData kept, out string error), error);
            Assert.AreEqual(Impossible, kept.gold, "되돌리기 전의 진행도");
        }
        finally
        {
            service.Dispose();
        }
    }

    // 개발자 도구의 골드 더하기는 기준을 올리고 곧 올리므로 되돌려지지 않는다. 같은 크기를 도구 없이 더하면(기준 그대로) 거절돼 되돌려진다.
    [Test]
    public void DevTools_ThatChangeProgress_RaiseTheBase_SoTheirSaveIsTaken()
    {
        FakeGameServer server = kit.NewServer();
        ServerCommandService service = kit.NewService(server, kit.NewState());
        Game game = NewGame(new PlayerSaveData());
        var restorer = new FakeProgressAccess();
        var storage = new ServerSaveStorage(service, restorer, () => kit.Now, 30d, new PlayerSaveData(), false, 0);
        var commands = new DevCommands(game, new DevBackupStore(Path.Combine(kit.Folder, "dev")), service, server, storage);
        try
        {
            storage.RequestUpload(game.CreateSaveData());
            RunUntil(service, storage, 0.1);
            Assert.AreEqual(1, storage.LastSavedNumber, "시작의 올리기가 기준을 만든다");

            for (int i = 0; i < 4; i++) commands.MultiplyGold(); // 1만 → 10만 → 100만 → 1000만
            RunUntil(service, storage, kit.Now + 0.1);
            Assert.AreEqual(2, storage.LastSavedNumber, "간격을 기다리지 않고 올렸고 서버가 받았다");
            CollectionAssert.IsEmpty(restorer.Restored);
            Assert.Greater(EarnedGold(game), 1e6);

            Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(Impossible), 0));
            storage.RequestUpload(game.CreateSaveData());
            RunUntil(service, storage, kit.Now + 0.1);
            Assert.AreEqual(1, restorer.Restored.Count, "기준을 맞추지 않은 증가는 거절 → 되돌리기");
            Assert.AreEqual(2, storage.LastSavedNumber);
        }
        finally
        {
            game.Dispose();
            service.Dispose();
        }
    }

    // ── 불변식: 가장 빠른 정상 플레이도 상한의 절반 아래 ──

    private const double PlaySeconds = 600d;

    [TestCase(1)]
    [TestCase(-1)] // 마지막 스테이지
    public void TheFastestPlayTheDataAllows_StaysUnderHalfTheCap(int startStage)
    {
        var errors = new List<string>();
        GameTables tables = HeadlessGame.Load<GameDataAssets>().Prepare(errors);
        Assert.IsNotNull(tables, string.Join("\n", errors));
        ProgressCheckRules real = ProgressCheckRules.From(tables.ServerRules.Settings);

        PlayerSaveData start = TopSave(startStage > 0 ? startStage : LastStage);
        var run = new HeadlessGame(start, challengeBosses: true, record: false);
        try
        {
            int kills = 0;
            string overReward = null;
            run.Game.World.Events.Subscribe(e =>
            {
                if (e.Type != CombatEventType.Died || e.Source.Team != Team.Enemy) return;
                kills++;
                int stage = run.Game.Flow.CurrentStageNumber.Value;
                ProgressLedger.MaxRewardPerKill(data, stage, out double maxGold, out int maxExp);
                if (overReward == null && (e.Gold.ToDouble() > maxGold || e.Exp > maxExp))
                    overReward = $"스테이지 {stage}의 처치 보상 {e.Gold.ToDouble()}/{e.Exp}이(가) 최대 {maxGold}/{maxExp}을(를) 넘음";
            });

            run.RunUntil(PlaySeconds, _ => 1d / 60d);

            Assert.IsNull(overReward);
            Assert.Greater(kills, 0, "처치가 있어야 잰 것이다");
            double rate = kills / run.Now;
            Assert.LessOrEqual(rate, real.MaxKillsPerSecond / 2d,
                $"초당 처치 {rate:0.###}가 상한 {real.MaxKillsPerSecond}의 절반을 넘는다: 엑셀 ServerRuleDatabase의 maxKillsPerSecond를 올린다");

            var strict = new ProgressCheck(data, new ProgressCheckRules(real.MaxKillsPerSecond / 2d, 0d));
            FakeServerCheckBase b = strict.Raise(null, start, 0L);
            Assert.IsNull(strict.FindRejection(b, run.Game.CreateSaveData(), (long)(run.Now * 1000d)), "절반의 상한, 여유 0으로도 받는다");
        }
        finally
        {
            run.Game.Dispose();
        }
    }
}
