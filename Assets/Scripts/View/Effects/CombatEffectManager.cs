using System.Collections.Generic;
using UnityEngine;

// 전투 연출의 입구(데미지 숫자, 타격 이펙트, 스킬 이펙트·소리, 보상 동전). 모두 월드 위치에 생기고, 카메라가 지나간다(3단계).
// 전투 사건(CombatEvent, 5-A)을 구독해서 연출 부품에 넘긴다. 전투 규칙은 이 클래스를 모른다(P7).
// 조립 지점(GameInitializer)이 Bind로 잇는다(정적 조회 없음, docs/COMBAT_ARCHITECTURE.md 12절 5-R5).
//
// 이 클래스가 하는 일은 셋이다: 사건 → 부품 연결(누가 맞았나 → 색·이펙트·위치), 씬에서 정한 값(직렬화 필드: 프리팹, 색, 동전 수 …)을
// 부품에 넘기기, 참조 검사(구조 점검 C8). 연출 하나하나는 부품이다(TODO "코드 품질", 예전에는 이 한 클래스가 다 했다):
//   DamageTextSpawner(숫자) · HitParticleSpawner(기본 공격 타격) · RewardDropSpawner(동전·상자, 임시 그림 PlaceholderRewardArt)
//   · SkillEffectPlayer(스킬 VFX·소리) · LiveWorldEffects(살아 있는 연출 목록: 원점 재설정 때 같은 양만큼 옮긴다, 9-3)
// 직렬화 필드의 이름은 그대로 둔다(씬의 값이 이름으로 읽힌다, CLAUDE.md "직렬화 함정").
// 이펙트 프리팹은 로컬 시뮬레이션 공간이어야 한다(트랜스폼만 옮기면 파티클도 따라오게). 월드 공간이면 데이터 검사가 잡는다.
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
    [Tooltip("동전 하나가 튀어나오는 모양")]
    [SerializeField] private RewardDropStyle coinDrop = new RewardDropStyle(0.25f, 0.45f, 0.15f, 0.45f, 0.7f, 0.16f, 0.22f, spin: true);
    [Tooltip("상자가 튀어나오는 모양")]
    [SerializeField] private RewardDropStyle chestDrop = new RewardDropStyle(0.35f, 0.3f, 0f, 0.65f, 0.65f, 0.35f, 0.35f, spin: false);
    [Tooltip("보상 그림의 움직임(동전·상자 공통)")]
    [SerializeField] private RewardDropMotion dropMotion = new RewardDropMotion(0.8f, 0.18f, 420f, 0.25f, 0.35f, 0.25f);

    [Header("Generic Skill VFX")]
    [SerializeField] private float defaultVfxLifetime = 1.5f;

    private readonly LiveWorldEffects live = new LiveWorldEffects();
    private System.IDisposable eventSubscription;
    private CombatantViews views;
    private GameObject placeholderDropPrefab; // 보상 드랍 프리팹이 연결되지 않았을 때의 임시 원본(한 번 만든다)

    private DamageTextSpawner damageTexts;
    private HitParticleSpawner hitParticles;
    private RewardDropSpawner rewardDrops;
    private SkillEffectPlayer skillEffects;

    private void Awake()
    {
        if (rewardDropPrefab == null) placeholderDropPrefab = PlaceholderRewardArt.CreateDropPrefab(transform);
    }

    // GameInitializer가 게임을 만든 뒤 잇는다. 위치는 뷰 표에서 찾는다(시뮬레이션 위치 기준).
    // 스킬의 VFX·소리는 Presentation(그림 자산)에서 스킬 id로 찾는다(docs/COMBAT_ARCHITECTURE.md 12절 D47).
    public void Bind(IReadOnlyCombatWorld world, CombatantViews combatantViews, Presentation presentationAssets, PoolManager poolManager)
    {
        eventSubscription?.Dispose();
        views = combatantViews;

        damageTexts = new DamageTextSpawner(damageTextPrefab, dynamicCanvas, poolManager, live);
        hitParticles = new HitParticleSpawner(hitParticlePrefab, playerHitParticlePrefab, poolManager, live);
        rewardDrops = new RewardDropSpawner(new RewardDropSpawner.Settings(
                rewardDropPrefab != null ? rewardDropPrefab : placeholderDropPrefab, coinSprite, chestSprite,
                minCoinDropCount, maxCoinDropCount, chestDropChance, rewardSortingOrder, coinDrop, chestDrop, dropMotion),
            poolManager, live);
        skillEffects = new SkillEffectPlayer(presentationAssets, poolManager, live, this, defaultVfxLifetime);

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
                damageTexts.Spawn(e.Amount, PivotOf(e.Source), e.Source.Team == Team.Ally ? playerDamageColor : monsterDamageColor);
                break;
            case CombatEventType.Healed:
                damageTexts.Spawn(e.Amount, PivotOf(e.Source), healColor, "+");
                break;
            case CombatEventType.BasicAttackHit:
                hitParticles.Spawn(e.Other.Team, EffectOf(e.Other));
                break;
            case CombatEventType.ActionStarted:
                if (e.SkillId > 0) skillEffects.PlayCast(e.SkillId, EffectOf(e.Source));
                break;
            case CombatEventType.SkillHit:
                skillEffects.PlayHit(e.SkillId, EffectOf(e.Other));
                break;
            case CombatEventType.Died:
                if (e.Source.Team == Team.Enemy) rewardDrops.Spawn(e.Gold, PivotOf(e.Source));
                break;
            case CombatEventType.OriginShifted:
                live.ShiftOrigin(e.Delta);
                break;
        }
    }

    private Vector3 PivotOf(IReadOnlyCombatant combatant) =>
        views != null && views.TryGet(combatant, out CombatantHost host) ? host.PivotPosition : Vector3.zero;

    private Vector3 EffectOf(IReadOnlyCombatant combatant) =>
        views != null && views.TryGet(combatant, out CombatantHost host) ? host.EffectPosition : Vector3.zero;
}
