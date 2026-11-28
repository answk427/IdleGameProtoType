// 업그레이드 가능한 스탯 1종의 단계가 저장 데이터의 어느 칸인지.
// 효과(한 단계의 양)와 비용 공식, 최대 단계는 데이터(엑셀 PlayerUpgradeDatabase → PlayerUpgradeData, 구조 점검 A6)이고,
// 효과를 능력치에 더하는 계산은 PlayerStats.ComputeCombatStats 한 곳이다. 화면의 "현재 → 다음"은 PlayerStats.PreviewUpgrade가 같은 계산으로 만든다.
// 새 스탯을 더하려면 이 구현과 등록 외에도 업그레이드 표의 행, 세이브 필드(형식 변경), 전투 능력치 계산, 표시가 필요하다(CLAUDE.md "UI 구조").
internal interface IUpgradeStat
{
    UpgradeStatType Type { get; }
    int GetLevel();
    void IncrementLevel();
}
