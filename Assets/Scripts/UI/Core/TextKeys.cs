// 화면 글의 키 전부(현지화 자리, docs/UI_DESIGN.md 10-11). 글은 엑셀 TextDatabase 시트에 있고, 여기에는 이름만 있다.
// - 이 상수들과 표의 화면 글 행(데이터 이름 skill.<id>.name 등을 뺀 것)은 1:1이다: 상수가 표에 없거나, 표의 행을 부르는 상수가 없으면
//   구조 테스트가 실패한다(안 쓰는 글이 쌓이지 않는다). 프리팹의 TextLabel 키도 여기 있는 상수여야 한다.
// - 뜻이 같으면 한 키(확인, 취소, 다시 시도), 글자만 같으면 따로 둔다(언어마다 갈라질 수 있다: 업그레이드 "공격력"과 장비 능력치 "공격력").
// - 키를 바꾸면 엑셀의 key 열도 같이 바꾼다.
public static class TextKeys
{
    public static class Common
    {
        public const string Confirm = "common.confirm";
        public const string Cancel = "common.cancel";
        public const string Retry = "common.retry";
        public const string Level = "common.level";     // Lv.{0}
        public const string Percent = "common.percent"; // {0}%
        public const string Max = "common.max";
        public const string New = "common.new";
    }

    public static class Quit
    {
        public const string Title = "quit.title";
        public const string Message = "quit.message";
        public const string Confirm = "quit.confirm";
    }

    // 시작 오류 창(세이브 오류 창, docs/UI_DESIGN.md 10-8, docs/SERVER_DESIGN.md 8-20)
    public static class SaveError
    {
        public const string Title = "save_error.title";               // 진행도를 읽지 못함
        public const string TitleServer = "save_error.title_server";  // 서버에 닿지 못함
        public const string TitleSync = "save_error.title_sync";      // 실행 중 서버와 진행도를 맞추지 못함(8-21)
        public const string Quit = "save_error.quit";
        public const string Reconnect = "save_error.reconnect";

        // 본문 = 무슨 일이 있었나 + 무엇을 할 수 있나 + 진행도는 어떻게 되나(문장 셋)
        public const string BodyTooNew = "save_error.body.too_new";
        public const string BodyReadFailed = "save_error.body.read_failed";
        public const string BodyStageMissing = "save_error.body.stage_missing";
        public const string BodyUnreadable = "save_error.body.unreadable";
        public const string BodyServerOffline = "save_error.body.server_offline";
        public const string BodyServerUnavailable = "save_error.body.server_unavailable";
        public const string BodyServerOfflineRunning = "save_error.body.server_offline_running";
        public const string BodyServerUnavailableRunning = "save_error.body.server_unavailable_running";
        public const string BodySyncStopped = "save_error.body.sync_stopped";
        public const string NextRetry = "save_error.next.retry";
        public const string NextUpdate = "save_error.next.update";
        public const string NextReconnect = "save_error.next.reconnect";
        public const string SaveUnchanged = "save_error.save.unchanged";
        public const string SaveResumeOnConnect = "save_error.save.resume_on_connect";
        public const string SaveUnsyncedLost = "save_error.save.unsynced_lost";

        // 이유 한 줄(저장소·서버가 준 진단 원문 {0}은 번역하지 않는다)
        public const string ReasonCorrupt = "save_error.reason.corrupt";
        public const string ReasonCorruptDetail = "save_error.reason.corrupt_detail";
        public const string ReasonTooNew = "save_error.reason.too_new";
        public const string ReasonReadFailed = "save_error.reason.read_failed";
        public const string ReasonReadFailedDetail = "save_error.reason.read_failed_detail";
        public const string ReasonStageMissing = "save_error.reason.stage_missing";
        public const string ReasonServerOffline = "save_error.reason.server_offline";
        public const string ReasonServerTimeout = "save_error.reason.server_timeout";
        public const string ReasonServerUnavailable = "save_error.reason.server_unavailable";
        public const string ReasonSyncStopped = "save_error.reason.sync_stopped";
        public const string ReasonSyncStoppedDetail = "save_error.reason.sync_stopped_detail";
    }

    public static class ProgressRestored
    {
        public const string Title = "progress_restored.title";
        public const string Message = "progress_restored.message";
    }

    public static class ProgressOtherDevice
    {
        public const string Title = "progress_other_device.title";
        public const string Message = "progress_other_device.message";
    }

    public static class LegacySaveUnreadable
    {
        public const string Title = "legacy_save_unreadable.title";
        public const string Message = "legacy_save_unreadable.message";
    }

    public static class Server
    {
        public const string Pending = "server.pending";
        public const string UnavailableMessage = "server.unavailable";
        public const string UnknownMessage = "server.unknown_message";
        public const string NetworkErrorTitle = "server.network_error_title";
        public const string TimeoutTitle = "server.timeout_title";
        public const string RejectNotEnoughGems = "server.reject.not_enough_gems";
        public const string RejectNotReady = "server.reject.not_ready";
        public const string RejectUnknownProduct = "server.reject.unknown_product";
        public const string RejectError = "server.reject.error";
    }

    public static class Equipment
    {
        public const string UnknownName = "equipment.unknown_name";
        public const string StatMaxHp = "equipment.stat.max_hp";
        public const string StatAttack = "equipment.stat.attack";
        public const string Effect = "equipment.effect"; // {0} +{1}
        public const string Count = "equipment.count";   // x{0}
        public const string NoBonus = "equipment.no_bonus";
        public const string Total = "equipment.total";   // 보유 효과  {0}
    }

    public static class Shop
    {
        public const string Offline = "shop.offline";
        public const string Unavailable = "shop.unavailable";
        public const string Cost = "shop.cost";
        public const string FreeGemReady = "shop.free_gem_ready";
        public const string FreeGemWaiting = "shop.free_gem_waiting";
        public const string FreeGem = "shop.free_gem";
        public const string OddsTitle = "shop.odds_title";
        public const string GemsLabel = "shop.gems_label"; // 프리팹(TextLabel)
    }

    public static class Gacha
    {
        public const string ResultTitle = "gacha.result_title"; // 프리팹(TextLabel)
    }

    public static class Character
    {
        public const string Level = "character.level"; // Lv. {0}
        public const string Exp = "character.exp";     // EXP {0} / {1}
        public const string LevelUp = "character.level_up"; // 프리팹(TextLabel)
        public const string UpgradeValue = "character.upgrade_value"; // {0} → {1}
        public const string NotEnoughGold = "character.not_enough_gold";
        public const string UpgradeMaxed = "character.upgrade_maxed";
        public const string NotEnoughExp = "character.not_enough_exp";
        public const string MaxLevel = "character.max_level";
    }

    public static class Upgrade
    {
        public const string Hp = "upgrade.hp.name";
        public const string Attack = "upgrade.attack.name";
        public const string AttackSpeed = "upgrade.attack_speed.name";
    }

    public static class Skill
    {
        public const string LevelTooLow = "skill.level_too_low";
        public const string Settings = "skill.settings"; // 프리팹(TextLabel)
    }

    public static class Tab
    {
        public const string Character = "tab.character.name";
        public const string Skill = "tab.skill.name";
        public const string Equipment = "tab.equipment.name";
        public const string Companion = "tab.companion.name";
        public const string Adventure = "tab.adventure.name";
        public const string Shop = "tab.shop.name";
        public const string NotReady = "tab.not_ready";
        public const string LockedLevel = "tab.locked.level";
        public const string LockedStage = "tab.locked.stage";
    }

    public static class Hud
    {
        public const string BossTime = "hud.boss_time";           // 보스 {0}:{1:00}
        public const string BossChallenge = "hud.boss_challenge"; // 프리팹(TextLabel)
    }

    public static class Stage
    {
        public const string Announcement = "stage.announcement"; // Stage {0}
    }

    // ── 종류(enum) → 키. 모든 값에 키가 있어야 한다(구조 테스트). 없으면 null ──

    public static string TabName(UITabType tab)
    {
        switch (tab)
        {
            case UITabType.Character: return Tab.Character;
            case UITabType.Skill: return Tab.Skill;
            case UITabType.Equipment: return Tab.Equipment;
            case UITabType.Companion: return Tab.Companion;
            case UITabType.Adventure: return Tab.Adventure;
            case UITabType.Shop: return Tab.Shop;
            default: return null; // None
        }
    }

    public static string UpgradeName(UpgradeStatType type)
    {
        switch (type)
        {
            case UpgradeStatType.Hp: return Upgrade.Hp;
            case UpgradeStatType.Attack: return Upgrade.Attack;
            case UpgradeStatType.AttackSpeed: return Upgrade.AttackSpeed;
            default: return null;
        }
    }

    public static string EquipmentStatName(EquipmentStat stat)
    {
        switch (stat)
        {
            case EquipmentStat.MaxHp: return Equipment.StatMaxHp;
            case EquipmentStat.Attack: return Equipment.StatAttack;
            default: return null;
        }
    }
}
