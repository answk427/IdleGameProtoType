using System;
using System.Globalization;
using System.IO;
using UnityEngine;

// 기기에 남은 옛 세이브 파일(player_save.json)을 서버로 옮기기 위한 읽기와 치우기(docs/SERVER_DESIGN.md 8-20). 세이브는 서버에만 있고,
// 이 파일은 "세이브는 서버에만" 전의 빌드가 쓴 것이다. 새로 쓰지 않는다.
//
// - Read: 파일이 없으면 None, 읽히면 Loaded, 손상·더 새 형식·원본 없이 .bak만이면 Unreadable(스스로 고쳐지지 않는다),
//   입출력 오류면 ReadFailed(일시적일 수 있다: 부르는 쪽은 옮기지 않고 시작을 멈춘다). 파일은 어느 경우에도 건드리지 않는다.
// - TryRetire: 파일 셋(원본, .bak, .tmp)을 migrated/<UTC 시각>/에 복사해 디스크까지 내린 뒤 원래 자리를 지운다. 복사하지 못하면
//   지우지 않는다. 보관 폴더는 지우지 않는다(문의 때 손으로 살릴 재료).
// 결과의 이유 줄에는 파일 경로를 넣지 않는다(시작 오류 창이 그대로 보인다). 폴더는 SaveProfile을 따른다(에디터 검증용 프로필).
public sealed class LegacyLocalSave
{
    public const string FileName = "player_save.json";
    public const string MigratedFolderName = "migrated";

    private readonly Func<string> directory;
    private readonly IClock clock;

    public LegacyLocalSave() : this(() => SaveProfile.SaveDirectory, new SystemClock()) { }

    // 시험이 임시 폴더와 고정 시계를 넘긴다. 시계는 보관 폴더의 이름에만 쓴다.
    public LegacyLocalSave(Func<string> directory, IClock clock)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    private string SavePath => Path.Combine(directory(), FileName);

    // 원본이든 .bak이든 .tmp든 하나라도 있으면 true(치울 것이 있다).
    public bool Exists
    {
        get
        {
            foreach (string file in AtomicFile.FileSet(SavePath))
            {
                if (File.Exists(file)) return true;
            }
            return false;
        }
    }

    public LegacyRead Read()
    {
        string path = SavePath;
        if (!File.Exists(path))
        {
            if (AtomicFile.HasOnlyBackup(path)) return LegacyRead.Unreadable("원본이 없고 직전 백업만 남아 있음");
            return Exists ? LegacyRead.Unreadable("임시 파일만 남아 있음") : LegacyRead.None;
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            Debug.LogWarning($"[LegacyLocalSave] 옛 세이브를 읽지 못함: {e}"); // 경로는 로그에만
            return LegacyRead.ReadFailed(e.GetType().Name);
        }

        return PlayerSaveFormat.TryRead(json, out PlayerSaveData data, out string error) == SaveReadStatus.Ok
            ? LegacyRead.Loaded(data)
            : LegacyRead.Unreadable(error);
    }

    public bool TryRetire(out string error)
    {
        string path = SavePath;
        try
        {
            string folder = CreateArchiveFolder();
            int copied = AtomicFile.CopySetTo(path, folder);
            AtomicFile.Delete(path);
            Debug.LogWarning($"[LegacyLocalSave] 옛 세이브 파일 {copied}개를 옮겼습니다(세이브는 이제 서버에만 있다): {folder}");
            error = null;
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            Debug.LogError($"[LegacyLocalSave] 옛 세이브를 옮기지 못함(원래 자리 그대로): {e}");
            error = $"옛 세이브를 옮기지 못했습니다 ({e.GetType().Name})";
            return false;
        }
    }

    // migrated/<UTC yyyyMMdd-HHmmss>/. 같은 초에 또 옮기면 -2, -3을 붙인다(옮긴 것을 덮지 않는다).
    private string CreateArchiveFolder()
    {
        string stamp = DateTimeOffset.FromUnixTimeMilliseconds(clock.UtcNowMilliseconds).UtcDateTime
            .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string parent = Path.Combine(directory(), MigratedFolderName);
        string folder = Path.Combine(parent, stamp);
        for (int n = 2; Directory.Exists(folder); n++) folder = Path.Combine(parent, $"{stamp}-{n}");

        Directory.CreateDirectory(folder);
        return folder;
    }

    // 파일 입출력이 낼 수 있는 예외(권한, 잠김, 경로 사라짐 등). 그 밖의 예외는 결함이라 잡지 않는다.
    private static bool IsFileError(Exception e) => e is IOException || e is UnauthorizedAccessException;
}

public enum LegacyReadStatus
{
    None,       // 옛 세이브가 없다
    Loaded,     // 읽혔다
    Unreadable, // 손상, 더 새 형식, 원본 없이 .bak만(스스로 고쳐지지 않는다)
    ReadFailed, // 입출력 오류(일시적일 수 있다)
}

public readonly struct LegacyRead
{
    public readonly LegacyReadStatus Status;
    public readonly PlayerSaveData Data; // Loaded일 때만
    public readonly string Detail;       // 경로 없는 이유 한 줄(Unreadable, ReadFailed)

    private LegacyRead(LegacyReadStatus status, PlayerSaveData data, string detail)
    {
        Status = status;
        Data = data;
        Detail = detail;
    }

    public static LegacyRead None => new LegacyRead(LegacyReadStatus.None, null, null);
    public static LegacyRead Loaded(PlayerSaveData data) => new LegacyRead(LegacyReadStatus.Loaded, data, null);
    public static LegacyRead Unreadable(string detail) => new LegacyRead(LegacyReadStatus.Unreadable, null, detail);
    public static LegacyRead ReadFailed(string detail) => new LegacyRead(LegacyReadStatus.ReadFailed, null, detail);
}
