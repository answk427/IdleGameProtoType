using System;
using System.Collections.Generic;
using NUnit.Framework;

// 씬 없이 실제 게임 데이터로 돌리는 검증(docs/COMBAT_ARCHITECTURE.md 5절 "5단계 후 테스트로", 11절 5-B, R7).
// 예전에는 에디터 플레이에서 Time.captureDeltaTime으로 재던 것들이다. 지금 수치가 아니라 불변식을 본다:
// - 프레임 길이(30fps, 120fps, 렉 섞기)가 전투·흐름의 결과를 바꾸지 않는다(R1).
// - 원래의 정지 재현 시드 1~3(긴 프레임이 섞임)에서 1500초 동안 진행이 멈추지 않는다(R4, docs/COMBAT_DESIGN.md).
// 뷰·애니메이터·이펙트가 하나도 없으니, 이 결과는 연출과 무관하다(R3).
[TestFixture]
public class HeadlessGameTests
{
    // 보스까지 깨며 스테이지를 넘어가는 세이브(사본 플레이 기준선과 같은 것).
    private static PlayerSaveData Strong() => new PlayerSaveData
    {
        stats = new PlayerStatsSaveData
        {
            level = 10, hpUpgradeLevel = 10, attackUpgradeLevel = 10, attackSpeedUpgradeLevel = 5,
            learnedSkillIds = new List<int> { 1, 6 }, equippedSkillSlotIds = new[] { 1, 6, -1, -1, -1 },
        },
        currentStageNumber = 1,
    };

    // 정지를 처음 재현한 세이브(docs/TODO.md "전투"의 재현법).
    private static PlayerSaveData StallRepro() => new PlayerSaveData
    {
        stats = new PlayerStatsSaveData
        {
            level = 1, learnedSkillIds = new List<int> { 1 }, equippedSkillSlotIds = new[] { -1, -1, 1, -1, -1 },
        },
        currentStageNumber = 1,
    };

    // 재현법의 프레임: 1/30초, 100번에 한 번 1/3초(float 값 그대로).
    private static Func<int, double> LagFrames(int seed)
    {
        var random = new Random(seed);
        return _ => random.Next(100) == 0 ? 1f / 3f : 1f / 30f;
    }

    [Test]
    public void FrameLength_DoesNotChangeTheBattleOrTheFlow()
    {
        const double seconds = 90.0;
        string Run(Func<int, double> frames)
        {
            var game = new HeadlessGame(Strong(), challengeBosses: true);
            game.RunUntil(seconds, frames);
            Assert.Greater(game.Kills, 5, "전투가 실제로 일어났다");
            return game.LogBefore(seconds);
        }

        string fps30 = Run(_ => 1f / 30f);
        string fps120 = Run(_ => 1f / 120f);
        string lag = Run(LagFrames(1));

        StringAssert.Contains("S ", fps30, "스테이지 입장(보스 처치 후 전환)까지 들어 있다");
        Assert.AreEqual(fps30, fps120);
        Assert.AreEqual(fps30, lag);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void OriginalStallSeeds_NeverStop_For1500Seconds(int seed)
    {
        const double seconds = 1500.0;
        const double maxGap = 40.0; // 재현법의 판정: 게임 시간 40초 동안 처치가 없으면 정지
        var game = new HeadlessGame(StallRepro(), challengeBosses: false, record: false);

        game.RunUntil(seconds, LagFrames(seed));

        Assert.Greater(game.Kills, 100);
        double previous = 0.0;
        foreach (double t in game.KillTimes)
        {
            Assert.That(t - previous, Is.LessThanOrEqualTo(maxGap), $"{previous:0.00}초 뒤 {t - previous:0.00}초 동안 처치가 없다");
            previous = t;
        }
        Assert.That(seconds - previous, Is.LessThanOrEqualTo(maxGap), "끝까지 진행했다");
    }

    // 적 풀의 장부(꺼낸 전투원 수)가 늘 월드의 적 수와 같다: 정리할 때 빠짐없이 돌려놓고, 다시 쓴 전투원을 두 번 세지 않는다
    // (docs/COMBAT_ARCHITECTURE.md 12절 D44). 보스와 스테이지 전환(풀 비우기)이 들어가도록 강한 세이브로 렉 섞기 300초.
    [Test]
    public void EnemyRoster_AlwaysMatchesTheWorld()
    {
        var game = new HeadlessGame(Strong(), challengeBosses: true, record: false);
        Func<int, double> frames = LagFrames(2);
        int cleared = 0, restarted = 0;
        game.Game.Flow.StageEntered.Subscribe(e =>
        {
            if (e.Reason == StageEntryReason.Cleared) cleared++;
            else if (e.Reason == StageEntryReason.Defeated) restarted++;
        });

        for (int i = 0; game.Now < 300.0; i++)
        {
            game.Game.Advance(frames(i));
            int enemies = 0;
            foreach (IReadOnlyCombatant c in game.Game.World.Combatants) if (c.Team == Team.Enemy) enemies++;
            Assert.AreEqual(enemies, game.Game.Roster.ActiveCount, $"{game.Now:0.00}초");
        }

        Assert.Greater(game.Kills, 10);
        // 클리어로 다음 스테이지에 들어가 이전 스테이지의 풀을 비우는 일까지 들어갔다. 예전에는 "본 스테이지 번호가 둘 이상"으로 봤는데,
        // 보스전 제한 시간(30초, 2026-11-28)이 생긴 뒤로 이 세이브는 2스테이지 보스에서 같은 스테이지를 다시 하므로(벽) 판정을 사유로 바꿨다.
        Assert.Greater(cleared, 0, "클리어로 다음 스테이지에 들어갔다");
        Assert.Greater(cleared + restarted, 1, "스테이지 전환(다음 또는 다시)이 여러 번 들어갔다");
    }

    // 화면은 쿨다운을 스킬 id로 묻는다(구조 점검 C3). 실제 게임에서 스킬을 쓴 뒤 다른 슬롯으로 옮기거나 풀어도 그 id의 쿨다운이
    // 바뀌지 않는다: 플레이어 전투가 장착을 맞추기 전에 읽어도 뒤에 읽어도 같은 값이라 구독 순서가 상관없다.
    [Test]
    public void SkillCooldownById_DoesNotChange_WhenTheSkillMovesOrIsUnequipped()
    {
        const int skillId = 1; // StallRepro: 슬롯 2에 스킬 1
        var game = new HeadlessGame(StallRepro(), challengeBosses: false, record: false);
        PlayerCombat player = game.Game.Player;

        for (int i = 0; player.GetSkillCooldownRatio(skillId) <= 0f && game.Now < 120.0; i++) game.Game.Advance(1.0 / 30.0);
        float cooling = player.GetSkillCooldownRatio(skillId);
        Assert.Greater(cooling, 0f, "스킬을 한 번 썼다");

        float seenDuringNotification = -1f;
        IDisposable probe = game.Game.Session.Stats.EquippedSlots.Subscribe(_ => seenDuringNotification = player.GetSkillCooldownRatio(skillId));
        seenDuringNotification = -1f; // 구독하는 순간 지금 값이 한 번 온다
        Assert.AreEqual(SkillSlotResult.Success, game.Game.Session.EquipSkill(skillId, 4));
        Assert.AreEqual(cooling, seenDuringNotification, "장착이 바뀌는 알림 안에서 읽어도 같다");
        probe.Dispose();
        Assert.AreEqual(cooling, player.GetSkillCooldownRatio(skillId), "옮겨도 같다");

        Assert.AreEqual(SkillSlotResult.Success, game.Game.Session.UnequipSkill(4));
        Assert.AreEqual(cooling, player.GetSkillCooldownRatio(skillId), "풀어도 같다(시계가 흐르지 않았다)");
        Assert.AreEqual(0f, player.GetSkillCooldownRatio(6), "장착한 적 없는 스킬은 0");
    }
}
