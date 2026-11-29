using System;
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 로컬 세이브 파일(docs/SERVER_DESIGN.md 8-8, docs/UI_DESIGN.md 10-8, CLAUDE.md "저장 시스템").
// - 진행도를 잃을 수 있는 경우(손상, 더 새 형식, 원본 없이 백업만, 읽기 오류)에는 새로 시작하지 않고 파일을 건드리지 않는다.
//   실패는 결과(이유 + 고를 수 있는 복구)로 온다.
// - 복구(백업으로 되돌리기, 새로 시작)는 무엇을 바꾸기 전에 파일 셋을 보관 폴더에 그대로 복사하고, 보관에 실패하면 아무것도 바꾸지 않는다.
// - 버전이 없는 옛 세이브는 그대로 읽히고, 다음 저장에서 버전이 적히며 원래 파일은 .bak으로 남는다.
[TestFixture]
public class LocalFileSaveStorageTests
{
    private static readonly long Now = new DateTimeOffset(2026, 11, 29, 9, 30, 15, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private const string NowStamp = "20261129-093015";

    private string root;
    private string path;
    private TestClock clock;
    private LocalFileSaveStorage storage;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "IdleGameSaveStorageTests_" + Guid.NewGuid().ToString("N"));
        clock = new TestClock { UtcNowMilliseconds = Now };
        storage = new LocalFileSaveStorage(() => root, clock);
        path = Path.Combine(root, LocalFileSaveStorage.FileName);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private string Backup => path + AtomicFile.BackupSuffix;
    private string Temp => path + AtomicFile.TempSuffix;
    private string PreservedRoot => Path.Combine(root, LocalFileSaveStorage.PreservedFolderName);
    private string Preserved(string stamp = NowStamp) => Path.Combine(PreservedRoot, stamp);

    // GameRunner.SaveGameImmediate처럼 끝까지 돌린다.
    private static void Run(IEnumerator routine)
    {
        while (routine.MoveNext()) { }
    }

    private static PlayerSaveData Sample(int level) => new PlayerSaveData
    {
        gold = 100,
        currentStageNumber = 2,
        stats = new PlayerStatsSaveData { level = level },
    };

    private const string CorruptJson = "{\"stats\":{\"level\":1}";

    private void WriteRaw(string target, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.WriteAllText(target, text);
    }

    private PlayerSaveData LoadOk()
    {
        SaveLoadResult result = storage.Load();
        Assert.IsTrue(result.Succeeded, $"읽혀야 한다: {result.Problem} {result.Detail}");
        return result.Data;
    }

    private SaveLoadResult LoadFailed(SaveProblem expected)
    {
        SaveLoadResult result = storage.Load();
        Assert.IsFalse(result.Succeeded, "읽히면 안 된다");
        Assert.AreEqual(expected, result.Problem);
        Assert.IsNull(result.Data);
        if (result.Detail != null) StringAssert.DoesNotContain(root, result.Detail, "창에 그대로 보이는 줄이라 경로를 넣지 않는다");
        return result;
    }

    // 원본은 손상, .bak은 레벨 7의 온전한 옛 세이브.
    private void ArrangeCorruptWithGoodBackup()
    {
        WriteRaw(path, CorruptJson);
        WriteRaw(Backup, SaveVersionTests.PreVersionSave);
    }

    // ── 읽기 ──────────────────────────────────────────────

    [Test]
    public void NoFile_StartsNew_AndWritesNothing()
    {
        PlayerSaveData data = LoadOk();

        Assert.AreEqual(1, data.stats.level);
        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(Directory.Exists(root));
    }

    [Test]
    public void OnlyBackup_DoesNotStartNew_OffersRestoreThenFresh()
    {
        WriteRaw(Backup, SaveVersionTests.PreVersionSave);

        SaveLoadResult result = LoadFailed(SaveProblem.BackupOnly);

        CollectionAssert.AreEqual(new[] { SaveRecovery.RestoreBackup, SaveRecovery.StartFresh }, result.Recoveries);
        Assert.IsFalse(File.Exists(path));
        Assert.AreEqual(SaveVersionTests.PreVersionSave, File.ReadAllText(Backup));
    }

    [Test]
    public void NewerVersion_IsRefused_NoRecovery_AndFileIsUntouched()
    {
        WriteRaw(path, SaveVersionTests.WithVersion("3"));
        WriteRaw(Backup, SaveVersionTests.PreVersionSave);
        byte[] before = File.ReadAllBytes(path);

        SaveLoadResult result = LoadFailed(SaveProblem.TooNew);

        StringAssert.Contains("더 새로운 버전", result.Detail);
        CollectionAssert.IsEmpty(result.Recoveries, "업데이트하면 읽히는 진행도라 되돌리기·새로 시작을 주지 않는다");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        Assert.IsFalse(File.Exists(Temp));
    }

    [Test]
    public void Corrupt_IsRefused_AndFileIsUntouched()
    {
        WriteRaw(path, CorruptJson);
        byte[] before = File.ReadAllBytes(path);

        SaveLoadResult result = LoadFailed(SaveProblem.Corrupt);

        Assert.IsNotNull(result.Detail, "검사기의 이유가 온다");
        CollectionAssert.AreEqual(new[] { SaveRecovery.StartFresh }, result.Recoveries, "백업이 없으면 새로 시작만");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        Assert.IsFalse(Directory.Exists(PreservedRoot), "읽기는 보관하지 않는다");
    }

    [Test]
    public void Corrupt_WithGoodBackup_OffersRestoreFirst()
    {
        ArrangeCorruptWithGoodBackup();

        SaveLoadResult result = LoadFailed(SaveProblem.Corrupt);

        CollectionAssert.AreEqual(new[] { SaveRecovery.RestoreBackup, SaveRecovery.StartFresh }, result.Recoveries);
    }

    // 되돌린 뒤에 읽지 못할 백업은 되돌리기를 주지 않는다.
    [TestCase(CorruptJson)]
    [TestCase("")]
    [TestCase("TOO_NEW")]
    public void Corrupt_WithUnusableBackup_OffersOnlyFresh(string backup)
    {
        WriteRaw(path, CorruptJson);
        WriteRaw(Backup, backup == "TOO_NEW" ? SaveVersionTests.WithVersion("3") : backup);

        SaveLoadResult result = LoadFailed(SaveProblem.Corrupt);

        CollectionAssert.AreEqual(new[] { SaveRecovery.StartFresh }, result.Recoveries);
    }

    [Test]
    public void OnlyCorruptBackup_OffersOnlyFresh()
    {
        WriteRaw(Backup, CorruptJson);

        SaveLoadResult result = LoadFailed(SaveProblem.BackupOnly);

        CollectionAssert.AreEqual(new[] { SaveRecovery.StartFresh }, result.Recoveries);
    }

    // 다른 프로그램이 파일을 잠근 경우(Windows의 공유 위반). Android에서는 권한 오류가 같은 길로 온다.
    [Test]
    public void ReadError_OffersRetry_ShowsTypeNotPath_AndFileIsUntouched()
    {
        Run(storage.Save(Sample(4)));
        byte[] before = File.ReadAllBytes(path);

        SaveLoadResult result;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            LogAssert.Expect(LogType.Warning, new Regex("세이브를 읽지 못함"));
            result = LoadFailed(SaveProblem.ReadFailed);
        }

        Assert.AreEqual(nameof(IOException), result.Detail);
        CollectionAssert.AreEqual(new[] { SaveRecovery.Retry }, result.Recoveries);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));

        Assert.IsTrue(storage.TryRecover(SaveRecovery.Retry, out string error), error);
        Assert.AreEqual(4, LoadOk().stats.level, "잠금이 풀리면 다시 시도로 읽힌다");
        Assert.IsFalse(Directory.Exists(PreservedRoot), "다시 시도는 아무것도 바꾸지 않는다");
    }

    // ── 복구 ──────────────────────────────────────────────

    [Test]
    public void RestoreBackup_PreservesTheSetAsIs_ThenLoadsTheBackup()
    {
        ArrangeCorruptWithGoodBackup();
        WriteRaw(Temp, "끊긴 쓰기의 조각");
        byte[] original = File.ReadAllBytes(path);
        byte[] backup = File.ReadAllBytes(Backup);
        byte[] temp = File.ReadAllBytes(Temp);
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("직전 백업으로 되돌렸습니다"));

        Assert.IsTrue(storage.TryRecover(SaveRecovery.RestoreBackup, out string error), error);

        CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(Preserved(), LocalFileSaveStorage.FileName)));
        CollectionAssert.AreEqual(backup, File.ReadAllBytes(Path.Combine(Preserved(), LocalFileSaveStorage.FileName + AtomicFile.BackupSuffix)));
        CollectionAssert.AreEqual(temp, File.ReadAllBytes(Path.Combine(Preserved(), LocalFileSaveStorage.FileName + AtomicFile.TempSuffix)));

        CollectionAssert.AreEqual(backup, File.ReadAllBytes(path), "백업의 글 그대로 원본이 된다");
        CollectionAssert.AreEqual(backup, File.ReadAllBytes(Backup), "온전한 백업이 손상된 원본으로 덮이지 않는다");
        Assert.AreEqual(7, LoadOk().stats.level);
    }

    [Test]
    public void RestoreBackup_FromOnlyBackup()
    {
        WriteRaw(Backup, SaveVersionTests.PreVersionSave);
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("직전 백업으로 되돌렸습니다"));

        Assert.IsTrue(storage.TryRecover(SaveRecovery.RestoreBackup, out string error), error);

        Assert.AreEqual(7, LoadOk().stats.level);
        Assert.AreEqual(SaveVersionTests.PreVersionSave, File.ReadAllText(Path.Combine(Preserved(), LocalFileSaveStorage.FileName + AtomicFile.BackupSuffix)));
        Assert.IsFalse(File.Exists(Path.Combine(Preserved(), LocalFileSaveStorage.FileName)), "없던 원본은 보관하지 않는다");
    }

    // 창을 띄운 뒤 .bak이 바뀌었어도 되돌릴 내용을 다시 검사한다. 쓸 수 없으면 보관도 하지 않고 아무것도 바꾸지 않는다.
    [Test]
    public void RestoreBackup_WithUnusableBackup_ChangesNothing()
    {
        WriteRaw(path, CorruptJson);
        WriteRaw(Backup, CorruptJson);

        Assert.IsFalse(storage.TryRecover(SaveRecovery.RestoreBackup, out string error));

        StringAssert.Contains("직전 백업", error);
        Assert.AreEqual(CorruptJson, File.ReadAllText(path));
        Assert.AreEqual(CorruptJson, File.ReadAllText(Backup));
        Assert.IsFalse(Directory.Exists(PreservedRoot));
    }

    [Test]
    public void StartFresh_PreservesOriginalAndBackup_ThenStartsNew_AndLaterSavesLeaveThePreservedAlone()
    {
        ArrangeCorruptWithGoodBackup();
        byte[] original = File.ReadAllBytes(path);
        byte[] backup = File.ReadAllBytes(Backup);
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("새로 시작합니다"));

        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out string error), error);

        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(File.Exists(Backup), "옛 .bak만 남으면 다음 시작이 다시 막힌다");
        Assert.AreEqual(1, LoadOk().stats.level);

        // 새 진행도를 두 번 저장한다: 두 번째 저장이 .bak을 쓴다. 보관한 것은 그대로다.
        Run(storage.Save(Sample(2)));
        Run(storage.Save(Sample(3)));
        Assert.AreEqual(3, LoadOk().stats.level);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(Preserved(), LocalFileSaveStorage.FileName)));
        CollectionAssert.AreEqual(backup, File.ReadAllBytes(Path.Combine(Preserved(), LocalFileSaveStorage.FileName + AtomicFile.BackupSuffix)));
    }

    [Test]
    public void PreservingTwiceInTheSameSecond_DoesNotOverwriteThePreserved()
    {
        WriteRaw(path, CorruptJson);
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("새로 시작합니다"));
        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out string error), error);

        WriteRaw(path, "{두 번째로 깨진 세이브");
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("새로 시작합니다"));
        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out error), error);

        Assert.AreEqual(CorruptJson, File.ReadAllText(Path.Combine(Preserved(), LocalFileSaveStorage.FileName)));
        Assert.AreEqual("{두 번째로 깨진 세이브", File.ReadAllText(Path.Combine(Preserved(NowStamp + "-2"), LocalFileSaveStorage.FileName)));
    }

    // 보관 자리를 쓸 수 없으면(여기서는 broken이 폴더가 아니라 파일) 아무것도 바꾸지 않는다.
    [Test]
    public void WhenPreservingFails_NothingChanges()
    {
        ArrangeCorruptWithGoodBackup();
        WriteRaw(PreservedRoot, "폴더를 만들 수 없게 막는 파일");
        byte[] original = File.ReadAllBytes(path);
        byte[] backup = File.ReadAllBytes(Backup);

        foreach (SaveRecovery recovery in new[] { SaveRecovery.StartFresh, SaveRecovery.RestoreBackup })
        {
            LogAssert.Expect(LogType.Error, new Regex("보관하지 못해 아무것도 바꾸지 않습니다"));
            Assert.IsFalse(storage.TryRecover(recovery, out string error), recovery.ToString());

            StringAssert.Contains("아무것도 바꾸지 않았습니다", error);
            StringAssert.DoesNotContain(root, error);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            CollectionAssert.AreEqual(backup, File.ReadAllBytes(Backup));
        }
    }

    // ── 저장 ──────────────────────────────────────────────

    [Test]
    public void PreVersionSave_LoadsAsIs_ThenSaveAddsVersion_AndKeepsTheOriginalAsBackup()
    {
        WriteRaw(path, SaveVersionTests.PreVersionSave);
        byte[] original = File.ReadAllBytes(path);

        PlayerSaveData data = LoadOk();
        Assert.AreEqual(7, data.stats.level);

        Run(storage.Save(data));

        Assert.AreEqual(PlayerSaveFormat.CurrentVersion, (int)JObject.Parse(File.ReadAllText(path))["saveVersion"], "다음 저장부터 지금 버전이 적힌다");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Backup), "원래 파일이 그대로 .bak으로 남는다");
        Assert.IsFalse(File.Exists(Temp));
        Assert.AreEqual(JsonUtility.ToJson(data), JsonUtility.ToJson(LoadOk()));
    }

    [Test]
    public void InvalidValue_IsNotSaved_FileAndBackupUntouched()
    {
        Run(storage.Save(Sample(1)));
        Run(storage.Save(Sample(2)));
        byte[] file = File.ReadAllBytes(path);
        byte[] backup = File.ReadAllBytes(Backup);

        PlayerSaveData bad = Sample(3);
        bad.gold = double.NaN;
        LogAssert.Expect(LogType.Error, new Regex("저장하지 않음"));
        Run(storage.Save(bad));

        CollectionAssert.AreEqual(file, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(backup, File.ReadAllBytes(Backup));
        Assert.IsFalse(File.Exists(Temp));
    }

    // 에디터 메뉴 "Reset Save Data"가 부른다. .bak이 남으면 다음 Load가 새로 시작하지 않으므로 같이 지운다.
    // 복구 때 보관한 폴더는 지우지 않는다.
    [Test]
    public void Delete_RemovesBackupAndTempToo_SoTheNextLoadStartsNew_ButKeepsThePreserved()
    {
        WriteRaw(path, CorruptJson);
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("새로 시작합니다"));
        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out string error), error);

        Run(storage.Save(Sample(1)));
        Run(storage.Save(Sample(2)));
        File.WriteAllText(Temp, "x");

        storage.Delete();

        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(File.Exists(Backup));
        Assert.IsFalse(File.Exists(Temp));
        Assert.AreEqual(1, LoadOk().stats.level);
        Assert.AreEqual(CorruptJson, File.ReadAllText(Path.Combine(Preserved(), LocalFileSaveStorage.FileName)));
    }

    // ── 서버가 받지 않은 진행도의 보관(docs/SERVER_DESIGN.md 8-18) ──

    private string Rejected(string stamp = NowStamp) =>
        Path.Combine(root, LocalFileSaveStorage.RejectedFolderName, stamp, LocalFileSaveStorage.FileName);

    private static int LevelIn(string file)
    {
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(File.ReadAllText(file), out PlayerSaveData data, out string error), error);
        return data.stats.level;
    }

    [Test]
    public void Archive_WritesTheProgressToItsOwnFolder_AndLeavesTheSaveAlone()
    {
        Run(storage.Save(Sample(3)));
        byte[] save = File.ReadAllBytes(path);

        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        Assert.IsTrue(storage.TryArchive(Sample(9), SaveReplaceReason.Rejected, out string error), error);

        Assert.AreEqual(9, LevelIn(Rejected()), "넘겨받은 진행도를 세이브 형식 그대로");
        CollectionAssert.AreEqual(save, File.ReadAllBytes(path), "세이브 파일은 그대로");
        Assert.IsFalse(File.Exists(Backup), "세이브 파일을 쓰지 않았다(.bak도 없다)");
        Assert.AreEqual(3, LoadOk().stats.level);
        Assert.IsFalse(Directory.Exists(PreservedRoot), "복구 때의 보관 폴더와 따로");

        storage.Delete();
        Assert.IsTrue(File.Exists(Rejected()), "Delete도 보관한 것은 지우지 않는다");
    }

    [Test]
    public void ArchivingTwiceInTheSameSecond_KeepsBoth()
    {
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        Assert.IsTrue(storage.TryArchive(Sample(1), SaveReplaceReason.Rejected, out string error), error);
        Assert.IsTrue(storage.TryArchive(Sample(2), SaveReplaceReason.Rejected, out error), error);

        Assert.AreEqual(1, LevelIn(Rejected()));
        Assert.AreEqual(2, LevelIn(Rejected(NowStamp + "-2")));
    }

    // 보관 자리를 쓸 수 없으면(rejected가 폴더가 아니라 파일) 실패를 경로 없이 알리고 세이브는 그대로다.
    [Test]
    public void WhenArchivingFails_ItSaysWhyWithoutThePath_AndTheSaveIsUntouched()
    {
        Run(storage.Save(Sample(3)));
        byte[] save = File.ReadAllBytes(path);
        WriteRaw(Path.Combine(root, LocalFileSaveStorage.RejectedFolderName), "폴더를 만들 수 없게 막는 파일");

        LogAssert.Expect(LogType.Error, new Regex("보관하지 못함"));
        Assert.IsFalse(storage.TryArchive(Sample(9), SaveReplaceReason.Rejected, out string error));

        StringAssert.Contains("보관하지 못했습니다", error);
        StringAssert.DoesNotContain(root, error);
        CollectionAssert.AreEqual(save, File.ReadAllBytes(path));
    }

    [Test]
    public void AnInvalidProgress_IsNotArchived()
    {
        Assert.IsFalse(storage.TryArchive(Sample(0), SaveReplaceReason.Rejected, out string error), "레벨 0은 형식 검사가 거부한다");
        StringAssert.Contains("검사를 통과하지 못했습니다", error);
        Assert.IsFalse(Directory.Exists(Path.Combine(root, LocalFileSaveStorage.RejectedFolderName)));
    }

    // 서버의 진행도를 받기 전의 보관은 rejected가 아니라 replaced 폴더다(docs/SERVER_DESIGN.md 8-19).
    [Test]
    public void Archive_BeforeReceivingTheServersProgress_GoesToItsOwnFolder()
    {
        LogAssert.Expect(LogType.Warning, new Regex("보관했습니다"));
        Assert.IsTrue(storage.TryArchive(Sample(4), SaveReplaceReason.Received, out string error), error);

        Assert.AreEqual(4, LevelIn(Path.Combine(root, LocalFileSaveStorage.ReplacedFolderName, NowStamp, LocalFileSaveStorage.FileName)));
        Assert.IsFalse(Directory.Exists(Path.Combine(root, LocalFileSaveStorage.RejectedFolderName)));
        Assert.AreNotEqual(LocalFileSaveStorage.ArchiveFolderName(SaveReplaceReason.Rejected), LocalFileSaveStorage.ArchiveFolderName(SaveReplaceReason.Received));
    }
}
