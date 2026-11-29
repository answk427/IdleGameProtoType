using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

public sealed class ShopTabArgs : IWindowArgs<ShopTabWindow> { }

// 상점 탭의 View(docs/SERVER_DESIGN.md 8-9): 보석 수, 연결 상태, 무료 보석 버튼, 뽑기 버튼(표의 행마다), 확률.
// 무엇을 보일지는 ShopTabPresenter가 정한다. 상품 버튼은 productItemPrefab으로 만든다(표에 행을 더하면 버튼이 생긴다).
// 프리팹 루트는 HUD의 탭 내용 영역(화면 아래 10.5~35%)에 맞춘다.
public sealed class ShopTabWindow : UIWindow<ShopTabArgs>, IShopTabView
{
    [Header("머리")]
    [SerializeField] private TextMeshProUGUI gemsText;
    [SerializeField] private TextMeshProUGUI connectionText;

    [Header("무료 보석")]
    [SerializeField] private UIButton freeGemButton;
    [SerializeField] private TextMeshProUGUI freeGemLabel;

    [Header("뽑기 상품")]
    [SerializeField] private Transform productContent;
    [SerializeField] private ShopProductItem productItemPrefab;

    [Header("확률")]
    [SerializeField] private TextMeshProUGUI oddsText;

    private readonly Dictionary<int, ShopProductItem> productItems = new Dictionary<int, ShopProductItem>();
    private readonly StringBuilder oddsBuilder = new StringBuilder();

    public override WindowOptions Options => WindowOptions.Tab;

    public event Action FreeGemTapped;
    public event Action<int> ProductTapped;

    protected override void OnInitialize()
    {
        if (freeGemButton != null) freeGemButton.onClick.AddListener(() => FreeGemTapped?.Invoke());
    }

    public void SetGems(string text)
    {
        if (gemsText != null) gemsText.text = text;
    }

    public void SetConnection(string text)
    {
        if (connectionText != null) connectionText.text = text;
    }

    public void SetFreeGem(string label, bool available)
    {
        if (freeGemLabel != null) freeGemLabel.text = label;
        if (freeGemButton != null) freeGemButton.Available = available; // 모양만 불가: 누르면 이유가 나온다
    }

    // 창 인스턴스는 다시 열 때 재사용된다. 상품 버튼은 처음 한 번만 만든다(같은 표).
    public void SetProducts(IReadOnlyList<ShopProductRow> products)
    {
        foreach (ShopProductRow row in products)
        {
            if (!productItems.TryGetValue(row.ProductId, out ShopProductItem item))
            {
                item = Instantiate(productItemPrefab, productContent);
                int id = row.ProductId;
                item.Bind(() => ProductTapped?.Invoke(id));
                productItems.Add(row.ProductId, item);
            }
            item.Show(row.Name, row.Cost);
        }
    }

    public void SetProductAvailable(int productId, bool available)
    {
        if (productItems.TryGetValue(productId, out ShopProductItem item)) item.SetAvailable(available);
    }

    public void SetOdds(string title, IReadOnlyList<GachaOddsRow> odds)
    {
        if (oddsText == null) return;

        oddsBuilder.Clear().Append(title).Append('\n');
        foreach (GachaOddsRow row in odds)
        {
            oddsBuilder.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(Settings.Style.GradeColor(row.Grade))).Append('>')
                .Append(row.Name).Append("</color>  ").Append(row.Percent).Append('\n');
        }
        oddsText.text = oddsBuilder.ToString();
    }
}
