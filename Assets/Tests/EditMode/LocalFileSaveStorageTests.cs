using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 로컬 세이브 파일(docs/SERVER_DESIGN.md 8-8, CLAUDE.md "저장 시스템"): 진행도를 잃을 수 있는 경우(손상, 더 새 형식, 원본 없이 백업만)에는
// 새로 시작하지 않고 파일을 건드리지 않는다. 버전이 없는 옛 세이브는 그대로 읽히고, 다음 저장에서 버전이 적히며 원래 파일은 .bak으로 남는다.
[TestFixture]
public class LocalFileSaveStorageTests
{
    private string root;
    private string path;
    private LocalFileSaveStorage storage;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "IdleGameSaveStorageTests_" + System.Guid.NewGuid().ToString("N"));
        storage = new LocalFileSaveStorage(() => root);
        path = Path.Combine(root, LocalFileSaveStorage.FileName);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private string Backup => path + AtomicFile.BackupSuffix;
    private string Temp => path + AtomicFile.TempSuffix;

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

    private void WriteRaw(string target, string text)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(target, text);
    }

    [Test]
    public void NoFile_StartsNew_AndWritesNothing()
    {
        PlayerSaveData data = storage.Load();

        Assert.AreEqual(1, data.stats.level);
        Assert.IsFalse(File.Exists(path));
    }

    [Test]
    public void OnlyBackup_DoesNotStartNew()
    {
        WriteRaw(Backup, SaveVersionTests.PreVersionSave);

        var e = Assert.Throws<InvalidDataException>(() => storage.Load());

        StringAssert.Contains("직전 백업", e.Message);
        Assert.IsFalse(File.Exists(path));
        Assert.AreEqual(SaveVersionTests.PreVersionSave, File.ReadAllText(Backup));
    }

    [Test]
    public void NewerVersion_IsRefused_AndFileIsUntouched()
    {
        WriteRaw(path, SaveVersionTests.WithVersion("2"));
        byte[] before = File.ReadAllBytes(path);

        var e = Assert.Throws<InvalidDataException>(() => storage.Load());

        StringAssert.Contains("더 새로운 버전", e.Message);
        StringAssert.DoesNotContain(root, e.Message, "창에 그대로 보이는 메시지라 경로를 넣지 않는다");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        Assert.IsFalse(File.Exists(Backup));
        Assert.IsFalse(File.Exists(Temp));
    }

    [Test]
    public void Corrupt_IsRefused_AndFileIsUntouched()
    {
        WriteRaw(path, "{\"stats\":{\"level\":1}");
        byte[] before = File.ReadAllBytes(path);

        var e = Assert.Throws<InvalidDataException>(() => storage.Load());

        StringAssert.Contains("손상", e.Message);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
    }

    [Test]
    public void PreVersionSave_LoadsAsIs_ThenSaveAddsVersion_AndKeepsTheOriginalAsBackup()
    {
        WriteRaw(path, SaveVersionTests.PreVersionSave);
        byte[] original = File.ReadAllBytes(path);

        PlayerSaveData data = storage.Load();
        Assert.AreEqual(7, data.stats.level);

        Run(storage.Save(data));

        Assert.AreEqual(1, (int)JObject.Parse(File.ReadAllText(path))["saveVersion"], "다음 저장부터 버전이 적힌다");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Backup), "원래 파일이 그대로 .bak으로 남는다");
        Assert.IsFalse(File.Exists(Temp));
        Assert.AreEqual(JsonUtility.ToJson(data), JsonUtility.ToJson(storage.Load()));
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
    [Test]
    public void Delete_RemovesBackupAndTempToo_SoTheNextLoadStartsNew()
    {
        Run(storage.Save(Sample(1)));
        Run(storage.Save(Sample(2)));
        File.WriteAllText(Temp, "x");

        storage.Delete();

        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(File.Exists(Backup));
        Assert.IsFalse(File.Exists(Temp));
        Assert.AreEqual(1, storage.Load().stats.level);
    }
}
