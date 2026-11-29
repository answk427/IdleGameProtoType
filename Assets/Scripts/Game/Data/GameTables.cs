// 준비된 데이터 표 한 벌(docs/COMBAT_ARCHITECTURE.md 12절 D46). GameDataAssets.Prepare가 만든다.
// 게임 쪽은 이것으로 GameData(데이터 행, 전투원의 몸)를, 뷰 쪽은 Presentation(프리팹, 아이콘, VFX, 배경)을 만든다.
// 둘이 같은 표(에디터 플레이에서는 같은 튜닝 사본)를 본다.
public sealed class GameTables
{
    public readonly PlayerStatDatabase PlayerStats;
    public readonly PlayerUpgradeDatabase Upgrades;
    public readonly MonsterDatabase Monsters;
    public readonly StageDatabase Stages;
    public readonly SkillDatabase Skills;
    public readonly CharacterDatabase Characters;
    public readonly ContentUnlockDatabase Unlocks;
    public readonly EquipmentDatabase Equipment; // 4차(가챠): 보유 효과·장비 탭(docs/SERVER_DESIGN.md 8-3)
    public readonly GachaDatabase Gacha;         // 4차(가챠): 뽑기 상품
    public readonly BalanceDatabase Balance;     // 설정 행 하나(성장 곡선, 흐름 시간, 공격 간격 하한)
    // 서버 전용(설정 행 하나: 처음 지급 보석, 무료 보석). GameData에는 없고 조립 지점이 가짜 서버에만 넘긴다(docs/CONFIG_DESIGN.md).
    // 앱·가짜 서버 말고는 읽지 않는다(ArchitectureTests).
    public readonly ServerRuleDatabase ServerRules;
    // 화면 글(현지화 자리, docs/UI_DESIGN.md 10-11). GameData에는 없고 조립 지점이 화면(UIText)에 넘긴다.
    // 화면·조립 지점·데이터 검사 말고는 읽지 않는다(ArchitectureTests).
    public readonly TextDatabase Texts;

    public GameTables(PlayerStatDatabase playerStats, PlayerUpgradeDatabase upgrades, MonsterDatabase monsters, StageDatabase stages,
        SkillDatabase skills, CharacterDatabase characters, ContentUnlockDatabase unlocks,
        EquipmentDatabase equipment, GachaDatabase gacha, BalanceDatabase balance, ServerRuleDatabase serverRules, TextDatabase texts)
    {
        PlayerStats = playerStats;
        Upgrades = upgrades;
        Monsters = monsters;
        Stages = stages;
        Skills = skills;
        Characters = characters;
        Unlocks = unlocks;
        Equipment = equipment;
        Gacha = gacha;
        Balance = balance;
        ServerRules = serverRules;
        Texts = texts;

        upgrades.EnsureLookup();
        monsters.EnsureLookup();
        stages.EnsureLookup();
        skills.EnsureLookup();
        characters.EnsureLookup();
        unlocks.EnsureLookup();
        equipment.EnsureLookup();
        gacha.EnsureLookup();
        balance.EnsureLookup();
        serverRules.EnsureLookup();
        texts.EnsureLookup();
    }
}
