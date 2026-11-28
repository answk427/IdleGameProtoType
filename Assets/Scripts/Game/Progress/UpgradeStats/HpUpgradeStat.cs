// Hp 업그레이드의 단계가 저장 데이터의 어느 칸인지(hpUpgradeLevel). 효과와 비용은 업그레이드 표(PlayerUpgradeDatabase)에 있다.
internal sealed class HpUpgradeStat : IUpgradeStat
{
    private readonly PlayerStats stats;

    public HpUpgradeStat(PlayerStats stats)
    {
        this.stats = stats;
    }

    public UpgradeStatType Type => UpgradeStatType.Hp;

    public int GetLevel() => stats.GetSaveData().hpUpgradeLevel;
    public void IncrementLevel() => stats.GetSaveData().hpUpgradeLevel++;
}
