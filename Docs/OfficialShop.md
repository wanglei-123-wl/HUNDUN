# 官方商店

打开市场并选择「官方商店」。从商品列表选择物品、调整数量后点击购买。价格来自服务端，页面按报价显示金币或灵石的单价和合计。灵石支付从背包扣除未绑定的灵石，数量不足时显示「未绑定灵石不足」。

`OfficialShopPanel` 通过现有 `PlayerTradeTabController` 生成标签和列表，在查询和购买回包中匹配请求序号及当前角色连接。查店声明 `supportsInventoryPayments`。灵石购买用 `expectedPaymentItemId` 确认 `ling_shi`，两种支付均使用原报价版本。价格或支付方式变动，以及商品下架时，重新查询目录。超时可重试同一购买回执，成功后请求现有背包对账。服务端配置及接口见 [359](../../../gameserver/docs/359-GM官方商店.md)。
