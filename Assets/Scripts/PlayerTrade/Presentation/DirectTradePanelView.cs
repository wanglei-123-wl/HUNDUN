using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.PlayerTrade.Presentation
{
    [DisallowMultipleComponent]
    public sealed class DirectTradePanelView : MonoBehaviour
    {
        private enum Page { Closed, Role, Waiting, Incoming, Offer, Result }

        [SerializeField] private Button inspectionEntry;
        [SerializeField] private GameObject background;
        [SerializeField] private TMP_Text heading;
        [SerializeField] private GameObject rolePage;
        [SerializeField] private GameObject waitingPage;
        [SerializeField] private TMP_Text waitingText;
        [SerializeField] private GameObject incomingPage;
        [SerializeField] private TMP_Text incomingText;
        [SerializeField] private GameObject offerPage;
        [SerializeField] private TMP_Text perspective;
        [SerializeField] private TMP_Text parties;
        [SerializeField] private PlayerTradeSellDropTarget itemDropTarget;
        [SerializeField] private Image itemIcon;
        [SerializeField] private TMP_Text itemInitial;
        [SerializeField] private TMP_Text itemName;
        [SerializeField] private TMP_Text itemQuantity;
        [SerializeField] private Button removeItem;
        [SerializeField] private Button sampleItem;
        [SerializeField] private TMP_InputField buyerPrice;
        [SerializeField] private TMP_Text sellerPrice;
        [SerializeField] private TMP_Text localStatus;
        [SerializeField] private TMP_Text otherStatus;
        [SerializeField] private TMP_Text offerHint;
        [SerializeField] private Button confirm;
        [SerializeField] private TMP_Text confirmLabel;
        [SerializeField] private Button previewOtherConfirm;
        [SerializeField] private TMP_Text previewOtherConfirmLabel;
        [SerializeField] private GameObject resultPage;
        [SerializeField] private TMP_Text resultText;

        private Page page;
        private string otherName;
        private bool initiatorIsBuyer;
        private bool previewAsOther;
        private bool openedFromIncoming;
        private bool buyerConfirmed;
        private bool sellerConfirmed;
        private string offeredItem;
        private Sprite offeredIcon;
        private string priceText = "";

        private bool LocalIsBuyer => previewAsOther != initiatorIsBuyer;
        private bool HasItem => !string.IsNullOrEmpty(offeredItem);
        private bool CanConfirm => HasItem && ReadPrice(out _);

        private void Awake()
        {
            itemDropTarget.SetDropHandler(source =>
            {
                if (page == Page.Offer && !LocalIsBuyer && !string.IsNullOrWhiteSpace(source.DisplayName))
                    DisplayItem(source.DisplayName, source.ItemIcon != null ? source.ItemIcon.sprite : null);
            });
            Show(Page.Closed);
        }

        private void OnEnable()
        {
            if (inspectionEntry != null) inspectionEntry.onClick.AddListener(OpenFromInspection);
            buyerPrice.onValueChanged.AddListener(EditPrice);
        }

        private void OnDisable()
        {
            if (inspectionEntry != null) inspectionEntry.onClick.RemoveListener(OpenFromInspection);
            if (buyerPrice != null) buyerPrice.onValueChanged.RemoveListener(EditPrice);
            if (background != null) Show(Page.Closed);
        }

        private void OpenFromInspection()
        {
            TargetInspectionPanelToggle.ReadSelection(out var target, out _);
            if (target.EntityType == "player" && target.IsValid
                && target.TargetTransform.TryGetComponent(out RemotePlayerSync player))
                OpenRoleSelection(player.DisplayName);
        }

        [ContextMenu("预览交易界面")]
        private void PreviewFromInspector()
        {
            if (Application.isPlaying) OpenRoleSelection("清风");
        }

        private void OpenRoleSelection(string nickname)
        {
            if (page != Page.Closed && page != Page.Result) return;
            otherName = string.IsNullOrWhiteSpace(nickname) ? "对方玩家" : nickname;
            Show(Page.Role);
        }

        public void ChooseBuy() => ChooseRole(true);
        public void ChooseSell() => ChooseRole(false);
        public void PreviewIncomingBuy() => PreviewIncomingInvite(true);
        public void PreviewIncomingSell() => PreviewIncomingInvite(false);

        private void ChooseRole(bool buy)
        {
            if (page != Page.Role) return;
            initiatorIsBuyer = buy;
            previewAsOther = false;
            openedFromIncoming = false;
            waitingText.text = buy ? $"等待 {otherName} 接受求购邀请" : $"等待 {otherName} 接受出售邀请";
            Show(Page.Waiting);
        }

        private void PreviewIncomingInvite(bool senderBuys)
        {
            if (page != Page.Role) return;
            initiatorIsBuyer = senderBuys;
            previewAsOther = true;
            openedFromIncoming = true;
            incomingText.text = senderBuys
                ? $"{otherName} 想向你购买物品\n接受后，由你放入物品"
                : $"{otherName} 想向你出售物品\n接受后，由你填写价格";
            Show(Page.Incoming);
        }

        public void AcceptInvite()
        {
            if (page != Page.Waiting && page != Page.Incoming) return;
            offeredItem = null;
            offeredIcon = null;
            priceText = "";
            ResetConfirmation();
            Show(Page.Offer);
            RefreshOffer();
        }

        public void DeclineInvite()
        {
            if (page == Page.Waiting) ShowResult("对方已拒绝交易邀请");
            else if (page == Page.Incoming) ShowResult("你已拒绝交易邀请");
        }

        public void PreviewInviteTimeout()
        {
            if (page == Page.Waiting || page == Page.Incoming) ShowResult("交易邀请已过期");
        }

        public void CloseOrCancel()
        {
            if (page == Page.Waiting) ShowResult("交易邀请已撤回");
            else if (page == Page.Incoming) DeclineInvite();
            else if (page == Page.Offer) ShowResult("交易已取消");
            else Show(Page.Closed);
        }

        public void SwitchPreviewPerspective()
        {
            if (page != Page.Offer) return;
            previewAsOther = !previewAsOther;
            RefreshOffer();
        }

        public void PlaceSampleItem()
        {
            if (page == Page.Offer && !LocalIsBuyer) DisplayItem("赤霄剑", null);
        }

        public void RemoveItem()
        {
            if (page == Page.Offer && !LocalIsBuyer && HasItem) DisplayItem(null, null);
        }

        private void DisplayItem(string name, Sprite icon)
        {
            offeredItem = name;
            offeredIcon = icon;
            priceText = "";
            ResetConfirmation();
            RefreshOffer();
        }

        private void EditPrice(string value)
        {
            if (page != Page.Offer || !LocalIsBuyer || !HasItem || value == priceText) return;
            priceText = value;
            ResetConfirmation();
            RefreshOffer();
        }

        public void ToggleConfirmation() => ToggleConfirmationFor(LocalIsBuyer);
        public void PreviewToggleOtherConfirmation() => ToggleConfirmationFor(!LocalIsBuyer);

        private void ToggleConfirmationFor(bool buyer)
        {
            if (page != Page.Offer || !CanConfirm) return;
            if (buyer) buyerConfirmed = !buyerConfirmed;
            else sellerConfirmed = !sellerConfirmed;

            if (buyerConfirmed && sellerConfirmed && ReadPrice(out long price))
                ShowResult($"双方已确认\n{offeredItem} × 1   /   {FormatPrice(price)} 灵石");
            else RefreshOffer();
        }

        private void ResetConfirmation()
        {
            buyerConfirmed = false;
            sellerConfirmed = false;
        }

        private bool ReadPrice(out long price) =>
            long.TryParse(priceText, NumberStyles.None, CultureInfo.InvariantCulture, out price) && price > 0;

        private static string FormatPrice(long price) => price.ToString("N0", CultureInfo.InvariantCulture);

        private void RefreshOffer()
        {
            bool buyer = LocalIsBuyer;
            bool ownConfirmed = buyer ? buyerConfirmed : sellerConfirmed;
            bool peerConfirmed = buyer ? sellerConfirmed : buyerConfirmed;
            bool hasPrice = ReadPrice(out long price);
            bool otherPerspective = previewAsOther != openedFromIncoming;
            perspective.text = $"{(otherPerspective ? "对方视角" : "我的视角")} · {(buyer ? "买家" : "卖家")}";
            parties.text = otherPerspective ? "交易对象  本机玩家" : $"交易对象  {otherName}";
            itemIcon.sprite = offeredIcon;
            itemIcon.enabled = offeredIcon != null;
            itemInitial.text = HasItem && offeredIcon == null ? offeredItem.Substring(0, 1) : "";
            itemName.text = HasItem ? offeredItem : buyer ? "等待卖家放入物品" : "将背包物品拖到这里";
            itemQuantity.text = HasItem ? "数量 1" : "";
            removeItem.gameObject.SetActive(!buyer && HasItem);
            sampleItem.gameObject.SetActive(!buyer);
            buyerPrice.gameObject.SetActive(buyer);
            buyerPrice.interactable = HasItem;
            if (buyerPrice.text != priceText) buyerPrice.SetTextWithoutNotify(priceText);
            sellerPrice.gameObject.SetActive(!buyer);
            sellerPrice.text = hasPrice ? FormatPrice(price) : "等待买家报价";
            localStatus.text = ownConfirmed ? "我方 · 已确认" : "我方 · 待确认";
            otherStatus.text = peerConfirmed ? "对方 · 已确认" : "对方 · 待确认";
            confirm.interactable = CanConfirm;
            previewOtherConfirm.interactable = CanConfirm;
            confirmLabel.text = ownConfirmed ? "撤回确认" : "确认本次交易";
            previewOtherConfirmLabel.text = peerConfirmed ? "模拟对方撤回" : "模拟对方确认";
            offerHint.text = !HasItem ? "卖家放入物品后，买家可填写总价"
                : !hasPrice ? "请输入大于零的整数报价"
                : ownConfirmed ? "等待对方确认当前报价"
                : "双方确认当前物品和报价后结束";
        }

        private void ShowResult(string message)
        {
            resultText.text = message;
            Show(Page.Result);
        }

        private void Show(Page next)
        {
            page = next;
            background.SetActive(next != Page.Closed);
            rolePage.SetActive(next == Page.Role);
            waitingPage.SetActive(next == Page.Waiting);
            incomingPage.SetActive(next == Page.Incoming);
            offerPage.SetActive(next == Page.Offer);
            resultPage.SetActive(next == Page.Result);
            heading.text = next switch
            {
                Page.Role => $"与 {otherName} 交易",
                Page.Waiting => "等待交易回应",
                Page.Incoming => "收到交易邀请",
                Page.Result => "交易结果",
                _ => "玩家交易"
            };
        }
    }
}
