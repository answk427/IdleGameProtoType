using System;
using System.Collections.Generic;

// Presenter가 아는 상점 탭의 전부(docs/SERVER_DESIGN.md 8-9). 표시 문자열은 Presenter가 만들어서 넘긴다.
public interface IShopTabView
{
    event Action FreeGemTapped;
    event Action<int> ProductTapped; // 뽑기 상품 id

    void SetGems(string text);
    // 연결 상태 안내("연결 필요" 또는 빈 글).
    void SetConnection(string text);
    void SetFreeGem(string label, bool available);
    // 상품 버튼(뽑기 표의 행마다 하나). 한 번 만든다.
    void SetProducts(IReadOnlyList<ShopProductRow> products);
    void SetProductAvailable(int productId, bool available);
    // 확률(머리 글 + 장비별 %). 한 번 만든다.
    void SetOdds(string title, IReadOnlyList<GachaOddsRow> odds);
}

public readonly struct ShopProductRow
{
    public readonly int ProductId;
    public readonly string Name;
    public readonly string Cost;

    public ShopProductRow(int productId, string name, string cost)
    {
        ProductId = productId;
        Name = name;
        Cost = cost;
    }
}

public readonly struct GachaOddsRow
{
    public readonly string Name;
    public readonly EquipmentGrade Grade;
    public readonly string Percent;

    public GachaOddsRow(string name, EquipmentGrade grade, string percent)
    {
        Name = name;
        Grade = grade;
        Percent = percent;
    }
}
