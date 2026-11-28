using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 개발자 도구의 "더하기"(docs/DEV_TOOLS.md T7)는 처치 보상과 같은 길(GameSession.GrantReward)을 지나서 같은 검사를 받는다
// (구조 점검 C2). 실제 게임 데이터로 만든 게임(HeadlessGame)에 명령을 부른다.
[TestFixture]
public class DevCommandsTests
{
    private string backupRoot;

    [SetUp]
    public void SetUp() => backupRoot = Path.Combine(Path.GetTempPath(), "IdleGameDevCommandsTests_" + System.Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, true);
    }

    private DevCommands Commands(PlayerSaveData save, out Game game)
    {
        game = new HeadlessGame(save, challengeBosses: false, record: false).Game;
        return new DevCommands(game, new DevBackupStore(backupRoot));
    }

    [Test]
    public void Add_GoesThroughTheRewardPath()
    {
        DevCommands commands = Commands(new PlayerSaveData { gold = 50 }, out Game game);
        int required = game.Session.Stats.RequiredExp.Value;

        commands.MultiplyGold();          // 50 + max(50 × 9, 10000)
        Assert.IsTrue(commands.AddExpForOneLevel());

        Assert.AreEqual(10050d, game.Session.Gold.Value.ToDouble());
        Assert.AreEqual(required, game.Session.Stats.Exp.Value);
        Assert.IsTrue(game.Session.Stats.CanLevelUp.Value, "레벨업은 게임의 LEVEL UP으로 한다(경험치만 쌓인다)");
        Assert.AreEqual(1, game.Session.Stats.Level.Value);
    }

    // 예전에는 골드에 무한대가 그대로 들어가 그 뒤 저장이 매번 거부됐다(진행도가 저장되지 않음). 이제 보상 경로가 막는다.
    [Test]
    public void MultiplyGold_ThatWouldOverflow_ChangesNothing_AndTheGameStillSaves()
    {
        DevCommands commands = Commands(new PlayerSaveData { gold = 1e308 }, out Game game);
        LogAssert.Expect(LogType.Error, new Regex("보상 값이 잘못돼"));

        commands.MultiplyGold(); // 1e308 × 9 = 무한대

        Assert.AreEqual(1e308, game.Session.Gold.Value.ToDouble());
        StringAssert.Contains("너무 커서", commands.LastMessage);
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(game.CreateSaveData(), false, out _, out string error), error);
    }
}
