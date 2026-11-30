using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Text.RegularExpressions;

// 기기에 남은 옛 세이브 파일(docs/SERVER_DESIGN.md 8-20): 읽기는 파일을 건드리지 않고 경우를 나눈다(없음, 읽힘, 쓸 수 없음, 입출력 오류),
// 옮기기는 파일 셋을 migrated/<시각>/에 그대로 복사한 뒤 원래 자리를 지운다(같은 초에 또 옮겨도 덮지 않는다).
[TestFixture]
public class LegacyLocalSaveTests
{
    private static readonly long Now = new DateTimeOffset(2026, 11, 30, 9, 30, 15, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private const string NowStamp = "20261130-093015";
    private const string CorruptJson = "{\"stats\":{\"level\":1}";

    private string root;
    private string path;
    private LegacyLocalSave legacy;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "IdleGameLegacySaveTests_" + Guid.NewGuid().ToString("N"));
        legacy = new LegacyLocalSave(() => root, new TestClock { UtcNowMilliseconds = Now });
        path = Path.Combine(root, LegacyLocalSave.FileName);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private string Migrated(string stamp = NowStamp) => Path.Combine(root, LegacyLocalSave.MigratedFolderName, stamp);

    private static void WriteRaw(string target, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.WriteAllText(target, text);
    }

    private static string Json(int level, double gold)
    {
        var save = new PlayerSaveData { gold = gold };
        save.stats.level = level;
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(save, prettyPrint: true, out string json, out string error), error);
        return json;
    }

    [Test]
    public void NoFile_IsNone()
    {
        Assert.AreEqual(LegacyReadStatus.None, legacy.Read().Status);
        Assert.IsFalse(legacy.Exists);
    }

    [Test]
    public void AReadableFile_IsLoaded_AndLeftAsItIs()
    {
        string text = Json(4, 120);
        WriteRaw(path, text);

        LegacyRead read = legacy.Read();
        Assert.AreEqual(LegacyReadStatus.Loaded, read.Status);
        Assert.AreEqual(4, read.Data.stats.level);
        Assert.AreEqual(120d, read.Data.gold);
        Assert.AreEqual(text, File.ReadAllText(path), "읽기는 파일을 건드리지 않는다");
    }

    // 버전이 없는 옛 세이브(v1 전)도 읽힌다(세이브 형식의 변환).
    [Test]
    public void APreVersionSave_IsLoaded()
    {
        WriteRaw(path, SaveVersionTests.PreVersionSave);
        Assert.AreEqual(LegacyReadStatus.Loaded, legacy.Read().Status);
    }

    [Test]
    public void ACorruptOrTooNewFile_IsUnreadable_AndLeftAsItIs()
    {
        WriteRaw(path, CorruptJson);
        LegacyRead corrupt = legacy.Read();
        Assert.AreEqual(LegacyReadStatus.Unreadable, corrupt.Status);
        Assert.IsNotNull(corrupt.Detail);
        Assert.AreEqual(CorruptJson, File.ReadAllText(path));

        WriteRaw(path, "{\"saveVersion\":99}");
        Assert.AreEqual(LegacyReadStatus.Unreadable, legacy.Read().Status, "더 새 형식도 이 앱은 읽지 못한다");
    }

    [Test]
    public void OnlyABackupOrATempFile_IsUnreadable_NotNone()
    {
        WriteRaw(path + AtomicFile.BackupSuffix, Json(3, 1));
        Assert.AreEqual(LegacyReadStatus.Unreadable, legacy.Read().Status, "원본 없이 .bak만: 없음으로 보면 그 진행도를 잃는다");
        File.Delete(path + AtomicFile.BackupSuffix);

        WriteRaw(path + AtomicFile.TempSuffix, Json(3, 1));
        Assert.AreEqual(LegacyReadStatus.Unreadable, legacy.Read().Status);
        Assert.IsTrue(legacy.Exists);
    }

    [Test]
    public void ALockedFile_IsReadFailed_WithTheTypeNameOnly()
    {
        WriteRaw(path, Json(2, 0));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"\[LegacyLocalSave\]"));
            LegacyRead read = legacy.Read();
            Assert.AreEqual(LegacyReadStatus.ReadFailed, read.Status);
            Assert.AreEqual(nameof(IOException), read.Detail, "화면에는 경로 없이 형식 이름만");
        }
    }

    [Test]
    public void Retire_MovesTheWholeSet_ByteForByte()
    {
        WriteRaw(path, Json(5, 1));
        WriteRaw(path + AtomicFile.BackupSuffix, Json(4, 1));
        WriteRaw(path + AtomicFile.TempSuffix, "조각");
        byte[] original = File.ReadAllBytes(path), backup = File.ReadAllBytes(path + AtomicFile.BackupSuffix);

        LogAssert.Expect(LogType.Warning, new Regex(@"\[LegacyLocalSave\].*옮겼습니다"));
        Assert.IsTrue(legacy.TryRetire(out string error), error);

        Assert.IsFalse(legacy.Exists, "원래 자리에는 아무것도 없다");
        Assert.AreEqual(LegacyReadStatus.None, legacy.Read().Status, "다시 읽지 않는다");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(Migrated(), LegacyLocalSave.FileName)));
        CollectionAssert.AreEqual(backup, File.ReadAllBytes(Path.Combine(Migrated(), LegacyLocalSave.FileName + AtomicFile.BackupSuffix)));
        Assert.AreEqual("조각", File.ReadAllText(Path.Combine(Migrated(), LegacyLocalSave.FileName + AtomicFile.TempSuffix)));
    }

    [Test]
    public void RetireTwiceInTheSameSecond_DoesNotOverwriteTheFirst()
    {
        WriteRaw(path, Json(5, 1));
        Assert.IsTrue(legacy.TryRetire(out string error), error);
        WriteRaw(path, Json(6, 1));
        Assert.IsTrue(legacy.TryRetire(out error), error);

        Assert.AreEqual(Json(5, 1), File.ReadAllText(Path.Combine(Migrated(), LegacyLocalSave.FileName)));
        Assert.AreEqual(Json(6, 1), File.ReadAllText(Path.Combine(Migrated(NowStamp + "-2"), LegacyLocalSave.FileName)));
    }

    [Test]
    public void RetireThatCannotCopy_LeavesTheFileWhereItIs()
    {
        WriteRaw(path, Json(5, 1));
        WriteRaw(Path.Combine(root, LegacyLocalSave.MigratedFolderName), "폴더를 만들 수 없게 막는 파일");

        LogAssert.Expect(LogType.Error, new Regex(@"\[LegacyLocalSave\].*옮기지 못함"));
        Assert.IsFalse(legacy.TryRetire(out string error));
        StringAssert.DoesNotContain(root, error, "이유 줄에 경로가 없다");
        Assert.AreEqual(Json(5, 1), File.ReadAllText(path), "옮기지 못하면 지우지 않는다");
    }
}
