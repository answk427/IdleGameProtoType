// WindowManagerTests가 쓰는 창: [Window]를 적지 않은 창. 옵션 없는 창을 Bind하면 거부하는지 본다(docs/UI_DESIGN.md 10-12).
// 테스트용 창을 이 어셈블리에 두는 이유는 TestPopupAWindow 참고.
public sealed class TestNoOptionsArgs : IWindowArgs<TestNoOptionsWindow> { }

public sealed class TestNoOptionsWindow : UIWindow<TestNoOptionsArgs>
{
}
