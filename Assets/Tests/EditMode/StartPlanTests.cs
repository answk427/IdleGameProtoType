using NUnit.Framework;

// 무엇으로 시작하나(docs/SERVER_DESIGN.md 8-20, StartPlan): 서버의 계정과 옛 세이브 파일의 모든 조합.
// 불변식: 서버의 세이브를 쓸 수 없으면 시작하지 않는다, 옛 파일이 서버보다 새것일 수 있으면 그것으로 시작해 올리고 받은 뒤에만 옮긴다,
// 옛 파일을 옮기기 전에 시작할 진행도가 정해져 있다(읽기 오류면 옮기지 않고 멈춘다).
[TestFixture]
public class StartPlanTests
{
    private static PlayerSaveData Save(double gold, long serverSaveNumber = 0)
    {
        var save = new PlayerSaveData { gold = gold, serverSaveNumber = serverSaveNumber };
        save.stats.level = 2;
        return save;
    }

    private static string Json(PlayerSaveData save)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(save, prettyPrint: false, out string json, out string error), error);
        return json;
    }

    private static AccountSnapshot Empty(long number = 0) => new AccountSnapshot(number, null, 0);
    private static AccountSnapshot WithSave(PlayerSaveData save, long number) => new AccountSnapshot(number, Json(save), 1234);

    [Test]
    public void NoOldFile_NoServerSave_StartsNew_AndUploadsIt()
    {
        StartPlan plan = StartPlan.Decide(Empty(), LegacyRead.None);
        Assert.IsNull(plan.Problem);
        Assert.IsTrue(PlayerSaveFormat.SameProgress(new PlayerSaveData(), plan.Save));
        Assert.IsFalse(plan.ServerHasStart, "새 진행도는 서버에 없다");
        Assert.AreEqual(LegacyRetire.None, plan.Retire);
    }

    [Test]
    public void NoOldFile_StartsFromTheServersSave()
    {
        StartPlan plan = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.None);
        Assert.AreEqual(50d, plan.Save.gold);
        Assert.IsTrue(plan.ServerHasStart);
        Assert.AreEqual(LegacyRetire.None, plan.Retire);
        Assert.IsFalse(plan.LegacyUnreadable);
    }

    [Test]
    public void OldFile_NoServerSave_StartsFromIt_AndMovesItOnlyAfterTheServerTakesIt()
    {
        StartPlan plan = StartPlan.Decide(Empty(2), LegacyRead.Loaded(Save(70)));
        Assert.AreEqual(70d, plan.Save.gold);
        Assert.IsFalse(plan.ServerHasStart);
        Assert.AreEqual(LegacyRetire.AfterAccepted, plan.Retire);
    }

    // B1 뒤의 빌드가 쓴 옛 파일: 서버의 지금 번호에서 이어 진행했으면 그 파일이 더 새것이다.
    [Test]
    public void OldFile_ContinuingTheServersCurrentSave_StartsFromTheFile()
    {
        StartPlan plan = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.Loaded(Save(80, serverSaveNumber: 3)));
        Assert.AreEqual(80d, plan.Save.gold, "올리지 못한 진행도를 잃지 않는다");
        Assert.IsFalse(plan.ServerHasStart);
        Assert.AreEqual(LegacyRetire.AfterAccepted, plan.Retire);
    }

    [Test]
    public void OldFile_SameAsTheServersCurrentSave_StartsFromTheServer_AndMovesItNow()
    {
        StartPlan plan = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.Loaded(Save(50, serverSaveNumber: 3)));
        Assert.IsTrue(plan.ServerHasStart, "같은 진행도라 올릴 것이 없다");
        Assert.AreEqual(LegacyRetire.Now, plan.Retire);
    }

    // 옛 파일이 서버의 옛 세이브에서 이어졌거나(다른 기기가 그 뒤 진행) 번호가 없다(서버가 생기기 전): 서버가 더 새것이다.
    [TestCase(2)]
    [TestCase(0)]
    [TestCase(4)]
    public void OldFile_FromAnotherLine_StartsFromTheServer_AndMovesItNow(long fileNumber)
    {
        StartPlan plan = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.Loaded(Save(999, serverSaveNumber: fileNumber)));
        Assert.AreEqual(50d, plan.Save.gold);
        Assert.IsTrue(plan.ServerHasStart);
        Assert.AreEqual(LegacyRetire.Now, plan.Retire, "지우지 않고 migrated/로");
    }

    [Test]
    public void AnUnreadableOldFile_IsMoved_AndTheStartGoesOn_WithANotice()
    {
        StartPlan withServer = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.Unreadable("손상"));
        Assert.IsNull(withServer.Problem, "스스로 고쳐지지 않으니 막지 않는다");
        Assert.AreEqual(50d, withServer.Save.gold);
        Assert.AreEqual(LegacyRetire.Now, withServer.Retire);
        Assert.IsTrue(withServer.LegacyUnreadable);

        StartPlan withoutServer = StartPlan.Decide(Empty(), LegacyRead.Unreadable("손상"));
        Assert.IsFalse(withoutServer.ServerHasStart, "서버에도 없으면 새 진행도");
        Assert.IsTrue(withoutServer.LegacyUnreadable);
    }

    [Test]
    public void AnOldFileThatCouldNotBeRead_StopsTheStart_AndMovesNothing()
    {
        StartPlan plan = StartPlan.Decide(WithSave(Save(50), 3), LegacyRead.ReadFailed("IOException"));
        Assert.AreEqual(SaveProblem.ReadFailed, plan.Problem);
        Assert.AreEqual("IOException", plan.Detail);
        Assert.IsTrue(plan.CanRetry);
        Assert.IsNull(plan.Save);
        Assert.AreEqual(LegacyRetire.None, plan.Retire);
    }

    [Test]
    public void AServerSaveThatCannotBeRead_StopsTheStart_WhateverTheOldFileIs()
    {
        foreach (LegacyRead legacy in new[] { LegacyRead.None, LegacyRead.Loaded(Save(1)), LegacyRead.Unreadable("x") })
        {
            StartPlan corrupt = StartPlan.Decide(new AccountSnapshot(3, "{broken", 0), legacy);
            Assert.AreEqual(SaveProblem.Corrupt, corrupt.Problem, legacy.Status.ToString());
            Assert.IsTrue(corrupt.CanRetry);
            Assert.AreEqual(LegacyRetire.None, corrupt.Retire, "옛 파일도 건드리지 않는다");

            StartPlan tooNew = StartPlan.Decide(new AccountSnapshot(3, "{\"saveVersion\":99}", 0), legacy);
            Assert.AreEqual(SaveProblem.TooNew, tooNew.Problem);
            Assert.IsFalse(tooNew.CanRetry, "앱을 업데이트해야 읽힌다");
        }
    }
}
