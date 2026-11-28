using System;

// 더블탭 제스처의 판정(순수 계산, 화면 시간). 판정은 제스처라 View가 갖고(UI_DESIGN), 시험은 이 계산을 값으로 본다.
// 모바일 터치는 EventSystem이 clickCount를 1→2로 올려 주지 못하는 경우가 많아서(PC에서는 더블클릭으로 인식되는데 모바일에서는
// 항상 1) 직접 시간차로 판정한다.
// - 같은 대상을 간격 안에(경계 포함) 두 번 누르면 더블탭이다. 대상까지 본다: A → B → A는 더블탭이 아니다.
// - 더블탭 뒤의 세 번째 탭은 다시 단일 탭이다.
public sealed class DoubleTapGesture
{
    private readonly float intervalSeconds;
    private int lastTarget;
    private float lastTime;
    private bool hasLast;

    // 간격은 클라이언트 설정(UITimingSettings.DoubleTapIntervalSeconds, 구성 검사가 0보다 큰지 본다).
    public DoubleTapGesture(float intervalSeconds)
    {
        if (!(intervalSeconds > 0f) || float.IsInfinity(intervalSeconds))
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), intervalSeconds, "더블탭 간격은 0보다 큰 유한한 값이어야 합니다.");
        this.intervalSeconds = intervalSeconds;
    }

    // 탭 하나. 더블탭이면 true.
    public bool Tap(int target, float now)
    {
        bool isDouble = hasLast && target == lastTarget && now - lastTime <= intervalSeconds;
        hasLast = !isDouble;
        lastTarget = target;
        lastTime = now;
        return isDouble;
    }

    // 지난 탭을 잊는다(창이 다시 열릴 때).
    public void Reset() => hasLast = false;
}
