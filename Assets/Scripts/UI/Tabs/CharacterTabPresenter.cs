using System;
using System.Globalization;
using UnityEngine;

// 캐릭터 탭의 로직. uGUI를 모른다. 진행도의 상태를 구독해서 그리고, 버튼은 명령으로 바꾼다.
// - "현재 → 다음" 값은 진행도의 미리보기(PlayerStats.PreviewUpgrade)로 그린다. 실제 능력치와 같은 계산이라
//   능력치 공식이 바뀌어도 화면이 따로 틀리지 않는다.
// - 진행도를 통째로 바꿔도(Game.LoadSnapshot → GameSession.Apply) 구독한 상태가 바뀌므로 화면이 따라온다.
// - 버튼은 진행도의 검사된 명령(GameSession.TryLevelUp, TryUpgrade)을 부르고 실패 이유만 안내한다. 규칙은 진행도에 있다.
public sealed class CharacterTabPresenter : IWindowPresenter
{
    private readonly ICharacterTabView view;
    private readonly GameSession session;
    private readonly PlayerStats stats;
    private readonly IToastService toasts;
    private readonly UIText text;
    private readonly CompositeDisposable disposables = new CompositeDisposable();

    // session: 진행도(읽기 + 명령). 줄의 "살 수 있음"은 CheckUpgrade(바꾸지 않음)라 탭의 레드닷(CanBuyUpgrade)과 같은 규칙이다.
    // toasts: 명령이 실패한 이유를 알린다. text: 화면 글.
    public CharacterTabPresenter(ICharacterTabView view, GameSession session, IToastService toasts, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        stats = session.Stats;
        this.toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        this.text = text ?? throw new ArgumentNullException(nameof(text));

        stats.Level.Subscribe(_ => RenderHeader()).AddTo(disposables);
        stats.Exp.Subscribe(_ => RenderHeader()).AddTo(disposables);
        stats.CanLevelUp.Subscribe(view.SetLevelUpAvailable).AddTo(disposables);

        // 줄의 값: 능력치(레벨·업그레이드 단계에서 나옴), 비용·최대 여부(업그레이드 단계), 살 수 있는지(골드).
        // 공격 간격이 하한에 닿으면 단계가 올라도 능력치는 그대로라 업그레이드 단계도 따로 구독한다.
        stats.CombatStats.Subscribe(_ => RenderRows()).AddTo(disposables);
        session.Gold.Subscribe(_ => RenderRows()).AddTo(disposables);
        foreach (UpgradeStatType type in view.UpgradeRows)
            stats.UpgradeLevel(type).Subscribe(_ => RenderRows()).AddTo(disposables);

        view.LevelUpTapped += HandleLevelUpTapped;
        view.UpgradeTapped += HandleUpgradeTapped;
    }

    public void Tick() { }

    public void Dispose()
    {
        view.LevelUpTapped -= HandleLevelUpTapped;
        view.UpgradeTapped -= HandleUpgradeTapped;
        disposables.Dispose();
    }

    // ── 표시 문자열(글은 화면 글 표 docs/UI_DESIGN.md 10-11, 숫자 표기는 코드) ─────────

    public static string FormatLevel(UIText text, int level) => text.Format(TextKeys.Character.Level, level);

    public static string FormatExp(UIText text, int exp, int required) =>
        text.Format(TextKeys.Character.Exp, NumberFormatUtility.Format(exp), NumberFormatUtility.Format(required));

    public static string FormatExpPercent(UIText text, int exp, int required)
    {
        double percent = required > 0 ? (double)exp / required * 100d : 0d;
        return text.Format(TextKeys.Common.Percent, percent.ToString("0.00", CultureInfo.InvariantCulture));
    }

    public static string FormatUpgradeLevel(UIText text, int upgradeLevel) => text.Format(TextKeys.Common.Level, upgradeLevel + 1);

    public static string FormatUpgradeName(UIText text, UpgradeStatType type)
    {
        string key = TextKeys.UpgradeName(type);
        return key != null ? text.Get(key) : type.ToString();
    }

    // 업그레이드가 올리는 능력치 하나. HP·공격력은 커지는 수라 단위를 줄여 보이고(1.2K),
    // 공격 간격은 작을수록 강해서 그대로 보이면 직관과 반대로 읽히므로 초당 공격 횟수로 바꿔 보인다.
    public static string FormatStat(UpgradeStatType type, PlayerCombatStats combat)
    {
        switch (type)
        {
            case UpgradeStatType.Hp: return NumberFormatUtility.Format(combat.MaxHp);
            case UpgradeStatType.Attack: return NumberFormatUtility.Format(combat.AttackDamage);
            case UpgradeStatType.AttackSpeed:
                return (1d / combat.AttackInterval).ToString("0.00", CultureInfo.InvariantCulture);
            default:
                Debug.LogError($"[CharacterTabPresenter] 표시 방법이 없는 업그레이드: {type}");
                return "-";
        }
    }

    // ── 그리기 ──────────────────────────────────────────────

    private void RenderHeader()
    {
        int exp = stats.Exp.Value;
        int required = stats.RequiredExp.Value;

        view.SetLevel(FormatLevel(text, stats.Level.Value));
        view.SetExp(required > 0 ? Mathf.Min(1f, (float)exp / required) : 0f, FormatExp(text, exp, required), FormatExpPercent(text, exp, required));
    }

    private void RenderRows()
    {
        PlayerCombatStats now = stats.CombatStats.Value;

        foreach (UpgradeStatType type in view.UpgradeRows)
        {
            bool isMaxed = stats.IsUpgradeMaxed(type);
            GameNumber cost = stats.GetNextUpgradeCost(type);

            string value = isMaxed
                ? FormatStat(type, now)
                : text.Format(TextKeys.Character.UpgradeValue, FormatStat(type, now), FormatStat(type, stats.PreviewUpgrade(type)));

            view.SetUpgradeRow(type, new UpgradeRowModel(
                FormatUpgradeName(text, type),
                FormatUpgradeLevel(text, stats.UpgradeLevel(type).Value),
                value,
                isMaxed ? text.Get(TextKeys.Common.Max) : NumberFormatUtility.Format(cost),
                session.CheckUpgrade(type) == UpgradeResult.Success));
        }
    }

    // 명령이 실패한 이유. 성공이면 null(화면은 바뀐 상태를 구독해 따라오므로 따로 알리지 않는다).
    public static string FormatUpgradeFailure(UIText text, UpgradeResult result)
    {
        switch (result)
        {
            case UpgradeResult.Success: return null;
            case UpgradeResult.NotEnoughGold: return text.Get(TextKeys.Character.NotEnoughGold);
            case UpgradeResult.MaxLevel: return text.Get(TextKeys.Character.UpgradeMaxed);
            default: return result.ToString();
        }
    }

    public static string FormatLevelUpFailure(UIText text, LevelUpResult result)
    {
        switch (result)
        {
            case LevelUpResult.Success: return null;
            case LevelUpResult.NotEnoughExp: return text.Get(TextKeys.Character.NotEnoughExp);
            case LevelUpResult.MaxLevel: return text.Get(TextKeys.Character.MaxLevel);
            default: return result.ToString();
        }
    }

    // ── 입력 ────────────────────────────────────────────────
    // 판정은 진행도가 하고(10-1), 실패하면 이유를 토스트로 알린다. 화면은 바뀐 상태를 구독해 따라온다.

    private void HandleLevelUpTapped() => ShowFailure(FormatLevelUpFailure(text, session.TryLevelUp()));

    private void HandleUpgradeTapped(UpgradeStatType type) => ShowFailure(FormatUpgradeFailure(text, session.TryUpgrade(type)));

    private void ShowFailure(string reason)
    {
        if (reason != null) toasts.Show(reason);
    }
}
