using System;
using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json;
using UnityEngine;

// 보유 효과 → 전투 능력치(docs/SERVER_DESIGN.md 8-7, 8-11 "능력치"):
// - 보유 효과가 0이면(서버 상태가 없음, 장비 없음, 표에 없는 장비) 능력치가 보유 효과가 생기기 전과 비트 단위로 같다(x + 0.0 = x).
//   극단값(아주 큰 기본값, 소수 증가량, 큰 업그레이드 단계)으로 본다.
// - 보유 효과가 있으면 실제 = 레벨 기본 + 업그레이드 + 보유 효과이고, 미리보기(PreviewUpgrade)도 같은 함수라 산 뒤의 실제와 같다.
// - 씬 없는 실행(실제 데이터)에서도 보유 효과 0의 기록이 그대로다(전투 기준선).
[TestFixture]
public class EquipmentBonusStatsTests
{
    private PlayerStatDatabase statDatabase;
    private PlayerUpgradeDatabase upgrades;
    private BalanceDatabase balance;
    private TestServer kit;

    private static PlayerStatData Level(int level, int baseMaxHp, int baseAttack, float interval) =>
        JsonConvert.DeserializeObject<PlayerStatData>(
            $"{{\"level\":{level},\"requiredExp\":100,\"baseMaxHp\":{baseMaxHp},\"baseAttackDamage\":{baseAttack},\"baseAttackInterval\":{interval.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}}}");

    [SetUp]
    public void SetUp()
    {
        statDatabase = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        statDatabase.ReplaceRows(new[] { Level(1, 50, 10, 1.0f), Level(2, int.MaxValue, int.MaxValue - 7, 0.73f) });
        upgrades = TestTables.Upgrades(hp: (20.3f, 50, 1.15f), attack: (3.7f, 80, 1.18f), attackSpeed: (0.013f, 80, 1.18f));
        balance = TestTables.Balance(minAttackInterval: 0.1f);
        kit = new TestServer();
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(statDatabase);
        UnityEngine.Object.DestroyImmediate(upgrades);
        UnityEngine.Object.DestroyImmediate(balance);
        kit.Dispose();
    }

    private GameSession Session(IReadOnlyReactiveProperty<EquipmentBonus> bonus, PlayerStatsSaveData save)
    {
        var session = new GameSession(statDatabase, upgrades, balance, equipmentBonus: bonus);
        session.Apply(new PlayerSaveData { stats = save });
        return session;
    }

    private static IEnumerable<PlayerStatsSaveData> Saves()
    {
        foreach (int level in new[] { 1, 2 })
        foreach (int up in new[] { 0, 1, 7, 123_457, 1_000_000_000 })
            yield return new PlayerStatsSaveData { level = level, hpUpgradeLevel = up, attackUpgradeLevel = up / 3, attackSpeedUpgradeLevel = up % 50 };
    }

    private static void AssertBitwiseEqual(PlayerCombatStats expected, PlayerCombatStats actual, string context)
    {
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.MaxHp.ToDouble()), BitConverter.DoubleToInt64Bits(actual.MaxHp.ToDouble()), $"최대 HP {context}");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.AttackDamage.ToDouble()), BitConverter.DoubleToInt64Bits(actual.AttackDamage.ToDouble()), $"공격력 {context}");
        Assert.AreEqual(BitConverter.SingleToInt32Bits(expected.AttackInterval), BitConverter.SingleToInt32Bits(actual.AttackInterval), $"공격 간격 {context}");
    }

    [Test]
    public void ZeroBonus_IsBitwiseTheSameAsNoBonusSource()
    {
        ServerOwnedState noEquipment = kit.NewState();
        noEquipment.ApplyInitial(new ServerStateData { revision = 1, gems = 5000, equipment = new OwnedEquipmentData[0] });
        ServerOwnedState unknownEquipment = kit.NewState();
        unknownEquipment.ApplyInitial(new ServerStateData { revision = 1, equipment = new[] { new OwnedEquipmentData(999, 50) } });

        foreach (PlayerStatsSaveData save in Saves())
        {
            string context = $"(레벨 {save.level}, 업그레이드 {save.hpUpgradeLevel})";
            PlayerCombatStats before = Session(null, save).Stats.CombatStats.Value;
            AssertBitwiseEqual(before, Session(new ReactiveProperty<EquipmentBonus>(EquipmentBonus.None), save).Stats.CombatStats.Value, context + " 효과 0");
            AssertBitwiseEqual(before, Session(kit.NewState().EquipmentBonus, save).Stats.CombatStats.Value, context + " 서버 상태 없음");
            AssertBitwiseEqual(before, Session(noEquipment.EquipmentBonus, save).Stats.CombatStats.Value, context + " 장비 없음");
            AssertBitwiseEqual(before, Session(unknownEquipment.EquipmentBonus, save).Stats.CombatStats.Value, context + " 표에 없는 장비");
        }
    }

    [Test]
    public void Bonus_IsAddedLast_AndPreviewMatchesTheActualAfterBuying()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyInitial(new ServerStateData { revision = 1, equipment = new[] { new OwnedEquipmentData(1, 3), new OwnedEquipmentData(2, 2) } });
        EquipmentBonus bonus = state.EquipmentBonus.Value; // 공격력 30, 최대 HP 200

        foreach (PlayerStatsSaveData save in Saves())
        {
            PlayerCombatStats plain = Session(null, save).Stats.CombatStats.Value;
            GameSession session = Session(state.EquipmentBonus, save);
            PlayerCombatStats withBonus = session.Stats.CombatStats.Value;

            Assert.AreEqual(plain.MaxHp.ToDouble() + bonus.MaxHp.ToDouble(), withBonus.MaxHp.ToDouble(), "최대 HP = (기본 + 업그레이드) + 보유 효과");
            Assert.AreEqual(plain.AttackDamage.ToDouble() + bonus.Attack.ToDouble(), withBonus.AttackDamage.ToDouble());
            Assert.AreEqual(plain.AttackInterval, withBonus.AttackInterval, "장비는 공격 간격을 바꾸지 않는다");

            foreach (UpgradeStatType type in (UpgradeStatType[])Enum.GetValues(typeof(UpgradeStatType)))
            {
                GameSession buying = Session(state.EquipmentBonus, save);
                PlayerCombatStats preview = buying.Stats.PreviewUpgrade(type);
                buying.Stats.Upgrade(type);
                AssertBitwiseEqual(preview, buying.Stats.CombatStats.Value, $"{type} 미리보기 = 산 뒤");
            }
        }
    }

    [Test]
    public void BonusChange_UpdatesCombatStats_Once()
    {
        ServerOwnedState state = kit.NewState();
        GameSession session = Session(state.EquipmentBonus, new PlayerStatsSaveData());
        var seen = new List<PlayerCombatStats>();
        bool initial = true;
        session.Stats.CombatStats.Subscribe(s => { if (!initial) seen.Add(s); });
        initial = false;

        state.ApplyResponse(new ServerStateData { revision = 1, equipment = new[] { new OwnedEquipmentData(2, 1) } });
        state.ApplyResponse(new ServerStateData { revision = 2, gems = 10, equipment = new[] { new OwnedEquipmentData(2, 1) } }); // 장비 그대로

        Assert.AreEqual(1, seen.Count);
        Assert.AreEqual(50 + 100, seen[0].MaxHp.ToDouble());
    }

    // 실제 데이터의 씬 없는 실행: 보유 효과 0이면 기록이 서버 상태가 없을 때와 같고, 효과가 있으면 달라진다.
    [Test]
    public void Headless_ZeroBonusKeepsTheRecord_RealBonusChangesIt()
    {
        PlayerSaveData Save() => new PlayerSaveData
        {
            stats = new PlayerStatsSaveData { level = 5, hpUpgradeLevel = 3, attackUpgradeLevel = 3, learnedSkillIds = new List<int> { 1 }, equippedSkillSlotIds = new[] { 1, -1, -1, -1, -1 } },
        };
        string Run(ServerStateData server, out HeadlessGame game)
        {
            game = new HeadlessGame(Save(), challengeBosses: true, serverState: server);
            game.RunUntil(60.0, _ => 1d / 30d);
            return game.LogBefore(60.0);
        }

        string baseline = Run(null, out HeadlessGame plain);
        Assert.AreEqual(baseline, Run(new ServerStateData { revision = 3, gems = 9000, equipment = new OwnedEquipmentData[0] }, out _), "장비 없음");
        Assert.AreEqual(baseline, Run(new ServerStateData { revision = 3, equipment = new[] { new OwnedEquipmentData(-12345, 9) } }, out _), "표에 없는 장비");

        EquipmentDatabase table = plain.Game.Data.Equipment;
        var all = new List<OwnedEquipmentData>();
        foreach (EquipmentData e in table.Entries) all.Add(new OwnedEquipmentData(e.Id, 5));
        string boosted = Run(new ServerStateData { revision = 3, equipment = all.ToArray() }, out HeadlessGame strong);

        Assert.AreNotEqual(baseline, boosted);
        Assert.Greater(strong.Game.Session.Stats.CombatStats.Value.MaxHp.ToDouble(), plain.Game.Session.Stats.CombatStats.Value.MaxHp.ToDouble());
        Assert.Greater(strong.Game.Session.Stats.CombatStats.Value.AttackDamage.ToDouble(), plain.Game.Session.Stats.CombatStats.Value.AttackDamage.ToDouble());
    }
}
