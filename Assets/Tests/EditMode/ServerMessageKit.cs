// 서버 메시지 시험 도구(docs/SERVER_DESIGN.md 8-22). 메시지는 봉투 + 명령별 내용이라, 시험이 요청을 만들고 응답의 내용을 읽을 때
// 명령 정의(ServerApi)를 지난다. 시험마다 같은 줄을 되풀이하지 않게 여기에 모은다.

// 요청 만들기(서버를 직접 부르는 시험용. 명령 서비스는 스스로 만든다).
public static class TestRequests
{
    public static ServerRequest Query(string id) => ServerApi.StateQuery.NewRequest(id);

    public static ServerRequest Gacha(string id, int productId = 1) =>
        ServerApi.Gacha.NewRequest(id, new GachaRequestBody { productId = productId });

    public static ServerRequest FreeGems(string id) => ServerApi.ClaimFreeGems.NewRequest(id);

    public static ServerRequest Upload(string id, string saveJson, long baseSaveNumber = 0) =>
        ServerApi.UploadSave.NewRequest(id, new UploadSaveRequestBody { saveJson = saveJson, baseSaveNumber = baseSaveNumber });

    public static ServerRequest LoadAccount(string id) => ServerApi.LoadAccount.NewRequest(id);
}

// 응답·요청의 내용 읽기.
public static class ServerMessageReading
{
    // 뽑기 응답의 뽑은 장비(뽑은 순서).
    public static GachaPullData[] Pulls(this ServerResponse response) => ServerApi.Gacha.ResponseOf(response).pulls;

    // 무료 보석 응답의 받은 보석.
    public static long GemsReceived(this ServerResponse response) => ServerApi.ClaimFreeGems.ResponseOf(response).gemsReceived;

    // 세이브 올리기·계정 받기 응답의 계정 세이브(번호, 서버의 세이브, 받은 시각). 내용이 없는 응답이면 기본값(0, 빈 글, 0).
    public static AccountSaveBody Save(this ServerResponse response) => ServerApi.UploadSave.ResponseOf(response);

    // 뽑기 요청의 상품.
    public static int ProductId(this ServerRequest request) => ServerApi.Gacha.RequestOf(request).productId;
}
