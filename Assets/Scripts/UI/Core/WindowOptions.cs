// 창이 스택에 들어가는 방식 (docs/UI_DESIGN.md 6-4).
public enum WindowStackMode
{
    // 지금 스택 위에 쌓인다(팝업).
    Overlay,

    // 열릴 때 System 구분 밑의 창을 닫고 바닥이 된다(탭). 닫는 것은 자기보다 먼저 열기를 요청한 창뿐이다.
    Exclusive,
}

// 창 내용이 놓이는 영역(화면 비율 사각형은 UIRoot가 정한다). 프리팹 루트의 앵커는 이 영역 안에서의 배치다.
public enum WindowRegion
{
    // 화면의 안전 영역(Screen.safeArea: 노치·둥근 모서리·시스템 바를 피한 곳). 팝업, 시스템 창.
    SafeArea = 0,

    // HUD의 탭 내용 영역(탭바 위, 하단 UI 안). 탭 창. 하단 UI의 높이를 바꾸면 탭 창이 따라온다(원천은 HUD 하나).
    TabContent = 1,
}

// 창의 구조(서로 독립인 축들). 동작이 프리팹 YAML에 숨지 않도록 코드로만 정한다 (docs/UI_DESIGN.md 6-1).
// 프리셋을 받아서 필요한 축만 고쳐 쓴다.
//
// 전체 화면, 캐시 정책 축은 그것을 쓰는 첫 창이 생길 때 추가한다. 그때까지 인스턴스는 재사용된다.
public struct WindowOptions
{
    public UISortBand Band;

    public WindowStackMode Stack;

    // 아래 화면을 어둡게 하고 입력을 막는다.
    public bool Modal;

    // 모달 바깥(딤)을 누르면 닫는다.
    public bool CloseOnOutside;

    // 뒤로가기로 닫는다. 꺼도 뒤로가기는 이 창이 먹는다(밑의 창으로 넘어가지 않는다).
    public bool CloseOnBack;

    // 내용이 놓이는 영역. 기본은 안전 영역이다(딤·전체 화면 배경은 영역 밖까지 덮는다: 딤은 창의 것이 아니다).
    public WindowRegion Region;

    public static WindowOptions ModalPopup => new WindowOptions
    {
        Band = UISortBand.Popup,
        Stack = WindowStackMode.Overlay,
        Modal = true,
        CloseOnOutside = true,
        CloseOnBack = true,
    };

    // 하단 탭의 내용. 모달이 아니라 밑의 HUD와 탭바를 그대로 누를 수 있다.
    public static WindowOptions Tab => new WindowOptions
    {
        Band = UISortBand.Window,
        Stack = WindowStackMode.Exclusive,
        Modal = false,
        CloseOnOutside = false,
        CloseOnBack = true,
        Region = WindowRegion.TabContent,
    };
}
