using System;

// 무엇으로 시작하나(docs/SERVER_DESIGN.md 8-20): 서버에서 받은 계정과 기기에 남은 옛 세이브 파일로 정한다. 순수 함수라 시험이 규칙을 본다.
// 세이브는 서버에만 있다. 옛 파일은 "세이브는 서버에만" 전의 빌드가 쓴 것이고, 한 번 옮기면 다시 읽지 않는다.
//
//   옛 파일 없음                 → 서버의 세이브(없으면 새 진행도)
//   옛 파일 읽힘, 서버에 세이브 없음 → 옛 파일로 시작해 올린다. 서버가 받으면 옛 파일을 옮긴다
//   옛 파일 읽힘, 옛 파일의 serverSaveNumber = 서버의 지금 번호(> 0) → 옛 파일이 서버의 그 세이브에서 이어 진행한 것이다. 같은 진행도면
//                                서버로 시작하고 바로 옮긴다. 다르면 옛 파일로 시작해 올리고, 받으면 옮긴다
//   옛 파일 읽힘, 그 밖          → 서버의 세이브로 시작하고 옛 파일을 옮긴다(서버가 더 새것이다: 다른 기기가 진행했다)
//   옛 파일 손상·더 새 형식·.bak만 → 옮기고 서버의 세이브(없으면 새 진행도)로 시작한 뒤 안내(스스로 고쳐지지 않아 막으면 시작할 수 없다)
//   옛 파일 입출력 오류           → 시작하지 않는다(다시 시도). 옮기면 그 진행도를 잃을 수 있다(일시적일 수 있다)
//   서버의 세이브 손상            → 시작하지 않는다(다시 시도). 더 새 형식이면 게임 종료만(앱 업데이트)
public enum LegacyRetire
{
    None,          // 옛 파일이 없다
    Now,           // 시작하면 바로 옮긴다
    AfterAccepted, // 서버가 올린 것을 받으면 옮긴다(받기 전에 꺼지면 다음 시작이 다시 한다)
}

public sealed class StartPlan
{
    public SaveProblem? Problem { get; private set; } // 있으면 시작하지 않는다
    public string Detail { get; private set; }         // 경로 없는 이유 한 줄
    public bool CanRetry { get; private set; }

    public PlayerSaveData Save { get; private set; }  // 시작할 진행도
    public bool ServerHasStart { get; private set; }  // 서버가 이미 그 진행도를 갖고 있다(아니면 시작하자마자 올린다)
    public LegacyRetire Retire { get; private set; }
    public bool LegacyUnreadable { get; private set; } // 옛 파일을 읽지 못해 옮겼다(안내)

    private StartPlan() { }

    public static StartPlan Decide(AccountSnapshot account, LegacyRead legacy)
    {
        PlayerSaveData server = null;
        if (account.HasSave)
        {
            switch (PlayerSaveFormat.TryRead(account.ServerSaveJson, out server, out string error))
            {
                case SaveReadStatus.TooNew: return Fail(SaveProblem.TooNew, error, canRetry: false);
                case SaveReadStatus.Corrupt: return Fail(SaveProblem.Corrupt, error, canRetry: true);
            }
        }

        switch (legacy.Status)
        {
            case LegacyReadStatus.ReadFailed:
                return Fail(SaveProblem.ReadFailed, legacy.Detail, canRetry: true);

            case LegacyReadStatus.Unreadable:
                return Start(server, LegacyRetire.Now, legacyUnreadable: true);

            case LegacyReadStatus.Loaded:
                PlayerSaveData local = legacy.Data;
                if (server == null) return StartFromLegacy(local);
                if (local.serverSaveNumber > 0 && local.serverSaveNumber == account.SaveNumber)
                {
                    return PlayerSaveFormat.SameProgress(local, server)
                        ? Start(server, LegacyRetire.Now, legacyUnreadable: false)
                        : StartFromLegacy(local);
                }
                return Start(server, LegacyRetire.Now, legacyUnreadable: false);

            default:
                return Start(server, LegacyRetire.None, legacyUnreadable: false);
        }
    }

    // 서버의 세이브로(없으면 새 진행도로) 시작한다. 새 진행도는 서버에 없으니 올린다.
    private static StartPlan Start(PlayerSaveData server, LegacyRetire retire, bool legacyUnreadable) => new StartPlan
    {
        Save = server ?? new PlayerSaveData(),
        ServerHasStart = server != null,
        Retire = retire,
        LegacyUnreadable = legacyUnreadable,
    };

    private static StartPlan StartFromLegacy(PlayerSaveData local) => new StartPlan
    {
        Save = local ?? throw new ArgumentNullException(nameof(local)),
        ServerHasStart = false,
        Retire = LegacyRetire.AfterAccepted,
    };

    private static StartPlan Fail(SaveProblem problem, string detail, bool canRetry) => new StartPlan
    {
        Problem = problem,
        Detail = detail,
        CanRetry = canRetry,
    };
}
