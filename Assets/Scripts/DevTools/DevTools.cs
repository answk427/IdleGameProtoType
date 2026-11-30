using System;
using UnityEngine;
using UnityEngine.InputSystem;

// 개발자 도구의 진입점(docs/DEV_TOOLS.md).
//
// 에디터와 개발 빌드에만 있다. 이 어셈블리(IdleGameProtoType.DevTools)는 define constraint가
// `UNITY_EDITOR || DEVELOPMENT_BUILD`라 릴리스 빌드에서는 컴파일되지 않는다(T1).
// 게임 코드는 이 클래스를 모른다. 씬이 열리면 스스로 생기고, GameInitializer가 조립을 끝냈다는 신호(Initialized)에 붙는다(T2).
//
// 열기: 화면의 DEV 버튼, 키보드 `(에디터). 닫기: 닫기 버튼, Escape(안드로이드 뒤로가기).
// 화면(DEV 버튼과 패널)은 게임 UI와 같은 uGUI다(DevScreen, T3). 한 터치는 EventSystem이 맨 위의 대상 하나에게만 주고
// 개발자 도구의 Canvas가 맨 위라서, 패널을 여닫는 터치가 밑의 게임 UI에 닿지 않는다.
// 열려 있는 동안 InputBlocker를 쥐는 것은 터치 때문이 아니라 뒤로가기·키보드 같은 게임 입력을 멈추기 위해서다.
public sealed class DevTools : MonoBehaviour
{
    // 코드에서 같은 명령을 부르는 입구(에디터의 Pipeline script eval 등). 게임이 시작되기 전이나 게임 씬이 아니면 null.
    public static DevCommands Commands { get; private set; }

    private GameInitializer initializer;
    private DevScreen screen;
    private DevPanel panel;
    private HitboxOverlay overlay;
    private UIStateOverlay uiOverlay;
    private DevOverlayDrawer overlayDrawer;
    private IDisposable inputLease;
    private bool isOpen;

    // 도메인 리로드를 끈 플레이에서도 이전 플레이의 명령이 남지 않게 한다. 씬을 읽을 때마다 붙는다: 세션 다시 시작은 씬 다시 읽기다
    // (docs/SERVER_DESIGN.md 8-21). 도구의 GameObject는 그 씬에 있어 씬과 함께 사라진다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Commands = null;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // 첫 씬도 이것으로 온다. 같은 씬에 두 번 붙지 않게 이미 있으면 그대로 둔다.
    private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (FindAnyObjectByType<DevTools>() != null) return;
        GameInitializer found = FindAnyObjectByType<GameInitializer>();
        if (found == null) return; // 게임 씬이 아니다

        new GameObject("DevTools").AddComponent<DevTools>().Attach(found);
    }

    private void Attach(GameInitializer target)
    {
        initializer = target;
        if (target.IsInitialized) HandleInitialized(target);
        else target.Initialized += HandleInitialized;
    }

    private void HandleInitialized(GameInitializer target)
    {
        target.Initialized -= HandleInitialized;

        Commands = new DevCommands(target.Game, new DevBackupStore(SaveProfile.SaveDirectory), target.ServerCommands, target.FakeServer,
            target.SaveStorage);
        overlay = new HitboxOverlay(target.Game.World, target.BattleView.Views, target.PlayArea);
        uiOverlay = new UIStateOverlay(target.UIRoot);
        overlayDrawer = gameObject.AddComponent<DevOverlayDrawer>();
        overlayDrawer.Init(overlay, uiOverlay);

        screen = new DevScreen(transform, () => SetOpen(!isOpen));
        panel = new DevPanel(Commands, overlay, uiOverlay, screen.PanelArea, () => SetOpen(false));
    }

    private void Update()
    {
        if (screen == null) return;

        screen.FitToScreen();
        if (isOpen) panel.Tick();
        overlayDrawer.Refresh();

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        if (keyboard.backquoteKey.wasPressedThisFrame) SetOpen(!isOpen);
        else if (isOpen && keyboard.escapeKey.wasPressedThisFrame) SetOpen(false);
    }

    private void SetOpen(bool open)
    {
        if (isOpen == open) return;
        isOpen = open;
        screen.SetOpen(open);

        if (open)
        {
            panel.OnOpened();
            // 사용자가 닫을 때까지 쥐는 차단이라 오래 걸려도 경고하지 않는다. 스피너도 필요 없다.
            inputLease = initializer.UIRoot.InputBlocker?.Acquire("개발자 도구 패널", showSpinner: false, warnIfLong: false);
        }
        else
        {
            ReleaseInput();
        }
    }

    private void ReleaseInput()
    {
        inputLease?.Dispose();
        inputLease = null;
    }

    private void OnEnable() => screen?.SetVisible(true);

    private void OnDisable()
    {
        if (screen != null)
        {
            if (isOpen) SetOpen(false);
            screen.SetVisible(false);
        }
        isOpen = false;
        ReleaseInput();
    }

    private void OnDestroy()
    {
        if (initializer != null) initializer.Initialized -= HandleInitialized;
        Commands = null;
    }
}
