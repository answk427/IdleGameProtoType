using UnityEngine;

// 처치 보상 연출: 동전 몇 개(골드 양에 비례, [min, max]로 제한)와 가끔 상자가 튀어나와 떨어진다.
// 보상 자체(골드·경험치)는 게임 쪽이 준다(Game의 처치 보상). 이것은 그림뿐이다.
// 그림·프리팹이 연결되지 않았으면 임시 그림(PlaceholderRewardArt)으로 대신한다(선택 참조, 구조 점검 C8).
internal sealed class RewardDropSpawner
{
    // 씬에서 정한 값(CombatEffectManager의 직렬화 필드).
    public readonly struct Settings
    {
        public readonly GameObject Prefab;     // RewardDropEffect가 루트에 있는 프리팹(없으면 임시 프리팹을 넘긴다)
        public readonly Sprite CoinSprite;     // 없으면 임시 원
        public readonly Sprite ChestSprite;    // 없으면 임시 상자
        public readonly int MinCoins;
        public readonly int MaxCoins;
        public readonly float ChestChance;
        public readonly int SortingOrder;

        public Settings(GameObject prefab, Sprite coinSprite, Sprite chestSprite, int minCoins, int maxCoins, float chestChance, int sortingOrder)
        {
            Prefab = prefab;
            CoinSprite = coinSprite;
            ChestSprite = chestSprite;
            MinCoins = minCoins;
            MaxCoins = maxCoins;
            ChestChance = chestChance;
            SortingOrder = sortingOrder;
        }
    }

    private readonly Settings settings;
    private readonly PoolManager pools;
    private readonly LiveWorldEffects live;

    private Sprite placeholderCoin;
    private Sprite placeholderChest;

    public RewardDropSpawner(in Settings settings, PoolManager pools, LiveWorldEffects live)
    {
        this.settings = settings;
        this.pools = pools;
        this.live = live;
    }

    public void Spawn(GameNumber goldAmount, Vector3 worldPos)
    {
        // 골드가 아무리 커도 동전 수는 [min, max]로 제한되므로, 먼저 max로 잘라서 int로 바꾼다.
        int cappedAmount = (int)GameNumber.Min(goldAmount, settings.MaxCoins).ToDouble();
        int coinCount = Mathf.Clamp(cappedAmount, settings.MinCoins, settings.MaxCoins);
        for (int i = 0; i < coinCount; i++)
        {
            var offset = new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(-0.15f, 0.15f), 0f);
            SpawnIcon(Coin(), worldPos + Vector3.up * 0.25f, offset, Random.Range(0.45f, 0.7f), Random.Range(0.16f, 0.22f), rotate: true);
        }

        if (Random.value <= settings.ChestChance)
        {
            SpawnIcon(Chest(), worldPos + Vector3.up * 0.35f, new Vector3(Random.Range(-0.3f, 0.3f), 0f, 0f), 0.65f, 0.35f, rotate: false);
        }
    }

    private void SpawnIcon(Sprite sprite, Vector3 startPosition, Vector3 landingOffset, float duration, float size, bool rotate)
    {
        GameObject obj = pools.Spawn(settings.Prefab, startPosition, Quaternion.identity);
        if (!obj.TryGetComponent(out RewardDropEffect effect))
        {
            Debug.LogError($"{settings.Prefab.name} needs RewardDropEffect on root.");
            Return(obj);
            return;
        }

        live.Add(effect);
        effect.Play(sprite, Color.white, startPosition, landingOffset, duration, size, settings.SortingOrder, rotate, Return);
    }

    private void Return(GameObject obj)
    {
        if (obj.TryGetComponent(out RewardDropEffect drop)) live.Remove(drop);
        pools.Despawn(settings.Prefab, obj);
    }

    // Unity 객체라 ??가 아니라 ==로 본다(파괴된 객체를 null로 보도록).
    private Sprite Coin()
    {
        if (settings.CoinSprite != null) return settings.CoinSprite;
        if (placeholderCoin == null) placeholderCoin = PlaceholderRewardArt.CreateCoin();
        return placeholderCoin;
    }

    private Sprite Chest()
    {
        if (settings.ChestSprite != null) return settings.ChestSprite;
        if (placeholderChest == null) placeholderChest = PlaceholderRewardArt.CreateChest();
        return placeholderChest;
    }
}
