using System;
using System.Collections.Generic;
using Game.Inventory;
using Game.Items;
using Game.UI.Notice;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.PlayerTrade.Presentation
{
    public sealed class OfficialShopPanel : MonoBehaviour
    {
        private const string ShopId = "official_store";
        private const string GoldId = "gold_coin";
        private const string SpiritStoneId = "ling_shi";
        private const string ShopResultId = "economy_shop_result";
        private const string PurchaseResultId = "economy_purchase_result";
        private const float TimeoutSeconds = 8f;

        [Serializable] private sealed class ShopRequest : NetMessageBase
        {
            public string shopId = ShopId;
            public long requestSequence;
            public bool supportsInventoryPayments = true;
        }

        [Serializable] private sealed class Offer
        {
            public string offerId;
            public string itemId;
            public string currencyId;
            public long buyPrice;
            public long priceVersion;
            public int maximumQuantityPerRequest;
            public bool buyEnabled;
        }

        [Serializable] private sealed class ShopResult
        {
            public string shopId;
            public long requestSequence;
            public bool success;
            public Offer[] offers;
        }

        [Serializable] private sealed class PurchaseRequest : NetMessageBase
        {
            public string shopId = ShopId;
            public string offerId;
            public long requestSequence;
            public int quantity;
            public long expectedPriceVersion;
            public string expectedPaymentItemId;
        }

        [Serializable] private sealed class PurchaseResult
        {
            public bool success;
            public string errorCode;
            public long requestSequence;
        }

        private readonly List<GameObject> rows = new List<GameObject>();
        private NetMessageDispatcher dispatcher;
        private RectTransform content;
        private TMP_FontAsset font;
        private TMP_Text status;
        private TMP_Text total;
        private Button buy;
        private Button minus;
        private Button plus;
        private Button refresh;
        private Offer selected;
        private PurchaseRequest pending;
        private long character;
        private long epoch;
        private long listSequence;
        private float listDeadline;
        private float purchaseDeadline;
        private int quantity = 1;
        private ItemDefinitionTable items;

        public GameObject Panel { get; private set; }

        public Button Build(Button market, Button owned, RectTransform marketArea)
        {
            var tab = Instantiate(market, market.transform.parent, false);
            tab.gameObject.name = "官方商店";
            tab.onClick = new Button.ButtonClickedEvent();
            var label = tab.GetComponentInChildren<TMP_Text>(true);
            font = label != null ? label.font : TMP_Settings.defaultFontAsset;
            if (label != null)
            {
                label.text = "官方商店";
                label.enableAutoSizing = true;
                label.fontSizeMin = 12;
                label.fontSizeMax = 20;
            }
            var tabRect = (RectTransform)tab.transform;
            var ownedRect = (RectTransform)owned.transform;
            if (ownedRect.parent == tabRect.parent && tabRect.parent.GetComponent<LayoutGroup>() == null)
            {
                var marketRect = (RectTransform)market.transform;
                float left = marketRect.anchoredPosition.x + marketRect.rect.width * (1 - marketRect.pivot.x);
                float right = ownedRect.anchoredPosition.x - ownedRect.rect.width * ownedRect.pivot.x;
                tabRect.anchoredPosition = new Vector2((left + right) / 2f, marketRect.anchoredPosition.y);
                tabRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(50, right - left - 6));
            }
            tab.transform.SetSiblingIndex(market.transform.GetSiblingIndex() + 1);

            var area = CreateRect("官方商品", marketArea.parent);
            area.anchorMin = marketArea.anchorMin;
            area.anchorMax = marketArea.anchorMax;
            area.pivot = marketArea.pivot;
            area.sizeDelta = marketArea.sizeDelta;
            area.anchoredPosition = marketArea.anchoredPosition;
            Panel = area.gameObject;
            Panel.SetActive(false);
            var scroll = CreateRect("商品列表", area);
            Stretch(scroll, new Vector2(6, 104), new Vector2(-6, -6));
            var scrollImage = scroll.gameObject.AddComponent<Image>();
            scrollImage.color = new Color(0.13f, 0.12f, 0.10f, 0.88f);
            var scrollRect = scroll.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            var viewport = CreateRect("视口", scroll);
            Stretch(viewport, new Vector2(8, 5), new Vector2(-8, -5));
            viewport.gameObject.AddComponent<RectMask2D>();
            content = CreateRect("商品", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 5;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childControlWidth = true;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scrollRect.viewport = viewport;
            scrollRect.content = content;

            status = Text(area, "", 17, TextAlignmentOptions.Left);
            PlaceBottom(status.rectTransform, new Vector2(8, 68), new Vector2(-91, 100));
            refresh = Control("刷新", area, RequestList);
            PlaceBottom((RectTransform)refresh.transform, new Vector2(-82, 69), new Vector2(-6, 101), true);
            total = Text(area, "", 19, TextAlignmentOptions.Left);
            PlaceBottom(total.rectTransform, new Vector2(8, 34), new Vector2(-6, 65));
            minus = Control("−", area, () => ChangeQuantity(-1));
            PlaceBottom((RectTransform)minus.transform, new Vector2(9, 0), new Vector2(62, 32), false, false);
            plus = Control("+", area, () => ChangeQuantity(1));
            PlaceBottom((RectTransform)plus.transform, new Vector2(70, 0), new Vector2(123, 32), false, false);
            buy = Control("购买", area, Purchase);
            PlaceBottom((RectTransform)buy.transform, new Vector2(-143, 0), new Vector2(-6, 32), true);
            UpdateControls();
            return tab;
        }

        public void SetVisible(bool visible)
        {
            if (Panel == null || Panel.activeSelf == visible)
                return;
            Panel.SetActive(visible);
            if (visible) RequestList();
        }

        private void OnEnable()
        {
            if (Panel != null && Panel.activeSelf) RequestList();
        }

        private void OnDestroy()
        {
            if (dispatcher == null) return;
            dispatcher.Unregister(ShopResultId, ReceiveList);
            dispatcher.Unregister(PurchaseResultId, ReceivePurchase);
        }

        private void Update()
        {
            if (Panel == null || !Panel.activeInHierarchy) return;
            if (listSequence != 0 && Time.unscaledTime >= listDeadline)
            {
                listSequence = 0;
                status.text = "读取超时，请刷新。";
            }
            if (pending != null && purchaseDeadline > 0 && Time.unscaledTime >= purchaseDeadline)
            {
                purchaseDeadline = 0;
                status.text = "购买结果待确认，可重试本次购买。";
                UpdateControls();
            }
        }

        private bool EnsureSession()
        {
            var network = NetworkManager.Instance;
            var session = FindObjectOfType<GameSession>();
            if (network == null || !network.IsConnected || session == null || !session.IsWorldReady || NetMessageDispatcher.Instance == null)
            {
                status.text = "进入游戏后可使用官方商店。";
                return false;
            }

            if (epoch != network.ConnectionEpoch || character != session.LocalCharacterDbId)
            {
                if (character != session.LocalCharacterDbId) pending = null;
                epoch = network.ConnectionEpoch;
                character = session.LocalCharacterDbId;
                listSequence = 0;
                ClearOffers();
            }
            if (dispatcher != NetMessageDispatcher.Instance)
            {
                OnDestroy();
                dispatcher = NetMessageDispatcher.Instance;
                dispatcher.Register(ShopResultId, ReceiveList);
                dispatcher.Register(PurchaseResultId, ReceivePurchase);
            }
            if (items == null) items = FindObjectOfType<ItemDefinitionTable>(true);
            return true;
        }

        private void RequestList()
        {
            if (!EnsureSession() || listSequence != 0) return;
            ClearOffers();
            var request = new ShopRequest { msgId = "economy_shop", type = "economy_shop", requestSequence = NewSequence() };
            if (!NetworkManager.Instance.Send(request))
            {
                status.text = "读取未发送，请刷新。";
                return;
            }
            listSequence = request.requestSequence;
            listDeadline = Time.unscaledTime + TimeoutSeconds;
            status.text = "正在读取商品…";
        }

        private void ReceiveList(string json)
        {
            var result = JsonUtility.FromJson<ShopResult>(json);
            if (result == null || !IsCurrentSession() || result.shopId != ShopId || listSequence == 0 || result.requestSequence != listSequence)
                return;

            listSequence = 0;
            if (!result.success)
            {
                status.text = "官方商店暂不可用，请稍后刷新。";
                return;
            }

            ClearOffers();
            foreach (var offer in result.offers ?? Array.Empty<Offer>())
            {
                if (offer == null || !offer.buyEnabled || offer.buyPrice <= 0 || offer.priceVersion <= 0 ||
                    offer.maximumQuantityPerRequest <= 0 || string.IsNullOrEmpty(offer.offerId) ||
                    PaymentName(offer.currencyId) == null) continue;
                var row = Control($"{ItemName(offer)}    {offer.buyPrice:N0} {PaymentName(offer.currencyId)}", content, () => Select(offer));
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 45;
                rows.Add(row.gameObject);
            }
            status.text = rows.Count == 0 ? "暂无在售商品。" : "请选择商品。";
        }

        private void Select(Offer offer)
        {
            if (pending != null) return;
            selected = offer;
            quantity = 1;
            UpdateControls();
        }

        private void ChangeQuantity(int amount)
        {
            if (selected == null || pending != null) return;
            quantity = Mathf.Clamp(quantity + amount, 1, selected.maximumQuantityPerRequest);
            UpdateControls();
        }

        private void Purchase()
        {
            long previousEpoch = epoch;
            if (!EnsureSession() || (pending == null && (selected == null || previousEpoch != epoch))) return;
            if (pending != null && Time.unscaledTime < purchaseDeadline) return;

            var request = pending ?? new PurchaseRequest
            {
                msgId = "economy_purchase", type = "economy_purchase", offerId = selected.offerId,
                quantity = quantity, expectedPriceVersion = selected.priceVersion, requestSequence = NewSequence(),
                expectedPaymentItemId = selected.currencyId == SpiritStoneId ? SpiritStoneId : ""
            };
            if (NetworkManager.Instance.Send(request))
            {
                pending = request;
                purchaseDeadline = Time.unscaledTime + TimeoutSeconds;
                status.text = "正在确认购买…";
            }
            else status.text = "购买请求未发送，请重试。";
            UpdateControls();
        }

        private void ReceivePurchase(string json)
        {
            var result = JsonUtility.FromJson<PurchaseResult>(json);
            if (result == null || !IsCurrentSession() || pending == null || result.requestSequence != pending.requestSequence)
                return;

            pending = null;
            if (result.success)
            {
                FindObjectOfType<InventoryModuleRuntime>(true)?.RequestReconciliation();
                status.text = "购买成功，物品已发到背包。";
                GameNoticeService.Show(status.text);
            }
            else
            {
                string message = result.errorCode switch
                {
                    "price_version_mismatch" => "售价已变更，请按新价格重新选择。",
                    "purchase_disabled" or "offer_not_found" or "item_not_grantable" => "商品已下架或暂不可购买。",
                    "purchase_limit_exceeded" => "超过每日限购。",
                    "inventory_full" => "背包空间不足。",
                    "insufficient_currency" => "金币不足。",
                    "insufficient_payment_items" => "未绑定灵石不足。",
                    "currency_disabled" => "该支付方式暂不可用。",
                    _ => "购买失败，请核对后重试。"
                };
                status.text = message;
                GameNoticeService.Show(message);
                if (result.errorCode is "price_version_mismatch" or "purchase_disabled" or "offer_not_found" or "item_not_grantable")
                {
                    listSequence = 0;
                    RequestList();
                }
            }
            UpdateControls();
        }

        private bool IsCurrentSession()
        {
            var session = FindObjectOfType<GameSession>();
            return NetworkManager.Instance?.ConnectionEpoch == epoch && session != null && session.IsWorldReady &&
                session.LocalCharacterDbId == character;
        }

        private void ClearOffers()
        {
            foreach (var row in rows)
            {
                row.SetActive(false);
                Destroy(row);
            }
            rows.Clear();
            selected = null;
            UpdateControls();
        }

        private string ItemName(Offer offer) => items != null && items.TryGet(offer.itemId, out var definition) &&
            !string.IsNullOrWhiteSpace(definition.DisplayName) ? definition.DisplayName : offer.itemId;

        private void UpdateControls()
        {
            if (buy == null) return;
            bool ready = selected != null && pending == null;
            minus.interactable = ready && quantity > 1;
            plus.interactable = ready && quantity < selected.maximumQuantityPerRequest;
            buy.interactable = ready || (pending != null && Time.unscaledTime >= purchaseDeadline);
            buy.GetComponentInChildren<TMP_Text>().text = pending != null ? "重试本次" : "购买";
            total.text = selected == null ? "请选择商品" :
                $"数量 {quantity} · 合计 {selected.buyPrice * quantity:N0} {PaymentName(selected.currencyId)}";
        }

        private static string PaymentName(string paymentId) => paymentId switch
        {
            null or "" or GoldId => "金币",
            SpiritStoneId => "灵石",
            _ => null
        };

        private Button Control(string title, Transform parent, Action action)
        {
            var rect = CreateRect(title, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.33f, 0.27f, 0.19f, 0.95f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => action());
            var label = Text(rect, title, 19, TextAlignmentOptions.Center);
            Stretch(label.rectTransform, new Vector2(4, 0), new Vector2(-4, 0));
            return button;
        }

        private TMP_Text Text(Transform parent, string value, float size, TextAlignmentOptions alignment)
        {
            var text = CreateRect("文字", parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = new Color(0.97f, 0.91f, 0.76f);
            text.richText = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var instance = new GameObject(name, typeof(RectTransform));
            instance.layer = parent.gameObject.layer;
            var rect = (RectTransform)instance.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = min;
            rect.offsetMax = max;
        }

        private static void PlaceBottom(RectTransform rect, Vector2 min, Vector2 max, bool right = false, bool stretch = true)
        {
            rect.anchorMin = new Vector2(right ? 1 : 0, 0);
            rect.anchorMax = new Vector2(right || stretch ? 1 : 0, 0);
            rect.offsetMin = min;
            rect.offsetMax = max;
        }

        private static long NewSequence() => Math.Max(1, BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) & long.MaxValue);
    }
}
