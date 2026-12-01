# 怪物探查面板

2026-12-01，配套 GameServer 的 [354 查询接口](../../../gameserver/docs/354-怪物详情查询与GM掉落说明.md)。

## 使用和显示

先用原有选中操作锁定一只存活怪物，再按「怪物探查」快捷键，默认 R；在设置中改键后沿用新键。再次按键关闭。文本输入、按键重绑、加载等原有 UI 输入屏障继续生效。没有已选怪物时只提示，不自动寻找附近怪物。

WorldShell 的 `探查面板` 挂载 `MonsterInspectionPanelToggle`，绑定如下：

| 位置 | 绑定节点 | 内容 |
| --- | --- | --- |
| 顶部 | 背景 / 怪物名称的主 TMP | 服务端返回的怪物名称；TMP SubMeshUI 是字形子节点 |
| 上方滚动区 | 探查面板滚动列表 / Viewport / Content / 属性 | 等级、物理攻击、物理防御、魔法攻击、魔法防御、攻击类型，共六行 |
| 下方滚动区 | 探查面板滚动列表 (1) / Viewport / Content / 掉落 | GM 填写的掉落名称和概率原文 |

不显示生命值、暴击率和暴击伤害。HP 与生命状态仅参与判断目标是否已死亡。所有服务端文字关闭 TMP richText，保留 GM 空格、百分号和换行；不解析类目、不计算实际概率。长文本竖向滚动，空说明显示「暂未填写掉落说明」。固定「属性：」「掉落：」标题和现有面板外观保留。

## 请求及生命周期

`MonsterInspectionMessages` 使用现有换行 JSON 连接和分发器，发送 `monster_inspect`、接收 `monster_inspect_result`。字段和错误码以 354 为准，不扩大状态帧或引入持续查询。

每次打开生成独立递增 `requestSequence`，绑定连接 `ConnectionEpoch`、服务器签发的 `sceneSessionId`、完整 `monsterInstanceId`、`spawnGeneration` 及本地选中修订。每秒最多发一次，等待五秒超时；关闭后仍保留冷却和编号，避免快速开关重用请求身份。

`MonsterSnapshotManager` 在应用权威实例数据时把生命代次绑定到 `MonsterNetworkView`；模型池重置时清除。原选中结构额外保存代次，本地取消并重选会推进修订。缺少可靠代次时请求原有怪物快照修复，并提示重新选中，不猜测代次。

目标死亡、离开视野、取消或切换选中、同 ID 重生、模型复用、断线和场景会话改变均使窗口失效。回包必须同时匹配当前连接、场景、选中、生命与请求号；过期、重复或关闭后的回复不能重开窗口。详情回包不写入 HP、战斗修订和怪物生命周期，不会复活实体或覆盖较新的战斗事件。每次重新打开才取新详情，窗口不持续刷新 GM 说明。

GM 实际掉落表与说明是两项配置：修改概率时需人工同步说明，并发布后等待 Gate 应用。客户端显示查询时 Gate 当前使用的说明，不能把 GM 草稿当作已生效配置。

## 验证

本地证据：`E:/gameserver/artifacts/unity-inspection-354/`。

- `Tests/MonsterInspectionSession.Tests.ps1`：44 项通过，覆盖六项格式、身份、冷却、超时、重复/旧回包、重生及原文边界。
- Unity 2022.3.62f1 实际编译、隔离场景 36 项检查通过；真实 Unity JSON 与本机隔离 Gate TCP 查询互通，核对四项攻防和多行掉落名称/概率。测试使用场景临时副本，不保存用户场景，结束后关闭并删除副本。
- 选中、连续普攻、攻击播放、怪物重生呈现、代次注册、战斗代次、SL002 状态、输入设置和 UI 输入屏障九组回归通过。选中测试保留锁定/攻击断言，旧「离线直接开窗」断言由查询状态和真实场景检查替代；部分源码片段夹具补充代次绑定接口。
- 另有三项既有测试失败并在 HEAD 复现：MonsterIdentity 缺少依赖 DTO、MonsterOverheadUiBinding 的 Canvas 射线断言、UiActionContinuity 的 KeyCode.R 桩缺项。未修改无关资源或放宽断言。
- 对照实施前备份，WorldShell 仅六个探查组件块改变；用户原有场景改动和男修士预制体保留。测试未进入真实账号、未部署云端；正式游戏中的鼠标选择、R 键及云端查询仍需联调验收。

编辑器菜单 `Tools / Tests / Monster Inspection Panel` 可运行真实场景绑定及布局检查。可选环境变量 `MONSTER_INSPECTION_TEST_PORT` 和 `MONSTER_INSPECTION_OUTPUT` 指定本机隔离 Gate 端口和证据目录；也支持显式写入 `Temp/MonsterInspectionSmokeRequest.json` 的 `{port,output}` 请求，在下一次脚本重载后只执行一次，不在正常编辑器更新中轮询。
