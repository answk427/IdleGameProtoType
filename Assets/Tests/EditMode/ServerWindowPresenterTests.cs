using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

// 뽑기 결과 창과 장비 탭의 Presenter(docs/SERVER_DESIGN.md 8-9, 8-11).
// - 결과 창: 뽑은 순서, 등급, 처음 얻음, 표에 없는 장비는 "알 수 없는 장비", 확인으로 닫힘.
// - 장비 탭: 장비 표의 장비 전부(표 순서, 0개는 흐리게), 개수, 장비 하나의 효과, 효과 합, 표에 없는데 가진 장비는 끝에, 상태가 바뀌면 따라온다.
[TestFixture]
public class ServerWindowPresenterTests
{
    private sealed class FakeResultView : IGachaResultView
    {
        public List<GachaPullRow> Rows;
        public event Action ConfirmTapped;
        public void SetPulls(IReadOnlyList<GachaPullRow> pulls) => Rows = pulls.ToList();
        public void Confirm() => ConfirmTapped?.Invoke();
        public bool HasListeners => ConfirmTapped != null;
    }

    private sealed class FakeContext : IWindowContext
    {
        public int Closed;
        public void Close() => Closed++;
    }

    private sealed class FakeEquipmentView : IEquipmentTabView
    {
        public string Total;
        public List<EquipmentRow> Rows;
        public int Renders;
        public void SetTotal(string text) => Total = text;
        public void SetRows(IReadOnlyList<EquipmentRow> rows) { Rows = rows.ToList(); Renders++; }
    }

    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer(new[]
    {
        TestServer.Equip(1, weight: 60, value: 10, stat: EquipmentStat.Attack),
        JsonEquip(2, "검", EquipmentGrade.Epic, EquipmentStat.MaxHp, 100),
        TestServer.Equip(3, weight: 10, value: 5, stat: EquipmentStat.Attack),
    });

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static EquipmentData JsonEquip(int id, string name, EquipmentGrade grade, EquipmentStat stat, int value) =>
        Newtonsoft.Json.JsonConvert.DeserializeObject<EquipmentData>(
            $"{{\"id\":{id},\"equipmentName\":\"{name}\",\"grade\":{(int)grade},\"statType\":{(int)stat},\"statValue\":{value},\"gachaWeight\":5}}");

    private static ServerStateData State(long revision, params (int id, long count)[] owned) => new ServerStateData
    {
        revision = revision,
        equipment = owned.Select(o => new OwnedEquipmentData(o.id, o.count)).ToArray(),
    };

    [Test]
    public void Result_ShowsPullsInOrder_WithGradeNewAndUnknown_AndConfirmCloses()
    {
        var view = new FakeResultView();
        var context = new FakeContext();
        var pulls = new[] { new GachaPull(2, true), new GachaPull(1, false), new GachaPull(999, true) };
        var presenter = new GachaResultPresenter(view, new GachaResultArgs(pulls), kit.Equipment, context);

        Assert.AreEqual(3, view.Rows.Count);
        Assert.AreEqual("검", view.Rows[0].Name);
        Assert.AreEqual(EquipmentGrade.Epic, view.Rows[0].Grade);
        Assert.IsTrue(view.Rows[0].IsNew);
        Assert.IsFalse(view.Rows[1].IsNew);
        Assert.AreEqual(EquipmentText.UnknownEquipmentName, view.Rows[2].Name);
        Assert.AreEqual((EquipmentGrade)0, view.Rows[2].Grade);

        view.Confirm();
        Assert.AreEqual(1, context.Closed);
        presenter.Dispose();
        Assert.IsFalse(view.HasListeners);
    }

    [Test]
    public void Result_WithNoPulls_IsEmpty()
    {
        var view = new FakeResultView();
        new GachaResultPresenter(view, new GachaResultArgs(null), kit.Equipment, new FakeContext()).Dispose();
        Assert.AreEqual(0, view.Rows.Count);
    }

    [Test]
    public void EquipmentTab_ListsTheWholeTable_DimsZero_AndShowsTheTotal()
    {
        ServerOwnedState state = kit.NewState();
        var view = new FakeEquipmentView();
        var presenter = new EquipmentTabPresenter(view, state, kit.Equipment);

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, view.Rows.Select(r => r.EquipmentId), "데이터가 없어도 표의 장비 전부");
        Assert.IsTrue(view.Rows.All(r => !r.Owned && r.Count == "x0"));
        Assert.AreEqual(EquipmentTabPresenter.NoBonus, view.Total);
        Assert.AreEqual("공격력 +10", view.Rows[0].Effect);
        Assert.AreEqual("최대 HP +100", view.Rows[1].Effect);

        state.ApplyResponse(State(1, (2, 3), (1, 1)));
        Assert.AreEqual("x3", view.Rows[1].Count);
        Assert.IsTrue(view.Rows[1].Owned);
        Assert.IsTrue(view.Rows[0].Owned);
        Assert.IsFalse(view.Rows[2].Owned);
        Assert.AreEqual("보유 효과  최대 HP +300  공격력 +10", view.Total);
        presenter.Dispose();
    }

    [Test]
    public void EquipmentTab_UnknownOwnedEquipment_ComesLast_WithoutEffect()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyCache(State(1, (777, 4), (3, 2)));
        var view = new FakeEquipmentView();
        new EquipmentTabPresenter(view, state, kit.Equipment);

        Assert.AreEqual(4, view.Rows.Count);
        EquipmentRow unknown = view.Rows.Last();
        Assert.AreEqual(777, unknown.EquipmentId);
        Assert.AreEqual(EquipmentText.UnknownEquipmentName, unknown.Name);
        Assert.AreEqual("x4", unknown.Count);
        Assert.AreEqual("", unknown.Effect);
        Assert.AreEqual("보유 효과  공격력 +10", view.Total, "표에 없는 장비는 효과가 없다");
    }

    [Test]
    public void EquipmentTab_StopsFollowingAfterDispose()
    {
        ServerOwnedState state = kit.NewState();
        var view = new FakeEquipmentView();
        new EquipmentTabPresenter(view, state, kit.Equipment).Dispose();
        int renders = view.Renders;

        state.ApplyResponse(State(1, (1, 1)));
        Assert.AreEqual(renders, view.Renders);
    }
}
