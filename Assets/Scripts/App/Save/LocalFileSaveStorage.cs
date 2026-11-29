using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

// ISaveStorage의 로컬 파일 구현
//
// Load: 파일이 없으면 신규 데이터. 파일이 있는데 온전히 읽을 수 없으면 실패 결과(신규로 대신하지 않는다).
//       원본은 없는데 직전 정상본(.bak)이 있어도 실패다(AtomicFile.HasOnlyBackup).
//       더 새 형식의 세이브도 실패다(읽고 다시 쓰면 새 형식의 값이 사라진다). 파일은 어느 경우에도 건드리지 않는다.
//       고를 수 있는 복구: 원본이 손상됐거나 없으면 새로 시작, 그리고 직전 정상본이 이 게임에서 온전히 읽히면 백업으로 되돌리기.
//       입출력 오류는 다시 시도. 더 새 형식은 없음(앱을 업데이트하면 읽힌다. 새로 시작을 주면 그 진행도를 버리게 된다).
// TryRecover: 무엇을 바꾸기 전에 파일 셋(원본, .bak, .tmp)을 broken/<UTC 시각>/에 복사해 디스크까지 내린다. 보관에 실패하면
//       아무것도 바꾸지 않는다. 보관 폴더는 지우지 않는다(문의 때 손으로 살릴 재료. Delete도 건드리지 않는다).
// TryArchive: 넘겨받은 진행도를 <이유의 폴더>/<UTC 시각>/player_save.json에 쓴다(서버의 세이브로 바꾸기 전. 세이브 파일은 그대로).
//       서버가 받지 않아 되돌리기 전은 rejected/, 서버의 진행도를 받기 전은 replaced/. 보관 폴더처럼 지우지 않는다.
// Save: 검사를 통과한 값만 원자적으로 쓴다(AtomicFile: 임시 파일 → 교체, 직전 정상본 .bak). 아니면 기존 파일을 남긴다.
// 형식(버전, 검사)은 PlayerSaveFormat이 정한다. 결과의 이유 줄에는 파일 경로를 넣지 않는다(세이브 오류 창이 그대로 보인다).
// 폴더는 SaveProfile이 정한다(에디터 검증용 프로필 분리). 호출마다 다시 읽어서 에디터에서 프로필을 바꿔도 따라간다.
public class LocalFileSaveStorage : ISaveStorage
{
    public const string FileName = "player_save.json";
    // 복구 전에 지금 세이브를 보관하는 폴더(세이브 폴더 안).
    public const string PreservedFolderName = "broken";
    // 서버가 받지 않아 되돌리기 전의 진행도를 보관하는 폴더(세이브 폴더 안, docs/SERVER_DESIGN.md 8-18).
    public const string RejectedFolderName = "rejected";
    // 서버의 진행도를 받기 전의 진행도를 보관하는 폴더(세이브 폴더 안, docs/SERVER_DESIGN.md 8-19).
    public const string ReplacedFolderName = "replaced";

    public static string ArchiveFolderName(SaveReplaceReason reason) =>
        reason == SaveReplaceReason.Rejected ? RejectedFolderName : ReplacedFolderName;

    private readonly Func<string> directory;
    private readonly IClock clock;

    public LocalFileSaveStorage() : this(() => SaveProfile.SaveDirectory, new SystemClock()) { }

    // 테스트가 임시 폴더와 고정 시계를 넘긴다. 시계는 보관 폴더의 이름에만 쓴다.
    public LocalFileSaveStorage(Func<string> directory, IClock clock)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    private string SavePath => Path.Combine(directory(), FileName);

    public SaveLoadResult Load()
    {
        string path = SavePath;
        if (!SaveProfile.IsDefault)
        {
            Debug.LogWarning($"[Save] 검증용 프로필 '{SaveProfile.ActiveName}' 사용 중: {path}");
        }

        if (!File.Exists(path))
        {
            if (AtomicFile.HasOnlyBackup(path))
                return SaveLoadResult.Failed(SaveProblem.BackupOnly, null, RecoveriesWhenDamaged(path));

            GameLog.Trace("[LocalFileSaveStorage] 저장 파일 없음 → 신규 데이터 생성");
            return SaveLoadResult.Loaded(new PlayerSaveData());
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // 메시지에 경로가 있어 로그에만 남긴다. 창에는 형식 이름만.
            Debug.LogWarning($"[LocalFileSaveStorage] 세이브를 읽지 못함: {e}");
            return SaveLoadResult.Failed(SaveProblem.ReadFailed, e.GetType().Name, SaveRecovery.Retry);
        }

        switch (PlayerSaveFormat.TryRead(json, out PlayerSaveData data, out string error))
        {
            case SaveReadStatus.TooNew:
                return SaveLoadResult.Failed(SaveProblem.TooNew, error);
            case SaveReadStatus.Corrupt:
                return SaveLoadResult.Failed(SaveProblem.Corrupt, error, RecoveriesWhenDamaged(path));
        }

        GameLog.Trace($"[LocalFileSaveStorage] 불러오기 완료 (레벨 {data.stats.level})");
        return SaveLoadResult.Loaded(data);
    }

    public bool TryRecover(SaveRecovery recovery, out string error)
    {
        string path = SavePath;
        switch (recovery)
        {
            case SaveRecovery.Retry:
                error = null;
                return true;

            case SaveRecovery.RestoreBackup:
                // 되돌릴 내용을 먼저 검사한다(창을 띄운 뒤에 .bak이 바뀌었을 수도 있다).
                if (!TryReadBackup(path, out string backupJson, out error)) return false;
                if (!TryPreserve(path, out error)) return false;
                try
                {
                    // 손상된 원본(보관했다)을 먼저 지운다. 원본이 있는 채로 쓰면 AtomicFile이 그것을 .bak으로 복사해 온전한 백업을 덮는다.
                    // 그래서 원본이 없는 자리에 쓴다(이름 바꾸기 한 번). 도중에 끊겨도 원본 없이 .bak만 남아 다음 시작이 같은 선택지를 준다.
                    DeleteIfExists(path);
                    AtomicFile.Write(path, backupJson); // 받은 글 그대로(다시 직렬화하며 값이 달라질 여지를 두지 않는다)
                }
                catch (Exception e) when (IsFileError(e))
                {
                    Debug.LogError($"[LocalFileSaveStorage] 직전 백업으로 되돌리지 못함(보관한 것은 그대로): {e}");
                    error = $"직전 백업으로 되돌리지 못했습니다 ({e.GetType().Name})";
                    return false;
                }
                Debug.LogWarning("[LocalFileSaveStorage] 세이브를 직전 백업으로 되돌렸습니다.");
                return true;

            case SaveRecovery.StartFresh:
                if (!TryPreserve(path, out error)) return false;
                try
                {
                    // 원본과 .bak을 둘 다 치운다. 원본만 치우면 .bak만 남아 다음 시작이 다시 막히고,
                    // 막지 않더라도 새 진행도의 두 번째 저장이 옛 .bak을 덮는다.
                    AtomicFile.Delete(path);
                }
                catch (Exception e) when (IsFileError(e))
                {
                    Debug.LogError($"[LocalFileSaveStorage] 새로 시작하려고 세이브를 치우지 못함(보관한 것은 그대로): {e}");
                    error = $"지금 세이브를 치우지 못했습니다 ({e.GetType().Name})";
                    return false;
                }
                Debug.LogWarning("[LocalFileSaveStorage] 지금 세이브를 보관하고 새로 시작합니다.");
                return true;

            default:
                error = $"알 수 없는 복구 ({recovery})";
                return false;
        }
    }

    public IEnumerator Save(PlayerSaveData data)
    {
        if (!PlayerSaveFormat.TrySerialize(data, prettyPrint: true, out string json, out string error))
        {
            Debug.LogError($"[LocalFileSaveStorage] 저장하지 않음, 기존 파일 유지: {error}");
            yield break;
        }

        string folder = directory();
        Directory.CreateDirectory(folder); // 프로필 폴더는 처음엔 없다
        string path = Path.Combine(folder, FileName);
        AtomicFile.Write(path, json);
        GameLog.Trace($"[LocalFileSaveStorage] 저장 완료: {path}");
    }

    public bool TryArchive(PlayerSaveData data, SaveReplaceReason reason, out string error)
    {
        if (!PlayerSaveFormat.TrySerialize(data, prettyPrint: true, out string json, out string formatError))
        {
            error = $"보관할 진행도가 검사를 통과하지 못했습니다: {formatError}";
            return false;
        }

        try
        {
            string file = Path.Combine(CreateArchiveFolder(ArchiveFolderName(reason)), FileName);
            AtomicFile.Write(file, json);
            Debug.LogWarning($"[LocalFileSaveStorage] 서버의 세이브로 바꾸기 전의 진행도를 보관했습니다({reason}): {file}");
            error = null;
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            Debug.LogError($"[LocalFileSaveStorage] 서버의 세이브로 바꾸기 전의 진행도를 보관하지 못함({reason}): {e}");
            error = $"지금 진행도를 보관하지 못했습니다 ({e.GetType().Name})";
            return false;
        }
    }

    // 파일은 Save 안에서 다 쓴다. 뒤에서 할 일이 없다.
    public void Tick() { }

    public void Flush() { }

    // 직전 정상본(.bak)과 남은 임시 파일도 지운다. .bak만 남으면 다음 Load가 새로 시작하지 않는다.
    // 복구 때 보관한 폴더(broken/)는 지우지 않는다.
    public void Delete()
    {
        string path = SavePath;
        AtomicFile.Delete(path);
        GameLog.Trace($"[LocalFileSaveStorage] 저장 파일 삭제(직전 백업·임시 파일 포함): {path}");
    }

    // 원본이 손상됐거나 없을 때의 선택지. 직전 정상본을 쓸 수 있으면 그것이 먼저다.
    private static SaveRecovery[] RecoveriesWhenDamaged(string path)
    {
        if (TryReadBackup(path, out _, out string backupError))
            return new[] { SaveRecovery.RestoreBackup, SaveRecovery.StartFresh };

        GameLog.Trace($"[LocalFileSaveStorage] 직전 백업으로 되돌릴 수 없음: {backupError}");
        return new[] { SaveRecovery.StartFresh };
    }

    // 직전 정상본이 있고 이 게임에서 온전히 읽히는가(더 새 형식도 안 된다: 되돌린 뒤 읽지 못한다).
    private static bool TryReadBackup(string path, out string json, out string error)
    {
        json = null;
        string backup = path + AtomicFile.BackupSuffix;
        if (!File.Exists(backup))
        {
            error = "직전 백업이 없습니다";
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(backup);
        }
        catch (Exception e) when (IsFileError(e))
        {
            Debug.LogWarning($"[LocalFileSaveStorage] 직전 백업을 읽지 못함: {e}");
            error = $"직전 백업을 읽지 못했습니다 ({e.GetType().Name})";
            return false;
        }

        if (PlayerSaveFormat.TryRead(text, out _, out string formatError) != SaveReadStatus.Ok)
        {
            error = $"직전 백업도 쓸 수 없습니다: {formatError}";
            return false;
        }

        json = text;
        error = null;
        return true;
    }

    // 파일 셋을 새 보관 폴더에 복사한다. 실패하면 아무것도 바꾸지 않은 채 false(이미 복사한 조각은 남는다: 지우지 않는다).
    private bool TryPreserve(string path, out string error)
    {
        try
        {
            string folder = CreateArchiveFolder(PreservedFolderName);
            int copied = AtomicFile.CopySetTo(path, folder);
            Debug.LogWarning($"[LocalFileSaveStorage] 복구 전에 세이브 파일 {copied}개를 보관했습니다: {folder}");
            error = null;
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            Debug.LogError($"[LocalFileSaveStorage] 세이브를 보관하지 못해 아무것도 바꾸지 않습니다: {e}");
            error = $"지금 세이브를 보관하지 못해 아무것도 바꾸지 않았습니다 ({e.GetType().Name})";
            return false;
        }
    }

    // <보관 폴더>/<UTC yyyyMMdd-HHmmss>/(broken, rejected, replaced). 같은 초에 또 보관하면 -2, -3을 붙인다(보관한 것을 덮지 않는다).
    private string CreateArchiveFolder(string folderName)
    {
        string stamp = DateTimeOffset.FromUnixTimeMilliseconds(clock.UtcNowMilliseconds).UtcDateTime
            .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string parent = Path.Combine(directory(), folderName);
        string folder = Path.Combine(parent, stamp);
        for (int n = 2; Directory.Exists(folder); n++) folder = Path.Combine(parent, $"{stamp}-{n}");

        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void DeleteIfExists(string file)
    {
        if (File.Exists(file)) File.Delete(file);
    }

    // 파일 입출력이 낼 수 있는 예외(권한, 잠김, 경로 사라짐 등). 그 밖의 예외는 결함이라 잡지 않는다.
    private static bool IsFileError(Exception e) => e is IOException || e is UnauthorizedAccessException;
}
