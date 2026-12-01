using System;
using System.Collections.Generic;
using UnityEngine;

// 하단 탭바의 View(씬에 배치된 HUD 위젯). 버튼을 tabs 목록(종류, 아이콘)으로 만들고, 누르면 알리기만 한다.
// 탭 추가/삭제는 tabs 목록 항목만 늘리거나 줄이면 된다(이름은 화면 글 표의 tab.<종류>.name, TextKeys.TabName).
// 균등 배치는 tabContainer의 HorizontalLayoutGroup이 한다. 버튼 하나의 부품은 TabButton(프리팹)이 갖는다.
// 이름은 UIRoot.Prepare가, 어느 탭이 열리는지·잠겼는지·무엇이 선택됐는지는 TabBarPresenter가 정한다.
// Presenter가 없으면(시작 실패) 모든 탭이 잠긴 모양이고 눌러도 아무 일이 없다.
public class TabBar : MonoBehaviour, ITabBarView
{
    [Serializable]
    public class TabDefinition
    {
        public UITabType tabType;
        [OptionalReference] public Sprite icon; // 없으면 탭 버튼 프리팹의 그림 그대로
    }

    [SerializeField] private TabButton tabButtonPrefab;
    [SerializeField] private Transform tabContainer;
    [SerializeField] private List<TabDefinition> tabs = new List<TabDefinition>();

    [Header("연출")]
    [Tooltip("선택된 탭 버튼의 배경색")]
    [SerializeField] private Color selectedColor = new Color(1f, 0.86f, 0.45f, 1f);

    private readonly List<TabButton> buttons = new List<TabButton>(); // tabTypes와 같은 번호
    private readonly List<UITabType> tabTypes = new List<UITabType>();

    public event Action<UITabType> TabTapped;

    public IReadOnlyList<UITabType> Tabs => tabTypes;

    // Presenter는 GameInitializer.Start(다른 Start보다 먼저)에서 생기므로 버튼은 Awake에서 만든다.
    private void Awake()
    {
        foreach (TabDefinition def in tabs)
        {
            if (tabTypes.Contains(def.tabType))
            {
                Debug.LogError($"[TabBar] 탭이 두 번 있습니다: {def.tabType}");
                continue;
            }

            UITabType type = def.tabType;
            TabButton button = Instantiate(tabButtonPrefab, tabContainer);
            button.Bind(def.icon, () => TabTapped?.Invoke(type));

            buttons.Add(button);
            tabTypes.Add(type);
        }
    }

    public void SetLabel(UITabType tab, string label) => Find(tab)?.SetLabel(label);

    public void SetLocked(UITabType tab, bool locked) => Find(tab)?.SetLocked(locked);

    public void SetBadge(UITabType tab, bool visible) => Find(tab)?.SetBadge(visible);

    public void SetSelected(UITabType tab)
    {
        for (int i = 0; i < buttons.Count; i++) buttons[i].SetSelected(tabTypes[i] == tab, selectedColor);
    }

    // 목록에 없는 탭이면 null(Presenter는 이 탭바의 Tabs만 묻는다).
    private TabButton Find(UITabType tab)
    {
        int index = tabTypes.IndexOf(tab);
        return index >= 0 ? buttons[index] : null;
    }
}
