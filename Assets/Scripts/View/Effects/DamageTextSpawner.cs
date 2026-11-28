using UnityEngine;

// 데미지·회복 숫자(DamageText)를 데미지 숫자 Canvas(Fx 구분)에 풀에서 꺼내 띄우고 끝나면 반납한다.
// 색은 부르는 쪽(CombatEffectManager)이 팀 기준으로 정한다(아군이 받은 피해 빨강, 적 흰색, 회복 "+N" 초록).
internal sealed class DamageTextSpawner
{
    private readonly GameObject prefab;
    private readonly Canvas canvas;
    private readonly PoolManager pools;
    private readonly LiveWorldEffects live;

    public DamageTextSpawner(GameObject prefab, Canvas canvas, PoolManager pools, LiveWorldEffects live)
    {
        this.prefab = prefab;
        this.canvas = canvas;
        this.pools = pools;
        this.live = live;
    }

    public void Spawn(GameNumber amount, Vector3 worldPos, Color color, string prefix = "")
    {
        GameObject obj = pools.Spawn(prefab, Vector3.zero, Quaternion.identity, canvas.transform, false);
        if (!obj.TryGetComponent(out DamageText damageText))
        {
            Debug.LogError($"{prefab.name} needs DamageText on root.");
            return;
        }

        live.Add(damageText);
        damageText.Play(amount, worldPos, canvas, canvas.transform as RectTransform, Return, color, prefix);
    }

    private void Return(GameObject obj)
    {
        if (obj.TryGetComponent(out DamageText text)) live.Remove(text);
        pools.Despawn(prefab, obj);
    }
}
