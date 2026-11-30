using UnityEditor;
using UnityEngine;

public static class SaveDataMenu
{
    private const string ResetMenuPath = "IdleGame/Reset Save Data";
    private const string DefaultProfileMenuPath = "IdleGame/Save Profile/Default (내 진행도)";
    private const string VerificationProfileMenuPath = "IdleGame/Save Profile/Verification (claude)";

    // 지우는 대상은 지금 켜진 프로필의 계정: 세이브는 서버에만 있고 서버는 기기 안의 가짜 서버라, 그 DB(보석·장비 포함)와 옛 세이브 파일을
    // 지운다(docs/SERVER_DESIGN.md 8-20). 보관 폴더(dev_backups/, migrated/)는 남긴다.
    [MenuItem(ResetMenuPath)]
    private static void ResetSaveData()
    {
        DeviceAccountFiles.Delete(SaveProfile.SaveDirectory);
        Debug.Log("[SaveDataMenu] 세이브 데이터(가짜 서버의 계정) 초기화 완료 — 다음 Play부터 새 계정으로 시작합니다.");
    }

    // 플레이 중에 지우면 종료 저장(OnApplicationQuit)이 현재 세션으로 계정을 되살리므로 막는다.
    [MenuItem(ResetMenuPath, true)]
    private static bool CanResetSaveData() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem(DefaultProfileMenuPath, priority = 100)]
    private static void UseDefaultProfile() => SaveProfile.SetActive(null);

    [MenuItem(DefaultProfileMenuPath, true)]
    private static bool CanUseDefaultProfile()
    {
        Menu.SetChecked(DefaultProfileMenuPath, SaveProfile.IsDefault);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    [MenuItem(VerificationProfileMenuPath, priority = 101)]
    private static void UseVerificationProfile() => SaveProfile.SetActive(SaveProfile.VerificationProfile);

    [MenuItem(VerificationProfileMenuPath, true)]
    private static bool CanUseVerificationProfile()
    {
        Menu.SetChecked(VerificationProfileMenuPath, SaveProfile.ActiveName == SaveProfile.VerificationProfile);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
