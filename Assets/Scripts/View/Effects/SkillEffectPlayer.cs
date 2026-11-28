using System.Collections;
using UnityEngine;

// 스킬 연출: 시전(행동 시작)과 타격(맞은 전투원 하나마다)의 VFX·소리. 사건은 스킬 id만 싣고 자산은 Presentation(SkillEntry)에 있다
// (docs/COMBAT_ARCHITECTURE.md 12절 D47). VFX는 풀에서 꺼내 파티클 길이(없으면 기본 수명)만큼 뒤에 반납한다.
// 반납 대기는 연출이라 게임 시간(WaitForSeconds, 배속을 따른다)이고 전투 규칙과 무관하다. 코루틴은 연출 관리자(MonoBehaviour)가 돌린다.
internal sealed class SkillEffectPlayer
{
    private readonly Presentation presentation;
    private readonly PoolManager pools;
    private readonly LiveWorldEffects live;
    private readonly MonoBehaviour routineHost;
    private readonly float defaultLifetime;

    public SkillEffectPlayer(Presentation presentation, PoolManager pools, LiveWorldEffects live, MonoBehaviour routineHost, float defaultLifetime)
    {
        this.presentation = presentation;
        this.pools = pools;
        this.live = live;
        this.routineHost = routineHost;
        this.defaultLifetime = defaultLifetime;
    }

    public void PlayCast(int skillId, Vector3 casterPosition)
    {
        SkillEntry entry = presentation?.Skill(skillId);
        if (entry == null) return;
        if (entry.castVfxPrefab != null) PlayVfx(entry.castVfxPrefab, casterPosition);
        if (entry.castSfx != null) AudioSource.PlayClipAtPoint(entry.castSfx, casterPosition);
    }

    public void PlayHit(int skillId, Vector3 targetPosition)
    {
        SkillEntry entry = presentation?.Skill(skillId);
        if (entry == null) return;
        if (entry.hitVfxPrefab != null) PlayVfx(entry.hitVfxPrefab, targetPosition);
        if (entry.hitSfx != null) AudioSource.PlayClipAtPoint(entry.hitSfx, targetPosition);
    }

    private void PlayVfx(GameObject prefab, Vector3 worldPos)
    {
        GameObject obj = pools.Spawn(prefab, worldPos, Quaternion.identity);
        live.Add(obj.transform);
        routineHost.StartCoroutine(ReturnAfter(prefab, obj, LifetimeOf(obj)));
    }

    private float LifetimeOf(GameObject obj) =>
        obj.TryGetComponent(out ParticleSystem ps) ? ps.main.duration + ps.main.startLifetime.constantMax : defaultLifetime;

    private IEnumerator ReturnAfter(GameObject prefab, GameObject instance, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (instance == null) yield break;
        live.Remove(instance.transform);
        pools.Despawn(prefab, instance);
    }
}
