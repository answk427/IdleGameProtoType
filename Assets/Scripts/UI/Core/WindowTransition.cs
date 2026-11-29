using System.Collections.Generic;
using UnityEngine;

// 창의 열기·닫기 연출(docs/UI_DESIGN.md 10-9). 창 프리팹 루트(UIWindow와 같은 오브젝트)에 붙이는 선택 컴포넌트이고,
// 없으면 창은 지금처럼 즉시 보이고 숨는다.
//
// 연출은 그림만 바꾼다. 창의 논리 상태(열림, 결과, 스택, 입력)는 WindowManager가 즉시 정하고, 이것은 보임 진행
// p(0 = 숨음, 1 = 다 보임)를 크기와 투명도로 그린다. 시간을 재지 않는다(Update 없음: 창은 Update를 쓰지 않는다).
// WindowManager.Tick이 화면 시간으로 p를 정해 Apply를 부른다. 값은 이 창의 연출이라 프리팹 필드다(딤 색과 같은 자리).
// 탭(Exclusive) 창에는 붙이지 않는다(옛 탭의 잔상이 새 탭과 겹친다, 창 목록 검사가 막는다).
[RequireComponent(typeof(CanvasGroup))]
[DisallowMultipleComponent]
public sealed class WindowTransition : MonoBehaviour
{
    [Tooltip("숨음 → 다 보임에 걸리는 화면 시간(초). 0이면 즉시")]
    [SerializeField] private float openSeconds = 0.15f;
    [Tooltip("다 보임 → 숨음에 걸리는 화면 시간(초). 0이면 즉시")]
    [SerializeField] private float closeSeconds = 0.1f;
    [Tooltip("숨었을 때의 크기(원래 크기에 곱한다, 0보다 크다)")]
    [SerializeField] private float hiddenScale = 0.92f;
    [Tooltip("숨었을 때의 투명도(0~1)")]
    [SerializeField, Range(0f, 1f)] private float hiddenAlpha;

    private CanvasGroup group;
    private Vector3 baseScale;
    private bool initialized;

    public float OpenSeconds => openSeconds;
    public float CloseSeconds => closeSeconds;

    // 보임 진행 p(0~1) → 보이는 정도(0~1). 감속 곡선: 열 때는 처음에 빠르고 끝에 느리며, 닫을 때(p가 줄어든다)는 끝에 빨라진다.
    // 창과 딤이 같은 곡선을 쓴다(WindowHost.Visibility). 끝값은 그대로다(0 → 0, 1 → 1): 연출이 없는 창은 0이나 1뿐이다.
    public static float Ease(float progress)
    {
        float remaining = 1f - Mathf.Clamp01(progress);
        return 1f - remaining * remaining * remaining;
    }

    // p(0~1)를 그린다.
    public void Apply(float progress)
    {
        EnsureInitialized();
        float eased = Ease(progress);
        transform.localScale = baseScale * Mathf.LerpUnclamped(hiddenScale, 1f, eased);
        group.alpha = Mathf.LerpUnclamped(hiddenAlpha, 1f, eased);
    }

    // 값 검사(창 목록 검사 WindowRegistry.CollectErrors가 부른다. 씬 구성 검사라 빌드를 막는다).
    public void CollectErrors(string owner, List<string> errors)
    {
        if (!IsNonNegative(openSeconds)) errors.Add($"[WindowTransition] {owner}: 여는 시간({openSeconds})은 0 이상의 수여야 합니다.");
        if (!IsNonNegative(closeSeconds)) errors.Add($"[WindowTransition] {owner}: 닫는 시간({closeSeconds})은 0 이상의 수여야 합니다.");
        if (!(hiddenScale > 0f) || float.IsInfinity(hiddenScale)) errors.Add($"[WindowTransition] {owner}: 숨었을 때의 크기({hiddenScale})는 0보다 큰 수여야 합니다.");
        if (!(hiddenAlpha >= 0f && hiddenAlpha <= 1f)) errors.Add($"[WindowTransition] {owner}: 숨었을 때의 투명도({hiddenAlpha})는 0~1이어야 합니다.");
    }

    private static bool IsNonNegative(float value) => value >= 0f && !float.IsInfinity(value);

    // 처음 그릴 때 원래 크기를 기억한다(프리팹의 크기가 1이 아니어도 그것이 "다 보임"이다).
    private void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;
        group = GetComponent<CanvasGroup>();
        baseScale = transform.localScale;
    }
}
