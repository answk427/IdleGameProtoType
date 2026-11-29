using System;
using System.Collections.Generic;

// ISaveStorage.Load의 결과(docs/UI_DESIGN.md 10-8). 읽지 못한 것도 예외가 아니라 결과의 하나다(서버 명령의 CommandResult와 같은 규칙).
//
// 성공: Data가 있다(파일이 없으면 신규 데이터).
// 실패: 이유(Problem), 경로 없는 한 줄(Detail: 검사기 메시지나 예외 형식 이름. 없을 수 있다), 고를 수 있는 복구(Recoveries).
//       무엇을 고를 수 있는지는 저장소가 정한다(직전 정상본을 쓸 수 있는지는 저장소만 안다). 창은 받은 것만 보인다.
public sealed class SaveLoadResult
{
    private static readonly SaveRecovery[] NoRecoveries = new SaveRecovery[0];

    public PlayerSaveData Data { get; }
    public bool Succeeded => Data != null;
    public SaveProblem Problem { get; }
    public string Detail { get; }
    public IReadOnlyList<SaveRecovery> Recoveries { get; }

    private SaveLoadResult(PlayerSaveData data, SaveProblem problem, string detail, IReadOnlyList<SaveRecovery> recoveries)
    {
        Data = data;
        Problem = problem;
        Detail = detail;
        Recoveries = recoveries;
    }

    public static SaveLoadResult Loaded(PlayerSaveData data) =>
        new SaveLoadResult(data ?? throw new ArgumentNullException(nameof(data)), default, null, NoRecoveries);

    public static SaveLoadResult Failed(SaveProblem problem, string detail, params SaveRecovery[] recoveries)
    {
        if (problem == SaveProblem.StageMissing)
            throw new ArgumentException("스테이지 없음은 저장소가 아니라 게임 생성이 낸다.", nameof(problem));
        return new SaveLoadResult(null, problem, detail, (SaveRecovery[])(recoveries ?? NoRecoveries).Clone());
    }
}
