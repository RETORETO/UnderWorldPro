# WM 第三轮 DS4.1F 实施回执（2026-12-02）

本轮按 [分工](WM第三轮十问复核与分工-2026-12-02.md) 推进 DS4.1F 名下四件：WP02（与 Codex 分工，本轮只收口）、WP03 四条边界补证、WP04 台账按卡文复核。WP01／WP02 共享落点与 WP05 归 Codex，已完成部分见 [Codex 回执](WM第三轮Codex实施回执-2026-12-02.md)。

用户 2026-12-02 追加口径：**断线重连部分延缓制作**，已做的逻辑完成收口、留下注释、不阻塞后续；远程报错（`JZFeedback20261123Tests.TestRF02`）尝试复现已不成立可无视。

## 一、结论总表

| 工单 | 状态 | 关键产出 |
| --- | --- | --- |
| WP02 · WM084 重连可见与一次收尾 | **延缓（已收口，不阻塞）** | 保留既有 2 例；接手说明写进类头（四条缺口／现成路径／坑），零共享引擎改动 |
| WP03 · WM012／051／085／086 边界补证 | **完成** | 四条具名场景全绿：`SCN-WM012-DECLINE-ENTER-TRIGGER`、`SCN-WM051-CANDIDATE-GESTURE-AND-CANCEL`、`SCN-WM085-ZERO-HIT-SHUFFLES-ONCE`、`SCN-WM086-STALE-WINDOW-HOST-LEFT` |
| WP04 · 台账按卡文复核并修正索引 | **完成（口径轴）** | 26 条补具名指针 ＋ 9 条补方法名 ＋ 3 处旧口径订正 ＋ 表头重算；机械复核 0 坏引用 |
| WP05 · 冻结版本／远程全量／登记 | 归 Codex | 本回执只交输入与证据 |

## 二、WP02 · WM084 重连（延缓，只做收口）

按用户口径**不动已做逻辑**，只在 `Script/Tests/Wm084ReconnectTests.cs` 类头补"接手前先读这段"，写清三件事：

1. **已覆盖 2 例**：`SCN-WM084-EACH-PLAYER-RECONNECT-SEAT2`／`SEAT1`（各席作答时断线、重连后同 `RequestId` 续答、结算收尾恰好一次）。
2. **尚未覆盖的 4 条**（分工原文口径）：① 一席在**真实选择目标阶段**失联；② 跨实际淡出时间后双方看到同一结算条目／本体仍在堆叠／原子锁保持；③ 重连后比较候选与版本；④ 收尾断言 `TailRuns == 1` 与只进墓一次、重复回包不再迁区。
3. **走通的现成路径**（避免接手人重新踩）：`StartRig`／`PrepareMatch` 建房→入座→交卡组→`StartMatch` 全生产链路；`Lobby.OnSessionLeft` 触发掉线；同名新会话 `JoinRoom` 走 `ReconnectToSeat`；`WaitFirstAskedSeat` 现取席位（**"第一席"是询问顺序不是座位号**）；资产区落点必须查 `GetZoneCards(CardZone.AssetZone, seat)`（`MoveToAsset` 内部 `TransferOwnership`）。

不阻塞的理由：WP02 的服务端落点缺陷已由 Codex 的 `ZoneDestinationController` 收口（`MoveToZone` 结算控制者优先），重连侧只消费快照与 `RequestId` 复用，**没有待改的共享引擎点**；剩下的四条都是纯验收用例，随时可在不改生产代码的前提下补。

## 三、WP03 · 四条边界补证

四条都是"原用例只走了顺利路径"的补面，断言口径取自卡文与十问，不取自现有实现。

| 卡 | 用例（`Scenario`） | 证到什么 |
| --- | --- | --- |
| WM012 | `TestWM012_主动放弃进场触发则不入栈也不授予屏障`<br>`SCN-WM012-DECLINE-ENTER-TRIGGER` | 普通触发 `Forced=false`，排序窗**真的会问**；放弃 ⇒ 0 条入堆叠、目标无屏障；真实走到 `EndPassTurn` 换回合后依然无屏障（放弃不留待兑现授予） |
| WM051 | `TestWM051_手势候选只含费用在限内且取消不扣费不入栈`<br>`SCN-WM051-CANDIDATE-GESTURE-AND-CANCEL` | 真卡布景（`BQ032_yanhuisiyi` 费用 3＝X／`BH011_kuimilingnengzhe` 费用 4＞X／`JC020_yinbidefeidao` 费用 2 附属）：超出 X 的落点**不上行**且弹卡面网格窗；窗内候选＝角色＋附属、不含超上限那张；点「取消」⇒ 费用／临时费／手牌／堆叠／原子锁／上行次数全不变；重来一次窗内点角色并确认 ⇒ 入堆叠、双方让过后封印在玩家2 秘社 |
| WM085 | `TestWM085_额外费用四选与结算期检索窗连续应答` ＋ `TestWM085_零命中时不下发检索窗且仍恰好洗一次`<br>`SCN-WM085-ZERO-HIT-SHUFFLES-ONCE` | 装 `CountingRandomSource` 数真实 `Shuffle` 调用：有命中＝取牌后**恰好 1 次**；无命中＝不下发检索窗、仍**恰好 1 次**、事务进墓地、堆叠复原、无残留请求 |
| WM086 | `TestWM086_选择窗开着时唯一超能力者离场则旧窗打出无副作用`<br>`SCN-WM086-STALE-WINDOW-HOST-LEFT` | 二选一窗打开后让唯一超能力者离场并推快照（先断言投影已撤权），再按旧窗「从资产区打出」⇒ 未横置、临时费与可用费不变、卡仍在 `AssetZone`、堆叠不变、未开取目标窗、`PendingCount(1)==0` |

配套的**桩改动**（`Script/Tests/JCTestStubs.cs`）：`AutoAnswerGateway` 与 `PendingGateway` 各加 `DeclineTriggerOrder`。原因值得记一笔——**"放弃触发"的正确回包是 `Cancelled = true`**，空 `SelectedIndices` 会被引擎读成"未指定顺序 ⇒ 全部入栈"（`RunTriggerPhaseAsync` 的兼容分支），首版就是这么红的。

## 四、WP04 · 台账按卡文复核

改的是 `文档/进度与核查/效果台账/玩家卡-WM.md`，三类：

1. **补指针**：26 条缺具名场景／标注阻断的行全部补上具名 `Suite.Method` 或具名 `SCN-` 号，每条加 `【WP04·2026-12-02】` 说明"这一段证到什么"；另有 9 条只有套件名的（WM013-2／WM024-2／WM029-2／WM029-3／WM041-3／WM050-3／WM061-2／WM068-2／WM077-3）与 WM085-1 补齐。
2. **订正旧口径**（三处都是"备注与卡文／代码相反"）：
   - `WM002-3`：旧备注写「强制」是反的（`Forced=false`，十问 §6.4 默认可放弃）；放弃路径无本卡具名用例，由同段逻辑的 `TestWM012_主动放弃进场触发则不入栈也不授予屏障` 覆盖。
   - `WM040-3`：旧备注写"全清对手标志"的布景已过期；现布景是对手 4 枚（3＋1）／双方暴露 2＋1 ⇒ X＝3＜4，遏制窗按 2＋1 真实分配，另有零移除反例。
   - `WM051-2`：旧「暂无独立用例」过期，补服务端正式打出 ＋ 客户端手势候选／取消两条；仍缺"结附宿主已离场时封印如何收口"⇒ 保留 🟡。
3. **表头重算**：按表体实数写 100 张／277 条／➖16、⬜0、🟡124、✅137、⛔0，并写明"🟡 仍是 🟡——补具名用例不等于人工核对卡面语义"。

机械复核结果：具名方法 107、具名场景 17、只有套件名 0、无指针 0、**坏引用 0**（台账引用的每个方法真实存在、类名与顶层类一致、每个 `SCN-` 都有真实用例）。

另补一条**只做断言不改行为**的缺口：`TestWM085_真实额外费用不允许漏选且四张先牺牲再检索` 开头加 `Assert.AreEqual(3, Load("WM085").SecretValue)`——原来这一行台账没有任何断言，谁把「隐秘：+3」改成 2 都不会红。

## 五、验证

| 日志 | 内容 | 结果 |
| --- | --- | --- |
| `logs/wp03-d.json` | `WmCardTextGapTests`（含 WM012 放弃反例） | 1 套件 / **51 通过 / 0 失败** |
| `logs/wp03-l.json` | WM051 手势窗（4 套件，`--only=TestWM051`） | **161 通过 / 0 失败** |
| `logs/wp03-m.json` | WM085 命中 ＋ 零命中（3 套件） | **69 通过 / 0 失败** |
| `logs/wp03-n.json` | WM086 五例（5 套件，`--only=TestWM086`） | **180 通过 / 0 失败** |
| `logs/wp04-a.json` | `EffectLedgerAuditTests`（台账门禁） | **6 通过 / 0 失败** |
| `logs/wp04-b.json` | WP03＋WP04 组合回归 | 13 套件 / **307 通过 / 0 失败**，引擎错误 0，漂移 0 |
| `logs/wp04-jzfb.json` | 远程报错复现尝试：`JZFeedback20261123Tests` | **11 通过 / 0 失败**（未复现） |
| `logs/wp04-icons3.json` | 环境修复验证：`DeckFilterIconsTests` | **9 通过 / 0 失败** |
| `logs/wp04-shard1b.json` | 分片 `--shard=1/4` | 116 套件 / **1154 通过 / 0 失败**，引擎错误 0，漂移 0 |

`ChoiceWindowContractsTests`（窗口生命周期契约）在 `wp04-b` 批内已通过，本轮未单独重跑。

## 六、两条环境发现（给 WP05 远程全量参考）

1. **陈旧 `.ctex` 不会被 `--import` 自愈**。分片 `wp04-shard1` 的唯一失败是 `DeckFilterIconsTests.TestOnlyOrganizationIconIsInverted`："猎魔人亮度仅 47.9"。定位＝`.godot/imported/liemoren.webp-*.ctex` 的 `source_md5` 与工程内源文件不一致（缓存来自 `.workbuddy/tmp/icons_backup/` 里的旧深色图，实测亮度正好 47.9；工程白图 md5 `aadb72ea…`、亮度 239.6），而 ctex 仍能打开 ⇒ `--import` 判"无需重建"，测试照旧读旧图。处置：`touch` 源文件后重跑 `--import`，`wp04-icons3` 9/9 立绿，`.import` 连带产生的 uid 变更已 `git checkout` 还原，`git status` 干净。
   - 时序说明：该缓存污染当日下午已做过一次 35 个 ctex 的强制重导（见当日工作日志 15:22），而 `wp04-shard1` 是在修复前启动的进程，所以仍读到旧图；重跑分片 `wp04-shard1b` 全绿即为对照。
   - 影响面：只影响"资源内容换了、路径没换"的本地态，**不是代码缺陷**，远程全量不会因它变红。
   - 建议（留给工具所有者）：`build-and-test.sh` 现在只 grep `Unable to open file: …ctex`，抓不到"能打开但是旧图"。可在 import 前比对 `.godot/imported/*.md5` 与源文件 md5，不一致就 `touch` 对应源文件。这条不属于本轮 WP 范围，未动工具。
2. **远程 `JZFeedback20261123Tests.TestRF02_血祭支付期三笔死亡只开一个排序窗` 的 `CardManager.GetInstance` 空键崩溃本地无法复现**：单套件 11/11 全绿（`logs/wp04-jzfb.json`），分片 1/4 亦全绿。按用户"已修复或无法复现可无视"处理，未改该用例。

## 七、状态与下一步

- 改动**留在工作区，未提交**；本批未跑整包全量（远程全量属 WP05）。
- 冻结输入待 Codex 执行 WP05：`wp04-b`（13 套件）＋ `wp04-shard1b`（1/4 分片）＋ 四条新场景承诺。
- 新增 `Scenario` 已随用例登记，承诺表与「受管范围」是否需要补录，按 WP05 的结构门禁结果定。
