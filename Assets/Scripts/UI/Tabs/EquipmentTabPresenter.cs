using System;
using System.Collections.Generic;

// Presenter가 아는 장비 탭의 전부(docs/SERVER_DESIGN.md 8-9).
public interface IEquipmentTabView
{
    void SetTotal(string text);
    // 줄 전부(장비 표의 장비 + 표에 없는데 가진 장비). 바뀔 때마다 통째로 다시 준다.
    void SetRows(IReadOnlyList<EquipmentRow> rows);
}

public readonly struct EquipmentRow
{
    public readonly int EquipmentId;
    public readonly string Name;
    public readonly EquipmentGrade Grade; // 장비 표에 없으면 0
    public readonly string Count;
    public readonly string Effect;        // 장비 하나의 효과(표에 없으면 빈 글)
    public readonly bool Owned;           // 0개면 흐리게

    public EquipmentRow(int equipmentId, string name, EquipmentGrade grade, string count, string effect, bool owned)
    {
        EquipmentId = equipmentId;
        Name = name;
        Grade = grade;
        Count = count;
        Effect = effect;
        Owned = owned;
    }
}

// 장비 탭의 로직(Tab). 장비 표의 장비 전부를 표 순서로, 개수(0은 흐리게), 장비 하나의 효과, 효과 합(보유 효과)을 보인다.
// 서버 소유 상태(가진 장비, 보유 효과)를 구독한다. 명령은 없다(장착·강화는 범위 밖, 8-2). 레드닷도 없다.
// 표에 없는 장비를 가졌으면(클라이언트 데이터가 옛것) 끝에 "알 수 없는 장비"로 보인다. 효과는 없다(8-3).
public sealed class EquipmentTabPresenter : IWindowPresenter
{
    // 효과 사이의 간격(배치 모양이라 글 표에 두지 않는다).
    private const string EffectSeparator = "  ";

    private readonly IEquipmentTabView view;
    private readonly ServerOwnedState server;
    private readonly EquipmentDatabase equipment;
    private readonly UIText text;
    private readonly CompositeDisposable disposables = new CompositeDisposable();

    public EquipmentTabPresenter(IEquipmentTabView view, ServerOwnedState server, EquipmentDatabase equipment, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.server = server ?? throw new ArgumentNullException(nameof(server));
        this.equipment = equipment;
        this.text = text ?? throw new ArgumentNullException(nameof(text));

        server.Equipment.Subscribe(_ => RenderRows()).AddTo(disposables);
        server.EquipmentBonus.Subscribe(RenderTotal).AddTo(disposables);
    }

    public void Tick() { }

    public void Dispose() => disposables.Dispose();

    public static string FormatCount(UIText text, long count) => text.Format(TextKeys.Equipment.Count, EquipmentText.Gems(count));

    public static string FormatTotal(UIText text, EquipmentBonus bonus)
    {
        bool hp = bonus.MaxHp > GameNumber.Zero;
        bool attack = bonus.Attack > GameNumber.Zero;
        if (!hp && !attack) return text.Get(TextKeys.Equipment.NoBonus);

        string effects;
        if (hp && attack)
            effects = EquipmentText.Effect(text, EquipmentStat.MaxHp, bonus.MaxHp) + EffectSeparator + EquipmentText.Effect(text, EquipmentStat.Attack, bonus.Attack);
        else if (hp) effects = EquipmentText.Effect(text, EquipmentStat.MaxHp, bonus.MaxHp);
        else effects = EquipmentText.Effect(text, EquipmentStat.Attack, bonus.Attack);
        return text.Format(TextKeys.Equipment.Total, effects);
    }

    private void RenderTotal(EquipmentBonus bonus) => view.SetTotal(FormatTotal(text, bonus));

    private void RenderRows()
    {
        var rows = new List<EquipmentRow>();
        var listed = new HashSet<int>();
        if (equipment != null)
        {
            foreach (EquipmentData e in equipment.Entries)
            {
                if (e == null || !listed.Add(e.Id)) continue;
                long count = server.CountOf(e.Id);
                rows.Add(new EquipmentRow(e.Id, EquipmentText.Name(text, e.Id), e.Grade, FormatCount(text, count),
                    EquipmentText.Effect(text, e.StatType, e.StatValue), count > 0));
            }
        }

        foreach (OwnedEquipment owned in server.Equipment.Value)
        {
            if (listed.Contains(owned.Id)) continue;
            rows.Add(new EquipmentRow(owned.Id, EquipmentText.UnknownName(text), 0, FormatCount(text, owned.Count), "", true));
        }

        view.SetRows(rows);
    }
}
