using System;
using System.IO;
using UnityEngine;

// 서버 소유 상태의 캐시 파일(server_cache.json, docs/SERVER_DESIGN.md 8-7 S4, 8-8).
// 지난 실행에서 받은 마지막 서버 상태를 남겨 두고 시작할 때 읽는다: 방치형은 연결 전·오프라인에서도 같은 능력치(보유 효과)로 돌아야 한다.
// 캐시라서 잃어도 잃는 것이 없다(다음 상태 조회가 채운다). 그래서 읽지 못하면(손상, 더 새 형식, 원본 없이 .bak만) 경고만 남기고 빈 상태로 시작한다.
// 세이브(진행도)와 달리 시작을 멈추지 않는 이유가 그것이다. 원본은 서버(가짜 서버 DB)다.
// 형식은 ServerStateFormat(버전, 검사), 쓰기는 AtomicFile. 폴더는 SaveProfile을 따른다(에디터 검증용 프로필 분리).
// 한계(7장): 캐시는 기기의 파일이라 고칠 수 있다. 오프라인 동안만 보유 효과가 부풀고, 연결되면 서버 값으로 돌아온다.
public sealed class ServerStateCache
{
    public const string FileName = "server_cache.json";

    private readonly Func<string> directory;

    public ServerStateCache() : this(() => SaveProfile.SaveDirectory) { }

    // 시험이 임시 폴더를 넘긴다.
    public ServerStateCache(Func<string> directory)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    private string FilePath => Path.Combine(directory(), FileName);

    // 없거나 쓸 수 없으면 null(빈 상태로 시작).
    public ServerStateData Load()
    {
        string path = FilePath;
        try
        {
            if (!File.Exists(path))
            {
                if (AtomicFile.HasOnlyBackup(path)) Debug.LogWarning("[ServerStateCache] 서버 상태 캐시가 없고 직전 백업만 있어 빈 상태로 시작합니다(서버가 채운다).");
                return null;
            }

            SaveReadStatus status = ServerStateFormat.TryRead(File.ReadAllText(path), out ServerStateData data, out string error);
            if (status == SaveReadStatus.Ok) return data;

            Debug.LogWarning($"[ServerStateCache] 서버 상태 캐시를 쓰지 않고 빈 상태로 시작합니다(서버가 채운다): {error}");
            return null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Debug.LogWarning($"[ServerStateCache] 서버 상태 캐시를 읽지 못해 빈 상태로 시작합니다: {e.Message}");
            return null;
        }
    }

    // 원자적으로 쓴다. 못 쓰면 경고만(캐시라서). 더 새 형식의 캐시가 있어도 덮어쓴다(원본은 서버다).
    public bool Save(ServerStateData data)
    {
        if (!ServerStateFormat.TrySerialize(data, prettyPrint: true, out string json, out string error))
        {
            Debug.LogWarning($"[ServerStateCache] 서버 상태 캐시를 쓰지 않음: {error}");
            return false;
        }

        try
        {
            Directory.CreateDirectory(directory());
            AtomicFile.Write(FilePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Debug.LogWarning($"[ServerStateCache] 서버 상태 캐시를 쓰지 못함: {e.Message}");
            return false;
        }
    }

    // 원본·직전 정상본·임시 파일을 지운다.
    public void Delete() => AtomicFile.Delete(FilePath);
}
