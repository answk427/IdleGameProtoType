using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

// 개발자 도구 패널의 내용(docs/DEV_TOOLS.md T3, T7). 명령은 DevCommands가 하고 여기는 보이기와 누르기만 한다.
//
// 게임 UI 규칙("새 창은 UIWindow")의 예외다. 릴리스 빌드에서 통째로 빠져야 해서 에셋을 가질 수 없어, 코드로 만든 uGUI다(DevUi).
// 2026-11-28까지는 IMGUI였는데, IMGUI와 uGUI가 같은 터치를 따로 처리해 패널을 여닫는 터치가 밑의 모달을 닫았다. 입력을 하나(uGUI)로 했다.
// 덮어쓰는 명령(레벨 지정, 새로 시작, 복원, 서버 초기화)은 두 번 눌러야 실행된다.
// 보이는 값(상태 줄, 서버 상태, 선택 표시)은 RefreshIntervalSeconds마다와 누른 직후에 다시 쓴다(매 프레임 글을 만들면 할당이 생긴다).
public sealed class DevPanel
{
    private const float ConfirmSeconds = 3f;
    private const float RefreshIntervalSeconds = 0.2f;
    private const int BackupsShown = 4;
    private const long GemsPerGrant = 3000;
    private const float StepButtonWidth = 44f;
    private const float RowLabelWidth = 88f;
    private const string ConfirmAgainLabel = "한 번 더 누르면 실행";
    private static readonly double[] Latencies = { 0d, 0.5d, 2d };
    private static readonly double[] LossRates = { 0d, 0.5d, 1d };

    private readonly DevCommands commands;
    private readonly HitboxOverlay overlay;
    private readonly UIStateOverlay uiOverlay;

    private readonly Text statusLine;
    private readonly Text messageLine;
    private readonly Text stageLabel;
    private readonly Text levelLabel;
    private readonly Text serverLine;
    private readonly Text noBackupsLine;
    private readonly List<(string Key, DevButton Button, string Label)> confirmButtons = new List<(string, DevButton, string)>();
    private readonly List<(DevButton Button, Func<bool> Selected)> choiceButtons = new List<(DevButton, Func<bool>)>();
    private readonly List<(DevButton Button, Func<string> Label, Func<bool> On, Color OnColor)> toggleButtons = new List<(DevButton, Func<string>, Func<bool>, Color)>();
    private readonly GameObject[] backupRows = new GameObject[BackupsShown];
    private readonly Text[] backupLabels = new Text[BackupsShown];

    private int targetStage;
    private int targetLevel;
    private string pendingConfirm;
    private float pendingUntil;
    private float nextRefreshAt;
    private IReadOnlyList<string> backupList = new List<string>();

    // area: 패널 자리(DevScreen.PanelArea). close: 닫기 버튼. 오버레이는 없을 수 있다(시험).
    public DevPanel(DevCommands commands, HitboxOverlay overlay, UIStateOverlay uiOverlay, RectTransform area, Action close)
    {
        this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
        this.overlay = overlay;
        this.uiOverlay = uiOverlay;

        VerticalLayoutGroup frame = area.gameObject.AddComponent<VerticalLayoutGroup>();
        frame.padding = new RectOffset(8, 8, 8, 8);
        frame.spacing = 2f;
        frame.childControlWidth = true;
        frame.childControlHeight = true;
        frame.childForceExpandWidth = true;
        frame.childForceExpandHeight = false;

        RectTransform header = DevUi.Row(area);
        Text title = DevUi.RowText(header, "개발자 도구", TextAnchor.MiddleLeft);
        title.fontSize = DevUi.TitleTextSize;
        title.fontStyle = FontStyle.Bold;
        DevUi.Button(header, "닫기", close, RowLabelWidth);

        // 상태와 결과는 한 줄 고정 높이: 글이 길어져도 아래 버튼이 손가락 밑에서 움직이지 않게.
        statusLine = DevUi.Line(area, "");
        messageLine = DevUi.Line(area, "");

        RectTransform content = Scroll(area);
        stageLabel = BuildStage(content);
        levelLabel = BuildProgress(content);
        serverLine = BuildServer(content);
        BuildTimeAndView(content);
        noBackupsLine = BuildSave(content); // 백업 목록은 길이가 바뀌므로 맨 아래(위의 버튼 자리를 밀지 않게)
    }

    public void OnOpened()
    {
        targetStage = commands.CurrentStage;
        targetLevel = commands.Session.Stats.Level.Value;
        pendingConfirm = null;
        RefreshBackups();
        Refresh();
    }

    // 열려 있는 동안 매 프레임(DevTools.Update). 다시 쓰기는 간격마다만 한다.
    public void Tick()
    {
        if (Time.unscaledTime < nextRefreshAt) return;
        Refresh();
    }

    // ── 묶음 ──

    private Text BuildStage(Transform content)
    {
        DevUi.Section(content, "스테이지");
        RectTransform row = DevUi.Row(content);
        DevUi.Button(row, "<", () => Act(() => { if (commands.HasStage(targetStage - 1)) targetStage--; }), StepButtonWidth);
        Text label = DevUi.RowText(row, "", TextAnchor.MiddleCenter);
        DevUi.Button(row, ">", () => Act(() => { if (commands.HasStage(targetStage + 1)) targetStage++; }), StepButtonWidth);
        DevUi.Button(row, "이동", () => Act(() => commands.GoToStage(targetStage)));

        row = DevUi.Row(content);
        DevUi.Button(row, "지금 스테이지 처음부터", () => Act(() => commands.RestartStage()));
        DevUi.Button(row, "보스 도전", () => Act(() => commands.ChallengeBoss()));
        return label;
    }

    private Text BuildProgress(Transform content)
    {
        DevUi.Section(content, "진행도");
        RectTransform row = DevUi.Row(content);
        DevUi.Button(row, "골드 x10", () => Act(commands.MultiplyGold));
        DevUi.Button(row, "경험치 +1레벨분", () => Act(() => commands.AddExpForOneLevel()));

        row = DevUi.Row(content);
        DevUi.Button(row, "<", () => Act(() => targetLevel = Mathf.Max(1, targetLevel - 1)), StepButtonWidth);
        Text label = DevUi.RowText(row, "", TextAnchor.MiddleCenter);
        DevUi.Button(row, ">", () => Act(() => targetLevel = Mathf.Min(commands.MaxLevel, targetLevel + 1)), StepButtonWidth);
        ConfirmButton(row, "level", "레벨 지정", () => { if (commands.SetLevel(targetLevel)) RefreshBackups(); });
        return label;
    }

    // 가짜 서버의 관리 명령(docs/SERVER_DESIGN.md 8-5). 뽑기·무료 보석 버튼은 상점 탭에 있다.
    private Text BuildServer(Transform content)
    {
        DevUi.Section(content, "서버 (가짜 서버)");
        Text status = DevUi.Line(content, "");
        if (!commands.HasFakeServer) return status;

        RectTransform row = DevUi.Row(content);
        DevUi.Button(row, $"보석 +{GemsPerGrant}", () => Act(() => commands.GrantGems(GemsPerGrant)));
        DevUi.Button(row, "상태 조회", () => Act(() => commands.RefreshServerState()));
        ConfirmButton(row, "server-reset", "서버 초기화", () => commands.ResetServer());
        ConfirmButton(row, "other-device", "다른 기기 흉내", () => commands.SimulateOtherDevice());

        // 기기에서 거절·멈춤 길을 보는 흉내(8-18, 8-21). 진행도가 바뀌거나 세션이 멈추므로 두 번 눌러야 한다.
        row = DevUi.Row(content);
        ConfirmButton(row, "unchecked-gold", "골드 x10(검사 기준 그대로)", commands.MultiplyGoldUnchecked);
        ConfirmButton(row, "newer-device", "새 버전 기기 흉내", () => commands.SimulateNewerDevice());

        ChoiceRow(content, "지연", Latencies, v => $"{v:0.#}초",
            v => commands.Network.LatencySeconds == v, v => commands.SetNetwork(commands.Network.WithLatency(v)));
        ChoiceRow(content, "요청 유실", LossRates, v => $"{v:P0}",
            v => commands.Network.RequestLossRate == v, v => commands.SetNetwork(commands.Network.WithRequestLoss(v)));
        ChoiceRow(content, "응답 유실", LossRates, v => $"{v:P0}",
            v => commands.Network.ResponseLossRate == v, v => commands.SetNetwork(commands.Network.WithResponseLoss(v)));

        row = DevUi.Row(content);
        ToggleButton(row, () => commands.Network.Offline ? "오프라인: 켬" : "오프라인: 끔", () => commands.Network.Offline,
            () => commands.SetNetwork(commands.Network.WithOffline(!commands.Network.Offline)), DevUi.WarnTextColor);
        return status;
    }

    private void BuildTimeAndView(Transform content)
    {
        DevUi.Section(content, "시간 · 보기");
        RectTransform row = DevUi.Row(content);
        foreach (float scale in DevCommands.TimeScales)
        {
            float value = scale;
            DevButton button = DevUi.Button(row, $"x{value:0.#}", () => Act(() => commands.TimeScale = value));
            choiceButtons.Add((button, () => Mathf.Approximately(Time.timeScale, value)));
        }

        row = DevUi.Row(content);
        ToggleButton(row, () => overlay != null && overlay.Enabled ? "판정 몸 표시: 켬" : "판정 몸 표시: 끔", () => overlay != null && overlay.Enabled,
            () => { if (overlay != null) overlay.Enabled = !overlay.Enabled; }, DevUi.SelectedTextColor);
        row = DevUi.Row(content);
        ToggleButton(row, () => uiOverlay != null && uiOverlay.Enabled ? "UI 상태 표시: 켬" : "UI 상태 표시: 끔", () => uiOverlay != null && uiOverlay.Enabled,
            () => { if (uiOverlay != null) uiOverlay.Enabled = !uiOverlay.Enabled; }, DevUi.SelectedTextColor);
    }

    private Text BuildSave(Transform content)
    {
        DevUi.Section(content, "세이브 (바꾸기 전에 자동 백업)");
        RectTransform row = DevUi.Row(content);
        DevUi.Button(row, "지금 백업", () => Act(() => { if (commands.Backup()) RefreshBackups(); }));
        ConfirmButton(row, "reset", "새로 시작", () => { if (commands.StartOver()) RefreshBackups(); });

        Text none = DevUi.Line(content, "백업 없음");
        for (int i = 0; i < BackupsShown; i++)
        {
            int index = i;
            RectTransform backupRow = DevUi.Row(content);
            backupLabels[i] = DevUi.RowText(backupRow, "", TextAnchor.MiddleLeft);
            ConfirmButton(backupRow, "restore:" + i, "복원", () =>
            {
                if (index < backupList.Count && commands.Restore(backupList[index])) RefreshBackups();
            }, RowLabelWidth);
            backupRows[i] = backupRow.gameObject;
        }
        return none;
    }

    // ── 도우미 ──

    // 누른 뒤에는 바로 다시 쓴다(결과 줄, 선택 표시).
    private void Act(Action action)
    {
        action();
        Refresh();
    }

    // 첫 번째로 누르면 확인 표시만 하고, ConfirmSeconds 안에 한 번 더 누르면 실행한다.
    private void ConfirmButton(Transform row, string key, string label, Action action, float? width = null)
    {
        DevButton button = DevUi.Button(row, label, () => Act(() =>
        {
            if (pendingConfirm == key && Time.unscaledTime < pendingUntil)
            {
                pendingConfirm = null;
                action();
                return;
            }
            pendingConfirm = key;
            pendingUntil = Time.unscaledTime + ConfirmSeconds;
        }), width);
        confirmButtons.Add((key, button, label));
    }

    private void ChoiceRow(Transform content, string name, double[] values, Func<double, string> label, Func<double, bool> selected, Func<double, bool> choose)
    {
        RectTransform row = DevUi.Row(content);
        DevUi.RowText(row, name, TextAnchor.MiddleLeft, RowLabelWidth);
        foreach (double value in values)
        {
            double v = value;
            DevButton button = DevUi.Button(row, label(v), () => Act(() => choose(v)));
            choiceButtons.Add((button, () => selected(v)));
        }
    }

    private void ToggleButton(Transform row, Func<string> label, Func<bool> on, Action toggle, Color onColor)
    {
        DevButton button = DevUi.Button(row, label(), () => Act(toggle));
        toggleButtons.Add((button, label, on, onColor));
    }

    private void Refresh()
    {
        nextRefreshAt = Time.unscaledTime + RefreshIntervalSeconds;

        SetText(statusLine, Status());
        SetText(messageLine, string.IsNullOrEmpty(commands.LastMessage) ? " " : commands.LastMessage);
        SetText(stageLabel, $"스테이지 {targetStage}");
        SetText(levelLabel, $"레벨 {targetLevel}");
        SetText(serverLine, commands.ServerStatus());

        if (pendingConfirm != null && Time.unscaledTime >= pendingUntil) pendingConfirm = null;
        foreach ((string key, DevButton button, string label) in confirmButtons)
        {
            bool pending = pendingConfirm == key;
            button.Show(pending ? ConfirmAgainLabel : label, pending ? DevUi.WarnTextColor : DevUi.TextColor);
        }
        foreach ((DevButton button, Func<bool> selected) in choiceButtons)
            button.Show(button.Label.text, selected() ? DevUi.SelectedTextColor : DevUi.TextColor);
        foreach ((DevButton button, Func<string> label, Func<bool> on, Color onColor) in toggleButtons)
            button.Show(label(), on() ? onColor : DevUi.TextColor);

        noBackupsLine.gameObject.SetActive(backupList.Count == 0);
        for (int i = 0; i < BackupsShown; i++)
        {
            bool shown = i < backupList.Count;
            backupRows[i].SetActive(shown);
            if (shown) SetText(backupLabels[i], Path.GetFileNameWithoutExtension(backupList[i]));
        }
    }

    private string Status()
    {
        PlayerStats stats = commands.Session.Stats;
        string busy = commands.IsBusy ? " · 전환 중" : "";
        return $"스테이지 {commands.CurrentStage} · Lv {stats.Level.Value} · 골드 {NumberFormatUtility.Format(commands.Session.Gold.Value)} · x{Time.timeScale:0.#}{busy}";
    }

    private void RefreshBackups() => backupList = commands.ListBackups();

    private static void SetText(Text text, string value)
    {
        if (text.text != value) text.text = value;
    }

    // 스크롤 칸: 보이는 창(가려 자름) 안에 세로로 쌓이는 내용. 남은 높이를 모두 쓴다.
    private static RectTransform Scroll(RectTransform parent)
    {
        RectTransform scrollRect = DevUi.Rect("Scroll", parent);
        LayoutElement fill = scrollRect.gameObject.AddComponent<LayoutElement>();
        fill.flexibleHeight = 1f;
        ScrollRect scroll = scrollRect.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        // 빈 곳을 끌어도 스크롤되게 보이는 창에 투명한 판을 둔다(끌기는 부모로 올라가 ScrollRect가 받는다).
        RectTransform viewport = DevUi.Panel(scrollRect, "Viewport", Color.clear).rectTransform;
        DevUi.Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();

        RectTransform content = DevUi.Rect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = Vector2.zero;
        content.offsetMax = Vector2.zero;
        VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll.viewport = viewport;
        scroll.content = content;
        return content;
    }
}
