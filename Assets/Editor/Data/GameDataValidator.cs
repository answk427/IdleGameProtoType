using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 데이터 한 벌 검사(docs/COMBAT_ARCHITECTURE.md 8-7, 12절 D46). ActionTimelineTools.ValidateCombatData가 부른다:
// 에디터가 열릴 때 에러 로그, 빌드 직전에는 빌드 실패. 비어 있으면 정상.
//
//   1. 원천: 프로젝트에 하나뿐인 GameDataAssets(GameDataRegistry)
//   2. 구성: 모든 자리가 연결됐다(GameDataAssets.Prepare가 게임과 같은 규칙으로 본다). 빠지면 게임이 시작하지 않으므로 빌드를 막는다
//   3. 데이터 규칙: 표마다의 행·값과 표 사이의 참조(GameDataChecks, 게임 층. 테스트도 같은 것을 쓴다)
//   4. 에셋 짝: 데이터와 프리팹·행동 시간표·이펙트(여기에만 있다. 에셋을 보므로)
// 예전에는 표를 "그 형식의 첫 에셋"으로 찾아서(LoadFirst) 게임이 쓰는 표와 다를 수 있었고, 2(구성)는 플레이 때만 드러났다.
public static class GameDataValidator
{
    public static List<string> Validate()
    {
        var errors = new List<string>();

        GameDataAssets set = GameDataRegistry.Find(out string error);
        if (set == null)
        {
            errors.Add(error);
            return errors;
        }

        var missing = new List<string>();
        GameTables tables = set.Prepare(missing); // 플레이 밖이라 원본 표(튜닝 사본이 아님)
        foreach (string message in missing) errors.Add($"[GameData] {message}");
        if (tables == null) return errors;

        errors.AddRange(GameDataChecks.Validate(tables));

        ValidateCombatantPrefabs(errors);
        ValidateMonsterAssets(tables.Monsters, tables.Skills, errors);
        ValidateCharacterAssets(tables.Characters, tables.Skills, errors);
        ValidateSkillEffects(tables.Skills, errors);
        return errors;
    }

    // 모든 전투원 프리팹: 애니메이션 뷰. (반너비와 시간표는 데이터다, docs/COMBAT_ARCHITECTURE.md 12절 D50)
    private static void ValidateCombatantPrefabs(List<string> errors)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            CombatantHost host = prefab != null ? prefab.GetComponent<CombatantHost>() : null;
            if (host == null) continue;

            var so = new SerializedObject(host);
            if (so.FindProperty("view").objectReferenceValue == null)
                errors.Add($"[GameData] {path}: CharacterAnimationView가 연결되지 않았습니다.");
        }
    }

    // 몬스터: 프리팹(Monster 컴포넌트), 시간표, 공격 간격이 있으면 Attack, 쓰는 스킬의 행동 키
    private static void ValidateMonsterAssets(MonsterDatabase monsters, SkillDatabase skills, List<string> errors)
    {
        foreach (MonsterEntry entry in monsters.Entries)
        {
            MonsterData data = entry?.data;
            if (data == null) continue;
            string where = $"[GameData] 몬스터 {data.Id}({data.MonsterName})";

            Monster host = entry.prefab != null ? entry.prefab.GetComponent<Monster>() : null;
            if (host == null)
            {
                errors.Add($"{where}: 프리팹이 없거나 Monster 컴포넌트가 없습니다.");
                continue;
            }

            ActionTimelineSet timelines = entry.timelines;
            if (timelines == null)
            {
                errors.Add($"{where}: 행동 시간표(MonsterDatabase 항목의 timelines)가 연결되지 않았습니다.");
                continue;
            }
            if (data.AttackInterval > 0f) RequireTimeline(timelines, ActionKeys.Attack, $"{where}: 공격 간격이 있는데(기본 공격) 시간표에", errors);

            SkillEntry skill = data.SkillId > 0 ? skills.GetById(data.SkillId) : null;
            if (skill?.data != null)
                RequireTimeline(timelines, skill.data.AnimationTrigger, $"{where}: 스킬 {skill.data.Id}({skill.data.SkillName})의 행동 키가 시간표에", errors);
        }
    }

    // 플레이어 캐릭터: 프리팹(PlayerController), 기본 공격·사망 동작, 배울 수 있는 모든 스킬의 동작
    private static void ValidateCharacterAssets(CharacterDatabase characters, SkillDatabase skills, List<string> errors)
    {
        foreach (CharacterEntry entry in characters.Entries)
        {
            CharacterData data = entry?.data;
            if (data == null) continue;
            string where = $"[GameData] 캐릭터 {data.Id}({data.CharacterName})";

            PlayerController host = entry.prefab != null ? entry.prefab.GetComponent<PlayerController>() : null;
            if (host == null)
            {
                errors.Add($"{where}: 프리팹이 없거나 PlayerController 컴포넌트가 없습니다.");
                continue;
            }

            ActionTimelineSet timelines = entry.timelines;
            if (timelines == null)
            {
                errors.Add($"{where}: 행동 시간표(CharacterDatabase 항목의 timelines)가 연결되지 않았습니다.");
                continue;
            }
            RequireTimeline(timelines, ActionKeys.Attack, $"{where}: 시간표에", errors);
            // 사망 동작이 없으면 사망 즉시 다시 시작한다(진행은 멈추지 않지만 사망을 보여 주지 못한다).
            RequireTimeline(timelines, ActionKeys.Death, $"{where}: 시간표에", errors);

            foreach (SkillEntry skill in skills.Entries)
            {
                if (skill?.data == null) continue;
                RequireTimeline(timelines, skill.data.AnimationTrigger, $"{where}: 스킬 {skill.data.Id}({skill.data.SkillName})의 행동 키가 시간표에", errors);
            }
        }
    }

    // 스킬 이펙트 프리팹의 파티클은 로컬 시뮬레이션 공간이어야 한다. 원점 재설정 때 CombatEffectManager가 트랜스폼만
    // 옮기므로, 월드 공간 파티클은 날아가던 입자가 제자리에 남아 튄다(docs/COMBAT_ARCHITECTURE.md 9-3).
    private static void ValidateSkillEffects(SkillDatabase skills, List<string> errors)
    {
        foreach (SkillEntry entry in skills.Entries)
        {
            if (entry?.data == null) continue;
            RequireLocalParticles(entry.castVfxPrefab, $"[GameData] 스킬 {entry.data.Id}({entry.data.SkillName})의 시전 이펙트", errors);
            RequireLocalParticles(entry.hitVfxPrefab, $"[GameData] 스킬 {entry.data.Id}({entry.data.SkillName})의 타격 이펙트", errors);
        }
    }

    private static void RequireLocalParticles(GameObject prefab, string context, List<string> errors)
    {
        if (prefab == null) return;
        foreach (ParticleSystem ps in prefab.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps.main.simulationSpace == ParticleSystemSimulationSpace.World)
                errors.Add($"{context}({prefab.name}/{ps.name}): 파티클이 월드 시뮬레이션 공간입니다. 로컬(Local)로 바꾸세요.");
        }
    }

    private static void RequireTimeline(ActionTimelineSet timelines, string key, string context, List<string> errors)
    {
        if (string.IsNullOrEmpty(key) || !timelines.TryGet(key, out ActionTimeline timeline))
        {
            errors.Add($"{context} '{key}' 행동이 없습니다({timelines.name}).");
            return;
        }
        if (!timeline.IsValid) errors.Add($"{context} '{key}' 행동이 잘못됐습니다({timelines.name}): {timeline.ValidationError}");
    }
}
