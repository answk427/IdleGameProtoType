using System.Collections.Generic;
using UnityEngine;

// 지금 화면에 살아 있는 월드 연출(데미지 숫자, 보상 동전·상자, 타격·스킬 이펙트)의 목록 한 곳.
// 원점 재설정(docs/COMBAT_ARCHITECTURE.md 9-3) 때 이것들만 같은 양만큼 옮긴다. 전투원·카메라·배경은 시뮬레이션에서 다시 계산한다.
// 연출 부품(CombatEffectManager의 부품들)이 꺼낼 때 더하고 반납할 때 뺀다.
internal sealed class LiveWorldEffects
{
    private readonly List<DamageText> texts = new List<DamageText>();
    private readonly List<RewardDropEffect> drops = new List<RewardDropEffect>();
    private readonly List<Transform> effects = new List<Transform>();

    public void Add(DamageText text) => texts.Add(text);
    public void Remove(DamageText text) => texts.Remove(text);
    public void Add(RewardDropEffect drop) => drops.Add(drop);
    public void Remove(RewardDropEffect drop) => drops.Remove(drop);
    public void Add(Transform effect) => effects.Add(effect);
    public void Remove(Transform effect) => effects.Remove(effect);

    public void ShiftOrigin(float delta)
    {
        for (int i = 0; i < texts.Count; i++) texts[i].ShiftOrigin(delta);
        for (int i = 0; i < drops.Count; i++) drops[i].ShiftOrigin(delta);
        for (int i = 0; i < effects.Count; i++)
        {
            Transform t = effects[i];
            if (t == null) continue;
            Vector3 position = t.position;
            position.x -= delta;
            t.position = position;
        }
    }
}
