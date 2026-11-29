using System.Collections.Generic;
using UnityEngine;

// 게임이 쓰는 데이터 표 전부를 가리키는 에셋 하나(docs/COMBAT_ARCHITECTURE.md 12절 D46).
// 값의 원천은 엑셀 → 각 데이터베이스 에셋이고, 이 에셋은 그 에셋들을 모아 가리키기만 한다.
// 조립 지점(GameInitializer)과 씬 없는 실행(테스트)이 같은 에셋에서 같은 방법(Prepare)으로 데이터를 만든다.
[CreateAssetMenu(fileName = "GameDataAssets", menuName = "Data/Game Data Assets")]
public class GameDataAssets : ScriptableObject
{
    [SerializeField] private PlayerStatDatabase playerStats;
    [SerializeField] private PlayerUpgradeDatabase upgrades;
    [SerializeField] private MonsterDatabase monsters;
    [SerializeField] private StageDatabase stages;
    [SerializeField] private SkillDatabase skills;
    [SerializeField] private CharacterDatabase characters;
    [SerializeField] private ContentUnlockDatabase unlocks;
    [SerializeField] private EquipmentDatabase equipment;
    [SerializeField] private GachaDatabase gacha;
    [SerializeField] private BalanceDatabase balance;
    // 서버 전용 표(docs/CONFIG_DESIGN.md): 같은 엑셀·같은 검사·같은 튜닝 길을 지나지만, 클라이언트 쪽 데이터(GameData)에는 싣지 않는다.
    [SerializeField] private ServerRuleDatabase serverRules;
    // 화면 글(docs/UI_DESIGN.md 10-11): 같은 엑셀·같은 검사를 지나지만 게임 쪽 데이터(GameData)에는 싣지 않는다. 화면(UIText)만 읽는다.
    [SerializeField] private TextDatabase texts;

    // 게임이 쓸 표를 준비한다. 에디터 플레이에서는 튜닝 덮어쓰기를 적용한 사본(8-7), 그 밖에서는 원본이다.
    // 빠진 표가 있거나 설정 표(밸런스, 서버 규칙)의 설정 행이 없으면 errors에 이유를 담고 null을 돌려준다(필수 데이터라 기본값으로 대신하지 않는다).
    // 그 밖의 값 검사는 데이터 검사(GameDataChecks: 에디터가 열릴 때, 빌드 직전)가 한다.
    public GameTables Prepare(List<string> errors)
    {
        int before = errors.Count;
        Require(playerStats, nameof(playerStats), errors);
        Require(upgrades, nameof(upgrades), errors);
        Require(monsters, nameof(monsters), errors);
        Require(stages, nameof(stages), errors);
        Require(skills, nameof(skills), errors);
        Require(characters, nameof(characters), errors);
        Require(unlocks, nameof(unlocks), errors);
        Require(equipment, nameof(equipment), errors);
        Require(gacha, nameof(gacha), errors);
        Require(balance, nameof(balance), errors);
        Require(serverRules, nameof(serverRules), errors);
        Require(texts, nameof(texts), errors);
        if (errors.Count > before) return null;
        RequireSettingsRow(balance.Settings, balance, nameof(balance), errors);
        RequireSettingsRow(serverRules.Settings, serverRules, nameof(serverRules), errors);
        if (errors.Count > before) return null;

        return new GameTables(
            DataTuning.Prepare(playerStats), DataTuning.Prepare(upgrades), DataTuning.Prepare(monsters), DataTuning.Prepare(stages),
            DataTuning.Prepare(skills), DataTuning.Prepare(characters), DataTuning.Prepare(unlocks),
            DataTuning.Prepare(equipment), DataTuning.Prepare(gacha), DataTuning.Prepare(balance), DataTuning.Prepare(serverRules),
            DataTuning.Prepare(texts));
    }

    private void RequireSettingsRow(IData settings, Object table, string field, List<string> errors)
    {
        if (settings == null) errors.Add($"{name}의 {field}({table.name})에 설정 행(id {SettingsRow.Id})이 없습니다.");
    }

    private void Require(Object table, string field, List<string> errors)
    {
        if (table == null) errors.Add($"{name}에 {field}가 연결되지 않았습니다.");
    }
}
