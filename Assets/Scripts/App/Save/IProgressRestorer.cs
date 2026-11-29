// 진행도를 서버의 세이브로 바꾸는 쪽(되돌리기 docs/SERVER_DESIGN.md 8-18, 받기 8-19). ServerSaveStorage가 부르고, 조립 지점이 게임과 UI로 잇는다
// (GameProgressRestorer. 저장소는 게임·화면을 모른다). 시험은 가짜를 넘긴다.
public interface IProgressRestorer
{
    // 보관할 지금 진행도(사본).
    PlayerSaveData CurrentProgress();

    // 진행도를 넘겨받은 세이브로 바꾼다(Game.LoadSnapshot). Busy면 바꾸지 않았고 나중에 다시 부르면 된다.
    SnapshotLoad TryRestore(PlayerSaveData save, out string error);

    // 바꿨다고 사용자에게 알린다(이유마다 안내가 다르다).
    void NotifyRestored(SaveReplaceReason reason);
}

// 실제 연결: 게임의 진행도 교체와 UI의 안내창.
public sealed class GameProgressRestorer : IProgressRestorer
{
    private readonly Game game;
    private readonly UIRoot ui;

    public GameProgressRestorer(Game game, UIRoot ui)
    {
        this.game = game ?? throw new System.ArgumentNullException(nameof(game));
        this.ui = ui != null ? ui : throw new System.ArgumentNullException(nameof(ui));
    }

    public PlayerSaveData CurrentProgress() => game.CreateSaveData();

    public SnapshotLoad TryRestore(PlayerSaveData save, out string error) => game.LoadSnapshot(save, out error);

    public void NotifyRestored(SaveReplaceReason reason)
    {
        if (reason == SaveReplaceReason.Rejected) ui.ShowProgressRestored();
        else ui.ShowProgressReceived();
    }
}
