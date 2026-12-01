using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

// 게임 시작 시 객체를 순서대로 만들고 서로 연결하는 조립 지점(Composition Root). 씬에 하나만 둔다.
//
//   0. 데이터 한 벌(GameDataAssets → GameData + Presentation + 화면 글, docs/COMBAT_ARCHITECTURE.md 12절 D46).
//      빠지면 개발 오류(콘솔 에러만)라 창 시스템도 만들지 않는다.
//   1. 창 시스템 준비(UIRoot.Prepare: 화면 설정, 화면 글). 시작에 실패해도(3·4) 안내창을 띄울 수 있게 서버보다 먼저 한다.
//      화면 글이 데이터 한 벌에 있어서 0 다음이다(docs/UI_DESIGN.md 10-11).
//   2. 서버(지금은 가짜 서버)와 명령 서비스, 빈 서버 소유 상태. 서버를 고르는 곳은 여기 한 곳이다(정적 스위치 없음).
//   3. 서버에서 계정 받기(LoadAccount: 서버 소유 상태 + 계정의 세이브, docs/SERVER_DESIGN.md 8-20). 세이브는 서버에만 있다.
//      기다리는 동안 입력을 막고(스피너) 프레임마다 명령 서비스를 돌린다. 기기에 옛 세이브 파일이 남아 있으면 함께 보고 무엇으로 시작할지
//      정한다(StartPlan: 한 번 서버로 옮긴다).
//   4. 게임 생성(Game.TryCreate: 진행도 + 3에서 받은 서버 소유 상태 + 전투 + 흐름)
//      3·4에서 멈추면(서버에 닿지 못함, 서버의 세이브를 쓸 수 없음, 저장된 스테이지가 데이터에 없음) 시작 오류 창을 띄우고 사용자의 선택을
//      기다린다. 다시 시도면 3부터 다시 한다(docs/UI_DESIGN.md 10-8). 씬을 다시 읽지 않는다: 2까지는 이미 성공했고, 실패한 3·4는
//      게임 쪽에 아무것도 만들지 않으므로 같은 자리에서 다시 할 수 있다.
//   (세션 = 이 씬 한 번. 실행 중에 세션을 다시 시작하는 길은 RestartSession(씬 다시 읽기) 하나다, docs/SERVER_DESIGN.md 8-21.
//    개발자 도구는 씬을 읽을 때마다 붙는다.)
//   5. 세이브 저장소(서버에 올리기만). 시작한 진행도가 서버에 없으면(새 계정, 옛 파일에서 이어 감) 곧 올린다
//   6. 뷰(BattleView, 이펙트, 배경)와 UI가 게임을 구독, 실행기(GameRunner)가 프레임마다 돌린다(명령 서비스의 Tick도)
//   7. 흐름 시작(game.Begin). 모든 구독이 연결된 뒤라 처음 값(스테이지 번호, 플레이어 등장 등)이 그대로 전달된다.
//      실행 중 서버 연결은 SaveSyncGuard가 지킨다(끊기면 진행을 멈추고 묻는다, 8-21).
//
// 실패는 게임을 만들기 전에 판정한다. 진행도를 지키려고 멈추는 경우(3, 4)는 사용자에게 안내하고, 참조·데이터 누락은
// 개발 오류라 콘솔 에러만 낸다. 어느 쪽이든 게임이 없으므로 저장 경로(종료·일시정지 저장 포함)가 아무것도 올리지 않아
// 서버의 세이브가 그대로 남는다.
//
// Awake가 아니라 Start에서 하는 이유: 각 객체의 Awake(자기 자신 초기화, PlayAreaBounds 계산 등)가
// 모두 끝난 뒤에 연결해야 하기 때문이다. "Awake = 자기 자신, Start = 다른 객체와 연결", DefaultExecutionOrder로 다른 Start보다 먼저 돈다.
[DefaultExecutionOrder(-1000)]
public class GameInitializer : MonoBehaviour
{
    [Header("데이터 (표 전부를 가리키는 에셋 하나)")]
    [SerializeField] private GameDataAssets gameData;

    [Header("플레이어")]
    [Tooltip("캐릭터 표(CharacterDatabase)의 id")]
    [SerializeField] private int characterId = 1;

    [Header("씬 참조")]
    [FormerlySerializedAs("combatSimulation")]
    [SerializeField] private GameRunner runner;
    [SerializeField] private BackgroundScroller background;
    [SerializeField] private UIRoot uiRoot;
    [Tooltip("전투 연출(데미지 숫자, 이펙트, 동전)")]
    [SerializeField] private CombatEffectManager effects;
    [Tooltip("GameObject 풀(전투원 그림, 이펙트)")]
    [SerializeField] private PoolManager pools;
    [Tooltip("바닥 높이(하단 UI 비율 기준)")]
    [SerializeField] private PlayAreaBounds playArea;
    [Tooltip("대열의 앞장을 따라가는 카메라(Main Camera)")]
    [SerializeField] private CameraRig cameraRig;

    [Header("설정 (docs/CONFIG_DESIGN.md)")]
    [Tooltip("클라이언트 설정 한 벌(화면 시간 규칙·스타일, 서버 명령의 통신 설정). 칸별로 나눠 넘긴다")]
    [SerializeField] private ClientSettings clientSettings;

    [Header("서버 (docs/SERVER_DESIGN.md 8장)")]
    [Tooltip("가짜 서버의 통신 흉내(지연, 유실)의 기본값. 경제 규칙은 엑셀의 서버 전용 표다")]
    [SerializeField] private FakeServerSettings fakeServerSettings;

    // 조립이 끝난 뒤에만 있다(시작에 실패하면 null). 조립 지점이 모르는 쪽(개발 도구, docs/DEV_TOOLS.md T2)이 읽는다.
    public Game Game { get; private set; }
    public bool IsInitialized => Game != null;
    public BattleView BattleView => runner != null ? runner.View : null;
    public UIRoot UIRoot => uiRoot;
    public PlayAreaBounds PlayArea => playArea;
    // 서버 명령(뽑기, 무료 보석, 상태 조회). 시작에 성공해야 생긴다.
    public IServerCommands ServerCommands { get; private set; }
    // 가짜 서버(관리 명령: 개발자 도구가 쓴다). 진짜 서버로 바꾸면 null이다.
    public FakeGameServer FakeServer { get; private set; }
    // 세이브 저장소(서버에 올리기). 개발자 도구의 상태 줄이 기준 번호를 본다. 시작에 성공해야 생긴다.
    public ServerSaveStorage SaveStorage { get; private set; }

    // 조립이 끝났을 때 한 번 알린다. 시작에 실패하면 알리지 않는다.
    public event System.Action<GameInitializer> Initialized;

    // 시작에 성공하기 전까지 이 조립 지점이 쥔 명령 서비스(시작하면 실행기가 쥐고 끝낸다).
    private ServerCommandService startingCommands;
    // 실행 중 서버 연결을 지키는 쪽(docs/SERVER_DESIGN.md 8-21). 시작에 성공한 뒤에만 있다.
    private SaveSyncGuard syncGuard;
    private bool restarting;

    // 세션을 다시 시작한다: 이 씬을 다시 읽어 계정 받기부터(세션 = 게임 씬 한 번, docs/SERVER_DESIGN.md 8-21). 서버가 받지 못한 이 기기의
    // 진행도는 잃는다(부르는 쪽이 알린 뒤에 부른다). 붙어 있던 것(게임, 뷰, UI, 명령 서비스)은 씬과 함께 사라진다.
    public void RestartSession()
    {
        if (restarting) return;
        restarting = true;
        Debug.LogWarning("[GameInitializer] 세션을 다시 시작합니다(씬을 다시 읽고 서버에서 계정을 받는다).");
        UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.buildIndex);
    }

    private async void Start()
    {
        // 참조가 빠지면(인스펙터 연결 누락) 에러 없이 null로 진행되다가 엉뚱한 곳에서 터진다.
        // 시작 지점에서 먼저 검사해 원인을 바로 보이게 한다. 빌드는 같은 검사로 미리 막는다(CollectCompositionErrors).
        var referenceErrors = new List<string>();
        CollectReferenceErrors(referenceErrors);
        if (referenceErrors.Count > 0)
        {
            foreach (string error in referenceErrors) Debug.LogError(error);
            return;
        }

        // 화면 출력(클라이언트 설정): 목표 프레임률. Android는 정하지 않으면 30으로 그린다. 전투 결과와는 무관하다(고정 단계 + 보간).
        Application.targetFrameRate = clientSettings.Display.TargetFrameRate;

        // 에디터 플레이에서는 튜닝 덮어쓰기를 적용한 사본을 쓴다(빌드에서는 원본 그대로, docs/COMBAT_ARCHITECTURE.md 8-7).
        var errors = new List<string>();
        GameTables tables = gameData.Prepare(errors);
        if (tables == null)
        {
            foreach (string error in errors) Debug.LogError($"[GameInitializer] {error}");
            return;
        }
        var data = new GameData(tables);
        var presentation = new Presentation(tables);

        // 실패 때만 쓰는 조립 경로를 따로 두지 않는다. 창 시스템은 성공과 실패 모두 이 한 번으로 준비된다.
        // 화면 글은 게임 쪽 데이터(GameData)가 아니라 화면에만 넘긴다(docs/UI_DESIGN.md 10-11).
        // 준비하지 못했으면(UI의 씬 참조·창 목록 오류, 에러 로그가 남았다) 여기서 멈춘다: 창 시스템 없이는 안내창도 띄울 수 없다.
        if (!uiRoot.Prepare(clientSettings.UI, UIText.From(tables.Texts))) return;

        // 화면 영역(안전 영역)이 정해졌다: 플레이 영역의 바닥(하단 UI의 윗변)을 다시 잰다. 그 뒤로 바뀌면 UI가 알린다.
        playArea.Refresh();
        uiRoot.LayoutChanged += playArea.Refresh;

        // 에디터의 검증용 세이브 프로필(가짜 서버 DB와 옛 세이브 파일의 폴더). 검증 절차가 이 경고를 보고 진짜 세이브를 건드리지 않는지 확인한다.
        if (!SaveProfile.IsDefault)
            Debug.LogWarning($"[Save] 검증용 프로필 '{SaveProfile.ActiveName}' 사용 중: {SaveProfile.SaveDirectory}");

        // 통신의 시간은 실제 시간(단조)이다: 배속·게임 정지와 무관하게 명령의 시간 제한이 흐른다.
        System.Func<double> realtime = () => Time.realtimeSinceStartupAsDouble;
        ServerCommandService serverCommands = CreateServer(data, tables, realtime, out FakeGameServer fakeServer, out ServerOwnedState serverState);
        startingCommands = serverCommands;
        var legacy = new LegacyLocalSave();

        // 받고 → 정하고 → 만든다. 멈추면 시작 오류 창의 선택(다시 시도)마다 한 번씩 돈다.
        Game game;
        StartPlan plan;
        long serverNumber;
        while (true)
        {
            ServerCall<AccountSnapshot> call = serverCommands.LoadAccount();
            using (uiRoot.InputBlocker.Acquire("서버에서 계정 받기"))
            {
                while (!call.IsCompleted)
                {
                    await Awaitable.NextFrameAsync();
                    if (this == null) return; // 화면이 사라졌다(플레이 종료)
                    serverCommands.Tick();
                }
            }

            SaveErrorArgs failure = TryCreateGame(data, serverState, legacy, call.Result, out game, out plan, out serverNumber);
            if (game != null) break;
            if (failure == null) return; // 개발 오류(콘솔 에러만)

            WindowResult<SaveRecovery> answer = await uiRoot.ShowSaveError(failure);
            // 창을 띄우지 못했거나(로그 있음) 화면이 사라졌다(플레이 종료): 시작하지 않는다. 서버의 세이브는 그대로다.
            if (answer.Status != WindowStatus.Closed || this == null) return;
        }

        startingCommands = null;
        StartGame(game, data, presentation, plan, serverNumber, legacy, fakeServer, serverCommands, realtime);
    }

    // 2. 서버. 진짜 서버로 바꿀 때 이 한 줄(IGameServer 구현)만 바뀐다. 가짜 서버의 DB는 세이브 폴더(검증용 프로필을 따른다)에 있고,
    // 서버의 표는 클라이언트와 같은 데이터 한 벌이다(진짜 서버라면 서버의 표). 경제 규칙(처음 지급, 무료 보석)은 그 안의 서버 전용 표라
    // 여기서 가짜 서버에만 넘긴다(GameData에는 없다, docs/CONFIG_DESIGN.md). 진행도 검사(세이브를 받기 전, 8-18)의 상한도 그 표다.
    // 뽑기 시드는 실행마다 다르다. 서버 소유 상태는 게임보다 먼저 만든다: 명령 서비스가 계정 받기의 응답으로 채우고, 게임은 그것을 받는다(8-20).
    private ServerCommandService CreateServer(GameData data, GameTables tables, System.Func<double> realtime, out FakeGameServer fakeServer,
        out ServerOwnedState serverState)
    {
        fakeServer = new FakeGameServer(new FakeServerDatabase(() => SaveProfile.SaveDirectory), data.Equipment, data.Gacha,
            FakeServerRules.From(tables.ServerRules.Settings), new ProgressCheck(data, ProgressCheckRules.From(tables.ServerRules.Settings)),
            fakeServerSettings.Network, new SystemClock(), realtime, System.Guid.NewGuid().GetHashCode());
        serverState = new ServerOwnedState(data.Equipment);
        return new ServerCommandService(fakeServer, serverState, clientSettings.Network, realtime);
    }

    // 계정 받기의 결과로 무엇으로 시작할지 정하고 게임을 만든다. 멈추면 게임 없이 창의 인자, 개발 오류면 게임 없이 null.
    private SaveErrorArgs TryCreateGame(GameData data, ServerOwnedState serverState, LegacyLocalSave legacy, CommandResult<AccountSnapshot> result,
        out Game game, out StartPlan plan, out long serverNumber)
    {
        game = null;
        plan = null;
        serverNumber = 0;
        SaveRecovery[] retry = { SaveRecovery.Retry };

        if (!result.IsSuccess)
        {
            SaveProblem problem;
            if (result.Status == CommandStatus.Timeout) problem = SaveProblem.ServerTimeout;
            else if (result.Status == CommandStatus.Rejected && result.Reason == ServerRejectReason.Unavailable) problem = SaveProblem.ServerUnavailable;
            else if (result.Status == CommandStatus.Rejected)
            {
                // 계정 받기는 판정할 것이 없다(읽기). 다른 거절은 코드 오류다. 다시 시도는 둔다(서버가 바뀌었을 수 있다).
                Debug.LogError($"[GameInitializer] 서버가 계정 받기를 거절했습니다({result.Reason}).");
                problem = SaveProblem.ServerUnavailable;
            }
            else problem = SaveProblem.ServerOffline;
            Debug.LogWarning($"[GameInitializer] 서버에서 계정을 받지 못해 게임을 시작하지 않습니다: {result}");
            return SaveErrorArgs.LoadFailed(problem, null, retry);
        }

        AccountSnapshot account = result.Value;
        if (account.SaveNumber < 0)
        {
            Debug.LogError($"[GameInitializer] 서버가 쓸 수 없는 세이브 번호({account.SaveNumber})를 줬습니다.");
            return SaveErrorArgs.LoadFailed(SaveProblem.Corrupt, $"saveNumber {account.SaveNumber}", retry);
        }

        LegacyRead old;
        try
        {
            old = legacy.Read();
        }
        catch (System.Exception e)
        {
            // 읽기는 실패를 결과로 돌려준다. 여기에 오는 예외는 결함이다. 그래도 옮기지 않고 다시 시도만 준다. 메시지에 경로가 있을 수 있다.
            Debug.LogError($"[GameInitializer] 옛 세이브 파일을 읽다가 예외가 났습니다(파일 그대로).\n{e}");
            return SaveErrorArgs.LoadFailed(SaveProblem.ReadFailed, e.GetType().Name, retry);
        }

        plan = StartPlan.Decide(account, old);
        if (plan.Problem.HasValue)
        {
            Debug.LogError($"[GameInitializer] 시작할 진행도를 정하지 못해 게임을 시작하지 않습니다(서버의 세이브·옛 파일 그대로): {plan.Problem} {plan.Detail}");
            return SaveErrorArgs.LoadFailed(plan.Problem.Value, plan.Detail, plan.CanRetry ? retry : new SaveRecovery[0]);
        }

        GameStart start = Game.TryCreate(data, plan.Save, serverState, new GameOptions(characterId));
        switch (start.Error)
        {
            case GameStartError.StageMissing:
                Debug.LogError($"[GameInitializer] 저장된 스테이지 {start.SavedStageNumber}가 StageDatabase에 없어 게임을 시작하지 않습니다(세이브 보존).");
                return SaveErrorArgs.StageMissing(start.SavedStageNumber);
            case GameStartError.CharacterMissing:
                Debug.LogError($"[GameInitializer] 캐릭터 표에 id {characterId}가 없거나 그 행동 시간표가 연결되지 않았습니다.");
                return null;
        }

        game = start.Game;
        serverNumber = account.SaveNumber;
        return null;
    }

    // 5~7. 게임이 만들어진 뒤에만, 한 번.
    private void StartGame(Game game, GameData data, Presentation presentation, StartPlan plan, long serverNumber, LegacyLocalSave legacy,
        FakeGameServer fakeServer, ServerCommandService serverCommands, System.Func<double> realtime)
    {
#if UNITY_EDITOR
        // 플레이 중에 튜닝 덮어쓰기가 바뀌면 진행도의 파생 상태(전투 능력치, 필요 경험치, 레드닷 조건, 해금)를 다시 계산한다.
        DataTuning.Changed += game.RecomputeFromData;
#endif

        // 세이브: 서버에만 올린다(docs/SERVER_DESIGN.md 8-20). 저장 계기마다 바로, 간격마다 바뀌었으면. 실행기는 이 저장소에 쓴다.
        // 서버가 진행도를 받지 않거나(8-18) 다른 기기가 진행했으면(8-20) 저장소가 게임의 진행도 교체와 UI의 안내로 바꾼다.
        var saveStorage = new ServerSaveStorage(serverCommands, new GameProgressAccess(game, uiRoot), realtime,
            clientSettings.SaveUpload.IntervalSeconds, plan.Save, plan.ServerHasStart, serverNumber);

        // 옛 세이브 파일(8-20): 서버로 시작했으면 바로, 그 파일에서 이어 갔으면 서버가 받은 뒤에 옮긴다(받기 전에 꺼지면 다음 시작이 다시 한다).
        if (plan.Retire == LegacyRetire.Now) legacy.TryRetire(out _);
        else if (plan.Retire == LegacyRetire.AfterAccepted)
        {
            System.Action<long> retire = null;
            retire = acceptedNumber =>
            {
                saveStorage.Accepted -= retire;
                legacy.TryRetire(out _);
            };
            saveStorage.Accepted += retire;
        }

        // 뷰와 UI가 게임을 구독한다. 흐름을 시작하기 전에 잇는다(첫 사건부터 받는다).
        runner.View.Bind(game, presentation, pools, playArea);
        effects.Bind(game.World, runner.View.Views, presentation, pools);
        cameraRig.Bind(game.World, runner.View.Views);
        background.Bind(game.Flow.CurrentStageNumber, presentation);
        uiRoot.BindGame(game, presentation, serverCommands);
        runner.Run(game, saveStorage, serverCommands);
        // 실행 중에 서버에 닿지 못하면 진행을 멈추고 묻는다. 복구할 수 없으면 다시 접속(세션 다시 시작)을 묻는다(8-21).
        // 멈춤은 게임의 상태다(Game.Suspended, 8-22): 전환 페이드가 그것을 보고 멈춘 동안 입력 차단을 쥐지 않는다.
        syncGuard = new SaveSyncGuard(saveStorage.SyncReported, () => saveStorage.StopReason, saveStorage.RetryNow, OpenSyncPrompt,
            game.Suspend, game.Resume, () => uiRoot.InputBlocker.Acquire("서버에 다시 연결"), RestartSession);

        game.Begin();
        // 시작한 진행도가 서버에 없으면(새 계정, 옛 파일에서 이어 감) 곧(다음 프레임) 올린다.
        if (!plan.ServerHasStart) saveStorage.RequestUpload(game.CreateSaveData());
        if (plan.LegacyUnreadable) uiRoot.ShowLegacySaveUnreadable();

        Game = game;
        ServerCommands = serverCommands;
        FakeServer = fakeServer;
        SaveStorage = saveStorage;
        Initialized?.Invoke(this);
    }

    // 실행 중 연결 끊김의 창(시작 오류 창과 같은 창). 닫히면 onClosed, 돌려준 함수는 밖에서 닫기.
    private System.Action OpenSyncPrompt(SaveErrorArgs args, System.Action<WindowResult<SaveRecovery>> onClosed)
    {
        WindowHandle<SaveRecovery> handle = uiRoot.OpenSaveError(args);
        if (handle == null)
        {
            onClosed(new WindowResult<SaveRecovery>(WindowStatus.Failed, default));
            return () => { };
        }
        AwaitPrompt(handle, onClosed);
        return handle.Close;
    }

    // 예외는 로그로 바꾸므로 async void로 시작해도 새지 않는다.
    private static async void AwaitPrompt(WindowHandle<SaveRecovery> handle, System.Action<WindowResult<SaveRecovery>> onClosed)
    {
        try
        {
            onClosed(await handle.Closed);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
    }

    private void OnDestroy()
    {
        if (uiRoot != null && playArea != null) uiRoot.LayoutChanged -= playArea.Refresh;
        syncGuard?.Dispose();
        startingCommands?.Dispose(); // 시작하지 못했다(시작했으면 실행기가 끝낸다)
#if UNITY_EDITOR
        if (Game != null) DataTuning.Changed -= Game.RecomputeFromData;
#endif
    }

    // 씬 구성 전체(이 조립 지점, 실행기, UI와 창 목록)의 오류. 빌드(씬마다)와 테스트가 쓴다. 비어 있으면 게임이 시작할 수 있는 씬이다.
    // 런타임에는 같은 검사가 두 번에 나뉘어 돈다: 이 객체·실행기·전투 연출은 Start 처음(CollectReferenceErrors), UI는 Prepare.
    // 데이터 한 벌의 내용(표가 다 연결됐는지, 값)은 데이터 검사(에디터의 GameDataValidator)가 본다.
    public void CollectCompositionErrors(List<string> errors)
    {
        CollectReferenceErrors(errors);
        if (uiRoot != null) uiRoot.CollectReferenceErrors(errors);
    }

    // 이 조립 지점, 실행기, 전투 연출의 씬 참조와 서버 설정.
    public void CollectReferenceErrors(List<string> errors)
    {
        if (gameData == null) errors.Add("[GameInitializer] gameData(GameDataAssets)가 연결되지 않았습니다.");
        if (fakeServerSettings == null) errors.Add("[GameInitializer] fakeServerSettings(FakeServerSettings)가 연결되지 않았습니다.");
        else fakeServerSettings.CollectErrors(errors);
        if (clientSettings == null) errors.Add("[GameInitializer] clientSettings(ClientSettings)가 연결되지 않았습니다.");
        else clientSettings.CollectErrors(errors);
        // 엔진과 게임의 관계(docs/CONFIG_DESIGN.md): Unity는 Time.deltaTime을 Maximum Allowed Timestep으로 먼저 자른다.
        // 그 설정이 시뮬레이션의 한 프레임 상한보다 작으면 엔진 쪽 상한이 소리 없이 이긴다.
        if (!(Time.maximumDeltaTime >= SimulationLoop.StandardMaxFrameSeconds))
            errors.Add($"[GameInitializer] 프로젝트 설정 Time > Maximum Allowed Timestep({Time.maximumDeltaTime}초)이 시뮬레이션의 한 프레임 상한({SimulationLoop.StandardMaxFrameSeconds:0.######}초)보다 작습니다. 그 이상으로 두세요.");
        if (background == null) errors.Add("[GameInitializer] background(BackgroundScroller)가 연결되지 않았습니다.");
        if (uiRoot == null) errors.Add("[GameInitializer] uiRoot가 연결되지 않았습니다.");
        if (effects == null) errors.Add("[GameInitializer] effects(CombatEffectManager)가 연결되지 않았습니다.");
        else effects.CollectReferenceErrors(errors);
        if (pools == null) errors.Add("[GameInitializer] pools(PoolManager)가 연결되지 않았습니다.");
        if (playArea == null) errors.Add("[GameInitializer] playArea(PlayAreaBounds)가 연결되지 않았습니다.");
        else playArea.CollectReferenceErrors(errors);
        if (cameraRig == null) errors.Add("[GameInitializer] cameraRig(CameraRig)가 연결되지 않았습니다.");
        if (runner == null) errors.Add("[GameInitializer] runner(GameRunner)가 연결되지 않았습니다.");
        else runner.CollectReferenceErrors(errors);
    }
}
