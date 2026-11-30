// 세이브 저장소가 게임의 진행도를 읽고 서버의 세이브로 바꾸는 쪽(docs/SERVER_DESIGN.md 8-18 되돌리기, 8-20 다른 기기·간격 올리기).
// ServerSaveStorage가 부르고, 조립 지점이 게임과 UI로 잇는다(GameProgressAccess. 저장소는 게임·화면을 모른다). 시험은 가짜를 넘긴다.
public interface IProgressAccess
{
    // 지금 진행도(사본). 간격 올리기가 읽는다.
    PlayerSaveData CurrentProgress();

    // 진행도를 넘겨받은 세이브로 바꾼다(Game.LoadSnapshot). Busy면 바꾸지 않았고 나중에 다시 부르면 된다.
    SnapshotLoad TryRestore(PlayerSaveData save, out string error);

    // 바꿨다고 사용자에게 알린다(이유마다 안내가 다르다).
    void NotifyRestored(SaveReplaceReason reason);
}

// 실제 연결: 게임의 진행도 교체와 UI의 안내창.
public sealed class GameProgressAccess : IProgressAccess
{
    private readonly Game game;
    private readonly UIRoot ui;

    public GameProgressAccess(Game game, UIRoot ui)
    {
        this.game = game ?? throw new System.ArgumentNullException(nameof(game));
        this.ui = ui != null ? ui : throw new System.ArgumentNullException(nameof(ui));
    }

    public PlayerSaveData CurrentProgress() => game.CreateSaveData();

    public SnapshotLoad TryRestore(PlayerSaveData save, out string error) => game.LoadSnapshot(save, out error);

    public void NotifyRestored(SaveReplaceReason reason)
    {
        if (reason == SaveReplaceReason.Rejected) ui.ShowProgressRestored();
        else ui.ShowProgressFromOtherDevice();
    }
}
