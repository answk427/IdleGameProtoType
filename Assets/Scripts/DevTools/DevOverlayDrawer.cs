using UnityEngine;

// 그림만 그리는 개발자 도구 오버레이(판정 몸, UI 상태)를 IMGUI로 그린다. 터치를 받지 않으므로 IMGUI여도 게임 UI와 입력이 겹치지 않는다.
// 둘 다 꺼져 있으면 이 컴포넌트를 꺼서 OnGUI가 아예 돌지 않게 한다(IMGUI는 도는 것만으로 매 프레임 할당이 생겨 측정을 흐린다).
public sealed class DevOverlayDrawer : MonoBehaviour
{
    private HitboxOverlay hitboxes;
    private UIStateOverlay uiState;

    public void Init(HitboxOverlay hitboxOverlay, UIStateOverlay uiStateOverlay)
    {
        hitboxes = hitboxOverlay;
        uiState = uiStateOverlay;
        Refresh();
    }

    // 켜고 끈 뒤에 부른다(DevTools.Update).
    public void Refresh() => enabled = (hitboxes != null && hitboxes.Enabled) || (uiState != null && uiState.Enabled);

    private void OnGUI()
    {
        hitboxes?.Draw(Camera.main, DevUi.Unit);
        uiState?.Draw(DevUi.Unit);
    }
}
