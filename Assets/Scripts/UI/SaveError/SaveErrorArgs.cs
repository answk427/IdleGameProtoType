using System;
using System.Collections.Generic;

// 세이브 오류 창의 인자(docs/UI_DESIGN.md 10-4, 10-8): 시작을 멈춘 이유와 고를 수 있는 복구. 표시 문자열은 들고 있지 않다
// (문구는 SaveErrorPresenter가 만든다). 무엇을 고를 수 있는지는 저장소가 정하고(ISaveStorage.Load의 결과), 창은 받은 것만 보인다.
// 창은 사용자가 고른 복구를 결과로 돌려주고(새로 시작은 창 안의 확인을 거친 뒤에만), 실행은 조립 지점이 저장소에 시킨다.
public sealed class SaveErrorArgs : IWindowArgs<SaveErrorWindow, SaveRecovery>
{
    // 한 번에 보일 수 있는 복구 수. 버튼 자리(SaveErrorPresenter.ButtonSlots) 가운데 하나는 게임 종료다.
    public const int MaxRecoveries = SaveErrorPresenter.ButtonSlots - 1;

    private static readonly SaveRecovery[] NoRecoveries = new SaveRecovery[0];

    private readonly SaveRecovery[] recoveries;

    public SaveProblem Problem { get; }

    // 저장소가 낸 경로 없는 이유 한 줄(검사기 메시지, 예외 형식 이름). 없을 수 있다.
    public string Detail { get; }

    // StageMissing일 때 저장된 스테이지 번호.
    public int StageNumber { get; }

    // 고를 수 있는 복구(보이는 순서). 비어 있으면 게임 종료만. 만든 뒤 바뀌지 않는다(받은 목록을 복사해 둔다).
    public IReadOnlyList<SaveRecovery> Recoveries => recoveries;

    // 직전에 고른 복구가 실패한 이유(경로 없음). 없으면 null.
    public string RecoveryError { get; }

    private SaveErrorArgs(SaveProblem problem, string detail, int stageNumber, SaveRecovery[] recoveries, string recoveryError)
    {
        Problem = problem;
        Detail = detail;
        StageNumber = stageNumber;
        this.recoveries = recoveries;
        RecoveryError = recoveryError;
    }

    // 저장소가 세이브를 읽지 못함.
    public static SaveErrorArgs LoadFailed(SaveProblem problem, string detail, IReadOnlyList<SaveRecovery> recoveries)
    {
        if (problem == SaveProblem.StageMissing)
            throw new ArgumentException("스테이지 없음은 StageMissing(번호)로 만든다.", nameof(problem));
        return new SaveErrorArgs(problem, detail, 0, Checked(recoveries), null);
    }

    // 세이브는 읽혔지만 저장된 스테이지가 게임 데이터에 없음(데이터 쪽 오류라 고칠 것이 없다: 게임 종료만).
    public static SaveErrorArgs StageMissing(int stageNumber) =>
        new SaveErrorArgs(SaveProblem.StageMissing, null, stageNumber, NoRecoveries, null);

    // 같은 이유에 "직전 복구가 실패했다"를 더한 것.
    public SaveErrorArgs WithRecoveryError(string error) =>
        new SaveErrorArgs(Problem, Detail, StageNumber, recoveries, error);

    private static SaveRecovery[] Checked(IReadOnlyList<SaveRecovery> recoveries)
    {
        if (recoveries == null) throw new ArgumentNullException(nameof(recoveries));
        if (recoveries.Count > MaxRecoveries)
            throw new ArgumentException($"복구는 {MaxRecoveries}개까지 보일 수 있다({recoveries.Count}개).", nameof(recoveries));

        var copy = new SaveRecovery[recoveries.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            SaveRecovery recovery = recoveries[i];
            if (!Enum.IsDefined(typeof(SaveRecovery), recovery))
                throw new ArgumentException($"알 수 없는 복구 {recovery}", nameof(recoveries));
            if (Array.IndexOf(copy, recovery, 0, i) >= 0)
                throw new ArgumentException($"같은 복구가 두 번 있다({recovery})", nameof(recoveries));
            copy[i] = recovery;
        }
        return copy;
    }
}
