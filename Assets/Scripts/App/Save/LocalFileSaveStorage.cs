using System;
using System.Collections;
using System.IO;
using UnityEngine;

// ISaveStorage의 로컬 파일 구현
//
// Load: 파일이 없으면 신규 데이터, 파일이 있는데 온전히 읽을 수 없으면 예외(신규로 대신하지 않는다).
//       원본은 없는데 직전 정상본(.bak)이 있어도 예외다(AtomicFile.HasOnlyBackup).
//       더 새 형식의 세이브도 예외다(읽고 다시 쓰면 새 형식의 값이 사라진다). 파일은 어느 경우에도 건드리지 않는다.
// Save: 검사를 통과한 값만 원자적으로 쓴다(AtomicFile: 임시 파일 → 교체, 직전 정상본 .bak). 아니면 기존 파일을 남긴다.
// 형식(버전, 검사)은 PlayerSaveFormat이 정한다. 예외 메시지에는 파일 경로를 넣지 않는다(세이브 오류 창이 그대로 보인다).
// 폴더는 SaveProfile이 정한다(에디터 검증용 프로필 분리). 호출마다 다시 읽어서 에디터에서 프로필을 바꿔도 따라간다.
public class LocalFileSaveStorage : ISaveStorage
{
    public const string FileName = "player_save.json";

    private readonly Func<string> directory;

    public LocalFileSaveStorage() : this(() => SaveProfile.SaveDirectory) { }

    // 테스트가 임시 폴더를 넘긴다.
    public LocalFileSaveStorage(Func<string> directory)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    private string SavePath => Path.Combine(directory(), FileName);

    public PlayerSaveData Load()
    {
        string path = SavePath;
        if (!SaveProfile.IsDefault)
        {
            Debug.LogWarning($"[Save] 검증용 프로필 '{SaveProfile.ActiveName}' 사용 중: {path}");
        }

        if (!File.Exists(path))
        {
            if (AtomicFile.HasOnlyBackup(path))
                throw new InvalidDataException("세이브 파일이 없고 직전 백업만 남아 있습니다(저장하는 도중 끊겼을 수 있습니다)");

            GameLog.Trace("[LocalFileSaveStorage] 저장 파일 없음 → 신규 데이터 생성");
            return new PlayerSaveData();
        }

        string json = File.ReadAllText(path);
        switch (PlayerSaveFormat.TryRead(json, out PlayerSaveData data, out string error))
        {
            case SaveReadStatus.TooNew:
                throw new InvalidDataException(error);
            case SaveReadStatus.Corrupt:
                throw new InvalidDataException($"세이브 파일이 손상되었습니다: {error}");
        }

        GameLog.Trace($"[LocalFileSaveStorage] 불러오기 완료 (레벨 {data.stats.level})");
        return data;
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

    // 직전 정상본(.bak)과 남은 임시 파일도 지운다. .bak만 남으면 다음 Load가 새로 시작하지 않는다.
    public void Delete()
    {
        string path = SavePath;
        AtomicFile.Delete(path);
        GameLog.Trace($"[LocalFileSaveStorage] 저장 파일 삭제(직전 백업·임시 파일 포함): {path}");
    }
}
