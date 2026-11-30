using System;
using System.Collections.Generic;

// 시작 오류 창(세이브 오류 창)의 인자(docs/UI_DESIGN.md 10-4, 10-8, docs/SERVER_DESIGN.md 8-20): 시작을 멈춘 이유와 고를 수 있는 것.
// 표시 문자열은 들고 있지 않다(문구는 SaveErrorPresenter가 만든다). 무엇을 고를 수 있는지는 조립 지점이 정하고, 창은 받은 것만 보인다.
// 창은 사용자가 고른 것을 결과로 돌려주고, 실행(서버에서 다시 받기)은 조립 지점이 한다.
public sealed class SaveErrorArgs : IWindowArgs<SaveErrorWindow, SaveRecovery>
{
    // 한 번에 보일 수 있는 선택지 수. 버튼 자리(SaveErrorPresenter.ButtonSlots) 가운데 하나는 게임 종료다.
    public const int MaxRecoveries = SaveErrorPresenter.ButtonSlots - 1;

    private static readonly SaveRecovery[] NoRecoveries = new SaveRecovery[0];

    private readonly SaveRecovery[] recoveries;

    public SaveProblem Problem { get; }

    // 언제 멈췄나(시작 / 실행 중, docs/SERVER_DESIGN.md 8-21). 글이 다르다.
    public SaveErrorPhase Phase { get; }

    // 경로 없는 이유 한 줄(검사기 메시지, 예외 형식 이름). 없을 수 있다.
    public string Detail { get; }

    // StageMissing일 때 저장된 스테이지 번호.
    public int StageNumber { get; }

    // 고를 수 있는 것(보이는 순서). 비어 있으면 게임 종료만. 만든 뒤 바뀌지 않는다(받은 목록을 복사해 둔다).
    public IReadOnlyList<SaveRecovery> Recoveries => recoveries;

    private SaveErrorArgs(SaveProblem problem, SaveErrorPhase phase, string detail, int stageNumber, SaveRecovery[] recoveries)
    {
        Problem = problem;
        Phase = phase;
        Detail = detail;
        StageNumber = stageNumber;
        this.recoveries = recoveries;
    }

    // 시작할 때: 서버에 닿지 못함, 서버의 세이브를 쓸 수 없음, 옛 세이브 파일을 읽지 못함.
    public static SaveErrorArgs LoadFailed(SaveProblem problem, string detail, IReadOnlyList<SaveRecovery> recoveries)
    {
        if (problem == SaveProblem.StageMissing)
            throw new ArgumentException("스테이지 없음은 StageMissing(번호)로 만든다.", nameof(problem));
        if (problem == SaveProblem.SyncStopped)
            throw new ArgumentException("올리기 멈춤은 실행 중에만 있다(Running).", nameof(problem));
        return new SaveErrorArgs(problem, SaveErrorPhase.Start, detail, 0, Checked(recoveries));
    }

    // 실행 중(8-21): 서버에 닿지 못함(ServerOffline·ServerTimeout·ServerUnavailable), 올리기를 멈춤(SyncStopped).
    public static SaveErrorArgs Running(SaveProblem problem, string detail, IReadOnlyList<SaveRecovery> recoveries)
    {
        if (problem != SaveProblem.ServerOffline && problem != SaveProblem.ServerTimeout && problem != SaveProblem.ServerUnavailable &&
            problem != SaveProblem.SyncStopped)
            throw new ArgumentException($"실행 중에는 서버 문제와 올리기 멈춤만 있다({problem}).", nameof(problem));
        return new SaveErrorArgs(problem, SaveErrorPhase.Running, detail, 0, Checked(recoveries));
    }

    // 세이브는 읽혔지만 저장된 스테이지가 게임 데이터에 없음(데이터 쪽 오류라 고칠 것이 없다: 게임 종료만).
    public static SaveErrorArgs StageMissing(int stageNumber) =>
        new SaveErrorArgs(SaveProblem.StageMissing, SaveErrorPhase.Start, null, stageNumber, NoRecoveries);

    private static SaveRecovery[] Checked(IReadOnlyList<SaveRecovery> recoveries)
    {
        if (recoveries == null) throw new ArgumentNullException(nameof(recoveries));
        if (recoveries.Count > MaxRecoveries)
            throw new ArgumentException($"선택지는 {MaxRecoveries}개까지 보일 수 있다({recoveries.Count}개).", nameof(recoveries));

        var copy = new SaveRecovery[recoveries.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            SaveRecovery recovery = recoveries[i];
            if (!Enum.IsDefined(typeof(SaveRecovery), recovery))
                throw new ArgumentException($"알 수 없는 선택지 {recovery}", nameof(recoveries));
            if (Array.IndexOf(copy, recovery, 0, i) >= 0)
                throw new ArgumentException($"같은 선택지가 두 번 있다({recovery})", nameof(recoveries));
            copy[i] = recovery;
        }
        return copy;
    }
}
