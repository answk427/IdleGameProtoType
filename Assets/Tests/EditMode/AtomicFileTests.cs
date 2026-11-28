using System.IO;
using NUnit.Framework;

// 원자적 쓰기(docs/SERVER_DESIGN.md 8-8): 끊긴 쓰기는 원본을 건드리지 않고, 쓸 때마다 직전 정상본이 남고, 임시 파일은 남지 않는다.
[TestFixture]
public class AtomicFileTests
{
    private string root;
    private string path;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "IdleGameAtomicFileTests_" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        path = Path.Combine(root, "data.json");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private string Backup => path + AtomicFile.BackupSuffix;
    private string Temp => path + AtomicFile.TempSuffix;

    [Test]
    public void FirstWrite_CreatesFile_WithoutBackupOrTemp()
    {
        AtomicFile.Write(path, "first");

        Assert.AreEqual("first", File.ReadAllText(path));
        Assert.IsFalse(File.Exists(Backup));
        Assert.IsFalse(File.Exists(Temp));
    }

    [Test]
    public void NextWrites_ReplaceContent_AndBackupIsAlwaysThePreviousFile()
    {
        AtomicFile.Write(path, "first");
        byte[] first = File.ReadAllBytes(path);

        AtomicFile.Write(path, "second");
        Assert.AreEqual("second", File.ReadAllText(path));
        CollectionAssert.AreEqual(first, File.ReadAllBytes(Backup));
        Assert.IsFalse(File.Exists(Temp));

        AtomicFile.Write(path, "third");
        Assert.AreEqual("third", File.ReadAllText(path));
        Assert.AreEqual("second", File.ReadAllText(Backup));
    }

    // 임시 파일을 쓰는 도중이나 교체 전에 끊긴 상태: 원본은 그대로이고, 다음 쓰기가 남은 조각을 덮어쓴다.
    [Test]
    public void InterruptedWrite_LeavesOriginalUntouched_AndNextWriteRecovers()
    {
        AtomicFile.Write(path, "good");
        File.WriteAllText(Temp, "{\"tru"); // 잘린 조각

        Assert.AreEqual("good", File.ReadAllText(path));

        AtomicFile.Write(path, "next");
        Assert.AreEqual("next", File.ReadAllText(path));
        Assert.AreEqual("good", File.ReadAllText(Backup));
        Assert.IsFalse(File.Exists(Temp));
    }

    // 세이브는 예전에 File.WriteAllText로 썼다. 같은 바이트(UTF-8, BOM 없음)여야 옛 앱과 다른 도구가 그대로 읽는다.
    [Test]
    public void WritesTheSameBytesAsWriteAllText()
    {
        const string text = "{\"이름\":\"전사\",\"gold\":1.5E+15}";
        string reference = Path.Combine(root, "reference.json");
        File.WriteAllText(reference, text);

        AtomicFile.Write(path, text);

        CollectionAssert.AreEqual(File.ReadAllBytes(reference), File.ReadAllBytes(path));
    }

    [Test]
    public void HasOnlyBackup_OnlyWhenOriginalIsMissingAndBackupExists()
    {
        Assert.IsFalse(AtomicFile.HasOnlyBackup(path), "둘 다 없음");

        AtomicFile.Write(path, "a");
        Assert.IsFalse(AtomicFile.HasOnlyBackup(path), "원본만");

        AtomicFile.Write(path, "b");
        Assert.IsFalse(AtomicFile.HasOnlyBackup(path), "둘 다");

        File.Delete(path);
        Assert.IsTrue(AtomicFile.HasOnlyBackup(path), "백업만");
    }

    [Test]
    public void Delete_RemovesOriginalBackupAndTemp_AndToleratesMissingFiles()
    {
        AtomicFile.Write(path, "a");
        AtomicFile.Write(path, "b");
        File.WriteAllText(Temp, "x");

        AtomicFile.Delete(path);

        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(File.Exists(Backup));
        Assert.IsFalse(File.Exists(Temp));
        Assert.DoesNotThrow(() => AtomicFile.Delete(path));
    }
}
