using System;
using System.Collections.Generic;

// 뽑기 결과 창의 인자: 뽑은 장비(뽑은 순서). 바뀐 보석·장비는 서버 소유 상태에 이미 들어가 있다.
public sealed class GachaResultArgs : IWindowArgs<GachaResultWindow>
{
    public GachaResultArgs(IReadOnlyList<GachaPull> pulls)
    {
        Pulls = pulls ?? Array.Empty<GachaPull>();
    }

    public IReadOnlyList<GachaPull> Pulls { get; }
}

// Presenter가 아는 결과 창의 전부.
public interface IGachaResultView
{
    event Action ConfirmTapped;
    // newMark: 처음 얻은 장비 옆의 표시(글 표의 글).
    void SetPulls(IReadOnlyList<GachaPullRow> pulls, string newMark);
}

public readonly struct GachaPullRow
{
    public readonly string Name;
    public readonly EquipmentGrade Grade; // 장비 표에 없으면 0
    public readonly bool IsNew;

    public GachaPullRow(string name, EquipmentGrade grade, bool isNew)
    {
        Name = name;
        Grade = grade;
        IsNew = isNew;
    }
}

// 뽑기 결과 창의 로직(docs/SERVER_DESIGN.md 8-9, ModalPopup). 뽑은 장비를 등급과 "처음 얻음"으로 보이고, 확인으로 닫는다.
// 장비 표에 없는 장비(클라이언트 데이터가 옛것)는 "알 수 없는 장비"다(8-3). 연출은 최소다.
public sealed class GachaResultPresenter : IWindowPresenter
{
    private readonly IGachaResultView view;
    private readonly IWindowContext window;

    public GachaResultPresenter(IGachaResultView view, GachaResultArgs args, EquipmentDatabase equipment, IWindowContext window, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.window = window ?? throw new ArgumentNullException(nameof(window));
        if (args == null) throw new ArgumentNullException(nameof(args));
        if (text == null) throw new ArgumentNullException(nameof(text));

        view.SetPulls(Rows(args.Pulls, equipment, text), text.Get(TextKeys.Common.New));
        view.ConfirmTapped += HandleConfirm;
    }

    public static IReadOnlyList<GachaPullRow> Rows(IReadOnlyList<GachaPull> pulls, EquipmentDatabase equipment, UIText text)
    {
        var rows = new List<GachaPullRow>(pulls.Count);
        foreach (GachaPull pull in pulls)
        {
            EquipmentData row = equipment != null ? equipment.GetById(pull.EquipmentId) : null;
            rows.Add(row != null
                ? new GachaPullRow(EquipmentText.Name(text, row.Id), row.Grade, pull.IsNew)
                : new GachaPullRow(EquipmentText.UnknownName(text), 0, pull.IsNew));
        }
        return rows;
    }

    public void Tick() { }

    public void Dispose() => view.ConfirmTapped -= HandleConfirm;

    private void HandleConfirm() => window.Close();
}
