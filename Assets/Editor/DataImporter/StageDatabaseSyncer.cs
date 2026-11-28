using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// StageData → StageDatabase(SO) 동기화 담당.
// bgTexturePath(Assets 아래 경로, 확장자 없음. 예: Textures/Backgrounds/BG_volcano_1024)의 텍스처를 StageEntry.backgroundTexture에 연결한다.
// 경로가 비었거나 그 자리에 텍스처가 없으면, 그 스테이지에 이미 연결돼 있던 텍스처를 그대로 둔다(동기화로 배경이 사라지지 않게. 경고는 남긴다).
// 같은 이름의 텍스처를 프로젝트 전체에서 찾아 대신 연결하지 않는다(구조 점검 A7: 예전에는 경로가 틀리면 같은 이름의 첫 번째를 조용히 골랐다).
// ExcelToJsonConverter는 이 클래스를 IDataSyncer 구현체로 리플렉션 탐색해 자동으로 실행한다.
public class StageDatabaseSyncer : IDataSyncer
{
    // 연결이 비어 있을 때 새로 만들 자리. 쓰는 표는 데이터 한 벌(GameDataAssets)에 연결된 것이다(GameDataRegistry).
    private const string DefaultPath = "Assets/Data/Stage/StageDatabase.asset";

    public Type DataType => typeof(StageData);

    public void Sync(IList dataList, Action<string> log)
    {
        var db = GameDataRegistry.TableForSync<StageDatabase>(DefaultPath, log);

        // 기존 연결을 스테이지 번호 기준으로 백업 (경로로 찾지 못했을 때 유지용)
        var existingByNumber = new Dictionary<int, Texture2D>();
        foreach (var e in db.Entries)
        {
            if (e?.data != null) existingByNumber[e.data.StageNumber] = e.backgroundTexture;
        }

        var newEntries = new List<StageEntry>();
        int matchedTexture = 0;

        foreach (StageData data in dataList)
        {
            Texture2D bg = null;
            string texturePath = string.IsNullOrEmpty(data.BgTexturePath) ? null : $"{DatabaseSyncUtility.AssetRoot}/{data.BgTexturePath}.png";
            if (texturePath != null) bg = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);

            if (bg != null) matchedTexture++;
            else if (existingByNumber.TryGetValue(data.StageNumber, out Texture2D kept) && kept != null)
            {
                bg = kept;
                log?.Invoke($"[SO 동기화 경고] Stage {data.StageNumber}의 배경 텍스처를 {texturePath ?? "(bgTexturePath 빈 칸)"} 에서 찾지 못해 기존 연결({kept.name})을 유지합니다. 엑셀의 bgTexturePath(Assets 아래 경로, 확장자 없음)를 확인하세요.");
            }
            else log?.Invoke($"[SO 동기화 경고] Stage {data.StageNumber}의 배경 텍스처를 {texturePath ?? "(bgTexturePath 빈 칸)"} 에서 찾지 못했습니다.");

            newEntries.Add(new StageEntry
            {
                data = data,
                backgroundTexture = bg
            });
        }

        db.ReplaceRows(newEntries);
        GameDataRegistry.Save(db); // 이 표만 저장한다

        log?.Invoke($"\u2705 StageDatabase 동기화 완료: {newEntries.Count}개 (텍스처 매칭 {matchedTexture}개)");
    }
}
