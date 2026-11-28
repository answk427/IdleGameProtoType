// 화면(UI)의 시간 규칙을 한 곳에(화면 시간 = Time.unscaledTime 기준, docs/UI_DESIGN.md 6-5·7장).
// 쓰는 곳에 숫자를 적지 않고 여기 이름으로 부른다.
//
// 뜻이 같은 값은 하나로 쓴다(예: 더블탭 간격은 슬롯 더블탭 인식과 바깥 터치 유예가 같이 쓴다).
// 숫자만 같고 뜻이 다른 값은 묶지 않는다: 하나를 바꿀 때 다른 규칙이 따라 바뀌면 안 된다
// (예: 스피너를 늦게 띄우려고 SpinnerDelay를 0.5로 바꿔도 더블탭 간격은 그대로여야 한다).
// 두 값 사이에 지켜야 할 관계가 있으면 검사로 둔다(예: 서버 명령의 최대 대기 < InputBlockWarning, WindowManagerTests).
public static class UITimings
{
    // 기다림을 사람이 알아차리기 시작하는 시간. 이보다 짧게 끝나는 입력 차단에는 스피너를 보이지 않는다(InputBlocker).
    public const float SpinnerDelay = 0.3f;

    // 두 탭을 더블탭으로 보는 최대 간격(Android의 더블탭 판정 시간 300ms와 같다). 쓰는 곳:
    // - 스킬 관리 창의 슬롯 더블탭 인식(SkillManageWindow)
    // - 모달이 보인 뒤 바깥(딤) 터치를 "닫기"로 받지 않는 유예(WindowManager): 팝업을 여는 버튼을 빠르게 두 번 누르면
    //   둘째 탭이 방금 뜬 딤에 떨어져 팝업이 바로 닫히던 것을 거른다(그 터치는 딤이 먹기만 한다).
    public const float DoubleTapInterval = 0.3f;

    // 입력 차단이 이보다 오래 풀리지 않으면 경고한다(영구 잠금 디버깅). 서버 명령 하나의 최대 대기는 이것보다 짧아야 한다
    // (ServerCommandSettings, 조립 지점의 구성 검사).
    public const float InputBlockWarning = 10f;
}
