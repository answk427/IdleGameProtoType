using System;
using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

// 스킬 탭(장착 슬롯 바) Presenter: 진짜 PlayerStats + 가짜 View.
// - 슬롯은 장착 슬롯 상태로 그린다(캐릭터를 거치지 않는다). 장착이 바뀌거나 진행도를 바꾸면 따라온다.
// - 쿨다운은 Tick에서 슬롯마다 그 슬롯의 스킬 id로 묻는다(아이콘과 같은 상태에서 나온다: 플레이어 전투가 장착을 먼저 맞췄는지와
//   무관, 구조 점검 C3). 슬롯 탭은 스킬 사용 요청, 관리 버튼은 스킬 관리 창 열기.
[TestFixture]
public class SkillTabPresenterTests
{
    private sealed class FakeView : ISkillTabView
    {
        public int SlotCount;
        public readonly Dictionary<int, Sprite> Icons = new Dictionary<int, Sprite>(); // 없으면 빈 슬롯
        public readonly Dictionary<int, float> Cooldowns = new Dictionary<int, float>();

        public event Action<int> SlotTapped;
        public event Action ManageTapped;

        public void SetSlotCount(int count) => SlotCount = count;
        public void ShowSlotSkill(int slot, Sprite icon) => Icons[slot] = icon;
        public void ClearSlot(int slot) => Icons.Remove(slot);
        public void SetSlotCooldown(int slot, float ratio) => Cooldowns[slot] = ratio;
        public readonly List<bool> ManageBadge = new List<bool>();
        public void SetManageBadge(bool visible) => ManageBadge.Add(visible);

        public void TapSlot(int slot) => SlotTapped?.Invoke(slot);
        public void TapManage() => ManageTapped?.Invoke();
        public bool HasListeners => SlotTapped != null || ManageTapped != null;
    }

    private PlayerStatDatabase statDatabase;
    private PlayerUpgradeDatabase upgrades;
    private BalanceDatabase balance;
    private PlayerStats stats;
    private FakeView view;
    private SkillTabPresenter presenter;
    private readonly List<Texture2D> textures = new List<Texture2D>();
    private readonly List<Sprite> sprites = new List<Sprite>();
    private SkillEntry fireball, heal;
    private readonly List<int> requested = new List<int>();
    private int manageOpened;

    [SetUp]
    public void SetUp()
    {
        statDatabase = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        statDatabase.ReplaceRows(new[] { JsonConvert.DeserializeObject<PlayerStatData>(
            "{\"level\":1,\"requiredExp\":100,\"baseMaxHp\":100,\"baseAttackDamage\":10,\"baseAttackInterval\":1.0}") });
        upgrades = TestTables.Upgrades();
        balance = TestTables.Balance();
        stats = new PlayerStats();
        stats.Initialize(statDatabase, upgrades, balance);

        fireball = TestSkills.CreateEntry(id: 1);
        fireball.icon = MakeSprite();
        heal = TestSkills.CreateEntry(id: 2, effectType: SkillEffectType.Heal);
        heal.icon = MakeSprite();

        // 배운 스킬 1, 2. 슬롯 0 = 1, 슬롯 2 = 2.
        stats.LoadSave(new PlayerStatsSaveData
        {
            learnedSkillIds = new List<int> { 1, 2 },
            equippedSkillSlotIds = new[] { 1, -1, 2, -1, -1 },
        });

        view = new FakeView();
        requested.Clear();
        manageOpened = 0;
    }

    [TearDown]
    public void TearDown()
    {
        presenter?.Dispose();
        presenter = null;
        foreach (Sprite sprite in sprites) Object.DestroyImmediate(sprite);
        foreach (Texture2D texture in textures) Object.DestroyImmediate(texture);
        sprites.Clear();
        textures.Clear();
        Object.DestroyImmediate(statDatabase);
        Object.DestroyImmediate(upgrades);
        Object.DestroyImmediate(balance);
    }

    private Sprite MakeSprite()
    {
        var texture = new Texture2D(2, 2);
        textures.Add(texture);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero);
        sprites.Add(sprite);
        return sprite;
    }

    private void Bind(Func<int, float> cooldown = null) =>
        presenter = new SkillTabPresenter(view, stats, new[] { fireball, heal }, cooldown ?? (_ => 0f),
            requested.Add, () => manageOpened++);

    [Test]
    public void Bind_DrawsEquippedSlots()
    {
        Bind();

        Assert.AreEqual(PlayerStatsSaveData.SkillSlotCount, view.SlotCount);
        Assert.AreSame(fireball.icon, view.Icons[0]);
        Assert.AreSame(heal.icon, view.Icons[2]);
        Assert.IsFalse(view.Icons.ContainsKey(1), "빈 슬롯");
        Assert.AreEqual(2, view.Icons.Count);
    }

    [Test]
    public void EquipChange_Redraws()
    {
        Bind();

        stats.EquipSkill(2, 4); // 슬롯 2에 있던 스킬을 4로 옮긴다
        stats.UnequipSkill(0);

        Assert.AreSame(heal.icon, view.Icons[4]);
        Assert.IsFalse(view.Icons.ContainsKey(2), "옮겨 간 자리는 빈다");
        Assert.IsFalse(view.Icons.ContainsKey(0));
    }

    [Test]
    public void ApplyingOtherProgress_Redraws()
    {
        Bind();
        stats.LoadSave(new PlayerStatsSaveData
        {
            learnedSkillIds = new List<int> { 1 },
            equippedSkillSlotIds = new[] { -1, -1, -1, 1, -1 },
        });

        CollectionAssert.AreEquivalent(new[] { 3 }, view.Icons.Keys);
    }

    [Test]
    public void UnknownSkillInSlot_ShowsEmpty()
    {
        stats.LoadSave(new PlayerStatsSaveData
        {
            learnedSkillIds = new List<int> { 99 },
            equippedSkillSlotIds = new[] { 99, -1, -1, -1, -1 },
        });
        Bind();

        Assert.IsEmpty(view.Icons, "데이터에 없는 스킬은 빈 슬롯으로 보인다");
    }

    // 쿨다운 함수는 스킬 id만 안다(플레이어 전투 없음). 빈 슬롯은 묻지 않고 0.
    private readonly List<int> askedIds = new List<int>();
    private float CooldownOf(int skillId)
    {
        askedIds.Add(skillId);
        return skillId == 1 ? 0.25f : skillId == 2 ? 0.75f : 0f;
    }

    [Test]
    public void Tick_ShowsTheCooldownOfTheSkillInEachSlot()
    {
        askedIds.Clear();
        Bind(CooldownOf);
        presenter.Tick();

        Assert.AreEqual(PlayerStatsSaveData.SkillSlotCount, view.Cooldowns.Count);
        CollectionAssert.AreEqual(new[] { 0.25f, 0f, 0.75f, 0f, 0f }, new[] { view.Cooldowns[0], view.Cooldowns[1], view.Cooldowns[2], view.Cooldowns[3], view.Cooldowns[4] });
        CollectionAssert.AreEquivalent(new[] { 1, 2 }, askedIds, "빈 슬롯은 묻지 않는다");
    }

    // C3: 장착이 바뀐 직후의 Tick은 옮겨 간 슬롯에 그 스킬의 쿨다운을 그린다. 장착을 맞추는 쪽(플레이어 전투)이 없어도 맞다:
    // 화면이 보는 슬롯 → 스킬은 진행도의 상태 하나이고, 쿨다운은 스킬 id에 붙어 있다.
    [Test]
    public void Tick_AfterEquipChange_FollowsTheSkill_WithoutAnyCombatSide()
    {
        Bind(CooldownOf);
        stats.EquipSkill(2, 4); // 슬롯 2의 스킬 2를 4로
        presenter.Tick();

        Assert.AreEqual(0.75f, view.Cooldowns[4], "옮겨 간 슬롯에 같은 스킬의 쿨다운");
        Assert.AreEqual(0f, view.Cooldowns[2], "비운 슬롯은 0");
        Assert.AreEqual(0.25f, view.Cooldowns[0]);
    }

    [Test]
    public void Taps_BecomeRequests()
    {
        Bind();

        view.TapSlot(2);
        view.TapSlot(1); // 빈 슬롯도 요청은 보낸다(쓸 스킬이 없으면 캐릭터가 무시한다)
        view.TapManage();

        CollectionAssert.AreEqual(new[] { 2, 1 }, requested);
        Assert.AreEqual(1, manageOpened);
    }

    [Test]
    public void Dispose_StopsFollowingAndListening()
    {
        Bind();
        presenter.Dispose();

        stats.UnequipSkill(0);
        view.TapSlot(0);

        Assert.AreSame(fireball.icon, view.Icons[0], "닫힌 뒤의 변경은 그리지 않는다");
        Assert.IsEmpty(requested);
        Assert.IsFalse(view.HasListeners);
        presenter = null;
    }
}
