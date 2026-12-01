using System;
using System.IO;

public enum FakeServerLoad
{
    Ok,      // 읽었다
    Missing, // 파일이 없다(새 계정)
    Broken,  // 읽을 수 없다(손상, 더 새 형식, 원본 없이 .bak만, 입출력 실패). 파일은 건드리지 않는다
}

// 가짜 서버의 DB(docs/SERVER_DESIGN.md 8-5, 8-8, 8-17). 표 둘이 파일 둘이다. 진짜 서버 DB처럼 다룬다:
// 쓰기는 원자적(AtomicFile), 읽지 못하면 새 계정으로 대신하지 않는다(부르는 쪽이 고장 상태로 멈춘다), 파일은 건드리지 않는다.
//   fake_server.json      서버 소유 상태(보석, 장비, 무료 보석). 형식은 응답의 상태와 같은 모양(ServerStateFormat)
//   fake_server_save.json 계정의 세이브(받은 진행도와 기록, FakeServerSaveFormat). 응답의 상태와 섞지 않으려고 따로 둔다
// 폴더는 앱이 정한다(세이브 폴더, 에디터의 검증용 프로필을 따른다). 시험은 임시 폴더를 넘긴다.
public sealed class FakeServerDatabase
{
    public const string FileName = "fake_server.json";
    public const string SaveFileName = "fake_server_save.json";

    private readonly Func<string> directory;

    public FakeServerDatabase(Func<string> directory)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    public string FilePath => Path.Combine(directory(), FileName);
    public string SaveFilePath => Path.Combine(directory(), SaveFileName);

    public FakeServerLoad Load(out ServerStateData state, out string error)
    {
        state = null;
        string path = FilePath;
        try
        {
            if (!File.Exists(path))
            {
                if (AtomicFile.HasOnlyBackup(path))
                {
                    error = "서버 DB가 없고 직전 백업만 남아 있습니다(쓰는 도중 끊겼을 수 있습니다)";
                    return FakeServerLoad.Broken;
                }
                error = null;
                return FakeServerLoad.Missing;
            }

            switch (ServerStateFormat.TryRead(File.ReadAllText(path), out state, out error))
            {
                case SaveReadStatus.Ok: return FakeServerLoad.Ok;
                case SaveReadStatus.TooNew: return FakeServerLoad.Broken;
                default:
                    error = $"서버 DB가 손상되었습니다: {error}";
                    return FakeServerLoad.Broken;
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            state = null;
            error = $"서버 DB를 읽지 못했습니다: {e.Message}";
            return FakeServerLoad.Broken;
        }
    }

    // 원자적으로 쓴다(임시 파일 → 교체, 직전 정상본 .bak). 못 쓰면 false(부르는 쪽은 그 변경을 확정하지 않는다).
    public bool TrySave(ServerStateData state, out string error)
    {
        if (!ServerStateFormat.TrySerialize(state, prettyPrint: true, out string json, out error)) return false;
        try
        {
            Directory.CreateDirectory(directory());
            AtomicFile.Write(FilePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            error = $"서버 DB를 쓰지 못했습니다: {e.Message}";
            return false;
        }
    }

    // 계정의 세이브. 파일이 없으면 Missing(받은 적 없음).
    public FakeServerLoad LoadSave(out FakeServerSaveRecord record, out string error)
    {
        record = null;
        string path = SaveFilePath;
        try
        {
            if (!File.Exists(path))
            {
                if (AtomicFile.HasOnlyBackup(path))
                {
                    error = "계정 세이브가 없고 직전 백업만 남아 있습니다(쓰는 도중 끊겼을 수 있습니다)";
                    return FakeServerLoad.Broken;
                }
                error = null;
                return FakeServerLoad.Missing;
            }

            switch (FakeServerSaveFormat.TryRead(File.ReadAllText(path), out record, out error))
            {
                case SaveReadStatus.Ok: return FakeServerLoad.Ok;
                case SaveReadStatus.TooNew: return FakeServerLoad.Broken;
                default:
                    error = $"계정 세이브가 손상되었습니다: {error}";
                    return FakeServerLoad.Broken;
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            record = null;
            error = $"계정 세이브를 읽지 못했습니다: {e.Message}";
            return FakeServerLoad.Broken;
        }
    }

    public bool TrySaveSave(FakeServerSaveRecord record, out string error)
    {
        if (!FakeServerSaveFormat.TrySerialize(record, prettyPrint: true, out string json, out error)) return false;
        try
        {
            Directory.CreateDirectory(directory());
            AtomicFile.Write(SaveFilePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            error = $"계정 세이브를 쓰지 못했습니다: {e.Message}";
            return false;
        }
    }

    // 계정 세이브의 백업 자리: 상태 백업 이름에 .save를 붙인다(x.json → x.save.json).
    public static string SaveBackupPathFor(string backupPath) =>
        Path.Combine(Path.GetDirectoryName(backupPath) ?? "", Path.GetFileNameWithoutExtension(backupPath) + ".save" + Path.GetExtension(backupPath));

    // 지금 DB 파일 둘을 다른 곳에 복사한다(서버 초기화 전 백업): 상태는 backupPath, 계정 세이브는 SaveBackupPathFor(backupPath).
    // 없는 파일은 할 것이 없다. 하나라도 복사하지 못하면 false(부르는 쪽은 바꾸지 않는다).
    public bool TryBackup(string backupPath, out string error)
    {
        return TryCopy(FilePath, backupPath, "서버 DB", out error)
            && TryCopy(SaveFilePath, SaveBackupPathFor(backupPath), "계정 세이브", out error);
    }

    private static bool TryCopy(string path, string backupPath, string what, out string error)
    {
        error = null;
        if (!File.Exists(path)) return true;
        try
        {
            string folder = Path.GetDirectoryName(backupPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.Copy(path, backupPath, overwrite: false);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
        {
            error = $"{what}를 백업하지 못했습니다: {e.Message}";
            return false;
        }
    }
}
