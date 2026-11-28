using System.Collections.Generic;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

// 장비·뽑기 상품 표의 데이터 검사(docs/SERVER_DESIGN.md 8-3): 극단값마다 오류가 나고, 경계값(효과 0, 가중치 0)은 정상이다.
// 실제 데이터(엑셀 → 에셋)가 검사를 통과하고 데이터 한 벌(GameDataAssets)에 연결돼 있는지도 본다.
[TestFixture]
public class GachaDataTests
{
    private readonly List<Object> assets = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object asset in assets) Object.DestroyImmediate(asset);
        assets.Clear();
    }

    // grade, stat은 enum 번호(1 = Common/MaxHp). 0이나 없는 번호를 넣어 검사를 시험한다.
    internal static EquipmentData Equip(int id, int weight, int value = 10, int grade = 1, int stat = 2) =>
        JsonConvert.DeserializeObject<EquipmentData>(
            $"{{\"id\":{id},\"equipmentName\":\"장비{id}\",\"grade\":{grade},\"statType\":{stat},\"statValue\":{value},\"gachaWeight\":{weight}}}");

    private static GachaData Product(int id, int pulls, int cost) =>
        JsonConvert.DeserializeObject<GachaData>($"{{\"id\":{id},\"productName\":\"상품{id}\",\"pullCount\":{pulls},\"gemCost\":{cost}}}");

    private EquipmentDatabase EquipmentTable(params EquipmentData[] rows)
    {
        var table = ScriptableObject.CreateInstance<EquipmentDatabase>();
        table.ReplaceRows(rows);
        assets.Add(table);
        return table;
    }

    private GachaDatabase GachaTable(params GachaData[] rows)
    {
        var table = ScriptableObject.CreateInstance<GachaDatabase>();
        table.ReplaceRows(rows);
        assets.Add(table);
        return table;
    }

    private static void AssertOneError(List<string> errors, string expected)
    {
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(expected, errors[0]);
    }

    [Test]
    public void Equipment_BoundaryValues_AreValid()
    {
        // 효과 0, 가중치 0(뽑기에 안 나옴)은 정상이다. 뽑을 장비가 하나는 있다.
        var table = EquipmentTable(Equip(1, weight: 1, value: 0), Equip(2, weight: 0), Equip(3, weight: 60, grade: 3, stat: 1));

        CollectionAssert.IsEmpty(EquipmentDatabase.Validate(table));
    }

    [Test]
    public void Equipment_NothingToDraw_IsError()
    {
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable(Equip(1, 0), Equip(2, 0))), "가중치의 합이 0");
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable()), "가중치의 합이 0");
    }

    [Test]
    public void Equipment_NegativeWeight_IsError_AndDoesNotCountTowardTheSum()
    {
        List<string> errors = EquipmentDatabase.Validate(EquipmentTable(Equip(1, -1), Equip(2, 0)));

        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("뽑기 가중치 -1", errors[0]);
        StringAssert.Contains("가중치의 합이 0", errors[1]);
    }

    [Test]
    public void Equipment_NegativeEffect_IsError()
    {
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable(Equip(1, 10, value: -1))), "효과 -1");
    }

    [TestCase(0, 1, "등급")]
    [TestCase(4, 1, "등급")]
    [TestCase(1, 0, "능력치")]
    [TestCase(1, 3, "능력치")]
    public void Equipment_UnknownGradeOrStat_IsError(int grade, int stat, string expected)
    {
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable(Equip(1, 10, grade: grade, stat: stat))), expected);
    }

    // 같은 id가 두 행이면 그 장비가 두 행의 가중치로 뽑혀 확률 표시와 어긋난다.
    [Test]
    public void Equipment_DuplicateId_IsError()
    {
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable(Equip(1, 10), Equip(1, 20))), "두 번");
    }

    [Test]
    public void Equipment_EmptyRowOrNoTable_IsError()
    {
        AssertOneError(EquipmentDatabase.Validate(EquipmentTable(Equip(1, 10), null)), "비어 있습니다");
        AssertOneError(EquipmentDatabase.Validate(null), "EquipmentDatabase가 없습니다");
    }

    [Test]
    public void Gacha_BoundaryValues_AreValid()
    {
        CollectionAssert.IsEmpty(GachaDatabase.Validate(GachaTable(Product(1, pulls: 1, cost: 1), Product(2, pulls: 10, cost: 2700))));
    }

    [Test]
    public void Gacha_NoProducts_IsError()
    {
        AssertOneError(GachaDatabase.Validate(GachaTable()), "하나도 없습니다");
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Gacha_PullCountBelowOne_IsError(int pulls)
    {
        AssertOneError(GachaDatabase.Validate(GachaTable(Product(1, pulls, 300))), "뽑는 수");
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Gacha_CostBelowOne_IsError(int cost)
    {
        AssertOneError(GachaDatabase.Validate(GachaTable(Product(1, 1, cost))), "보석 비용");
    }

    [Test]
    public void Gacha_DuplicateIdEmptyRowOrNoTable_IsError()
    {
        AssertOneError(GachaDatabase.Validate(GachaTable(Product(1, 1, 300), Product(1, 10, 2700))), "두 번");
        AssertOneError(GachaDatabase.Validate(GachaTable(Product(1, 1, 300), null)), "비어 있습니다");
        AssertOneError(GachaDatabase.Validate(null), "GachaDatabase가 없습니다");
    }

    // 실제 데이터: 데이터 한 벌에 두 표가 연결돼 있고, 엑셀에서 온 값이 검사를 통과하고, 모든 콘텐츠(상점·장비 포함)에 해금 행이 있다.
    [Test]
    public void RealData_IsLinked_AndPassesChecks()
    {
        var errors = new List<string>();
        GameTables tables = HeadlessGame.Load<GameDataAssets>().Prepare(errors);
        Assert.IsNotNull(tables, string.Join("\n", errors));

        CollectionAssert.IsEmpty(EquipmentDatabase.Validate(tables.Equipment));
        CollectionAssert.IsEmpty(GachaDatabase.Validate(tables.Gacha));
        CollectionAssert.IsEmpty(ContentUnlockDatabase.Validate(tables.Unlocks, tables.PlayerStats.MaxLevel,
            stage => tables.Stages.GetByNumber(stage) != null));

        var odds = new GachaOdds(tables.Equipment.Entries);
        double sum = 0;
        foreach (EquipmentData e in tables.Equipment.Entries) sum += odds.Probability(e.Id);
        Assert.AreEqual(1.0, sum, 1e-12);
    }
}
