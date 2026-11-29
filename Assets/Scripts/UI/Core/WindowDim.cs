using System;
using UnityEngine;
using UnityEngine.UI;

// 공용 딤 1장. 맨 위 모달 바로 아래(-1칸)에 놓여 그 밑의 터치를 막는다.
// 창마다 두면 겹칠 때마다 점점 까매진다.
// 그림과 입력은 따로 정한다(docs/UI_DESIGN.md 10-9): 입력은 논리상 맨 위 모달이 있을 때만, 그림(투명도)은 딤을 가진 창의 보이는 정도를
// 따른다(창의 그림과 같은 곡선, WindowHost.Visibility)(마지막 모달이 닫히면 입력은 바로 꺼지고 그림은 잔상과 함께 옅어진다). 정하는 것은 WindowManager다.
internal sealed class WindowDim
{
    private readonly Canvas canvas;
    private readonly GraphicRaycaster raycaster;
    private readonly Image image;

    public WindowDim(Transform uiRoot, Action onClicked)
    {
        canvas = UILayerFactory.CreateLayer("Dim", uiRoot, UISort.DimOrder((int)UISortBand.Popup));
        raycaster = canvas.gameObject.AddComponent<GraphicRaycaster>();
        image = UILayerFactory.CreateFullScreenImage("DimImage", canvas.transform, Color.clear);

        // 바깥 터치도 UI 클릭이라 같은 규칙(한 프레임 하나)을 지난다. 닫기라 소리는 내지 않는다.
        UIButton button = image.gameObject.AddComponent<UIButton>();
        button.Sound = UIButtonSound.None;
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => onClicked());

        Hide();
    }

    // blocksInput: 터치를 막는다(논리상 맨 위 모달이 있다). 아니면 그림만 그린다(닫힌 모달의 잔상과 함께 옅어지는 중).
    public void Show(int order, Color color, bool blocksInput)
    {
        if (canvas == null) return;

        canvas.enabled = true;
        raycaster.enabled = blocksInput;
        UISort.Apply(canvas, order);
        image.color = color;
    }

    public void Hide()
    {
        if (canvas == null) return;

        canvas.enabled = false;
        raycaster.enabled = false;
    }
}
