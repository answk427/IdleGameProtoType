using System;
using System.Collections.Generic;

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

// 자주 쓰는 옵션 묶음. [Window(프리셋)]에 쓴다(속성 인자는 상수여야 해서 묶음을 enum으로 가리킨다).
public enum WindowPreset
{
    // 묶음 없음: 모든 축이 기본값이다. 구분(Band)은 반드시 정해야 한다.
    None = 0,

    // 모달 팝업: Popup 구분, 딤, 바깥 터치·뒤로가기로 닫힘.
    ModalPopup,

    // 하단 탭의 내용: Window 구분, Exclusive, 모달 아님(밑의 HUD와 탭바를 그대로 누를 수 있다), 뒤로가기로 닫힘, 탭 내용 영역.
    Tab,
}

// 창의 구조(서로 독립인 축들). 동작이 프리팹 YAML에 숨지 않도록 코드로만 정한다 (docs/UI_DESIGN.md 6-1).
// 창 클래스에 [Window]로 적는다: 프리셋을 고르고 필요한 축만 고쳐 쓴다. 창 형식만으로 알 수 있어서(프리팹을 로드하지 않아도)
// 창 관리자가 열기를 요청받은 순간 그 창의 구분과 스택 방식을 안다(10-12).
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

    public static WindowOptions Of(WindowPreset preset)
    {
        switch (preset)
        {
            case WindowPreset.ModalPopup: return ModalPopup;
            case WindowPreset.Tab: return Tab;
            default: return default;
        }
    }

    // 창 형식의 옵션([Window])을 읽는다. 속성이 없거나 구분이 창의 것(Window, Popup, System)이 아니면 false다(이유는 CollectErrors).
    public static bool TryRead(Type windowType, out WindowOptions options)
    {
        if (windowType == null) throw new ArgumentNullException(nameof(windowType));

        var declared = (WindowAttribute)Attribute.GetCustomAttribute(windowType, typeof(WindowAttribute), false);
        options = declared != null ? declared.Options : default;
        return declared != null && IsWindowBand(options.Band);
    }

    // 창 형식의 옵션 오류. 창 목록 검사(WindowRegistry.CollectErrors)가 모든 창 형식을 이것으로 본다(빌드를 막는다). 비어 있으면 정상.
    public static void CollectErrors(Type windowType, List<string> errors)
    {
        if (windowType == null) throw new ArgumentNullException(nameof(windowType));

        var declared = (WindowAttribute)Attribute.GetCustomAttribute(windowType, typeof(WindowAttribute), false);
        if (declared == null)
            errors.Add($"[Window] {windowType.Name}에 [Window]가 없습니다. 창 클래스에 구분과 성격을 적으세요(예: [Window(WindowPreset.ModalPopup)]).");
        else if (!IsWindowBand(declared.Options.Band))
            errors.Add($"[Window] {windowType.Name}의 구분({declared.Options.Band})은 창의 구분이 아닙니다. Window, Popup, System 가운데 하나여야 합니다.");
    }

    private static bool IsWindowBand(UISortBand band) => band == UISortBand.Window || band == UISortBand.Popup || band == UISortBand.System;
}

// 창 클래스에 붙이는 옵션(docs/UI_DESIGN.md 6-1, 10-12):
//   [Window(WindowPreset.ModalPopup)]                          프리셋 그대로
//   [Window(WindowPreset.ModalPopup, CloseOnOutside = false)]  프리셋에서 한 축만 고침
//   [Window(Band = UISortBand.System, Modal = true)]           프리셋 없이(나머지 축은 기본값)
// 이름 붙인 인자는 생성자(프리셋) 뒤에 적용되므로 프리셋을 고쳐 쓰는 모양이 된다.
// 상속되지 않는다: 창마다 자기 것을 적는다(없으면 창 목록 검사가 막는다).
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class WindowAttribute : Attribute
{
    private WindowOptions options;

    public WindowAttribute(WindowPreset preset = WindowPreset.None)
    {
        options = WindowOptions.Of(preset);
    }

    public UISortBand Band { get => options.Band; set => options.Band = value; }
    public WindowStackMode Stack { get => options.Stack; set => options.Stack = value; }
    public bool Modal { get => options.Modal; set => options.Modal = value; }
    public bool CloseOnOutside { get => options.CloseOnOutside; set => options.CloseOnOutside = value; }
    public bool CloseOnBack { get => options.CloseOnBack; set => options.CloseOnBack = value; }
    public WindowRegion Region { get => options.Region; set => options.Region = value; }

    public WindowOptions Options => options;
}
