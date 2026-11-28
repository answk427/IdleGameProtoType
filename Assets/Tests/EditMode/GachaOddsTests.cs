using System;
using System.Collections.Generic;
using NUnit.Framework;

// 뽑기 확률(docs/SERVER_DESIGN.md 8-3): 굴림 값 [0, 가중치 합)을 모두 돌리면 장비마다 정확히 "가중치"번 나오고(확률 표시 = 실제),
// 가중치 0은 절대 나오지 않는다. 경계 굴림, 장비 하나뿐인 표, int를 넘는 가중치 합도 본다.
[TestFixture]
public class GachaOddsTests
{
    private static EquipmentData Equip(int id, int weight) => GachaDataTests.Equip(id, weight);

    [Test]
    public void Probability_IsWeightOverTotal_AndSumsToOne()
    {
        var odds = new GachaOdds(new[] { Equip(1, 60), Equip(2, 0), Equip(3, 25), Equip(4, 15) });

        Assert.AreEqual(100, odds.TotalWeight);
        Assert.AreEqual(0.60, odds.Probability(1), 1e-15);
        Assert.AreEqual(0.00, odds.Probability(2));
        Assert.AreEqual(0.25, odds.Probability(3), 1e-15);
        Assert.AreEqual(0.15, odds.Probability(4), 1e-15);
        Assert.AreEqual(1.0, odds.Probability(1) + odds.Probability(2) + odds.Probability(3) + odds.Probability(4), 1e-12);
        Assert.AreEqual(0.0, odds.Probability(999), "표에 없는 장비");
    }

    // 확률 표시와 실제 뽑기가 같은 함수라는 것의 확인: 모든 굴림 값을 한 번씩 넣으면 장비별 횟수 = 가중치.
    [Test]
    public void EveryRoll_PicksEachEquipmentExactlyWeightTimes()
    {
        var rows = new[] { Equip(1, 7), Equip(2, 0), Equip(3, 1), Equip(4, 13), Equip(5, 0), Equip(6, 4) };
        var odds = new GachaOdds(rows);

        var counts = new Dictionary<int, long>();
        for (long roll = 0; roll < odds.TotalWeight; roll++)
        {
            int id = odds.Pick(roll).Id;
            counts.TryGetValue(id, out long n);
            counts[id] = n + 1;
        }

        foreach (EquipmentData e in rows)
        {
            counts.TryGetValue(e.Id, out long n);
            Assert.AreEqual(e.GachaWeight, n, $"장비 {e.Id}");
            Assert.AreEqual((double)n / odds.TotalWeight, odds.Probability(e.Id), 1e-15, $"장비 {e.Id} 확률 = 실제 비율");
        }
    }

    [Test]
    public void Boundaries_FollowTableOrder_AndSkipZeroWeight()
    {
        var odds = new GachaOdds(new[] { Equip(1, 60), Equip(2, 0), Equip(3, 25), Equip(4, 15) });

        Assert.AreEqual(1, odds.Pick(0).Id);
        Assert.AreEqual(1, odds.Pick(59).Id);
        Assert.AreEqual(3, odds.Pick(60).Id, "가중치 0인 장비 2를 건너뛴다");
        Assert.AreEqual(3, odds.Pick(84).Id);
        Assert.AreEqual(4, odds.Pick(85).Id);
        Assert.AreEqual(4, odds.Pick(99).Id);
        CollectionAssert.AreEqual(new[] { 1, 3, 4 }, Ids(odds.Pool));
    }

    [Test]
    public void SingleEquipment_IsAlwaysPicked()
    {
        var odds = new GachaOdds(new[] { Equip(0, 0), Equip(7, 1), Equip(8, 0) });

        Assert.AreEqual(1, odds.TotalWeight);
        Assert.AreEqual(7, odds.Pick(0).Id);
        Assert.AreEqual(1.0, odds.Probability(7));
    }

    [TestCase(-1L)]
    [TestCase(100L)]
    [TestCase(long.MaxValue)]
    public void RollOutsideTheRange_Throws(long roll)
    {
        var odds = new GachaOdds(new[] { Equip(1, 60), Equip(2, 40) });

        Assert.Throws<ArgumentOutOfRangeException>(() => odds.Pick(roll));
    }

    [Test]
    public void NothingToDraw_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GachaOdds(new[] { Equip(1, 0), Equip(2, 0) }));
        Assert.Throws<ArgumentException>(() => new GachaOdds(new EquipmentData[0]));
        Assert.Throws<ArgumentException>(() => new GachaOdds(new EquipmentData[] { null }));
        Assert.Throws<ArgumentNullException>(() => new GachaOdds(null));
    }

    // 가중치는 int지만 합은 int를 넘을 수 있다(long으로 센다).
    [Test]
    public void WeightSumAboveIntRange_DoesNotOverflow()
    {
        var odds = new GachaOdds(new[] { Equip(1, int.MaxValue), Equip(2, int.MaxValue), Equip(3, int.MaxValue) });

        Assert.AreEqual(3L * int.MaxValue, odds.TotalWeight);
        Assert.AreEqual(1, odds.Pick(int.MaxValue - 1L).Id);
        Assert.AreEqual(2, odds.Pick(int.MaxValue).Id);
        Assert.AreEqual(3, odds.Pick(odds.TotalWeight - 1).Id);
        Assert.AreEqual(1.0 / 3, odds.Probability(2), 1e-15);
    }

    private static List<int> Ids(IReadOnlyList<EquipmentData> rows)
    {
        var ids = new List<int>();
        foreach (EquipmentData e in rows) ids.Add(e.Id);
        return ids;
    }
}
