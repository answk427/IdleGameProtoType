// 이 기기의 세이브 폴더에 있는 계정 파일(docs/SERVER_DESIGN.md 8-20): 가짜 서버의 DB 둘(서버 소유 상태, 계정의 세이브)과 옛 세이브 파일.
// 세이브는 서버에만 있고 지금 서버는 기기 안의 가짜 서버라, "세이브를 지운다" = 가짜 서버의 계정을 지운다.
// 에디터 메뉴(IdleGame/Reset Save Data)가 쓴다(FakeServer 어셈블리는 에디터 스크립트가 바로 참조하지 않는다).
// 보관 폴더(dev_backups/, migrated/)는 지우지 않는다(진행도를 지우는 것이다).
public static class DeviceAccountFiles
{
    public static void Delete(string saveDirectory)
    {
        var database = new FakeServerDatabase(() => saveDirectory);
        AtomicFile.Delete(database.FilePath);
        AtomicFile.Delete(database.SaveFilePath);
        AtomicFile.Delete(System.IO.Path.Combine(saveDirectory, LegacyLocalSave.FileName));
    }
}
