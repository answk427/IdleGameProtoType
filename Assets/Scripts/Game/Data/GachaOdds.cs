using System;
using System.Collections.Generic;

// 뽑기 확률(docs/SERVER_DESIGN.md 8-3): 장비 하나의 확률 = 가중치 ÷ 가중치 합. 가중치 0인 장비는 확률 0이고 뽑히지 않는다.
// 서버의 뽑기(Pick)와 화면의 확률 표시(Probability)가 이 한 곳을 쓴다. 따로 계산하면 둘이 어긋날 수 있다.
//
// 뽑기는 실수가 아니라 정수 굴림으로 한다: 굴림 r은 [0, 가중치 합) 범위의 정수이고, 누적 가중치에서 r이 떨어진 자리의 장비가 나온다.
// 그래서 장비마다 정확히 "가중치"개의 굴림 값을 갖고, 확률이 표시값과 정확히 같다(실수 경계에서 생기는 치우침이 없다).
// 굴림 값을 만드는 난수는 부르는 쪽(서버)이 갖는다.
public sealed class GachaOdds
{
    private readonly EquipmentData[] pool;              // 가중치 > 0인 장비, 표 순서
    private readonly long[] cumulativeEnd;              // pool[i]가 맡는 굴림 범위의 끝(포함하지 않음)
    private readonly Dictionary<int, long> weightById;  // 확률 표시용

    // 표의 행에서 만든다(비어 있는 행은 건너뛴다). 뽑을 장비가 없으면(가중치 합 0) 예외: 데이터 검사(EquipmentDatabase.Validate)가 먼저 막는다.
    public GachaOdds(IReadOnlyList<EquipmentData> equipment)
    {
        if (equipment == null) throw new ArgumentNullException(nameof(equipment));

        var rows = new List<EquipmentData>();
        var ends = new List<long>();
        weightById = new Dictionary<int, long>();
        long total = 0;
        foreach (EquipmentData e in equipment)
        {
            if (e == null || e.GachaWeight <= 0) continue;

            total += e.GachaWeight;
            rows.Add(e);
            ends.Add(total);
            weightById.TryGetValue(e.Id, out long weight);
            weightById[e.Id] = weight + e.GachaWeight;
        }

        if (total <= 0) throw new ArgumentException("뽑을 장비가 없습니다(가중치 합 0). EquipmentDatabase 검사를 확인하세요.", nameof(equipment));

        pool = rows.ToArray();
        cumulativeEnd = ends.ToArray();
        TotalWeight = total;
    }

    // 굴림 범위의 크기(가중치 합).
    public long TotalWeight { get; }

    // 뽑힐 수 있는 장비(가중치 > 0), 표 순서.
    public IReadOnlyList<EquipmentData> Pool => pool;

    // 0 ~ 1. 표에 없거나 가중치가 0이면 0.
    public double Probability(int equipmentId) =>
        weightById.TryGetValue(equipmentId, out long weight) ? (double)weight / TotalWeight : 0d;

    // roll: [0, TotalWeight) 범위의 정수. 범위 밖이면 예외(부르는 쪽의 오류다).
    public EquipmentData Pick(long roll)
    {
        if (roll < 0 || roll >= TotalWeight)
            throw new ArgumentOutOfRangeException(nameof(roll), roll, $"굴림은 0 이상 {TotalWeight} 미만이어야 합니다.");

        // roll < cumulativeEnd[i]인 첫 i
        int index = Array.BinarySearch(cumulativeEnd, roll + 1);
        if (index < 0) index = ~index;
        return pool[index];
    }
}
