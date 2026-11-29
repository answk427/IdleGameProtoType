using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json;
using UnityEngine;

// 플레이어 HUD Presenter(docs/COMBAT_ARCHITECTURE.md 10-10): 가짜 View로 표시 규칙을 본다.
// 진행도·HP·골드를 따라가고(진행도 교체 포함), 경험치 막대를 0~1로 자르고, 보스전 남은 시간은 제한이 있을 때만,
// 글자는 보이는 초가 바뀔 때만 만든다.
[TestFixture]
public class PlayerHudPresenterTests
{
    private sealed class FakeView : IPlayerHudView
    {
        public bool Visible;
        public float HpRatio, ExpRatio;
        public string HpText, Level, Gold, TimerText;
        public bool TimerVisible, TimerUrgent;
        public int TimerCalls;
        public int UrgentSeconds = 10; // 강조 기준(실제 HUD는 View의 직렬화 필드)

        public int BossTimerUrgentSeconds => UrgentSeconds;

        public void SetVisible(bool visible) => Visible = visible;
        public void SetHp(float ratio, string text) { HpRatio = ratio; HpText = text; }
        public void SetExp(float ratio) => ExpRatio = ratio;
        public void SetLevel(string text) => Level = text;
        public void SetGold(string text) => Gold = text;

        public void SetBossTimer(bool visible, string text, bool urgent)
        {
            TimerCalls++;
            TimerVisible = visible;
            TimerText = text;
            TimerUrgent = urgent;
        }
    }

    private PlayerStatDatabase statDatabase;
    private PlayerUpgradeDatabase upgrades;
    private BalanceDatabase balance;
    private PlayerStats stats;
    private GoldWallet wallet;
    private ReactiveProperty<HpState> hp;
    private FakeView view;
    private double deadline;
    private double now;

    private static PlayerStatData MakeLevel(int level, int requiredExp) =>
        JsonConvert.DeserializeObject<PlayerStatData>(
            $"{{\"level\":{level},\"requiredExp\":{requiredExp},\"baseMaxHp\":100,\"baseAttackDamage\":10,\"baseAttackInterval\":1.0}}");

    [SetUp]
    public void SetUp()
    {
        statDatabase = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        statDatabase.ReplaceRows(new[]
        {
            MakeLevel(1, 100),
            MakeLevel(2, 200),
            MakeLevel(3, 300),
        });
        upgrades = TestTables.Upgrades();
        balance = TestTables.Balance();

        stats = new PlayerStats();
        stats.Initialize(statDatabase, upgrades, balance);
        wallet = new GoldWallet();
        hp = new ReactiveProperty<HpState>(new HpState((GameNumber)80, (GameNumber)100));
        view = new FakeView();
        deadline = double.PositiveInfinity;
        now = 0.0;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(statDatabase);
        Object.DestroyImmediate(upgrades);
        Object.DestroyImmediate(balance);
    }

    private PlayerHudPresenter Bind() => new PlayerHudPresenter(view, stats, wallet.Gold, hp, () => deadline, () => now, TestText.Real);

    [Test]
    public void Bind_DrawsCurrentValues_AndShowsHud()
    {
        wallet.AddGold((GameNumber)1500);
        Bind();

        Assert.IsTrue(view.Visible);
        Assert.AreEqual("Lv.1", view.Level);
        Assert.AreEqual(NumberFormatUtility.Format((GameNumber)1500), view.Gold);
        Assert.AreEqual(0.8f, view.HpRatio, 1e-6f);
        Assert.AreEqual($"{NumberFormatUtility.Format((GameNumber)80)} / {NumberFormatUtility.Format((GameNumber)100)}", view.HpText);
        Assert.AreEqual(0f, view.ExpRatio);
        Assert.IsFalse(view.TimerVisible, "처음에는 보스 시간이 숨겨져 있다");
    }

    [Test]
    public void FollowsProgress_IncludingWholeReplace()
    {
        Bind();

        stats.AddExp(50);
        Assert.AreEqual(0.5f, view.ExpRatio, 1e-6f);

        stats.LoadSave(new PlayerStatsSaveData { level = 3, currentExp = 30 });
        wallet.LoadGold((GameNumber)9e12);
        hp.Value = new HpState((GameNumber)0, (GameNumber)100);

        Assert.AreEqual("Lv.3", view.Level);
        Assert.AreEqual(1f, view.ExpRatio, "최대 레벨이면 가득");
        Assert.AreEqual(NumberFormatUtility.Format((GameNumber)9e12), view.Gold);
        Assert.AreEqual(0f, view.HpRatio);
    }

    [TestCase(150, 100, false, 1f)]   // 수동 레벨업이라 필요량을 넘어 머문다
    [TestCase(50, 100, false, 0.5f)]
    [TestCase(0, 100, false, 0f)]
    [TestCase(-5, 100, false, 0f)]
    [TestCase(10, 0, false, 1f)]      // 필요량 0(데이터 오류)
    [TestCase(5, 100, true, 1f)]      // 최대 레벨
    public void ExpRatio_IsClampedToZeroOne(int exp, int required, bool isMaxLevel, float expected)
    {
        Assert.AreEqual(expected, PlayerHudPresenter.ExpRatio(exp, required, isMaxLevel), 1e-6f);
    }

    [Test]
    public void BossTimer_HiddenWithoutLimit_AndNoRedrawEachFrame()
    {
        PlayerHudPresenter presenter = Bind();
        int callsAfterBind = view.TimerCalls;

        for (int i = 0; i < 100; i++) presenter.Tick();

        Assert.IsFalse(view.TimerVisible);
        Assert.AreEqual(callsAfterBind, view.TimerCalls, "제한이 없으면 매 프레임 다시 그리지 않는다");
    }

    [Test]
    public void BossTimer_ShowsCeilSeconds_RedrawsOnlyWhenSecondChanges_AndTurnsUrgent()
    {
        PlayerHudPresenter presenter = Bind();
        deadline = 100.0;

        now = 73.7; // 26.3초 남음 → 0:27
        presenter.Tick();
        Assert.IsTrue(view.TimerVisible);
        Assert.AreEqual("보스 0:27", view.TimerText);
        Assert.IsFalse(view.TimerUrgent);
        int calls = view.TimerCalls;

        now = 73.9; // 아직 27초
        presenter.Tick();
        Assert.AreEqual(calls, view.TimerCalls, "보이는 초가 같으면 다시 그리지 않는다");

        now = 90.0; // 10초 = View의 기준 → 강조
        presenter.Tick();
        Assert.AreEqual("보스 0:10", view.TimerText);
        Assert.IsTrue(view.TimerUrgent);

        now = 105.0; // 지남 → 0:00
        presenter.Tick();
        Assert.AreEqual("보스 0:00", view.TimerText);

        deadline = double.PositiveInfinity; // 보스전이 끝남
        presenter.Tick();
        Assert.IsFalse(view.TimerVisible);
    }

    // 강조 기준은 View(HUD)의 연출 값이다. Presenter는 그 값으로만 판정한다(경계 포함, 0이면 끝난 때만).
    [TestCase(3, 4.0, false)]
    [TestCase(3, 3.0, true)]
    [TestCase(3, 2.1, true)]
    [TestCase(0, 0.5, false)]
    [TestCase(0, 0.0, true)]
    public void BossTimer_TurnsUrgentAtTheViewsThreshold(int urgentSeconds, double remaining, bool urgent)
    {
        view.UrgentSeconds = urgentSeconds;
        PlayerHudPresenter presenter = Bind();
        deadline = 100.0;
        now = deadline - remaining;
        presenter.Tick();
        Assert.AreEqual(urgent, view.TimerUrgent, $"남은 {remaining}초, 기준 {urgentSeconds}초");
    }

    [Test]
    public void FormatBossTime_UsesMinutesAndSeconds()
    {
        Assert.AreEqual("보스 1:15", PlayerHudPresenter.FormatBossTime(TestText.Real, 75));
        Assert.AreEqual("보스 0:05", PlayerHudPresenter.FormatBossTime(TestText.Real, 5));
        Assert.AreEqual("보스 10:00", PlayerHudPresenter.FormatBossTime(TestText.Real, 600));
    }

    [Test]
    public void Dispose_StopsFollowing()
    {
        PlayerHudPresenter presenter = Bind();
        presenter.Dispose();

        stats.LoadSave(new PlayerStatsSaveData { level = 2 });

        Assert.AreEqual("Lv.1", view.Level);
    }
}
