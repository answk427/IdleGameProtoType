// Attack 업그레이드의 단계가 저장 데이터의 어느 칸인지(attackUpgradeLevel). 효과와 비용은 업그레이드 표(PlayerUpgradeDatabase)에 있다.
internal sealed class AttackUpgradeStat : IUpgradeStat
{
    private readonly PlayerStats stats;

    public AttackUpgradeStat(PlayerStats stats)
    {
        this.stats = stats;
    }

    public UpgradeStatType Type => UpgradeStatType.Attack;

    public int GetLevel() => stats.GetSaveData().attackUpgradeLevel;
    public void IncrementLevel() => stats.GetSaveData().attackUpgradeLevel++;
}
