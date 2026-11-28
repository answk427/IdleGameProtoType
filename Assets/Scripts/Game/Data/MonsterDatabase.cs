using System.Collections.Generic;
using UnityEngine;

// 몬스터 표(엑셀 MonsterDatabase 시트 → 이 에셋). 항목은 데이터 행 + 그림 자산(프리팹, groundOffset, 행동 시간표).
[CreateAssetMenu(fileName = "MonsterDatabase", menuName = "Data/Monster Database")]
public class MonsterDatabase : GameDataTable<MonsterEntry, MonsterData>
{
    // 없으면 null.
    public MonsterEntry GetById(int id) => GetEntry(id);

    protected override MonsterData RowOf(MonsterEntry entry) => entry.data;

    // 데이터 검사(행, 값 범위, 쓰는 스킬이 스킬 표에 있는가). 프리팹·시간표의 짝은 에디터 검사(GameDataValidator)가 본다. 비어 있으면 정상.
    public static List<string> Validate(MonsterDatabase table, SkillDatabase skills)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] MonsterDatabase가 없습니다(몬스터).");
            return errors;
        }
        table.CollectRowErrors(errors);

        foreach (MonsterEntry entry in table.Entries)
        {
            MonsterData data = entry?.data;
            if (data == null) continue;
            string where = $"[GameData] 몬스터 {data.Id}({data.MonsterName})";

            if (data.MaxHp <= 0) errors.Add($"{where}: maxHp는 0보다 커야 합니다: {data.MaxHp}");
            if (data.AttackDamage < 0) errors.Add($"{where}: attackDamage는 0 이상이어야 합니다: {data.AttackDamage}");
            if (!(data.AttackInterval >= 0f) || float.IsInfinity(data.AttackInterval))
                errors.Add($"{where}: attackInterval은 0 이상이어야 합니다(0 = 기본 공격 없음): {data.AttackInterval}");
            if (!(data.AttackRange >= 0f)) errors.Add($"{where}: attackRange는 0 이상이어야 합니다: {data.AttackRange}");
            if (data.MovePolicy != MovePolicy.Hold && data.MovePolicy != MovePolicy.Approach)
                errors.Add($"{where}: movePolicy는 Hold 또는 Approach여야 합니다: {data.MovePolicy}");
            GameDataChecks.RequireHalfWidth(data.HalfWidth, where, errors);
            if (!(data.MoveSpeed >= 0f) || float.IsInfinity(data.MoveSpeed))
                errors.Add($"{where}: moveSpeed는 0 이상이어야 합니다: {data.MoveSpeed}");
            else if (data.MovePolicy == MovePolicy.Approach && !(data.MoveSpeed > 0f))
                errors.Add($"{where}: 접근(Approach) 몬스터의 moveSpeed는 0보다 커야 합니다(0이면 다가오지 않는다)");

            if (data.SkillId > 0 && (skills == null || skills.GetById(data.SkillId)?.data == null))
                errors.Add($"{where}: 스킬 {data.SkillId}이 SkillDatabase에 없습니다.");
        }
        return errors;
    }
}
