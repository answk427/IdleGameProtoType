using UnityEngine;

// 기본 공격의 타격 이펙트(HitParticle). 어떤 이펙트를 쓸지는 "맞은 대상이 아군(플레이어)인가"로 정한다
// (데미지 숫자 색과 같은 기준). 플레이어 피격 이펙트가 연결되지 않았으면 몬스터 타격 이펙트로 대신한다(선택 참조, 구조 점검 C8).
internal sealed class HitParticleSpawner
{
    private readonly GameObject hitPrefab;        // 플레이어가 몬스터를 벨 때(검 이펙트)
    private readonly GameObject playerHitPrefab;  // 플레이어가 맞을 때(없으면 hitPrefab)
    private readonly PoolManager pools;
    private readonly LiveWorldEffects live;

    public HitParticleSpawner(GameObject hitPrefab, GameObject playerHitPrefab, PoolManager pools, LiveWorldEffects live)
    {
        this.hitPrefab = hitPrefab;
        this.playerHitPrefab = playerHitPrefab;
        this.pools = pools;
        this.live = live;
    }

    public void Spawn(Team targetTeam, Vector3 worldPos)
    {
        GameObject prefab = targetTeam == Team.Ally && playerHitPrefab != null ? playerHitPrefab : hitPrefab;
        GameObject obj = pools.Spawn(prefab, worldPos, Quaternion.identity);
        if (!obj.TryGetComponent(out HitParticle hitParticle))
        {
            Debug.LogError($"{prefab.name} needs HitParticle on root.");
            return;
        }

        live.Add(obj.transform);
        hitParticle.Play(worldPos, returned => Return(prefab, returned));
    }

    private void Return(GameObject prefab, GameObject obj)
    {
        live.Remove(obj.transform);
        pools.Despawn(prefab, obj);
    }
}
