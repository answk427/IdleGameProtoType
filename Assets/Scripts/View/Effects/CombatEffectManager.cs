using System.Collections.Generic;
using UnityEngine;

// 전투 연출(데미지 숫자, 타격 이펙트, 스킬 이펙트·소리, 보상 동전). 모두 월드 위치에 생기고, 카메라가 지나간다(3단계).
// 전투 사건(CombatEvent, 5-A)을 구독해서 그린다. 전투 규칙은 이 클래스를 모른다(P7).
// 원점 재설정 사건 때는 지금 살아 있는 것을 같은 양만큼 옮긴다(docs/COMBAT_ARCHITECTURE.md 9-3).
// 이펙트 프리팹은 로컬 시뮬레이션 공간이어야 한다(트랜스폼만 옮기면 파티클도 따라오게). 월드 공간이면 데이터 검사가 잡는다.
// 조립 지점(GameInitializer)이 Bind로 잇는다(정적 조회 없음, docs/COMBAT_ARCHITECTURE.md 12절 5-R5).
public class CombatEffectManager : MonoBehaviour
{
    [SerializeField] private GameObject damageTextPrefab;
    [SerializeField] private GameObject hitParticlePrefab; // 플레이어가 몬스터를 벨 때 (검 이펙트)
    [SerializeField] private GameObject playerHitParticlePrefab; // 플레이어가 맞을 때 (타격 이펙트)
    [SerializeField] private Canvas dynamicCanvas;

    [Header("Floating Text Colors")]
    [SerializeField] private Color playerDamageColor = Color.red;
    [SerializeField] private Color monsterDamageColor = Color.white;
    [SerializeField] private Color healColor = Color.green;

    [Header("Reward Drop")]
    [SerializeField] private GameObject rewardDropPrefab;
    [SerializeField] private Sprite coinSprite;
    [SerializeField] private Sprite chestSprite;
    [SerializeField] private int minCoinDropCount = 3;
    [SerializeField] private int maxCoinDropCount = 6;
    [SerializeField] private float chestDropChance = 0.15f;
    [SerializeField] private int rewardSortingOrder = 30;

    // 지금 살아 있는 월드 연출(원점 재설정 때 옮긴다)
    private readonly List<DamageText> liveTexts = new List<DamageText>();
    private readonly List<RewardDropEffect> liveDrops = new List<RewardDropEffect>();
    private readonly List<Transform> liveEffects = new List<Transform>();

    private System.IDisposable eventSubscription;
    private CombatantViews views;
    private Presentation presentation;
    private PoolManager pools;

    private Sprite defaultCoinSprite;
    private Sprite defaultChestSprite;
    private GameObject runtimeRewardDropPrefab;

    private void Awake()
    {
        EnsureRewardDropPrefab();
    }

    // GameInitializer가 게임을 만든 뒤 잇는다. 위치는 뷰 표에서 찾는다(시뮬레이션 위치 기준).
    // 스킬의 VFX·소리는 Presentation(그림 자산)에서 스킬 id로 찾는다(docs/COMBAT_ARCHITECTURE.md 12절 D47).
    public void Bind(IReadOnlyCombatWorld world, CombatantViews combatantViews, Presentation presentationAssets, PoolManager poolManager)
    {
        eventSubscription?.Dispose();
        views = combatantViews;
        presentation = presentationAssets;
        pools = poolManager;
        eventSubscription = world.Events.Subscribe(HandleEvent);

        // 선택 참조의 대체는 숨기지 않고 알린다(구조 점검 C8). 한 번만.
        var fallbacks = new List<string>();
        CollectFallbacks(fallbacks);
        if (fallbacks.Count > 0) Debug.LogWarning($"[CombatEffectManager] 연결되지 않은 연출 자산을 대체합니다: {string.Join(", ", fallbacks)}.", this);
    }

    // ── 참조 검사(구조 점검 C8) ──
    // 필수: 없으면 첫 사건에서 예외가 난다. 조립 지점의 참조 검사(GameInitializer.CollectReferenceErrors)가 시작할 때와 빌드할 때 본다.
    // 선택: 없으면 대체해서 그린다(CollectFallbacks, Bind가 경고). 연결된 프리팹은 선택이어도 필요한 컴포넌트가 있어야 한다.
    public void CollectReferenceErrors(List<string> errors)
    {
        RequirePrefab<DamageText>(damageTextPrefab, nameof(damageTextPrefab), required: true, errors);
        RequirePrefab<HitParticle>(hitParticlePrefab, nameof(hitParticlePrefab), required: true, errors);
        RequirePrefab<HitParticle>(playerHitParticlePrefab, nameof(playerHitParticlePrefab), required: false, errors);
        RequirePrefab<RewardDropEffect>(rewardDropPrefab, nameof(rewardDropPrefab), required: false, errors);
        if (dynamicCanvas == null) errors.Add("[CombatEffectManager] dynamicCanvas(데미지 숫자 Canvas)가 연결되지 않았습니다.");
    }

    // 연결되지 않아 대체하는 선택 참조(이름과 대체물). 비어 있으면 모두 연결된 것이다.
    public void CollectFallbacks(List<string> fallbacks)
    {
        if (playerHitParticlePrefab == null) fallbacks.Add($"{nameof(playerHitParticlePrefab)} → {nameof(hitParticlePrefab)}");
        if (rewardDropPrefab == null) fallbacks.Add($"{nameof(rewardDropPrefab)} → 실행 중에 만든 임시 오브젝트");
        if (coinSprite == null) fallbacks.Add($"{nameof(coinSprite)} → 임시 원");
        if (chestSprite == null) fallbacks.Add($"{nameof(chestSprite)} → 임시 상자 그림");
    }

    private static void RequirePrefab<T>(GameObject prefab, string field, bool required, List<string> errors) where T : Component
    {
        if (prefab == null)
        {
            if (required) errors.Add($"[CombatEffectManager] {field}가 연결되지 않았습니다.");
            return;
        }
        if (prefab.GetComponent<T>() == null) errors.Add($"[CombatEffectManager] {field}({prefab.name})의 루트에 {typeof(T).Name}이(가) 없습니다.");
    }

    private void OnDestroy() => eventSubscription?.Dispose();

    private void HandleEvent(CombatEvent e)
    {
        switch (e.Type)
        {
            // 데미지 숫자는 출처와 무관하게 항상 표시하되, 맞은 대상이 아군인지에 따라 색만 다르게 한다(아군 빨강, 적 흰색).
            case CombatEventType.Damaged:
                SpawnDamageText(e.Amount, PivotOf(e.Source), e.Source.Team == Team.Ally ? playerDamageColor : monsterDamageColor);
                break;
            case CombatEventType.Healed:
                SpawnDamageText(e.Amount, PivotOf(e.Source), healColor, "+");
                break;
            case CombatEventType.BasicAttackHit:
                SpawnHitParticle(e.Other);
                break;
            case CombatEventType.ActionStarted:
                if (e.SkillId > 0) PlayCast(FindSkill(e.SkillId), EffectOf(e.Source));
                break;
            case CombatEventType.SkillHit:
                PlayHit(FindSkill(e.SkillId), EffectOf(e.Other));
                break;
            case CombatEventType.Died:
                if (e.Source.Team == Team.Enemy) SpawnRewardDrop(e.Gold, PivotOf(e.Source));
                break;
            case CombatEventType.OriginShifted:
                ShiftOrigin(e.Delta);
                break;
        }
    }

    private Vector3 PivotOf(IReadOnlyCombatant combatant) =>
        views != null && views.TryGet(combatant, out CombatantHost host) ? host.PivotPosition : Vector3.zero;

    private Vector3 EffectOf(IReadOnlyCombatant combatant) =>
        views != null && views.TryGet(combatant, out CombatantHost host) ? host.EffectPosition : Vector3.zero;

    private SkillEntry FindSkill(int skillId) => presentation?.Skill(skillId);

    public void SpawnDamageText(GameNumber amount, Vector3 worldPos, Color color, string prefix = "")
    {
        GameObject obj = pools.Spawn(
            damageTextPrefab,
            Vector3.zero,
            Quaternion.identity,
            dynamicCanvas.transform,
            false
        );

        if (!obj.TryGetComponent(out DamageText damageText))
        {
            Debug.LogError($"{damageTextPrefab.name} needs DamageText on root.");
            return;
        }

        RectTransform canvasRect = dynamicCanvas.transform as RectTransform;
        liveTexts.Add(damageText);
        damageText.Play(amount, worldPos, dynamicCanvas, canvasRect, ReturnDamageText, color, prefix);
    }

    // 어떤 이펙트를 쓸지는 "맞은 대상이 아군(플레이어)인가"로 결정한다 (데미지 텍스트 색 판단과 동일한 기준).
    public void SpawnHitParticle(IReadOnlyCombatant target)
    {
        bool isPlayerHit = target.Team == Team.Ally;
        GameObject prefab = isPlayerHit && playerHitParticlePrefab != null
            ? playerHitParticlePrefab
            : hitParticlePrefab;

        Vector3 worldPos = EffectOf(target);
        GameObject obj = pools.Spawn(
            prefab,
            worldPos,
            Quaternion.identity
        );

        if (!obj.TryGetComponent(out HitParticle hitParticle))
        {
            Debug.LogError($"{prefab.name} needs HitParticle on root.");
            return;
        }

        liveEffects.Add(obj.transform);
        hitParticle.Play(worldPos, returnedObj => ReturnHitParticle(prefab, returnedObj));
    }

    public void SpawnRewardDrop(GameNumber goldAmount, Vector3 worldPos)
    {
        // 골드가 아무리 커도 코인 개수는 [min, max]로 제한되므로, 먼저 max로 잘라서 int로 바꾼다.
        int cappedAmount = (int)GameNumber.Min(goldAmount, maxCoinDropCount).ToDouble();
        int coinCount = Mathf.Clamp(cappedAmount, minCoinDropCount, maxCoinDropCount);
        for (int i = 0; i < coinCount; i++)
        {
            Vector3 offset = new Vector3(
                Random.Range(-0.45f, 0.45f),
                Random.Range(-0.15f, 0.15f),
                0f
            );

            SpawnRewardIcon(
                GetCoinSprite(),
                Color.white,
                worldPos + Vector3.up * 0.25f,
                offset,
                Random.Range(0.45f, 0.7f),
                Random.Range(0.16f, 0.22f),
                true
            );
        }

        if (Random.value <= chestDropChance)
        {
            SpawnRewardIcon(
                GetChestSprite(),
                Color.white,
                worldPos + Vector3.up * 0.35f,
                new Vector3(Random.Range(-0.3f, 0.3f), 0f, 0f),
                0.65f,
                0.35f,
                false
            );
        }
    }

    private void SpawnRewardIcon(
        Sprite sprite,
        Color color,
        Vector3 startPosition,
        Vector3 landingOffset,
        float duration,
        float size,
        bool rotate)
    {
        GameObject prefab = EnsureRewardDropPrefab();
        if (prefab == null)
        {
            Debug.LogError("CombatEffectManager needs a RewardDropEffect prefab.");
            return;
        }

        GameObject obj = pools.Spawn(prefab, startPosition, Quaternion.identity);
        if (!obj.TryGetComponent(out RewardDropEffect effect))
        {
            Debug.LogError($"{prefab.name} needs RewardDropEffect on root.");
            ReturnRewardDrop(obj);
            return;
        }

        liveDrops.Add(effect);
        effect.Play(sprite, color, startPosition, landingOffset, duration, size, rewardSortingOrder, rotate, ReturnRewardDrop);
    }

    private GameObject EnsureRewardDropPrefab()
    {
        if (rewardDropPrefab != null) return rewardDropPrefab;
        if (runtimeRewardDropPrefab != null) return runtimeRewardDropPrefab;

        runtimeRewardDropPrefab = new GameObject("RewardDropEffect_RuntimePrefab");
        runtimeRewardDropPrefab.transform.SetParent(transform);
        runtimeRewardDropPrefab.AddComponent<SpriteRenderer>();
        runtimeRewardDropPrefab.AddComponent<RewardDropEffect>();
        runtimeRewardDropPrefab.SetActive(false);

        return runtimeRewardDropPrefab;
    }

    private Sprite GetCoinSprite()
    {
        if (coinSprite != null) return coinSprite;
        if (defaultCoinSprite == null)
        {
            defaultCoinSprite = CreateCircleSprite("Default Coin Sprite", new Color(1f, 0.78f, 0.16f), new Color(1f, 0.95f, 0.45f));
        }

        return defaultCoinSprite;
    }

    private Sprite GetChestSprite()
    {
        if (chestSprite != null) return chestSprite;
        if (defaultChestSprite == null)
        {
            defaultChestSprite = CreateChestSprite();
        }

        return defaultChestSprite;
    }

    private Sprite CreateCircleSprite(string spriteName, Color baseColor, Color highlightColor)
    {
        const int size = 32;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = spriteName;
        texture.filterMode = FilterMode.Point;

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.42f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                if (distance > radius)
                {
                    texture.SetPixel(x, y, Color.clear);
                    continue;
                }

                Color pixelColor = distance < radius * 0.62f ? highlightColor : baseColor;
                texture.SetPixel(x, y, pixelColor);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private Sprite CreateChestSprite()
    {
        const int width = 36;
        const int height = 28;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.name = "Default Chest Sprite";
        texture.filterMode = FilterMode.Point;

        Color outline = new Color(0.22f, 0.12f, 0.05f);
        Color wood = new Color(0.62f, 0.32f, 0.12f);
        Color lid = new Color(0.8f, 0.45f, 0.16f);
        Color metal = new Color(1f, 0.82f, 0.22f);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool body = x >= 3 && x < width - 3 && y >= 5 && y < 20;
                bool top = x >= 5 && x < width - 5 && y >= 17 && y < 25;

                if (!body && !top)
                {
                    texture.SetPixel(x, y, Color.clear);
                    continue;
                }

                bool edge = x == 3 || x == width - 4 || y == 5 || y == 19 || y == 24;
                bool band = x >= 16 && x <= 19;
                bool lockPlate = x >= 15 && x <= 20 && y >= 9 && y <= 14;

                if (edge)
                {
                    texture.SetPixel(x, y, outline);
                }
                else if (band || lockPlate)
                {
                    texture.SetPixel(x, y, metal);
                }
                else
                {
                    texture.SetPixel(x, y, top && y > 19 ? lid : wood);
                }
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 32f);
    }

    [Header("Generic Skill VFX")]
    [SerializeField] private float defaultVfxLifetime = 1.5f;

    // 스킬 시전 연출(이펙트, 소리). 사건은 스킬 id만 싣고, 자산은 SkillEntry(Presentation)에 있다.
    private void PlayCast(SkillEntry entry, Vector3 casterPosition)
    {
        if (entry == null) return;
        if (entry.castVfxPrefab != null) PlayVfx(entry.castVfxPrefab, casterPosition);
        if (entry.castSfx != null) AudioSource.PlayClipAtPoint(entry.castSfx, casterPosition);
    }

    // 스킬 타격 연출. 맞은 전투원 하나의 몸 위치에 재생한다(맞은 수만큼 사건이 온다).
    private void PlayHit(SkillEntry entry, Vector3 targetPosition)
    {
        if (entry == null) return;
        if (entry.hitVfxPrefab != null) PlayVfx(entry.hitVfxPrefab, targetPosition);
        if (entry.hitSfx != null) AudioSource.PlayClipAtPoint(entry.hitSfx, targetPosition);
    }

    // 스킬 등 범용 일회성 VFX 프리팹 재생. 풀링 후 일정 시간 뒤 자동 반납.
    public void PlayVfx(GameObject vfxPrefab, Vector3 worldPos)
    {
        if (vfxPrefab == null) return;

        GameObject obj = pools.Spawn(vfxPrefab, worldPos, Quaternion.identity);
        liveEffects.Add(obj.transform);
        StartCoroutine(ReturnVfxAfterDelay(vfxPrefab, obj, GetVfxLifetime(obj)));
    }

    private float GetVfxLifetime(GameObject obj)
    {
        if (obj.TryGetComponent(out ParticleSystem ps))
        {
            return ps.main.duration + ps.main.startLifetime.constantMax;
        }
        return defaultVfxLifetime;
    }

    private System.Collections.IEnumerator ReturnVfxAfterDelay(GameObject prefab, GameObject instance, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (instance != null)
        {
            liveEffects.Remove(instance.transform);
            pools.Despawn(prefab, instance);
        }
    }

    public void ReturnDamageText(GameObject obj)
    {
        if (obj.TryGetComponent(out DamageText text)) liveTexts.Remove(text);
        pools.Despawn(damageTextPrefab, obj);
    }

    public void ReturnHitParticle(GameObject prefab, GameObject obj)
    {
        liveEffects.Remove(obj.transform);
        pools.Despawn(prefab, obj);
    }

    public void ReturnRewardDrop(GameObject obj)
    {
        if (obj.TryGetComponent(out RewardDropEffect drop)) liveDrops.Remove(drop);
        pools.Despawn(EnsureRewardDropPrefab(), obj);
    }

    // 원점 재설정: 지금 살아 있는 월드 연출을 같은 양만큼 옮긴다(전투원·카메라·배경은 시뮬레이션에서 다시 계산하므로 할 일이 없다).
    public void ShiftOrigin(float delta)
    {
        for (int i = 0; i < liveTexts.Count; i++) liveTexts[i].ShiftOrigin(delta);
        for (int i = 0; i < liveDrops.Count; i++) liveDrops[i].ShiftOrigin(delta);
        for (int i = 0; i < liveEffects.Count; i++)
        {
            Transform t = liveEffects[i];
            if (t == null) continue;
            Vector3 position = t.position;
            position.x -= delta;
            t.position = position;
        }
    }
}
