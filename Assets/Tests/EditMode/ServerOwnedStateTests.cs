using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 서버 소유 상태(docs/SERVER_DESIGN.md 8-4): 경계에서 복사, 리비전 순서 규칙(이번 실행에서 받은 것보다 작으면 버림, 캐시와는 비교하지 않음),
// 보유 효과 합(표에 없는 장비는 효과 없음), 알림은 내용이 바뀔 때만.
[TestFixture]
public class ServerOwnedStateTests
{
    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer();

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static ServerStateData State(long revision, long gems, params (int id, long count)[] equipment)
    {
        var owned = new OwnedEquipmentData[equipment.Length];
        for (int i = 0; i < owned.Length; i++) owned[i] = new OwnedEquipmentData(equipment[i].id, equipment[i].count);
        return new ServerStateData { revision = revision, gems = gems, equipment = owned, freeGemAmount = 300, freeGemReadyAt = 5 };
    }

    [Test]
    public void StartsWithoutData_AndNoBonus()
    {
        ServerOwnedState state = kit.NewState();
        Assert.IsFalse(state.HasData.Value);
        Assert.AreEqual(0, state.Gems.Value);
        Assert.AreEqual(0, state.Equipment.Value.Count);
        Assert.AreEqual(EquipmentBonus.None, state.EquipmentBonus.Value);
        Assert.IsNull(state.CreateSnapshot());
    }

    [Test]
    public void Apply_CopiesAtTheBoundary_BothWays()
    {
        ServerOwnedState state = kit.NewState();
        ServerStateData sent = State(1, 500, (1, 2));
        Assert.IsTrue(state.ApplyResponse(sent));

        sent.gems = 0;
        sent.equipment[0].count = 99;
        Assert.AreEqual(500, state.Gems.Value, "넘긴 쪽이 나중에 고쳐도 상태는 그대로");
        Assert.AreEqual(2, state.CountOf(1));

        ServerStateData snapshot = state.CreateSnapshot();
        snapshot.equipment[0].count = 77;
        Assert.AreEqual(2, state.CreateSnapshot().equipment[0].count, "사본을 고쳐도 상태는 그대로");
    }

    [Test]
    public void LowerRevisionThanAlreadyReceived_IsDropped_EqualIsKept()
    {
        ServerOwnedState state = kit.NewState();
        Assert.IsTrue(state.ApplyResponse(State(5, 500)));
        Assert.IsFalse(state.ApplyResponse(State(3, 900)), "늦게 온 옛 응답");
        Assert.AreEqual(500, state.Gems.Value);
        Assert.IsTrue(state.ApplyResponse(State(5, 500)), "같은 리비전은 같은 내용이다");
        Assert.IsTrue(state.ApplyResponse(State(6, 200)));
        Assert.AreEqual(6, state.Revision.Value);
    }

    // 캐시의 리비전과는 비교하지 않는다: 서버가 기준이라 서버 리비전이 내려가도(DB를 지움) 이번 실행의 첫 응답이 이긴다.
    [Test]
    public void FirstResponse_BeatsTheCache_EvenWithALowerRevision()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyCache(State(10, 9999, (1, 5)));
        Assert.IsTrue(state.HasData.Value);
        Assert.AreEqual(9999, state.Gems.Value);

        Assert.IsTrue(state.ApplyResponse(State(0, 3000)));
        Assert.AreEqual(3000, state.Gems.Value);
        Assert.AreEqual(0, state.CountOf(1));
        Assert.AreEqual(EquipmentBonus.None, state.EquipmentBonus.Value, "캐시의 장비 효과도 서버 값으로 사라진다");
    }

    [Test]
    public void CacheAfterAResponse_IsNotApplied()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyResponse(State(1, 100));
        LogAssert.Expect(LogType.Error, new Regex("응답을 받은 뒤에는 캐시를"));
        state.ApplyCache(State(50, 99999));
        Assert.AreEqual(100, state.Gems.Value);
    }

    [Test]
    public void InvalidState_IsNotApplied()
    {
        ServerOwnedState state = kit.NewState();
        LogAssert.Expect(LogType.Error, new Regex("응답의 상태가 잘못돼"));
        Assert.IsFalse(state.ApplyResponse(State(1, -5)));
        Assert.IsFalse(state.HasData.Value);

        LogAssert.Expect(LogType.Warning, new Regex("캐시가 잘못돼"));
        state.ApplyCache(State(1, 10, (1, 1), (1, 2)));
        Assert.IsFalse(state.HasData.Value);
    }

    // 보유 효과 = Σ 장비 하나의 효과 × 개수(능력치별). 표에 없는 장비는 효과가 없다(클라이언트 데이터가 옛것).
    [Test]
    public void Bonus_SumsValueTimesCount_PerStat_AndIgnoresUnknownEquipment()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyResponse(State(1, 0, (1, 3), (2, 2), (3, 4), (777, 100)));

        EquipmentBonus bonus = state.EquipmentBonus.Value;
        Assert.AreEqual(3 * 10 + 4 * 5, bonus.Attack.ToDouble());
        Assert.AreEqual(2 * 100, bonus.MaxHp.ToDouble());
        Assert.AreEqual(100, state.CountOf(777), "개수는 보인다(효과만 없다)");
    }

    [Test]
    public void Bonus_HandlesHugeCounts_WithoutOverflow()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyResponse(State(1, 0, (2, long.MaxValue)));
        Assert.AreEqual(100d * long.MaxValue, state.EquipmentBonus.Value.MaxHp.ToDouble());
    }

    [Test]
    public void Changed_FiresOncePerContentChange_AfterEverythingIsUpdated()
    {
        ServerOwnedState state = kit.NewState();
        var seen = new List<(long revision, long gems)>();
        state.Changed.Subscribe(r => seen.Add((r, state.Gems.Value)));

        state.ApplyResponse(State(1, 100));
        state.ApplyResponse(State(1, 100)); // 같은 내용
        state.ApplyResponse(State(2, 50, (1, 1)));
        state.ApplyResponse(State(1, 999)); // 버린다

        CollectionAssert.AreEqual(new[] { (1L, 100L), (2L, 50L) }, seen);
    }

    // 리비전이 같아도 내용이 다르면(가짜 서버 DB를 지우고 새 계정) 알린다: 캐시가 낡은 채 남지 않게.
    [Test]
    public void Changed_FiresForSameRevisionWithDifferentContent()
    {
        ServerOwnedState state = kit.NewState();
        state.ApplyCache(State(0, 3000));
        int changes = 0;
        state.Changed.Subscribe(_ => changes++);

        ServerStateData fresh = State(0, 3000);
        fresh.freeGemReadyAt = 123456;
        state.ApplyResponse(fresh);
        Assert.AreEqual(1, changes);
    }
}
