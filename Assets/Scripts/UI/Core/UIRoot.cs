using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// 화면 UI의 진입점이자 조립 지점 (docs/UI_DESIGN.md 3장). 준비는 두 단계다:
// - Prepare: 창 시스템(정렬 구분, 입력 차단, WindowManager, 뒤로가기, 토스트, 확인창)과 세션이 필요 없는 창
//   (세이브 오류 창, 확인창), HUD의 고정 글(화면 글 표, docs/UI_DESIGN.md 10-11).
//   GameInitializer가 참조 검사 직후 항상 부른다. 그래서 창 시스템은 시작의 성공과 실패가 같은 코드로 준비된다.
// - BindGame: 게임이 시작될 때만. 게임(Game)과 서버 명령(IServerCommands)이 필요한 것(HUD Presenter, 탭과 스킬 창, 상점·장비 탭과
//   뽑기 결과 창, 페이드).
// 시작을 멈추면(세이브를 읽지 못함 등) BindGame 대신 ShowSaveError를 부르고, 사용자가 고른 복구가 통하면 그 뒤에 BindGame을
// 부른다(docs/UI_DESIGN.md 10-8). HUD 위젯은 Presenter가 없으면 숨어 있거나(값을 보이는 위젯) 아무 일도 하지 않는다(탭바).
//
// 창(탭 내용, 팝업, 치명 오류)은 전부 WindowManager가 열고 닫는다. 씬에 배치된 것은 HUD 위젯뿐이다.
// 그리는 순서는 정렬 구분(UISortBand)이다. 씬의 HUD Canvas에도 여기서 구분을 넣는다:
// HUD·탭바(StaticCanvas) = Hud, 데미지 숫자(DynamicCanvas) = Fx. 창(Window, Popup), 토스트, 전환 페이드(Fade)는 그 위이고,
// 시스템 창(System)과 입력 차단은 페이드보다도 위다(게임이 멈춘 화면 위에서도 시스템 창을 누를 수 있다, docs/SERVER_DESIGN.md 8-22).
//
// 화면 영역(docs/UI_DESIGN.md 9장 3차 SafeArea·하단 UI 영역):
// - 안전 영역(Screen.safeArea: 노치·둥근 모서리·시스템 바를 피한 곳)은 HUD Canvas와 창의 내용 칸에 적용한다.
//   딤, 페이드, 데미지 숫자 층은 화면 전체를 덮는다. 안전 영역이나 화면 크기가 바뀌면 프레임 할 일이 다시 맞춘다(LayoutChanged).
// - 하단 UI의 높이는 HUD 한 곳(씬의 BottomUIRoot와 그 안의 TabContent)이 원천이다. 탭 창은 열릴 때 TabContent의 자리에 놓이고
//   (WindowRegion.TabContent), 플레이 영역의 바닥(PlayAreaBounds)은 BottomUIRoot의 윗변이다. 예전에는 같은 비율이 세 곳에 있었다.
[RequireComponent(typeof(Canvas))]
public class UIRoot : MonoBehaviour
{
    [SerializeField] private WindowRegistry registry;

    [Header("Fade 구분 (전환 페이드)")]
    [SerializeField] private Canvas fadeLayer;
    [SerializeField] private FadeController fadeController;

    [Header("토스트 (Toast 구분, 스택 밖)")]
    [SerializeField] private ToastView toastPrefab;

    [Header("입력 차단")]
    [Tooltip("기다림이 길어지면 보이는 스피너(모양과 회전 속도는 프리팹). 언제 보일지는 화면 설정의 스피너 지연")]
    [SerializeField] private InputSpinner spinnerPrefab;

    [Header("소리 (UIButton 클릭)")]
    [SerializeField] private UISoundSet soundSet;

    [Header("HUD 위젯 (View, Presenter는 여기서 만든다)")]
    [SerializeField] private PlayerHud playerHud;
    [SerializeField] private BossChallengeButton bossChallengeButton;
    [SerializeField] private StageAnnouncement stageAnnouncement;
    [SerializeField] private TabBar tabBar;

    [Header("정렬 구분 (씬의 HUD Canvas)")]
    [Tooltip("HUD, 보스 버튼, 스테이지 안내, 탭바가 있는 Canvas → Hud 구분")]
    [SerializeField] private Canvas hudCanvas;
    [Tooltip("데미지 숫자가 있는 Canvas → Fx 구분(HUD 아래, GraphicRaycaster 없음)")]
    [SerializeField] private Canvas fxCanvas;

    [Header("화면 영역")]
    [Tooltip("HUD의 탭 내용 영역(BottomUIRoot 안, 탭바 위). 탭 창이 이 자리에 놓인다")]
    [SerializeField] private RectTransform tabContentArea;

    private readonly CompositeDisposable disposables = new CompositeDisposable();

    // 매 프레임 할 일(창, 입력 차단, 토스트, HUD). 준비할 때 한 번 만들고 Update가 하나씩 격리해 부른다(구조 점검 C4):
    // 하나가 예외를 내도 나머지는 돈다. 대리자를 미리 만들어 두어 프레임마다 할당하지 않는다.
    private readonly List<Action> frameTicks = new List<Action>();

    private WindowManager windows;
    private InputBlocker inputBlocker;
    private ToastService toasts;
    private DialogService dialogs;
    private UIText text;
    private BackNavigator backNavigator;
    private InputAction backAction;
    private bool isGameBound;

    // 안전 영역의 원천(기기가 정한다. 에디터 플레이에서는 화면 전체). 마지막으로 맞춘 값과 화면 크기.
    private readonly Func<Rect> safeArea = () => Screen.safeArea;
    private Rect appliedSafeArea;
    private Vector2Int appliedScreen;

    // 화면 영역(안전 영역, 화면 크기)이 바뀌어 HUD와 창의 자리를 다시 맞췄다. 조립 지점이 플레이 영역에 전한다.
    public event Action LayoutChanged;

    // Prepare 뒤에만 있다(게임 시작에 실패해도 있다). 창이 아닌 화면(개발 도구 패널)도 같은 입력 차단을 쓴다.
    public InputBlocker InputBlocker => inputBlocker;

    // 지금 UI 상태(창 스택, 딤, 입력 차단 이유, 토스트)를 사본에 채운다. 개발자 도구의 UI 상태 표시가 읽는다.
    // Prepare 전이면 비어 있다.
    public void Describe(UIDebugSnapshot into)
    {
        into.Clear();
        if (windows == null) return;

        windows.Describe(into);
        inputBlocker.Describe(into);
        into.Toast = toasts.Current;
    }

    // 창 시스템을 준비한다. 세션이 없어도 된다. settings는 화면 설정 한 벌(클라이언트 설정 에셋, 조립 지점이 넘긴다. 값 검사는
    // 조립 지점의 구성 검사). text는 화면 글(데이터 한 벌의 글 표, docs/UI_DESIGN.md 10-11): 창과 Presenter에 넘기고, HUD의 고정 글
    // (TextLabel, 탭 이름)은 여기서 채운다(게임이 시작하지 않아도 보인다). 참조나 설정이 빠졌으면 false(에러 로그, 창을 띄울 수 없다).
    public bool Prepare(UISettings settings, UIText text)
    {
        if (windows != null) return true;

        var referenceErrors = new List<string>();
        CollectReferenceErrors(referenceErrors);
        if (settings == null) referenceErrors.Add("[UIRoot] 화면 설정(UISettings)이 없습니다.");
        if (text == null) referenceErrors.Add("[UIRoot] 화면 글(UIText)이 없습니다.");
        if (referenceErrors.Count > 0)
        {
            foreach (string error in referenceErrors) Debug.LogError(error);
            return false;
        }

        this.text = text;
        UISort.Apply(fadeLayer, UISort.FadeOrder);
        UISort.Apply(hudCanvas, (int)UISortBand.Hud);
        UISort.Apply(fxCanvas, (int)UISortBand.Fx);
        ApplySafeArea();

        inputBlocker = new InputBlocker(transform, settings.Timings.SpinnerDelaySeconds, spinnerPrefab);
        windows = new WindowManager(transform, registry, inputBlocker, settings, text, () => Time.unscaledTime, RegionOf);
        toasts = CreateToasts();
        dialogs = new DialogService(windows);
        backNavigator = new BackNavigator(() => inputBlocker.IsBlocked.Value, windows.Back, dialogs, QuitGame, text);
        CreateSoundPlayer().AddTo(disposables);

        BindSystemWindows();
        WriteHudText();

        frameTicks.Add(CheckLayout);
        frameTicks.Add(windows.Tick); // 창마다 다시 격리한다(WindowManager.Tick)
        frameTicks.Add(inputBlocker.Tick);
        frameTicks.Add(toasts.Tick);

        inputBlocker.IsBlocked.Subscribe(_ => RefreshNavigation()).AddTo(disposables);
        windows.HasModal.Subscribe(_ => RefreshNavigation()).AddTo(disposables);

        // 안드로이드 뒤로가기도 Escape로 들어온다.
        backAction = new InputAction("Back", InputActionType.Button, "<Keyboard>/escape");
        backAction.performed += HandleBack;
        backAction.Enable();
        return true;
    }

    // 게임이 시작될 때만 부른다(Prepare 뒤). UI는 게임(Game: 진행도, 서버 소유 상태, 흐름, 플레이어 전투 상태와 명령), 서버 명령
    // (IServerCommands: 뽑기·무료 보석, docs/SERVER_DESIGN.md 8-9)과 그림 자산(Presentation: 스킬 아이콘)만 본다.
    // 뷰 객체(GameObject)를 거치지 않는다(docs/COMBAT_ARCHITECTURE.md 12절 D45).
    public void BindGame(Game game, Presentation presentation, IServerCommands serverCommands)
    {
        if (serverCommands == null) throw new ArgumentNullException(nameof(serverCommands));
        if (isGameBound) return;
        if (windows == null)
        {
            Debug.LogError("[UIRoot] Prepare가 끝나지 않아 게임 UI를 연결하지 않습니다.");
            return;
        }
        isGameBound = true;

        fadeController.Initialize(inputBlocker, game.Flow, game.Suspended);
        BindGameWindows(game.Session, presentation.Skills, game.Player);
        BindServerWindows(game, serverCommands);
        BindHudWidgets(game.Session, game.Player, game.Flow, serverCommands);
    }

    // 시작을 멈췄다는 안내(System 구분, 바깥 터치·뒤로가기로 닫히지 않음, docs/UI_DESIGN.md 10-8). 사용자가 고른 복구가 결과다
    // (Closed). 게임 종료는 창이 직접 한다. 창을 띄울 수 없으면(Prepare 전) Failed가 바로 온다.
    public Awaitable<WindowResult<SaveRecovery>> ShowSaveError(SaveErrorArgs args)
    {
        WindowHandle<SaveRecovery> handle = OpenSaveError(args);
        if (handle != null) return handle.Closed;

        var failed = new AwaitableCompletionSource<WindowResult<SaveRecovery>>();
        failed.SetResult(new WindowResult<SaveRecovery>(WindowStatus.Failed, default));
        return failed.Awaitable;
    }

    // 같은 창을 손잡이로 연다(실행 중 연결 끊김: 연결이 돌아오면 부르는 쪽이 닫는다, docs/SERVER_DESIGN.md 8-21). Prepare 전이면 null.
    public WindowHandle<SaveRecovery> OpenSaveError(SaveErrorArgs args)
    {
        if (windows != null) return windows.Open(args);
        Debug.LogError("[UIRoot] Prepare가 끝나지 않아 세이브 오류 창을 띄울 수 없습니다.");
        return null;
    }

    // 서버가 진행도를 받지 않아 서버에 마지막으로 저장된 진행도로 되돌렸다는 안내(docs/SERVER_DESIGN.md 8-18).
    public void ShowProgressRestored() => ShowNotice(TextKeys.ProgressRestored.Title, TextKeys.ProgressRestored.Message);

    // 서버에 다른 기기가 진행한 세이브가 있어 그것으로 이어 간다는 안내(docs/SERVER_DESIGN.md 8-20).
    public void ShowProgressFromOtherDevice() => ShowNotice(TextKeys.ProgressOtherDevice.Title, TextKeys.ProgressOtherDevice.Message);

    // 기기에 남은 옛 세이브 파일을 읽지 못해 옮겨 두고 서버의 진행도(없으면 처음)로 시작했다는 안내(docs/SERVER_DESIGN.md 8-20).
    public void ShowLegacySaveUnreadable() => ShowNotice(TextKeys.LegacySaveUnreadable.Title, TextKeys.LegacySaveUnreadable.Message);

    // 버튼 하나인 안내, 답은 쓰지 않는다. 다른 확인창이 떠 있으면(종료 확인 등) 열리지 않는다(DialogService가 경고). 알릴 일은 이미 끝났다.
    // 예외는 여기서 로그로 바꾸므로 async void로 시작해도 새지 않는다.
    private async void ShowNotice(string titleKey, string messageKey)
    {
        if (dialogs == null)
        {
            Debug.LogError($"[UIRoot] Prepare가 끝나지 않아 안내({titleKey})를 띄울 수 없습니다.");
            return;
        }
        try
        {
            await dialogs.Confirm(ConfirmArgs.Notice(text.Get(titleKey), text.Get(messageKey)));
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    // 세션이 없어도 여는 창. 시작에 실패했을 때도 열 수 있어야 한다.
    private void BindSystemWindows()
    {
        windows.Bind<SaveErrorWindow, SaveErrorArgs, SaveRecovery>((view, args, window) => new SaveErrorPresenter(view, args, window, QuitGame, text));
        windows.Bind<ConfirmDialogWindow, ConfirmArgs, bool>((view, args, window) => new ConfirmDialogPresenter(view, args, window, text));
    }

    // HUD의 고정 글: 프리팹·씬의 TextLabel(보스 도전 등)과 탭 이름. 게임과 무관해서 시작에 실패해도(세이브 오류 창 뒤) 맞는 글이다.
    private void WriteHudText()
    {
        TextLabel.ApplyAll(hudCanvas.gameObject, text);
        TabBarPresenter.WriteTabNames(tabBar, text);
    }

    // 토스트는 창이 아니라 스택 밖의 층 하나다(뒤로가기·AlreadyOpen·입력 차단과 무관, docs/UI_DESIGN.md 10-6).
    // 층에 GraphicRaycaster를 두지 않아 밑의 터치를 가로채지 않는다(Fx Canvas와 같은 규칙).
    private ToastService CreateToasts()
    {
        Canvas layer = UILayerFactory.CreateLayer("Toast", transform, (int)UISortBand.Toast);
        ToastView view = Instantiate(toastPrefab, layer.transform, false);
        return new ToastService(view, () => Time.unscaledTime);
    }

    // 버튼 클릭 소리를 내는 한 곳(UIButtonEvents를 구독한다). 2D 소리라 위치와 무관하다.
    private UISoundPlayer CreateSoundPlayer()
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        return new UISoundPlayer(soundSet.Get, source.PlayOneShot);
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void BindGameWindows(GameSession session, IReadOnlyList<SkillEntry> skills, PlayerCombat player)
    {
        // 쿨다운은 저장되지 않는 전투 상태라 세션이 아니라 플레이어 전투(PlayerCombat)가 갖는다. Presenter에는 읽는 함수만 넘긴다.
        // 쿨다운은 시뮬레이션 시계 기준의 준비 시각이라, 지금 시각을 아는 쪽에 비율을 묻는다. 스킬 id로 묻는다(구조 점검 C3).
        float SkillCooldownRatio(int skillId) => player.GetSkillCooldownRatio(skillId);

        // 진행도를 바꾸는 버튼은 세션의 검사된 명령을 부른다(구조 점검 C2: 검사 없는 쓰기는 UI에서 컴파일되지 않는다).
        windows.Bind<CharacterTabWindow, CharacterTabArgs>((view, args, window) =>
            new CharacterTabPresenter(view, session, toasts, text));

        windows.Bind<SkillTabWindow, SkillTabArgs>((view, args, window) =>
            new SkillTabPresenter(view, session.Stats, skills, SkillCooldownRatio, player.RequestSkillSlot, OpenSkillManage));

        windows.Bind<SkillManageWindow, SkillManageArgs>((view, args, window) =>
            new SkillManagePresenter(view, session, skills, SkillCooldownRatio, window, toasts, text));
    }

    private void OpenSkillManage() => windows.Open<SkillManageWindow>(new SkillManageArgs());

    // 서버가 판정하는 기능의 창(docs/SERVER_DESIGN.md 8-9). 서버 소유 상태는 읽기만 하고, 바꾸는 것은 서버 명령(응답)이다.
    // 서버 명령의 UI 규칙(입력 차단, 거절 토스트, 응답 없음 확인창)은 Presenter마다 하나씩 갖는 ServerCommandFlow다(Presenter와 함께 버려진다).
    private void BindServerWindows(Game game, IServerCommands serverCommands)
    {
        ServerCommandFlow NewFlow() => new ServerCommandFlow(serverCommands, reason => inputBlocker.Acquire(reason), dialogs, toasts, text);

        windows.Bind<ShopTabWindow, ShopTabArgs>((view, args, window) =>
            new ShopTabPresenter(view, serverCommands, game.Server, game.Data.Gacha, game.Data.Equipment, NewFlow(), toasts,
                pulls => windows.Open<GachaResultWindow>(new GachaResultArgs(pulls)), text));

        windows.Bind<GachaResultWindow, GachaResultArgs>((view, args, window) =>
            new GachaResultPresenter(view, args, game.Data.Equipment, window, text));

        windows.Bind<EquipmentTabWindow, EquipmentTabArgs>((view, args, window) =>
            new EquipmentTabPresenter(view, game.Server, game.Data.Equipment, text));
    }

    // 씬에 배치된 HUD 위젯. 창이 아니라 WindowManager를 거치지 않고, Presenter의 수명은 UIRoot와 같다.
    private void BindHudWidgets(GameSession session, PlayerCombat player, IEncounterFlow flow, IServerCommands serverCommands)
    {
        // 보스전 남은 시간은 흐름의 제한 시각과 시뮬레이션 시계로 계산한다(매 프레임 값, Tick).
        PlayerHudPresenter hudPresenter = new PlayerHudPresenter(playerHud, session.Stats, session.Gold, player.Hp,
            () => flow.BossDeadline, () => flow.Now, text).AddTo(disposables);
        frameTicks.Add(hudPresenter.Tick);
        new BossChallengePresenter(bossChallengeButton, flow).AddTo(disposables);
        new StageAnnouncementPresenter(stageAnnouncement, flow.CurrentStageNumber, text).AddTo(disposables);

        // 탭 = Exclusive 창. 여기 있는 탭(내용 창이 있는 탭)만 해금되면 열리고, 나머지는 "준비 중"이다.
        // 탭 창을 여는 함수는 탭바 Presenter만 받는다. 탭(UI) → 콘텐츠(게임)의 짝은 여기서 맺는다.
        // 레드닷 묶음(어느 탭에 어느 조건)은 화면 구성이라 UI가 정하고, 조건 하나하나는 게임 쪽 파생 상태다(5-8).
        var characterBadge = new DerivedProperty<bool>(
            () => session.Stats.CanLevelUp.Value || session.CanBuyUpgrade.Value,
            session.Stats.CanLevelUp, session.CanBuyUpgrade).AddTo(disposables);

        TabEntry Tab(GameContent content, Func<WindowHandle> open, IReadOnlyReactiveProperty<bool> badge) =>
            new TabEntry(open, session.Unlocks.IsUnlocked(content), () => session.Unlocks.ConditionOf(content), badge);

        var tabs = new Dictionary<UITabType, TabEntry>
        {
            [UITabType.Character] = Tab(GameContent.Character, () => windows.Open<CharacterTabWindow>(new CharacterTabArgs()), characterBadge),
            [UITabType.Skill] = Tab(GameContent.Skill, () => windows.Open<SkillTabWindow>(new SkillTabArgs()), session.Stats.HasLearnableSkill),
            // 상점 탭 레드닷 = 무료 보석을 받을 수 있음(서버 시각 추정, 그 시각을 지날 때 명령 서비스의 Tick이 다시 계산한다). 장비 탭은 레드닷이 없다.
            [UITabType.Shop] = Tab(GameContent.Shop, () => windows.Open<ShopTabWindow>(new ShopTabArgs()), serverCommands.FreeGemReady),
            [UITabType.Equipment] = Tab(GameContent.Equipment, () => windows.Open<EquipmentTabWindow>(new EquipmentTabArgs()), null),
        };
        new TabBarPresenter(tabBar, tabs, () => windows.CloseBelow(UISortBand.System), toasts, text).AddTo(disposables);
    }

    // ── 화면 영역 ──

    // 영역의 화면 비율 사각형(창 내용 칸의 자리).
    private Rect RegionOf(WindowRegion region)
    {
        var screen = new Vector2(Screen.width, Screen.height);
        switch (region)
        {
            case WindowRegion.TabContent:
                return ScreenSpace.TryNormalizedRect(tabContentArea, out Rect tab) ? UILayout.Clamp01(tab) : new Rect(0f, 0f, 1f, 1f);
            default:
                return UILayout.Normalize(safeArea(), screen);
        }
    }

    // HUD Canvas를 안전 영역에 맞춘다. 탭 내용 영역(HUD 안)도 따라 움직인다.
    private void ApplySafeArea()
    {
        appliedSafeArea = safeArea();
        appliedScreen = new Vector2Int(Screen.width, Screen.height);
        UILayout.Stretch((RectTransform)hudCanvas.transform, UILayout.Normalize(appliedSafeArea, appliedScreen));
        Canvas.ForceUpdateCanvases();
    }

    // 안전 영역이나 화면 크기가 바뀌었으면 HUD와 열린 창을 다시 맞추고 알린다(기기에서 드물다: 접는 기기, 컷아웃 설정).
    private void CheckLayout()
    {
        if (safeArea() == appliedSafeArea && Screen.width == appliedScreen.x && Screen.height == appliedScreen.y) return;

        ApplySafeArea();
        windows.RefreshRegions();
        LayoutChanged?.Invoke();
    }

    // 할 일이 없으면(Prepare 전) 아무것도 하지 않는다. HUD는 게임이 시작될 때만 목록에 들어간다.
    private void Update()
    {
        for (int i = 0; i < frameTicks.Count; i++)
        {
            try
            {
                frameTicks[i]();
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
        }
    }

    private void OnDestroy()
    {
        if (windows == null) return;

        backAction.performed -= HandleBack;
        backAction.Disable();
        backAction.Dispose();

        // HUD Presenter(탭바 포함)를 먼저 버린다. 창을 닫을 때 나오는 알림에 파괴 중인 위젯이 반응하지 않게.
        disposables.Dispose();
        windows.Dispose();
    }

    // 입력 차단 중 무시 → 맨 위 창 → 창이 없으면 종료 확인창(BackNavigator).
    private void HandleBack(InputAction.CallbackContext _) => backNavigator.HandleBack();

    // 모달과 입력 차단은 터치만 막아서는 부족하다. 키보드 이동/Submit이 밑의 버튼을 누를 수 있다.
    private void RefreshNavigation()
    {
        if (EventSystem.current == null) return;

        EventSystem.current.sendNavigationEvents = !inputBlocker.IsBlocked.Value && !windows.HasModal.Value;
    }

    // 씬 참조와 창 목록의 오류. Prepare가 먼저 보고(로그), 빌드와 테스트는 GameInitializer.CollectCompositionErrors로 같은 것을 본다.
    // 창 목록: UI 어셈블리의 모든 창 형식에 프리팹이 하나씩 있어야 한다(없으면 그 창을 처음 열 때에야 실패한다).
    public void CollectReferenceErrors(List<string> errors)
    {
        if (registry == null) errors.Add("[UIRoot] registry(WindowRegistry)가 연결되지 않았습니다.");
        else registry.CollectErrors(WindowTypes(), errors);
        if (fadeLayer == null) errors.Add("[UIRoot] fadeLayer가 연결되지 않았습니다.");
        if (fadeController == null) errors.Add("[UIRoot] fadeController가 연결되지 않았습니다.");
        if (toastPrefab == null) errors.Add("[UIRoot] toastPrefab(ToastView)이 연결되지 않았습니다.");
        if (spinnerPrefab == null) errors.Add("[UIRoot] spinnerPrefab(InputSpinner)이 연결되지 않았습니다.");
        if (soundSet == null) errors.Add("[UIRoot] soundSet(UISoundSet)이 연결되지 않았습니다.");
        if (playerHud == null) errors.Add("[UIRoot] playerHud가 연결되지 않았습니다.");
        if (hudCanvas == null) errors.Add("[UIRoot] hudCanvas(StaticCanvas)가 연결되지 않았습니다.");
        if (fxCanvas == null) errors.Add("[UIRoot] fxCanvas(DynamicCanvas)가 연결되지 않았습니다.");
        if (bossChallengeButton == null) errors.Add("[UIRoot] bossChallengeButton이 연결되지 않았습니다.");
        if (stageAnnouncement == null) errors.Add("[UIRoot] stageAnnouncement가 연결되지 않았습니다.");
        if (tabBar == null) errors.Add("[UIRoot] tabBar가 연결되지 않았습니다.");
        if (tabContentArea == null) errors.Add("[UIRoot] tabContentArea(HUD의 TabContent)가 연결되지 않았습니다.");
        else if (hudCanvas != null && !tabContentArea.IsChildOf(hudCanvas.transform))
            errors.Add("[UIRoot] tabContentArea는 HUD Canvas(hudCanvas) 안에 있어야 합니다(안전 영역을 함께 따른다).");

        // HUD 위젯(과 그것이 가리키는 프리팹: 탭 버튼), 토스트·스피너 프리팹, 페이드의 직렬화 참조가 다 채워졌는가(docs/UI_DESIGN.md 10-12).
        // 창 프리팹은 위의 창 목록 검사가 같은 검사로 본다. 그래서 View는 참조가 있다고 믿고 쓴다(없으면 여기서 막힌다).
        var checkedRoots = new HashSet<GameObject>();
        if (hudCanvas != null) UIReferenceCheck.Collect(hudCanvas.gameObject, "[UIRoot] HUD", errors, checkedRoots);
        if (toastPrefab != null) UIReferenceCheck.Collect(toastPrefab.gameObject, "[UIRoot] toastPrefab", errors, checkedRoots);
        if (spinnerPrefab != null) UIReferenceCheck.Collect(spinnerPrefab.gameObject, "[UIRoot] spinnerPrefab", errors, checkedRoots);
        if (fadeController != null) UIReferenceCheck.Collect(fadeController.gameObject, "[UIRoot] fadeController", errors, checkedRoots);
    }

    // 이 게임의 창 형식 전부(UI 어셈블리의 구체 UIWindow). 시험용 창은 다른 어셈블리라 들어가지 않는다.
    public static IEnumerable<Type> WindowTypes()
    {
        foreach (Type type in typeof(UIWindow).Assembly.GetTypes())
        {
            if (!type.IsAbstract && !type.ContainsGenericParameters && typeof(UIWindow).IsAssignableFrom(type)) yield return type;
        }
    }
}
