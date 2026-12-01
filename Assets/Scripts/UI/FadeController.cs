using System;
using UnityEngine;

// 스테이지 전환 페이드(docs/COMBAT_ARCHITECTURE.md 10-5). 전환은 흐름(EncounterDirector)의 시뮬레이션 시간이고,
// 이것은 그 시간을 그리기만 한다: 알파는 전환 시작 0 → 가운데(스테이지가 바뀌는 순간) 1 → 끝 0.
// 시뮬레이션 시간이라 배속에서는 전환과 함께 빨라지고, 기기의 프레임률이 전환 동안 도는 전투 단계 수를 바꾸지 않는다.
// 전환 중에는 입력을 막는다(흐름 단계를 구독). 단, 게임이 멈춘 동안(Game.Suspended)은 쥐지 않는다(docs/SERVER_DESIGN.md 8-22):
// 멈추면 시뮬레이션 시간이 서서 전환이 끝나지 않으므로, 쥔 채로 두면 멈춘 이유를 묻는 시스템 창을 누를 수 없다.
// 그림은 그대로 둔다(멈춘 화면은 어두운 채로, 시스템 창은 페이드보다 위에 그려진다: UISort.FadeOrder).
public class FadeController : MonoBehaviour
{
    [SerializeField] private CanvasGroup fadeCanvasGroup;

    private IEncounterFlow director;
    private IReadOnlyReactiveProperty<bool> suspended;
    private InputBlocker inputBlocker;
    private IDisposable phaseSubscription;
    private IDisposable suspendedSubscription;

    // 전환 중 쥐는 입력 차단. 구독 콜백이 아니라 이 객체가 들고 있어서 꺼질 때(OnDisable)도 푼다.
    private IDisposable inputLease;

    // 그리는 순서(Fade 구분)와 입력 차단은 UIRoot가 준다. gameSuspended: 게임이 멈췄는가(Game.Suspended).
    public void Initialize(InputBlocker blocker, IEncounterFlow flow, IReadOnlyReactiveProperty<bool> gameSuspended)
    {
        inputBlocker = blocker;
        director = flow ?? throw new ArgumentNullException(nameof(flow));
        suspended = gameSuspended ?? throw new ArgumentNullException(nameof(gameSuspended));
        phaseSubscription?.Dispose();
        suspendedSubscription?.Dispose();
        phaseSubscription = director.Phase.Subscribe(_ => RefreshInput());
        suspendedSubscription = suspended.Subscribe(_ => RefreshInput());
    }

    private void Awake()
    {
        fadeCanvasGroup.alpha = 0f;
        fadeCanvasGroup.blocksRaycasts = false;
    }

    private void OnDisable() => ReleaseInput();

    private void OnDestroy()
    {
        phaseSubscription?.Dispose();
        suspendedSubscription?.Dispose();
        ReleaseInput();
    }

    // 입력 차단을 쥐는 조건: 전환 중이고 게임이 멈추지 않았다. 두 상태 가운데 어느 것이 바뀌어도 같은 규칙으로 다시 정한다.
    private void RefreshInput()
    {
        if (director == null || suspended == null) return; // Initialize가 두 구독을 다 잇기 전

        bool hold = director.Phase.Value == FlowPhase.Transition && !suspended.Value;
        if (!hold)
        {
            ReleaseInput();
            return;
        }
        if (inputLease == null) inputLease = inputBlocker?.Acquire("ScreenFade", showSpinner: false);
    }

    private void Update()
    {
        if (director == null) return; // 게임이 시작되기 전

        fadeCanvasGroup.alpha = director.Phase.Value == FlowPhase.Transition
            ? FadeAlpha(director.Transition, director.Now)
            : 0f;
    }

    // 삼각형: 시작 0 → 가운데 1 → 끝 0. 단계 경계의 시각으로 그린다(최대 한 단계 늦다).
    public static float FadeAlpha(TransitionTimes times, double now)
    {
        if (now < times.Middle) return Mathf.Clamp01((float)((now - times.Start) / (times.Middle - times.Start)));
        if (times.End <= times.Middle) return now <= times.Middle ? 1f : 0f;
        return Mathf.Clamp01((float)((times.End - now) / (times.End - times.Middle)));
    }

    private void ReleaseInput()
    {
        inputLease?.Dispose();
        inputLease = null;
    }
}
