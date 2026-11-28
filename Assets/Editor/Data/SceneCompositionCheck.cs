using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

// 씬 구성 검사(docs/COMBAT_ARCHITECTURE.md 12절 D46): 게임 씬이 시작할 수 있는가를 빌드 전에 본다.
// 예전에는 씬 참조(조립 지점, 실행기, UI, 창 목록)를 플레이를 시작할 때만 검사해서, 참조가 빠진 씬도 빌드는 성공하고 기기에서 멈췄다.
//
//   - 씬의 참조와 창 목록: GameInitializer.CollectCompositionErrors(런타임 Start·Prepare와 같은 검사)
//   - 원천 사슬: 씬의 gameData가 프로젝트에 하나뿐인 데이터 한 벌(GameDataRegistry)인가. 데이터 한 벌의 내용은 데이터 검사(GameDataValidator)가 본다
public static class SceneCompositionCheck
{
    // 씬 하나의 구성 오류. 게임 씬이 아니면(GameInitializer가 없음) 비어 있다.
    public static List<string> Collect(Scene scene)
    {
        var errors = new List<string>();
        var initializers = new List<GameInitializer>();
        foreach (GameObject root in scene.GetRootGameObjects()) initializers.AddRange(root.GetComponentsInChildren<GameInitializer>(true));

        if (initializers.Count == 0) return errors;
        if (initializers.Count > 1)
        {
            errors.Add($"[Scene] {scene.path}: GameInitializer가 {initializers.Count}개 있습니다. 조립 지점은 하나여야 합니다.");
            return errors;
        }

        GameInitializer initializer = initializers[0];
        initializer.CollectCompositionErrors(errors);

        GameDataAssets only = GameDataRegistry.Find(out string error);
        Object linked = new SerializedObject(initializer).FindProperty("gameData").objectReferenceValue;
        if (only == null) errors.Add(error);
        else if (linked != null && linked != only)
            errors.Add($"[Scene] {scene.path}: GameInitializer의 gameData({AssetDatabase.GetAssetPath(linked)})가 프로젝트의 데이터 한 벌({AssetDatabase.GetAssetPath(only)})이 아닙니다.");

        return errors;
    }
}

// 빌드되는 씬마다 검사하고, 문제가 있으면 빌드를 실패시킨다.
internal sealed class SceneCompositionBuildCheck : IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report == null) return; // 플레이 진입 때도 불린다. 그때는 GameInitializer.Start와 UIRoot.Prepare가 같은 검사를 한다

        List<string> errors = SceneCompositionCheck.Collect(scene);
        if (errors.Count == 0) return;

        foreach (string error in errors) Debug.LogError(error);
        throw new BuildFailedException($"씬 {scene.path}의 구성 검사 실패 {errors.Count}건. 씬의 참조와 창 목록(WindowRegistry)을 확인하세요.");
    }
}
