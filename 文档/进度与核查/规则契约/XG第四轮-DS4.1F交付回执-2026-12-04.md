# XG 第四轮 DS4.1F 交付回执

日期：2026-12-04　　承接：[XG第四轮十问实施与核查-2026-12-04](XG第四轮十问实施与核查-2026-12-04.md) 的四项工单；
同时回应 [XG第三轮DS交付独立复核-2026-12-04](XG第三轮DS交付独立复核-2026-12-04.md) 的 **V01／V02**。

## 一、四项交付

| 工单 | 落点 | 可审核场景 | 结果 |
| --- | --- | --- | --- |
| XG039 低费不消费（V01） | `XgRoundThreeDsTests.cs`：`SCN-XG039-FILTER-AND-RECOVERY` 重写；新增 `SCN-XG039-FREE-PLAY-CONSUMES-AND-RECOVERS` | `SCN-XG039-FILTER-AND-RECOVERY`／`SCN-XG039-FREE-PLAY-CONSUMES-AND-RECOVERS`／`SCN-XG039-FIRST-QUALIFIED-PLAY-CONSUMES-AT-ZERO` | 绿 |
| XG018／043 客户端发起（V02） | `GuiInputSmokeTests.cs`：`SCN-XG018-NETWORK-ASSET-CHARACTER-PLAY`、`SCN-XG043-NETWORK-HAND-PLAYER-CHOICE` | 同上 ＋ `SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY` | 绿 |
| XG025／043 联机绑定 | `规则/卡片验收承诺.json` | `SCN-XG025-NETWORK-SEALED-BADGE-ACTIVATION`／`SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY` | 绿 |
| 台账对账 | `工具/台账对账.py` ＋ [XG台账对账-2026-12-04](XG台账对账-2026-12-04.md) | — | 见第四节 |

### 1. XG039：低费不消费真的能证明了（V01）

V01 指出旧用例「3 费 → **免费** 6 费 → 下一张全额」的问题是：**3 费即使误消费资格，免费那张仍然成功、下一张仍然全额**，两次断言都过得去。现在拆成两条互不掩盖的场景：

- `SCN-XG039-FILTER-AND-RECOVERY`（证明**低费不消费**）：正常打出 3 费真实卡（`XG043_anyemimou`，实付 **3**）⇒ **紧接着正常付费**打印刷 6 费牌（`WM006_alansituomanv30`）必须实付 **4**；如果 3 费那张误消费了首次资格，这一步只能是 6，测试立刻红。
- 同一条场景继续验**共享计数**：随后用**另一条支付通道**（付费现身，同一个 6 费牌的暗藏副本）实付 **6** ⇒ 资格已被上一步的「打出」用掉，两条通道确实共用一份计数。
- `SCN-XG039-FREE-PLAY-CONSUMES-AND-RECOVERS`（证明**免费也消费**且**次回合恢复**）：免费打出 6 费 ⇒ 同回合后续 6 费全额 **6**；`NextTurn()` 之后又是第一张 ⇒ 实付 **4**。
- 「其他减费**降到零**仍消费」保留在 `XgStackAndResetTests.SCN-XG039-FIRST-QUALIFIED-PLAY-CONSUMES-AT-ZERO`（`freePlay` 与 `ApplyCostModification` 两条各跑一次），本轮已把它加进 `EXP-XG039-FIRST-BIG-DISCOUNT` 的 `requiredScenarios`，不再是"回执里口头提到"的孤儿证据。

### 2. XG018／XG043：从客户端入口发起（V02）

两条都走**客户端生产出口**，不是服务端直接 `PlayCard`：

**`SCN-XG018-NETWORK-ASSET-CHARACTER-PLAY`**
1. 真实资产区卡浮层：`SimulatePileMemberActivatedForTest(monk)` → `AssetGestureChoiceWindow` 可见 → 点「从资产区打出」按钮；
2. 断言手势窗关闭、`TargetSelectionWindow` 打开、`ActivationTargetSelectionActiveForTest` 为真（资产角色打出直接进选地区）；
3. **实点地区**：先 `AreaSlotForTest(area).IsTargetSelectable` 与 `CurbHitProbeForTest(center) == area` 双探针，再 `GuiInputDriver.Click`；
4. 断言入栈、**实付 3**（`GetTemporaryMana`：原 8 ＋ 自动横置 1 − 3 = 6，绕开"资产区那张自己也算费用来源"）、角色落到所选地区、**双方秘社各 +1【暴露】**。

**`SCN-XG043-NETWORK-HAND-PLAYER-CHOICE`**（同一张卡连跑三次）
1. 真实手牌拖拽 `TryDragHandCardOnce(spell, area)` ⇒ 服务端下发 `SelectPlayer` 窗，`OptionPlayerIds == {1,2}`；
2. 此时断言**费用未扣、堆叠为空**（选目标玩家是提出的第一部分，未提交前不落地）；
3. 三次分别选：**放弃** ⇒ 牌在手、费用原样、堆叠空、原子锁已释放；**选自己（1）**；**选对手（2）**；
4. 选中后断言 `StackManager.Top.TargetPlayerId == picked`、实付 **3**；推进结算后 `SelectHandCard` 窗**只发给被选座位**（另一席 `PeekPendingRequest(3-picked)` 为 null），两轮各弃一张，事务牌入墓；
5. 保密另有一条 `SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY`：对侧快照里目标手牌全是占位（无实名 UID）。

## 二、XG025 注入处理器的覆盖边界

XG025 的两席用例用 `ArenaOl` 的两个 `internal` 测试注入口，**只替代两跳几何**，其余全真实：

| 环节 | 走什么 |
| --- | --- |
| 徽章面板成员集合、封印区判定、`HasCharacterSealScopedActivation`（只认"宿主是正面在场角色"） | **真实** |
| 可发动能力收集 → `LegalityProjection` 逐座位投影（拥有方有、对手无） | **真实** |
| 取目标态、合法目标集合（只含相邻地区敌方角色） | **真实** |
| 上行 `ActivateAbility(源, 能力, 目标, requesterId)` → 服务端接管 → 代价 → 入栈 → 结算 → 落点 | **真实** |
| ①「鼠标悬停封印徽章 → 开角标面板」 | **注入**（headless 下 `GetGlobalMousePosition()` 恒 (0,0)，悬停浮层不可注入） |
| ②「场上点选激活目标的几何命中」 | **注入**（`SimulateActivationTargetPickedForTest` 直调 `OnActivationTargetPicked`） |

**仍未覆盖、待真机手测**：真实鼠标悬停展开角标面板、双击判定、目标瞄准点击；以及**双方让过优先权的 UI**——用例里堆叠推进走的是 `ResolveStackTop`，不是两席真实点「让过」。

## 三、验证记录（真实命令与结果）

```sh
# 1) XG 全部套件（含两条新联机场景）
bash 工具/build-and-test.sh xg-r5-verify --only=Xg
# → 14 套件 / 180 通过 / 0 失败 / 0 引擎错误 / 198 472 ms / TEST_EXIT=0

# 2) 整包及交叉回归（本轮验收面）
bash 工具/build-and-test.sh xg-r5-pack --only=Xg,PlanAdvanceTests,WmPlanAdvanceTimingTests,CqNp68Tests,ChoiceSpecAuditTests,Sys03GrantTests,P5VictoryAndUniqueTests,GuiInputSmokeTests
# → 21 套件 / 302 通过 / 0 失败 / 0 引擎错误 / 513 190 ms / 漂移 0 / TEST_EXIT=0

# 3) 承诺引用的跨包关键词族（补齐 4 条 KWFAM 场景）
bash 工具/build-and-test.sh xg-r5-kwfam --only=Sys05KeywordFamilyTests
# → 1 套件 / 8 通过 / 1 失败 / TEST_EXIT=1
#   唯一失败＝Test族_传闻只认手牌牌库进墓地（SCN-KWFAM-FAMOUS），属 D01 工单，与本包承诺无关；
#   本包引用的 SCN-KWFAM-{SPIRIT,CONFUSION,NONASSET,PUBLIC} 四条全绿
```

契约门禁见第五节。

## 四、台账对账

**方法**（不靠人肉记忆，链路可复跑）：`python 工具/台账对账.py --pkg=XG --report=logs/xg-r5-pack.json,logs/xg-r5-kwfam.json --write`

```
.tres 卡面（台账「效果」列逐句抄自它）
   ↓  导出：python 工具/规则契约.py export
生成/card-abilities.json 的义务节点（ability／mode／cardRule，排除印刷值 Cards/Cost）
   ↓  绑定
规则/卡片验收承诺.json 的 requiredScenarios
   ↓  实测
logs/xg-r5-pack.json ＋ logs/xg-r5-kwfam.json 的 per-case scenarios + status
```

台账行与节点的桥用的是**同一句卡文**（`EffectData.CardText` ↔ 台账「效果」列），不用序号猜；`EffectData` 没写 `CardText` 的 30 个节点退回按序号对，并在表里标为弱证据。

**结论（XG 包）**

| 指标 | 值 |
| --- | ---: |
| 台账行（效果条目） | 135 |
| 未收口行（⬜／🟡／⛔） | 92 |
| 义务节点（能力／模式／卡级规则） | 141 |
| 无承诺的义务节点 | **0** |
| 承诺引用源码里不存在的场景 | **0** |
| 承诺（节点级）／其中引用场景**全部**跑绿 | **141／141** |
| 结论为「可收口候选」的卡 | **38** |
| 已收口（无未收口行）的卡 | 10 |

- **XG009 误分类已纠正**：`在本次隐秘对抗后…置于你的牌库顶` 从 `➖ 非效果` 改回 `🟡 已接线`，绑 `SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION`（实测绿）。注意这条场景**同时**覆盖 `XG009_1_SearchCosineAfterDuel` 与 `XG009_2_DestroyMageOrNonhuman` 两个节点——按《测试规范》"同卡任一场景通过不能替代逐能力核对"，人工标 ✅ 时仍需分别比对两句卡文。
- **XG046 三行**：地区结附、双方行动、胜者触发从 `⬜ 未开始` 更正为 `🟡 已接线`；「强制触发」以 `.tres` 与 `Forced=true` 为准（台账上一行末尾的那个词不另立枪）。
- 本表**不代填状态**：只给「有节点＋有承诺＋有实测绿场景」的可收口候选，`✅ 已核查` 仍需人工比对卡面语义。

**切分待人工（不判违规，只列出来）**

- 台账行对不上任何节点 **10 行**：`XG005-2`／`XG012-1`／`XG024-1`／`XG035-1`／`XG040-1`／`XG044-1`／`XG045-1`／`XG046-1` 的「[前缀] 结附于…」，`XG041-1` 的「额外费用」，`XG044-3` 的「可视同角色般被分配战斗伤害」。前八条是**前缀行**：`.tres` 里它们有独立句子，但生产侧由共享规则（结附合法性／额外费用）消费，没有独立 `EffectId`。
- 节点找不到对应台账行 **18 个**：`UniqueField` 12 个（台账通常写在卡名或 [前缀] 行，没单列）、`XG021` 的 `Cards/SecretPlan`、`XG011_3/4`（同一行的被出/被刺二、三档）、`XG042_2_ChooseAttachmentHosts` 及其两个模式节点。

这两类要人工决定"归到哪一行"，脚本不替它选。

## 五、门禁与生成物

```sh
python 工具/规则契约.py export --run-id xg-r5-20261204
python 工具/规则契约.py check
python 工具/规则契约.py check --generated
python 工具/规则契约.py graph
python 工具/规则契约.py verify-evidence --run xg-r5-20261204
```

（结果见下方交付说明，本表随命令实际输出填写。）

| 命令 | 结果 |
| --- | --- |
| `export --run-id xg-r5-20261204` | 卡 667 / 节点 2889 / 失败 0 / 费用 0–19；场景绑定 **1749**（1767 条）／缺口 0／LC 包验收通过；✅ 裁定 48 / 承诺 **1088** / 节点 2889 |
| `check` | ✅ 同上（无新增违规） |
| `check --generated` | ✅ 生成物与当前输入一致、产物完好（无陈旧／无手改） |
| `graph` | ✅ 契约 14 / 映射 83 / 类型 1769 / 解析失败 0 |
| `record-evidence --run-id xg-r5-evidence-20261204` | 已登记（2 套件／19 用例／运行清单 `logs/xg-r5-evidence.run.json`） |
| `verify-evidence --run xg-r5-evidence-20261204` | ⚠ **scenario-partial**：绑定 1767，通过 20 / 未跑到 1747 —— 定向批的正常形态，**不构成全库验收** |

定向证据命令：

```sh
bash 工具/build-and-test.sh xg-r5-evidence --only=XgRoundThreeDsTests,XgRoundThreeGuiTests
# → 2 套件 / 19 通过 / 0 失败 / 0 引擎错误 / 33 738 ms / TEST_EXIT=0
```

## 六、仍待

| 项 | 状态 |
| --- | --- |
| 台账 92 行的人工 ✅ | 证据已齐（逐卡明细在 [台账对账](XG台账对账-2026-12-04.md)），但按台账纪律只能人工填 |
| 切分待人工 10 行／18 节点 | 需要人工决定归属，脚本不猜 |
| `SCN-KWFAM-FAMOUS` 传闻族 | D01 工单，仍红，不属本包 |
| 真机鼠标 | XG025 悬停展开／双击／目标瞄准、XG018 资产浮层真实悬停，均待真机手测 |
| 全量回归 | 本轮未跑（并行改动仍在同一棵树）；按 `TEST_TIMEOUT=2700` 安排 |
