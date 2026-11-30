using System;
using UnityEngine;
using UnityEngine.Serialization;

// 게임(Game, 순수 C#)을 Unity에서 돌리는 실행기(docs/COMBAT_ARCHITECTURE.md 11절 5-B, 12절 D45). 씬에 하나만 둔다.
// - 화면 프레임마다: 흐른 게임 시간(Time.deltaTime, 배속 포함)만큼 게임을 진행하고(고정 단계는 SimulationLoop가 센다),
//   전투의 그림(BattleView)을 직전 두 단계 사이로 보간한다. 다른 Update보다 먼저 돈다(예전 FixedUpdate가 Update보다 먼저였던 순서).
//   카메라와 배경은 그 뒤(CameraRig.LateUpdate).
// - 저장: 게임이 저장할 때가 됐다고 알리면(SaveRequested) 저장소에 넘긴다(세이브는 서버에만, docs/SERVER_DESIGN.md 8-20). 일시정지·종료
//   때는 지금 진행도를 넘기고 서버에 닿게 한다(Flush). 저장소의 뒤에서 할 일(올리기, 간격 올리기)은 프레임마다 명령 서비스 다음에 돌린다.
// - 서버(docs/SERVER_DESIGN.md 8-7): 프레임마다 게임을 진행하기 전에 명령 서비스의 Tick(서버 Pump → 응답 처리 → 시간 초과 → 재시도).
//   응답은 고정 단계 처리 밖에서 적용된다(D48, 업그레이드 명령과 같은 자리).
// 전투 쪽에서 Time.deltaTime을 읽는 곳은 여기 한 곳이고, 루프의 입력일 뿐이다.
// (예전 CombatSimulation과 GameManager의 저장 부분. 파일과 GUID를 옮겨 씬의 참조가 그대로 남는다.)
[DefaultExecutionOrder(-500)]
public class GameRunner : MonoBehaviour
{
    [FormerlySerializedAs("monsterSpawner")]
    [SerializeField] private BattleView battleView;

    private readonly CompositeDisposable subscriptions = new CompositeDisposable();
    private ISaveStorage storage;
    private ServerCommandService serverCommands;

    // 시작에 성공한 뒤에만 있다.
    public Game Game { get; private set; }
    public BattleView View => battleView;

    // 전투 진행을 멈췄다(서버 연결이 끊겨 묻는 동안, docs/SERVER_DESIGN.md 8-21). 그리기·명령 서비스·저장소는 계속 돈다.
    // 멈춘 동안 게임 시간이 흐르지 않으므로 올리지 못한 진행도가 쌓이지 않는다.
    public bool IsSuspended { get; private set; }

    public void Suspend() => IsSuspended = true;

    public void Resume() => IsSuspended = false;

    // 씬 참조의 오류(GameInitializer가 모은다).
    public void CollectReferenceErrors(System.Collections.Generic.List<string> errors)
    {
        if (battleView == null) errors.Add("[GameRunner] battleView가 연결되지 않았습니다.");
    }

    // GameInitializer가 게임과 뷰를 이은 뒤 부른다. 이때부터 프레임마다 진행하고, 저장 계기마다 저장소에 넘긴다.
    // 서버 명령 서비스는 프레임마다 돌리고, 끝날 때 끝낸다.
    public void Run(Game game, ISaveStorage saveStorage, ServerCommandService commands)
    {
        storage = saveStorage ?? throw new ArgumentNullException(nameof(saveStorage));
        serverCommands = commands ?? throw new ArgumentNullException(nameof(commands));
        Game = game ?? throw new ArgumentNullException(nameof(game));
        game.SaveRequested.Subscribe(_ => SaveGame()).AddTo(subscriptions);
        game.Flow.StageEntered.Subscribe(e =>
        {
            if (e.Reason != StageEntryReason.Start) GameLog.Trace($"[GameRunner] 스테이지 {e.StageNumber} 입장({e.Reason})");
        }).AddTo(subscriptions);
        game.Flow.Stalled.Subscribe(message => Debug.LogWarning(message)).AddTo(subscriptions);
    }

    private void Update()
    {
        if (Game == null) return;

        // 서버의 도착한 결과를 먼저 적용한다(실제 시간, 배속과 무관). 보유 효과가 바뀌면 플레이어 능력치가 구독으로 따라온다.
        serverCommands.Tick();
        // 세이브 저장소의 뒤에서 할 일(올리기, 간격 올리기, docs/SERVER_DESIGN.md 8-20). 명령 서비스가 방금 낸 결과를 받는다.
        storage.Tick();

        // 흐른 게임 시간만큼 고정 단계를 돌린다(배속과 한 프레임 상한이 들어 있다). 단계 밖의 사건도 여기서 배달된다.
        // 멈춘 동안은 진행하지 않는다(그 프레임의 시간은 버린다: 다시 이어 갈 때 한꺼번에 따라잡지 않는다).
        if (!IsSuspended) Game.Advance(Time.deltaTime);
        battleView.Render(Game.RenderAlpha); // 그려지는 위치는 실제 시뮬레이션보다 최대 한 단계 늦다
    }

    // 곧 프로세스가 끝나거나 멈춰 다음 프레임이 없을 수 있다: 지금 진행도를 넘기고 그 자리에서 서버에 닿게 한다(8-20).
    private void OnApplicationQuit() => SaveGameImmediate();

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus) SaveGameImmediate();
    }

    private void OnDestroy()
    {
        subscriptions.Dispose();
        serverCommands?.Dispose();
        Game?.Dispose();
    }

    // 게임을 시작하지 못했으면(서버에 닿지 못함 등) 게임이 없어 아무것도 올리지 않는다. 그래서 서버의 세이브가 그대로 남는다.
    private void SaveGame()
    {
        if (Game != null) storage.Save(Game.CreateSaveData());
    }

    // 진짜 서버라면 요청은 나가지만 응답은 못 받을 수 있다(다음 시작이 서버에서 받는다). 기기 안의 가짜 서버는 그 자리에서 처리한다.
    private void SaveGameImmediate()
    {
        if (Game == null) return;
        storage.Save(Game.CreateSaveData());
        storage.Flush();
    }
}
