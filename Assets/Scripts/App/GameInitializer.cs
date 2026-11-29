using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

// 게임 시작 시 객체를 순서대로 만들고 서로 연결하는 조립 지점(Composition Root). 씬에 하나만 둔다.
//
//   0. 데이터 한 벌(GameDataAssets → GameData + Presentation + 화면 글, docs/COMBAT_ARCHITECTURE.md 12절 D46).
//      빠지면 개발 오류(콘솔 에러만)라 창 시스템도 만들지 않는다.
//   1. 창 시스템 준비(UIRoot.Prepare: 화면 설정, 화면 글). 시작에 실패해도(2·3) 안내창을 띄울 수 있게 세이브보다 먼저 한다.
//      화면 글이 데이터 한 벌에 있어서 0 다음이다(docs/UI_DESIGN.md 10-11).
//   2. 저장소를 만들고 세이브 로드. 저장소를 고르는 곳은 여기 한 곳이다(정적 스위치 없음). 읽기와 복구는 로컬 파일이고,
//      시작한 뒤의 저장은 4에서 그 로컬을 감싼 세이브 저장소(로컬 + 서버 사본, docs/SERVER_DESIGN.md 8-17)가 한다
//      이어서 서버 상태 캐시 로드(docs/SERVER_DESIGN.md 8-7 S4. 읽지 못하면 경고만 남기고 빈 상태: 캐시라서)
//   3. 게임 생성(Game.TryCreate: 진행도 + 서버 소유 상태 + 전투 + 흐름)
//      2·3에서 세이브를 지키려고 멈추면(읽지 못함, 저장된 스테이지가 데이터에 없음) 세이브 오류 창을 띄우고 사용자의 선택을 기다린다.
//      고른 복구(백업으로 되돌리기, 새로 시작, 다시 시도)를 저장소에 시키고 2부터 다시 한다(docs/UI_DESIGN.md 10-8).
//      씬을 다시 읽지 않는다: 1까지는 이미 성공했고, 실패한 2·3은 게임 쪽에 아무것도 만들지 않으므로 같은 자리에서 다시 할 수 있다.
//      (개발자 도구는 플레이 시작의 첫 씬 로드 때 한 번만 붙는다: 씬을 다시 읽으면 붙지 않는다.)
//   4. 서버(지금은 가짜 서버)와 명령 서비스, 세이브 저장소(로컬 + 서버 사본). 서버를 고르는 곳도 여기 한 곳이다. 게임을 만든 뒤에만 만든다
//   5. 뷰(BattleView, 이펙트, 배경)와 UI가 게임을 구독, 실행기(GameRunner)가 프레임마다 돌린다(명령 서비스의 Tick도)
//   6. 흐름 시작(game.Begin). 모든 구독이 연결된 뒤라 처음 값(스테이지 번호, 플레이어 등장 등)이 그대로 전달된다.
//   7. 서버 상태 조회(뒤에서. 캐시로 바로 시작하고 응답이 오면 서버 값으로 맞춘다)와 세이브 올리기(지난 실행의 마지막 올리기가 끊겼을 수 있다)
//
// 실패는 게임을 만들기 전에 판정한다. 세이브를 지키려고 멈추는 경우(2, 3)는 사용자에게 안내하고, 참조·데이터 누락은
// 개발 오류라 콘솔 에러만 낸다. 어느 쪽이든 게임이 없으므로 저장 경로(종료·일시정지 저장 포함)가 아무것도 쓰지 않아
// 세이브 파일이 그대로 남는다. 세이브 파일을 바꾸는 것은 사용자가 고른 복구뿐이고, 저장소가 먼저 보관한다.
//
// 세이브가 정상이면 Start 안에서 기다리는 일 없이 끝까지 돈다. 복구를 거치면 4부터는 창의 버튼을 누른 그 호출 안에서 돈다
// (창의 결과는 기다리던 코드를 Set 안에서 바로 잇는다, AwaitableSignal).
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
    // 세이브 저장소(로컬 + 서버 사본). 개발자 도구의 상태 줄이 서버 사본의 번호를 본다. 시작에 성공해야 생긴다.
    public ServerSaveStorage SaveStorage { get; private set; }

    // 조립이 끝났을 때 한 번 알린다. 시작에 실패하면 알리지 않는다.
    public event System.Action<GameInitializer> Initialized;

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
        uiRoot.Prepare(clientSettings.UI, UIText.From(tables.Texts));

        // 화면 영역(안전 영역)이 정해졌다: 플레이 영역의 바닥(하단 UI의 윗변)을 다시 잰다. 그 뒤로 바뀌면 UI가 알린다.
        playArea.Refresh();
        uiRoot.LayoutChanged += playArea.Refresh;

        // 세이브 읽기와 복구는 로컬 파일이다. 게임이 시작한 뒤에는 이것을 감싼 세이브 저장소(서버 사본)가 쓴다(StartGame).
        ISaveStorage storage = new LocalFileSaveStorage();
        var serverCache = new ServerStateCache();

        // 세이브를 지키려고 멈추면 사용자가 고른 복구를 저장소에 시키고 다시 읽는다. 사용자가 고를 때마다 한 번씩 돈다.
        Game game;
        PlayerSaveData loadedSave;
        string recoveryError = null;
        while ((game = TryCreateGame(data, storage, serverCache, out loadedSave, out SaveErrorArgs failure)) == null)
        {
            if (failure == null) return; // 개발 오류(콘솔 에러만)

            if (recoveryError != null) failure = failure.WithRecoveryError(recoveryError);
            WindowResult<SaveRecovery> answer = await uiRoot.ShowSaveError(failure);
            // 창을 띄우지 못했거나(로그 있음) 화면이 사라졌다(플레이 종료): 시작하지 않는다. 세이브는 그대로다.
            if (answer.Status != WindowStatus.Closed || this == null) return;

            recoveryError = TryRecover(storage, answer.Value);
        }

        StartGame(game, data, tables, presentation, storage, serverCache, loadedSave);
    }

    // 세이브를 읽고 게임을 만든다. 세이브를 지키려고 멈추면 null과 창의 인자(failure), 개발 오류면 null과 null.
    // loadedSave: 읽은 세이브(세이브 저장소가 서버 세이브 번호의 처음 값과 "이 기기가 올린 것인가"의 비교에 쓴다, docs/SERVER_DESIGN.md 8-19).
    private Game TryCreateGame(GameData data, ISaveStorage storage, ServerStateCache serverCache, out PlayerSaveData loadedSave, out SaveErrorArgs failure)
    {
        failure = null;
        loadedSave = null;
        SaveLoadResult loaded;
        try
        {
            loaded = storage.Load();
        }
        catch (System.Exception e)
        {
            // 저장소는 실패를 결과로 돌려준다(ISaveStorage). 여기에 오는 예외는 저장소의 결함이다. 그래도 새 데이터로 대신하지 않고,
            // 아무것도 바꾸지 않는 다시 읽기만 고를 수 있다. 메시지에 경로가 있을 수 있어 창에는 형식 이름만 낸다.
            Debug.LogError($"[GameInitializer] 세이브를 읽다가 예외가 나서 게임을 시작하지 않습니다(원본 보존).\n{e}");
            failure = SaveErrorArgs.LoadFailed(SaveProblem.ReadFailed, e.GetType().Name, new[] { SaveRecovery.Retry });
            return null;
        }

        if (!loaded.Succeeded)
        {
            // 새 데이터로 대신 시작하지 않는다. 게임이 없으면 저장 경로(종료 저장 포함)가 아무것도 쓰지 않으므로 원본이 그대로 남는다.
            Debug.LogError($"[GameInitializer] 세이브를 읽지 못해 게임을 시작하지 않습니다(원본 보존): {loaded.Problem} {loaded.Detail}");
            failure = SaveErrorArgs.LoadFailed(loaded.Problem, loaded.Detail, loaded.Recoveries);
            return null;
        }

        // 서버 상태 캐시: 지난 실행의 마지막 서버 상태로 바로 시작한다(보유 효과가 오프라인에서도 같다). 서버 응답이 오면 서버 값으로 바뀐다.
        ServerStateData cachedServerState = serverCache.Load();

        GameStart start = Game.TryCreate(data, loaded.Data, cachedServerState, new GameOptions(characterId));
        switch (start.Error)
        {
            case GameStartError.StageMissing:
                Debug.LogError($"[GameInitializer] 저장된 스테이지 {start.SavedStageNumber}가 StageDatabase에 없어 게임을 시작하지 않습니다(세이브 보존).");
                failure = SaveErrorArgs.StageMissing(start.SavedStageNumber);
                return null;
            case GameStartError.CharacterMissing:
                Debug.LogError($"[GameInitializer] 캐릭터 표에 id {characterId}가 없거나 그 행동 시간표가 연결되지 않았습니다.");
                return null;
        }
        loadedSave = loaded.Data;
        return start.Game;
    }

    // 사용자가 고른 복구를 저장소에 시킨다. 실패하면 그 이유(경로 없음, 창의 이유 줄에 더한다). 다음 읽기가 지금 상태를 다시 보인다.
    private static string TryRecover(ISaveStorage storage, SaveRecovery recovery)
    {
        try
        {
            if (storage.TryRecover(recovery, out string error)) return null;

            Debug.LogError($"[GameInitializer] 세이브 복구({recovery})에 실패했습니다: {error}");
            return error;
        }
        catch (System.Exception e)
        {
            // 저장소의 결함. 무엇이 바뀌었는지는 다음 읽기가 보인다.
            Debug.LogError($"[GameInitializer] 세이브 복구({recovery}) 중 예외가 났습니다.\n{e}");
            return e.GetType().Name;
        }
    }

    // 4~7. 게임이 만들어진 뒤에만, 한 번.
    private void StartGame(Game game, GameData data, GameTables tables, Presentation presentation, ISaveStorage storage, ServerStateCache serverCache,
        PlayerSaveData loadedSave)
    {
#if UNITY_EDITOR
        // 플레이 중에 튜닝 덮어쓰기가 바뀌면 진행도의 파생 상태(전투 능력치, 필요 경험치, 레드닷 조건, 해금)를 다시 계산한다.
        DataTuning.Changed += game.RecomputeFromData;
#endif

        // 서버. 진짜 서버로 바꿀 때 이 한 줄(IGameServer 구현)만 바뀐다. 가짜 서버의 DB는 세이브 폴더(검증용 프로필을 따른다)에 있고,
        // 서버의 표는 클라이언트와 같은 데이터 한 벌이다(진짜 서버라면 서버의 표). 경제 규칙(처음 지급, 무료 보석)은 그 안의 서버 전용 표라
        // 여기서 가짜 서버에만 넘긴다(GameData에는 없다, docs/CONFIG_DESIGN.md). 진행도 검사(세이브를 받기 전, 8-18)의 상한도 그 표다.
        // 뽑기 시드는 실행마다 다르다.
        // 통신의 시간은 실제 시간(단조)이다: 배속·게임 정지와 무관하게 명령의 시간 제한이 흐른다.
        System.Func<double> realtime = () => Time.realtimeSinceStartupAsDouble;
        var fakeServer = new FakeGameServer(new FakeServerDatabase(() => SaveProfile.SaveDirectory), data.Equipment, data.Gacha,
            FakeServerRules.From(tables.ServerRules.Settings), new ProgressCheck(data, ProgressCheckRules.From(tables.ServerRules.Settings)),
            fakeServerSettings.Network, new SystemClock(), realtime, System.Guid.NewGuid().GetHashCode());
        var serverCommands = new ServerCommandService(fakeServer, game.Server, clientSettings.Network, realtime);
        // 세이브: 로컬에 바로 쓰고 서버 사본은 간격마다 묶어서 올린다(docs/SERVER_DESIGN.md 8-17). 실행기는 이 저장소에 쓴다.
        // 서버가 진행도를 받지 않거나(8-18) 서버의 진행도를 받을 때(8-19) 저장소가 게임의 진행도 교체와 UI의 안내로 바꾼다.
        // 기준 번호(이어진 서버 세이브의 번호)는 읽은 세이브에서 시작한다.
        var saveStorage = new ServerSaveStorage(storage, serverCommands, new GameProgressRestorer(game, uiRoot), realtime,
            clientSettings.SaveUpload.IntervalSeconds, loadedSave);

        // 뷰와 UI가 게임을 구독한다. 흐름을 시작하기 전에 잇는다(첫 사건부터 받는다).
        runner.View.Bind(game, presentation, pools, playArea);
        effects.Bind(game.World, runner.View.Views, presentation, pools);
        cameraRig.Bind(game.World, runner.View.Views);
        background.Bind(game.Flow.CurrentStageNumber, presentation);
        uiRoot.BindGame(game, presentation, serverCommands);
        runner.Run(game, saveStorage, serverCommands, serverCache);

        game.Begin();
        // 서버 소유 상태를 다시 받는다(3장 복구 규칙: 앱이 꺼졌거나 응답이 사라졌어도 서버가 기준이라 이것으로 맞는다, S8).
        serverCommands.RefreshState();
        // 지금 진행도를 서버 사본으로 올린다(다음 프레임). 지난 실행의 마지막 올리기가 끊겼어도 이것으로 맞고, 서버 세이브와 맞추는 확인도 된다
        // (서버에 이 기기가 모르는 세이브가 있으면 충돌로 알린다, 8-19).
        saveStorage.RequestUpload(game.CreateSaveData());

        Game = game;
        ServerCommands = serverCommands;
        FakeServer = fakeServer;
        SaveStorage = saveStorage;
        Initialized?.Invoke(this);
    }

    private void OnDestroy()
    {
        if (uiRoot != null && playArea != null) uiRoot.LayoutChanged -= playArea.Refresh;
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
