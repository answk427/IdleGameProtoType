// AttackSpeed 업그레이드의 단계가 저장 데이터의 어느 칸인지(attackSpeedUpgradeLevel). 효과와 비용은 업그레이드 표(PlayerUpgradeDatabase)에 있다.
internal sealed class AttackSpeedUpgradeStat : IUpgradeStat
{
    private readonly PlayerStats stats;

    public AttackSpeedUpgradeStat(PlayerStats stats)
    {
        this.stats = stats;
    }

    public UpgradeStatType Type => UpgradeStatType.AttackSpeed;

    public int GetLevel() => stats.GetSaveData().attackSpeedUpgradeLevel;
    public void IncrementLevel() => stats.GetSaveData().attackSpeedUpgradeLevel++;
}
