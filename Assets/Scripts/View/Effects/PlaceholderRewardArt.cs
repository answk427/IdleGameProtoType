using UnityEngine;

// 보상 연출의 임시 그림(아트가 연결되기 전까지). 씬의 CombatEffectManager에 동전·상자 그림과 보상 드랍 프리팹이 연결되지 않았으면
// 이것으로 대신 그린다(선택 참조의 대체, 구조 점검 C8: 시작할 때 경고 한 줄로 알린다). 아트를 연결하면 쓰이지 않는다.
// 지금 씬은 셋 다 미연결이라 실제로 쓰이는 경로다(TODO "코드 품질"). 그림은 코드로 그린 픽셀이고 연출 규칙은 없다.
internal static class PlaceholderRewardArt
{
    // RewardDropEffect가 붙은 비활성 오브젝트(풀이 복제하는 원본). parent 밑에 숨겨 둔다.
    public static GameObject CreateDropPrefab(Transform parent)
    {
        var prefab = new GameObject("RewardDropEffect_RuntimePrefab");
        prefab.transform.SetParent(parent);
        prefab.AddComponent<SpriteRenderer>();
        prefab.AddComponent<RewardDropEffect>();
        prefab.SetActive(false);
        return prefab;
    }

    // 금색 원(가운데가 밝다).
    public static Sprite CreateCoin()
    {
        const int size = 32;
        Color baseColor = new Color(1f, 0.78f, 0.16f);
        Color highlightColor = new Color(1f, 0.95f, 0.45f);
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Default Coin Sprite", filterMode = FilterMode.Point };

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.42f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                if (distance > radius) texture.SetPixel(x, y, Color.clear);
                else texture.SetPixel(x, y, distance < radius * 0.62f ? highlightColor : baseColor);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    // 나무 상자(테두리, 뚜껑, 쇠띠, 자물쇠).
    public static Sprite CreateChest()
    {
        const int width = 36;
        const int height = 28;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "Default Chest Sprite", filterMode = FilterMode.Point };

        Color outline = new Color(0.22f, 0.12f, 0.05f);
        Color wood = new Color(0.62f, 0.32f, 0.12f);
        Color lid = new Color(0.8f, 0.45f, 0.16f);
        Color metal = new Color(1f, 0.82f, 0.22f);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool body = x >= 3 && x < width - 3 && y >= 5 && y < 20;
                bool top = x >= 5 && x < width - 5 && y >= 17 && y < 25;
                if (!body && !top)
                {
                    texture.SetPixel(x, y, Color.clear);
                    continue;
                }

                bool edge = x == 3 || x == width - 4 || y == 5 || y == 19 || y == 24;
                bool band = x >= 16 && x <= 19;
                bool lockPlate = x >= 15 && x <= 20 && y >= 9 && y <= 14;

                if (edge) texture.SetPixel(x, y, outline);
                else if (band || lockPlate) texture.SetPixel(x, y, metal);
                else texture.SetPixel(x, y, top && y > 19 ? lid : wood);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 32f);
    }
}
