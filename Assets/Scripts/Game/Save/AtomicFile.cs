using System.IO;
using System.Text;

// 파일 하나를 통째로 바꾸는 쓰기(docs/SERVER_DESIGN.md 8-8). 쓰는 도중 앱이 죽어도 원본은 쓰기 전 그대로 남는다.
//
//   1. 새 내용을 <경로>.tmp에 다 쓰고 디스크까지 내린다(Flush(true). 안 하면 OS 캐시에만 있다가 전원이 꺼질 때 빈 파일이 남을 수 있다).
//   2. 원본이 있으면 <경로>.bak으로 복사한다(직전 정상본).
//   3. .tmp로 원본을 바꾼다(File.Replace. 원본이 없으면 이름만 바꾼다).
//
// 2에서 옮기지 않고 복사하는 이유: Mono의 File.Replace에 백업 이름을 주면 유닉스(Android)에서 이름 바꾸기를 두 번 한다
// (원본 → 백업, 새 파일 → 원본). 그 사이에 끊기면 원본 이름에 파일이 없다. 복사하면 원본 이름이 비는 순간이 없다.
// Android(IL2CPP)에서 3이 원자적인지는 기기에서 아직 확인하지 않았다(docs/TODO.md "저장").
//
// 읽는 쪽은 .tmp를 보지 않는다(끊긴 쓰기의 조각일 수 있다). 다음 쓰기가 덮어쓴다.
public static class AtomicFile
{
    public const string TempSuffix = ".tmp";
    public const string BackupSuffix = ".bak";

    private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false); // File.WriteAllText와 같은 바이트

    public static void Write(string path, string contents)
    {
        string temp = path + TempSuffix;
        WriteDurably(temp, Utf8NoBom.GetBytes(contents), FileMode.Create);

        if (File.Exists(path))
        {
            File.Copy(path, path + BackupSuffix, overwrite: true);
            File.Replace(temp, path, null);
        }
        else
        {
            File.Move(temp, path);
        }
    }

    // 원본은 없고 직전 정상본만 있다: 교체 도중 끊겼거나 원본만 지워졌다. 이것을 "파일 없음 = 새로 시작"으로 다루면
    // 새 데이터의 두 번째 저장이 .bak까지 덮어써서 진행도가 사라진다. 부르는 쪽은 새로 시작하지 않는다.
    public static bool HasOnlyBackup(string path) => !File.Exists(path) && File.Exists(path + BackupSuffix);

    // 이 경로에 딸린 파일 셋: 원본, 직전 정상본, 남은 임시 파일.
    public static string[] FileSet(string path) => new[] { path, path + BackupSuffix, path + TempSuffix };

    // 파일 셋을 모두 지운다(없는 것은 건너뛴다).
    public static void Delete(string path)
    {
        foreach (string file in FileSet(path))
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    // 파일 셋 가운데 있는 것을 folder에 같은 이름으로 복사하고 디스크까지 내린다(복구 전 보관, docs/UI_DESIGN.md 10-8).
    // 원래 자리는 건드리지 않는다. folder에 같은 이름이 있으면 덮어쓰지 않고 예외다(보관한 것을 덮지 않는다).
    // 실패하면 예외이고, 그 전에 복사한 것은 남는다. 복사한 파일 수를 돌려준다.
    public static int CopySetTo(string path, string folder)
    {
        int copied = 0;
        foreach (string file in FileSet(path))
        {
            if (!File.Exists(file)) continue;

            WriteDurably(Path.Combine(folder, Path.GetFileName(file)), File.ReadAllBytes(file), FileMode.CreateNew);
            copied++;
        }
        return copied;
    }

    // 다 쓰고 디스크까지 내린다(Flush(true): 안 하면 OS 캐시에만 있다가 전원이 꺼질 때 빈 파일이 남을 수 있다).
    private static void WriteDurably(string target, byte[] bytes, FileMode mode)
    {
        using (var stream = new FileStream(target, mode, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }
    }
}
