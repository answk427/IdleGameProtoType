using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

// 개발자 도구 화면(docs/DEV_TOOLS.md T3): 코드로 만든 uGUI. 2026-11-28에 IMGUI에서 바꿨다(IMGUI와 uGUI가 같은 터치를 따로 처리해
// 패널을 여닫는 터치가 밑의 모달을 닫았다, 기기 호출 스택으로 확인). 한 터치가 한 대상에게만 가는지는 EventSystem의 일이라
// 기기에서 본다. 여기서는 그 전제를 본다: 맨 위 Canvas, 모든 버튼이 UIButton, 열고 닫기, 버튼이 명령을 부름, 두 번 눌러야 하는 명령.
[TestFixture]
public class DevScreenTests
{
    private GameObject parent;
    private string backupRoot;

    [SetUp]
    public void SetUp()
    {
        parent = new GameObject("DevScreenTests");
        backupRoot = Path.Combine(Path.GetTempPath(), "IdleGameDevScreenTests_" + System.Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(parent);
        if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, true);
    }

    private (DevScreen Screen, DevPanel Panel, Game Game) Build()
    {
        Game game = new HeadlessGame(new PlayerSaveData { gold = 50 }, challengeBosses: false, record: false).Game;
        var commands = new DevCommands(game, new DevBackupStore(backupRoot));
        DevScreen screen = null;
        screen = new DevScreen(parent.transform, () => screen.SetOpen(!screen.IsOpen));
        var panel = new DevPanel(commands, null, null, screen.PanelArea, () => screen.SetOpen(false));
        return (screen, panel, game);
    }

    // 글이 label인 버튼들(만든 순서).
    private static (UIButton Button, Text Label)[] All(DevScreen screen, string label) =>
        screen.Canvas.GetComponentsInChildren<UIButton>(true)
            .Select(b => (b, b.GetComponentInChildren<Text>(true)))
            .Where(p => p.Item2 != null && p.Item2.text == label)
            .ToArray();

    private static (UIButton Button, Text Label) Find(DevScreen screen, string label)
    {
        (UIButton, Text)[] found = All(screen, label);
        Assert.IsNotEmpty(found, $"'{label}' 버튼이 없다");
        return found[0];
    }

    [Test]
    public void Screen_IsOneOverlayCanvas_AboveEveryGameUILayer()
    {
        (DevScreen screen, _, _) = Build();

        Assert.AreEqual(RenderMode.ScreenSpaceOverlay, screen.Canvas.renderMode);
        Assert.IsNotNull(screen.Canvas.GetComponent<GraphicRaycaster>(), "게임 UI와 같은 EventSystem이 터치를 나눈다");
        Assert.Greater(screen.Canvas.sortingOrder, UISort.InputBlockOrder);
        Assert.Greater(screen.Canvas.sortingOrder, UISort.FadeOrder);
        Assert.AreEqual(1, screen.Canvas.GetComponentsInChildren<Canvas>(true).Length, "중첩 Canvas 없이 한 장");
    }

    // 화면 UI의 모든 버튼은 UIButton(한 프레임에 클릭 하나, docs/UI_DESIGN.md 10-6). 코드로 만든 버튼도.
    [Test]
    public void EveryButton_IsAUIButton()
    {
        (DevScreen screen, _, _) = Build();

        Selectable[] selectables = screen.Canvas.GetComponentsInChildren<Selectable>(true);
        Assert.IsNotEmpty(selectables);
        foreach (Selectable s in selectables.Where(s => s is Button))
            Assert.IsInstanceOf<UIButton>(s, s.name);
    }

    // 닫혀 있으면 DEV 버튼만, 열려 있으면 화면 전체 판과 패널이 터치를 받는다.
    [Test]
    public void OpenAndClose_SwapTheToggleButtonAndThePanel()
    {
        (DevScreen screen, _, _) = Build();
        Assert.IsFalse(screen.IsOpen);
        Assert.IsTrue(screen.ToggleButton.gameObject.activeSelf);

        Find(screen, "DEV").Button.onClick.Invoke();
        Assert.IsTrue(screen.IsOpen);
        Assert.IsFalse(screen.ToggleButton.gameObject.activeSelf);
        Image block = screen.Canvas.GetComponentsInChildren<Image>(true).First(i => i.name == "TouchBlock");
        Assert.IsTrue(block.raycastTarget && block.gameObject.activeInHierarchy, "패널 밖의 터치도 먹는다");

        Find(screen, "닫기").Button.onClick.Invoke();
        Assert.IsFalse(screen.IsOpen);
        Assert.IsTrue(screen.ToggleButton.gameObject.activeSelf);
    }

    // 버튼 줄은 남는 높이를 받지 않는다: 머리 줄이 스크롤 칸과 남는 높이를 나눠 가져 세로로 늘어났었다(2026-11-28 기기 화면).
    [Test]
    public void Rows_KeepTheirHeight_AndTheScrollTakesTheRest()
    {
        (DevScreen screen, DevPanel panel, _) = Build();
        screen.SetOpen(true);
        panel.OnOpened();
        LayoutRebuilder.ForceRebuildLayoutImmediate(screen.PanelArea);

        RectTransform header = screen.PanelArea.GetChild(0) as RectTransform;
        Assert.AreEqual("Row", header.name);
        Assert.AreEqual(44f, header.rect.height, 0.01f, "머리 줄");
        RectTransform scroll = screen.PanelArea.Find("Scroll") as RectTransform;
        float others = 0f;
        foreach (RectTransform child in screen.PanelArea) if (child != scroll) others += child.rect.height;
        Assert.Greater(scroll.rect.height, others, "남는 높이는 스크롤 칸이 받는다");
    }

    [Test]
    public void Buttons_CallTheCommands()
    {
        (DevScreen screen, DevPanel panel, Game game) = Build();
        screen.SetOpen(true);
        panel.OnOpened();

        Find(screen, "골드 x10").Button.onClick.Invoke(); // 50 + max(50 × 9, 10000), DevCommandsTests와 같은 규칙
        Assert.AreEqual(10050d, game.Session.Gold.Value.ToDouble());
    }

    // 덮어쓰는 명령은 두 번 눌러야 실행된다. 첫 번째는 확인 표시만.
    [Test]
    public void OverwritingCommands_NeedASecondTap()
    {
        (DevScreen screen, DevPanel panel, Game game) = Build();
        screen.SetOpen(true);
        panel.OnOpened();
        All(screen, ">").Last().Button.onClick.Invoke(); // ">"는 스테이지와 레벨 둘. 뒤의 것이 레벨: 목표 레벨 2

        (UIButton Button, Text Label) setLevel = Find(screen, "레벨 지정");
        setLevel.Button.onClick.Invoke();
        Assert.AreEqual(1, game.Session.Stats.Level.Value, "첫 번째는 확인 표시만");
        Assert.AreEqual("한 번 더 누르면 실행", setLevel.Label.text);

        setLevel.Button.onClick.Invoke();
        Assert.AreEqual(2, game.Session.Stats.Level.Value);
        Assert.AreEqual("레벨 지정", setLevel.Label.text);
    }
}
