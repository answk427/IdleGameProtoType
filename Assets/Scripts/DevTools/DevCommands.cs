using System;
using System.Collections.Generic;
using UnityEngine;

// 개발 도구의 명령(docs/DEV_TOOLS.md T7). 화면(DevPanel)은 이것을 부르기만 한다.
// 에디터에서는 DevTools.Commands로 같은 명령을 코드에서 부를 수 있다(Pipeline script eval 등).
//
// 원칙(2장): 개발 도구 전용 게임 API를 만들지 않는다.
//   - 더하는 명령은 게임의 보상 경로(GameSession.GrantReward, 처치 보상과 같은 함수)를 그대로 쓴다. 그 함수는 internal이라
//     UI에서는 컴파일되지 않고, 이 도구만 친구 접근으로 부른다(Game의 AssemblyInfo). 도구가 쓰는 게임 층의 internal 멤버는
//     그것 하나다(ArchitectureTests가 이 어셈블리의 IL로 확인한다).
//   - 값을 통째로 바꾸는 명령(새로 시작, 복원, 레벨 지정)은 모두 Game.LoadSnapshot 하나를 지난다.
//   - 덮어쓰기 전에는 지금 진행도를 백업한다. 백업이 실패하면 덮어쓰지 않는다.
//   - 서버 쪽 일(보석 지급, 서버 초기화, 통신 흉내)은 가짜 서버의 관리 명령이다(docs/SERVER_DESIGN.md 8-5, 8-10). 서버 소유 상태의
//     internal 적용 함수는 부르지 않는다: 바꾼 뒤 상태 조회(공개 서버 명령)를 보내 클라이언트가 응답으로 받게 한다.
//   - 진행도를 바꾼 명령(골드·경험치 더하기, 레벨 지정, 복원, 새로 시작) 뒤에는 서버의 진행도 검사 기준을 지금 진행도로 올리고
//     (관리 명령) 서버 사본을 곧 올린다(8-18). 그러지 않으면 다음 올리기가 "말이 안 되는 증가"로 거절돼 진행도가 되돌려진다.
public sealed class DevCommands
{
    public static readonly float[] TimeScales = { 1f, 2f, 5f, 10f };
    // "다른 기기 흉내"가 다른 기기의 진행도로 둘 때 지금 진행도에 더하는 골드(둘 다 진행한 충돌을 만든다).
    public const double OtherDeviceExtraGold = 1000d;

    private readonly Game game;
    private readonly GameSession session;
    private readonly IEncounterFlow flow;
    private readonly DevBackupStore backups;
    private readonly IServerCommands serverCommands;
    private readonly FakeGameServer fakeServer;
    private readonly ServerSaveStorage saveStorage;

    // serverCommands·fakeServer: 서버 명령과 가짜 서버(없으면 서버 명령을 하지 않는다. 진짜 서버로 바꾸면 fakeServer가 없다).
    // saveStorage: 세이브 저장소(서버 사본을 곧 올리게 한다. 없으면 다음 간격에 올라간다).
    public DevCommands(Game game, DevBackupStore backups, IServerCommands serverCommands = null, FakeGameServer fakeServer = null,
        ServerSaveStorage saveStorage = null)
    {
        this.game = game ?? throw new ArgumentNullException(nameof(game));
        session = game.Session;
        flow = game.Flow;
        this.backups = backups ?? throw new ArgumentNullException(nameof(backups));
        this.serverCommands = serverCommands;
        this.fakeServer = fakeServer;
        this.saveStorage = saveStorage;
    }

    // 마지막 명령의 결과. 패널이 보여 주고, 콘솔에도 남긴다.
    public string LastMessage { get; private set; } = "";

    public GameSession Session => session;
    public DevBackupStore Backups => backups;
    public bool IsBusy => flow.Phase.Value == FlowPhase.Transition;
    public FlowPhase Phase => flow.Phase.Value;

    // ── 스테이지 (흐름의 명령을 그대로 부른다, 실행은 다음 고정 단계) ──

    // 지금 플레이 중인 스테이지(흐름 기준). 진행도 교체 직후 전환 가운데까지는 세션의 스테이지 번호와 다를 수 있다.
    public int CurrentStage => flow.CurrentStageNumber.Value;

    // 스테이지 표에 있는 스테이지인가(이동 입력 검사).
    public bool HasStage(int stageNumber) => stageNumber >= 1 && game.Data.Stage(stageNumber) != null;

    public bool GoToStage(int stageNumber)
    {
        RestartResult result = flow.RestartAt(stageNumber);
        return Report(result == RestartResult.Accepted, $"스테이지 {stageNumber} 시작",
            result == RestartResult.NoSuchStage ? $"스테이지 {stageNumber}가 없습니다." : "스테이지 전환 중입니다. 끝난 뒤 다시 하세요.");
    }

    public bool RestartStage() => GoToStage(CurrentStage);

    // 보스 도전 버튼과 같은 명령이다(D27): 인카운터를 다 깨서 도전 가능할 때만 받는다.
    // 개발 도구 전용 입구("보스부터 시작")를 만들지 않는다. 빨리 보려면 배속을 올린다.
    public bool ChallengeBoss()
    {
        switch (flow.RequestBossChallenge())
        {
            case BossChallengeResult.Accepted:
                return Report(true, $"스테이지 {CurrentStage} 보스 도전", "");
            case BossChallengeResult.NotAvailable:
                if (flow.Phase.Value == FlowPhase.BossIntro || flow.Phase.Value == FlowPhase.Boss)
                    return Report(false, "", "이미 보스전입니다.");
                int needed = flow.Stage != null ? flow.Stage.EncountersToComplete : 0;
                if (flow.EncountersCleared >= needed)
                    return Report(false, "", "보스 도전을 이미 받았습니다(다음 단계에 시작).");
                return Report(false, "", $"아직 보스 도전 가능이 아닙니다(인카운터 {flow.EncountersCleared}/{needed}). 배속을 올리면 빨리 됩니다.");
            default:
                return Report(false, "", $"지금은 보스 도전을 받을 수 없습니다({flow.Phase.Value}).");
        }
    }

    // ── 진행도(더하기: 보상 경로) ─────────────────────────

    // 지금 골드의 10배가 되게 더한다(최소 1만). 방치형 경제는 지수적으로 커져서 고정량보다 쓸모 있다.
    public void MultiplyGold()
    {
        double gold = session.Gold.Value.ToDouble();
        GameNumber amount = GameNumber.FromDouble(Math.Max(gold * 9d, 10000d));
        // 보상 경로가 값을 검사한다(골드가 표현 범위를 넘으면 주지 않는다).
        bool ok = session.GrantReward(amount, 0);
        if (ok) SyncServerCheck();
        Report(ok, $"골드 +{NumberFormatUtility.Format(amount)}", "골드가 너무 커서 더할 수 없습니다.");
    }

    // 골드 x10과 같은 보상 경로로 더하되 서버의 검사 기준은 올리지 않는다: 도구 없이 말이 안 되는 증가가 생긴 것을 흉내 낸다(8-18 거절과
    // 되돌리기를 기기에서 보려고). 곧 올리므로 서버가 받지 않고 마지막으로 받은 세이브로 되돌린다.
    public void MultiplyGoldUnchecked()
    {
        double gold = session.Gold.Value.ToDouble();
        GameNumber amount = GameNumber.FromDouble(Math.Max(gold * 9d, 10000d));
        bool ok = session.GrantReward(amount, 0);
        if (ok) saveStorage?.RequestUpload(game.CreateSaveData());
        Report(ok, $"골드 +{NumberFormatUtility.Format(amount)}(검사 기준 그대로: 서버가 거절하면 되돌린다)", "골드가 너무 커서 더할 수 없습니다.");
    }

    // 지금 레벨의 필요 경험치만큼 더한다. 레벨업은 게임의 LEVEL UP 버튼으로 한다.
    public bool AddExpForOneLevel()
    {
        PlayerStats stats = session.Stats;
        if (stats.IsMaxLevel.Value) return Report(false, "", "최대 레벨입니다.");

        int amount = stats.RequiredExp.Value;
        bool ok = session.GrantReward(GameNumber.Zero, amount);
        if (ok) SyncServerCheck();
        return Report(ok, $"경험치 +{amount} (LEVEL UP 버튼으로 레벨업)", $"경험치 {amount}를 더하지 못했습니다.");
    }

    // ── 진행도(바꾸기: LoadSnapshot) ──────────────────────

    public int MaxLevel => session.Stats.MaxLevel;

    // 레벨만 바꾸고 경험치는 0. 나머지(업그레이드, 스킬, 골드, 스테이지)는 그대로. 지금 스테이지를 처음부터 다시 한다.
    public bool SetLevel(int level)
    {
        level = Mathf.Clamp(level, 1, MaxLevel);
        if (!TryBackupBeforeReplace("before-level")) return false;

        PlayerSaveData snapshot = CopyOfCurrent();
        snapshot.stats.level = level;
        snapshot.stats.currentExp = 0;
        return Replace(snapshot, $"레벨 {level}로 바꿈");
    }

    // ── 세이브 ────────────────────────────────────────────

    public bool Backup()
    {
        bool ok = backups.TryWrite(game.CreateSaveData(), "manual", out string path, out string error);
        return Report(ok, $"백업함: {System.IO.Path.GetFileName(path)}", error);
    }

    public IReadOnlyList<string> ListBackups() => backups.List();

    public bool Restore(string backupPath)
    {
        if (!backups.TryRead(backupPath, out PlayerSaveData data, out string error)) return Report(false, "", error);
        if (!TryBackupBeforeReplace("before-restore")) return false;
        return Replace(data, $"복원함: {System.IO.Path.GetFileName(backupPath)}");
    }

    // 처음 계정과 같은 진행도(서버에 세이브가 없을 때 시작하는 새 진행도)로 바꾼다. 바꾼 진행도는 서버에 올라간다(8-20).
    public bool StartOver()
    {
        if (!TryBackupBeforeReplace("before-reset")) return false;
        return Replace(new PlayerSaveData(), "새로 시작함(레벨 1, 스테이지 1)");
    }

    // ── 서버(가짜 서버의 관리 명령) ─────────────────────────

    public bool HasFakeServer => fakeServer != null && serverCommands != null;
    public IServerCommands ServerCommands => serverCommands;
    public NetworkSimulation Network => fakeServer != null ? fakeServer.Network : default;

    // 보석을 서버에서 더하고 상태를 조회한다(처음 지급, 무료 보석 말고 보석을 얻는 세 번째 길, 8-13 S2).
    public bool GrantGems(long amount)
    {
        if (!HasFakeServer) return Report(false, "", "가짜 서버가 없습니다.");
        if (!fakeServer.TryGrantGems(amount, out string error)) return Report(false, "", $"보석을 더하지 못했습니다: {error}");
        serverCommands.RefreshState();
        return Report(true, $"보석 +{amount} (서버). 상태를 조회합니다", "");
    }

    // 서버의 계정을 처음으로(보석·장비·무료 보석만, 진행도는 그대로). 먼저 서버 DB를 dev_backups/server/에 복사한다.
    public bool ResetServer()
    {
        if (!HasFakeServer) return Report(false, "", "가짜 서버가 없습니다.");
        string backupPath = backups.NewServerBackupPath("before-server-reset");
        if (!fakeServer.TryResetAccount(backupPath, out string error)) return Report(false, "", $"서버를 초기화하지 않았습니다: {error}");
        serverCommands.RefreshState();
        return Report(true, $"서버 초기화함(백업 {System.IO.Path.GetFileName(backupPath)}). 상태를 조회합니다", "");
    }

    // 다른 기기가 지금 진행도에서 조금 더 진행해 서버에 올린 것처럼 둔다(가짜 서버의 관리 명령, docs/SERVER_DESIGN.md 8-19). 이 기기의 기준 번호는
    // 그대로라 다음 올리기(곧 보낸다)가 충돌을 받는다: 이 기기는 서버의 진행도(다른 기기의 것)로 바뀌고 안내가 뜬다(8-20).
    public bool SimulateOtherDevice()
    {
        if (!HasFakeServer) return Report(false, "", "가짜 서버가 없습니다.");
        PlayerSaveData other = game.CreateSaveData();
        other.gold += OtherDeviceExtraGold;
        if (!fakeServer.TrySimulateOtherDevice(other, out string error)) return Report(false, "", $"다른 기기의 세이브를 두지 못했습니다: {error}");
        saveStorage?.RequestUpload(game.CreateSaveData());
        return Report(true, $"서버에 다른 기기의 세이브 #{fakeServer.SavedNumber}(골드 +{OtherDeviceExtraGold:0})를 두었습니다. 다음 올리기가 충돌해 그 진행도로 바뀝니다", "");
    }

    // 새 버전 앱의 기기가 이 앱에 없는 스테이지까지 진행해 서버에 올린 것처럼 둔다(가짜 서버의 관리 명령, 데이터 범위를 보지 않음, 8-21).
    // 다음 올리기가 충돌을 받고, 이 기기는 그 세이브를 받지 못해(스테이지가 데이터에 없음) 올리기를 멈추고 다시 접속을 묻는다.
    // 다시 접속하면 시작 오류 창(저장된 스테이지가 없음: 앱 업데이트)에서 멈춘다. 되돌리려면 세이브 폴더의 계정 세이브를 손으로 되돌린다.
    public bool SimulateNewerDevice()
    {
        if (!HasFakeServer) return Report(false, "", "가짜 서버가 없습니다.");
        int lastStage = Math.Max(CurrentStage, 1);
        while (HasStage(lastStage + 1)) lastStage++;
        PlayerSaveData other = game.CreateSaveData();
        other.currentStageNumber = lastStage + 1;
        if (!fakeServer.TrySimulateOtherDevice(other, out string error, checkRange: false))
            return Report(false, "", $"새 버전 기기의 세이브를 두지 못했습니다: {error}");
        saveStorage?.RequestUpload(game.CreateSaveData());
        return Report(true, $"서버에 새 버전 기기의 세이브 #{fakeServer.SavedNumber}(스테이지 {lastStage + 1})를 두었습니다. 다음 올리기가 충돌해 올리기를 멈춥니다", "");
    }

    // 통신 흉내(지연, 요청·응답 유실, 오프라인). 그 뒤에 보내는 요청부터 따른다.
    public bool SetNetwork(NetworkSimulation network)
    {
        if (!HasFakeServer) return Report(false, "", "가짜 서버가 없습니다.");
        try
        {
            fakeServer.Network = network;
        }
        catch (ArgumentException e)
        {
            return Report(false, "", e.Message);
        }
        return Report(true, $"통신 흉내: {network}", "");
    }

    public bool RefreshServerState()
    {
        if (serverCommands == null) return Report(false, "", "서버 명령이 없습니다.");
        serverCommands.RefreshState();
        return Report(true, "서버 상태를 조회합니다", "");
    }

    // 패널의 서버 상태 한 줄.
    public string ServerStatus()
    {
        if (!HasFakeServer) return "서버 없음";
        ServerOwnedState server = game.Server;
        string gems = server.HasData.Value ? server.Gems.Value.ToString() : "-";
        string broken = fakeServer.IsBroken ? " · 서버 고장" : "";
        string busy = serverCommands.IsBusy ? " · 명령 중" : "";
        // 서버가 보관한 계정 세이브의 번호(docs/SERVER_DESIGN.md 8-17). 아직 없으면 "-".
        long saved = fakeServer.SavedNumber;
        string saveNumber = saved > 0 ? $"#{saved}" : "-";
        // 이 기기의 기준 번호(이어진 서버 세이브, 8-19)와 올리기를 멈춘 상태(서버의 세이브로 바꾸지 못함).
        string sync = "";
        if (saveStorage != null)
        {
            sync = $" (기기 기준 #{saveStorage.ConfirmedNumber})";
            if (saveStorage.UploadsStopped) sync += " · 올리기 멈춤";
        }
        return $"보석 {gems} · 장비 {server.Equipment.Value.Count}종 · 리비전 {server.Revision.Value} · 세이브 {saveNumber}{sync} · {serverCommands.Connection.Value}{busy}{broken}";
    }

    // ── 시간 ──────────────────────────────────────────────

    // 전투는 고정 단계라 배속을 바꿔도 결과(처치·타격 시각)는 같고, 화면 프레임당 단계 수만 늘어난다.
    // 프레임당 단계는 Maximum Allowed Timestep(1/3초)에서 막혀, 느린 기기의 높은 배속은 요청보다 느리게 돈다.
    public float TimeScale
    {
        get => Time.timeScale;
        set
        {
            Time.timeScale = Mathf.Max(0f, value);
            Report(true, $"배속 x{Time.timeScale:0.#}", "");
        }
    }

    // ── 내부 ──────────────────────────────────────────────

    private bool TryBackupBeforeReplace(string reason)
    {
        if (IsBusy) return Report(false, "", "스테이지 전환 중입니다. 끝난 뒤 다시 하세요.");

        if (backups.TryWrite(game.CreateSaveData(), reason, out _, out string error)) return true;
        return Report(false, "", $"백업하지 못해 진행도를 바꾸지 않았습니다: {error}");
    }

    private bool Replace(PlayerSaveData snapshot, string success)
    {
        bool ok = game.LoadSnapshot(snapshot, out string error) == SnapshotLoad.Loaded;
        if (ok) SyncServerCheck();
        return Report(ok, success, error);
    }

    // 서버의 진행도 검사 기준을 지금 진행도로 올리고(가짜 서버의 관리 명령, 기준은 내려가지 않는다) 서버 사본을 곧 올린다.
    // 스테이지 이동은 부르지 않는다: 검사가 세이브의 스테이지를 이미 센다(처치 보상의 상한).
    private void SyncServerCheck()
    {
        if (fakeServer == null) return;
        PlayerSaveData current = game.CreateSaveData();
        if (!fakeServer.TryRaiseCheckBase(current, out string error))
            Debug.LogWarning($"[DevTools] 서버의 진행도 검사 기준을 올리지 못했습니다(다음 올리기가 거절돼 되돌려질 수 있음): {error}");
        saveStorage?.RequestUpload(current);
    }

    // CreateSaveData는 사본을 준다(D49). 고쳐도 지금 진행도는 바뀌지 않고, 바꾸는 것은 LoadSnapshot이다.
    private PlayerSaveData CopyOfCurrent() => game.CreateSaveData();

    private bool Report(bool ok, string success, string failure)
    {
        LastMessage = ok ? success : failure;
        if (ok) Debug.Log($"[DevTools] {LastMessage}");
        else Debug.LogWarning($"[DevTools] {LastMessage}");
        return ok;
    }
}
