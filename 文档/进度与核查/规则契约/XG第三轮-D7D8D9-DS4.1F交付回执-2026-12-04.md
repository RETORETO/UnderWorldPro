# XG 第三轮 DS4.1F（D7–D9）交付回执

日期：2026-12-04　　承接：[XG第三轮十问分工-2026-12-03](XG第三轮十问分工-2026-12-03.md) 的 D7a／D7b／D8／D9
范围：XG015 雾涌海怪、XG025 伥鬼、XG018 欧米伽小姐、XG043 暗夜密谋、XG039 驻唱歌手（5 张实卡）

## 一、交付范围

| 工单 | 卡 | 新增场景（本轮） | 复用证据 |
| --- | --- | --- | --- |
| D7a | XG015 雾涌海怪 | `SCN-XG015-FEE-BY-DESTROYED-AREAS`／`SCN-XG015-CONFUSION-LANDING-AND-EQUIP-REFUSED`／`SCN-XG015-REVEAL-DESTROYS-FINAL-AREA`＋`-EFFECT` | `SCN-XG015-WATER-FINAL-LAYER-SEVEN-ICONS`（`XgStackAndResetTests`，水域七类图标／同层顺序／最后扣创伤） |
| D7b | XG025 伥鬼 | `SCN-XG025-SPIRIT-PREVENTS-DAMAGE`／`SCN-XG025-ADJACENT-ENEMY-ONLY-AND-ONCE-PER-TURN`／`SCN-XG025-NETWORK-SEALED-BADGE-ACTIVATION`（GUI） | `SCN-XG025-DEATH-SEALS-LOCKED-GRAVE-CARD`／`SCN-XG025-SEALED-SOURCE-ADJACENT-ORIGIN`／`SCN-XG025-TURN-INSTANCE-LIMIT`（`XgStackAndResetTests`） |
| D8 | XG018 欧米伽小姐 | `SCN-XG018-ASSET-REAL-RENOWN-PLAY`／`SCN-XG018-ASSET-PERMISSION-SCOPE` | `SCN-XG018-ASSET-PLAY`（`Sys02NonHandPlayTests`）／`SCN-XG018-EXPOSED-BOTH-COUNCILS`（`XgSecondBatchTests`） |
| D8 | XG043 暗夜密谋 | `SCN-XG043-TARGET-PLAYER-SEATS`／`SCN-XG043-EXPOSED-BLOCKS-ASSET-AND-CANCEL`／`SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY`（GUI） | `SCN-XG043-DISCARD-TWO`（`XgSecondBatchTests`） |
| D9 | XG039 驻唱歌手 | `SCN-XG039-TWO-CHANNELS-SHARE-FIRST-QUALIFICATION`／`SCN-XG039-FILTER-AND-RECOVERY` | `SCN-XG039-FIRST-BIG-DISCOUNT`（`Sys06PrimitiveBatchBTests`）／`SCN-XG039-FIRST-QUALIFIED-PLAY-CONSUMES-AT-ZERO`（`XgStackAndResetTests`） |

- 套件：`Script/Tests/XgRoundThreeDsTests.cs`（11 例 / 12 场景）＋ `GuiInputSmokeTests.XgRoundThreeGuiTests`（2 例 / 2 场景，真实两席联机）。
- 注册表：`TestsRunner.BuildRunners()` 新增两套件，注册数 → **487**。
- **没有改生产结算逻辑**：本批的产品代码改动只有两个 GUI 测试注入口（见第三节）。D7–D9 报红的共享缺陷走的是已合入的 `299546bc`／`f0e0c29a`。

## 二、逐卡断言要点（只列机器能证伪的那一条）

- **XG015 动态减费**：0／1／2 个已毁灭地区 ⇒ 正面打出实付 **6／4／2**（读真实扣费差，不读报价字段）；同一批状态下的**付费现身恒 6**（`ExtraCost.AppliesOnCovert` 缺省 false）。
- **XG015 混乱**：真实 `PlayCard` 声明地区 A、随机源指到 B ⇒ 卡落在 B、**A 里不得留下这张卡**；装备类附属（隐的飞刀）被「不能被装备结附」拒绝且不扣费留手牌，非装备附属（毒血诅咒）仍可结附（`Param` 为空 ⇒ 只拦装备）。
- **XG015 现身毁灭**：付费现身与效果现身（`ActionVerb.Uncover` 真实执行器）各一次，落点都被混乱改判 ⇒ **毁灭最终地区**、起始地区不被毁灭。
- **XG025 灵体**：本地区对手领域图标 0 < 本方 1 ⇒ 伤害被防止且不判死；同地区敌方 1 个图标（相等）⇒ 照常落 2 点；**创伤不防**（1 点创伤照落）。
- **XG025 机动**：候选只含**相邻地区敌方角色**（同地区／本方／自身全不入）；发动后目标真的到**发动时**所在地区；同一回合第二次被拒且**不弹窗**（门禁在开窗前），换版／下一回合各自恢复（下一回合目标已给定 ⇒ 直接入栈）。
- **XG025 联机两席**：拥有方投影里「封印在**角色**上」的伥鬼可发动，**封印在秘社上**的不产生激活能力；对手席拿不到「可发动」；角标徽章双击 → 场上点选态只亮 1 个合法目标 → 上行 `ActivateAbility` 被服务端接受、目标真移动到发动时地区、来源仍在封印区。
- **XG018 资产区打出**：本方投影 `AssetPlayUids` 列出资产区里的真实声望角色、**对手投影不列**；实付印刷费用 3（用 `GetTemporaryMana` 读，避开"资产区卡自己也是费用来源"）；落点＝声明地区；**双方秘社各 +1【暴露】**。
- **XG018 许可边界**：资产区里的**非声望**角色不获许可（拒打、不扣费、留资产区）；来源离场 ⇒ `HasPlaySourcePermission` 立即为假、再次拒打。
- **XG043 分席**：目标玩家＝对手与自己各作正例；弃牌窗 `PlayerId` 恒为目标玩家、`Kind=SelectHandCard` **逐张问两次**；目标手牌恰好减 2、事务牌入墓。
- **XG043 边界**：有【暴露】⇒「非资产」成立、`EstablishAsset` 被拒，但**仍可依法打出**；弃牌窗**合法取消** ⇒ 一张不弃、事务牌照常结算入墓、堆叠清空。
- **XG043 联机保密**：P2 收到弃牌窗、P1 收不到；P1 那一席快照里 P2 的手牌全是占位（无实名 UID）；P2 真实弃两张后手牌基线 −2。
- **XG039 双通道**：顺序 A（先打出 4、再付费现身 6）与顺序 B（先现身 4、再打出 6）都验；印刷 3 费的牌**不消费**资格；**免费打出 6 费牌仍消费**；下一回合恢复（实付 4）。

## 三、共享消费者

| 文件 | 改动 | 影响面 |
| --- | --- | --- |
| `Script/UI/ArenaOl.cs` | 追加 `SimulateBadgeMemberActivatedForTest(uid)`、`SimulateActivationTargetPickedForTest(targetUid)` 两个 `internal` 测试注入口（生产不调） | 只替代 headless 下不可注入的两跳：①悬停命中胶囊→开角标面板；②场上点选激活目标的几何命中。面板成员集合、封印区判定、取目标态、上行意图全走原链路 |
| `Script/Tests/GuiInputSmokeTests.cs` | 新增嵌套类 `XgRoundThreeGuiTests` | 与 `XgRoundTwoGuiTests`／`WmFeedbackFollowupGuiTests` 同文件同层，无共享夹具改动 |
| `Script/Tests/TestsRunner.cs` | 注册两套件 | 注册数 487 |
| `规则/受管范围.json` | XG015 4 个节点（`Cards/ExtraCost`、`Effects/XG015_1_Confusion`、`Effects/XG015_2_NoEquipment`、`Effects/XG015_4_DestroyAreaOnReveal`）＋ XG025 1 个节点（`Effects/XG025_1_Spirit`）；两卡标 `Managed` | 节点 2889 不变（受管节点 +5） |
| `规则/卡片验收承诺.json` | 新增 `EXP-XG015-EXTRACOST-DESTROYED`（`cardRuleKey: "ExtraCost"`，**不带 `effectId`**）／`EXP-XG015-1-CONFUSION`／`EXP-XG015-2-NOEQUIPMENT`／`EXP-XG015-4-DESTROYAREAONREVEAL`／`EXP-XG025-1-SPIRIT`；给 4 条既有承诺补 `requiredScenarios` | 承诺 1083 → **1088** |

## 四、验证记录（真实命令与结果）

```sh
# 1) 先红：GUI 两席首跑（2 例全红，红点＝"服务端没接受意图"与"弃牌窗没到 P2"）
bash 工具/build-and-test.sh xg-r3-gui-3 --only=XgRoundThreeGuiTests
# → 1 套件，通过 0 / 失败 2，TEST_EXIT=1

# 2) 定位后第二轮（仍 1 红：手牌基线写死 4 张，真实对局 P2 还有发牌）
bash 工具/build-and-test.sh xg-r3-gui-4 --only=XgRoundThreeGuiTests
# → 通过 1 / 失败 1，TEST_EXIT=1

# 3) 转绿：GUI 两席
bash 工具/build-and-test.sh xg-r3-gui-5 --only=XgRoundThreeGuiTests
# → 1 套件，通过 2 / 失败 0，0 引擎错误，TEST_EXIT=0

# 4) 本批验收面（DS 11 例 ＋ GUI 2 例）
bash 工具/build-and-test.sh xg-r3-gui-2 --only=XgRoundThreeDsTests,GuiInputSmokeTests.XgRoundThreeGuiTests
# → DS 套件 11/11（`--only` 前缀不跨嵌套类，GUI 单独跑见第 3 条）

# 5) XG 影响面全量（14 套件）
bash 工具/build-and-test.sh xg-r3-all --only=Xg
# → 14 套件 / 174 通过 / 0 失败 / 0 崩溃 / 0 引擎错误 / 209 305 ms / TEST_EXIT=0

# 6) fast 档
bash 工具/build-and-test.sh xg-r3-fast --tier=fast
# → 26 套件 / 通过 210 / 失败 2，TEST_EXIT=1
#   既有红（非本批）：JCEffectSelfAuditTests／XQEffectSelfAuditTests 的 TestAudit_承诺落地清单
#   —— 承诺表关键字仍是旧调用串，与 `discountApplied:` 参数化（e4a39e4e）不同步

# 7) 真对象导出 ＋ 契约检查 ＋ 影响图
python 工具/规则契约.py export --run-id xg-r3-ds-20261204c
python 工具/规则契约.py verify-evidence --run xg-r3-ds-20261204c
python 工具/规则契约.py check
python 工具/规则契约.py graph
# → export：卡 667 / 节点 2889 / 失败 0；场景绑定 1743（1761 条）／缺口队列 0／LC 包验收通过
# → verify-evidence：✅ export-only（不构成卡片场景验收）
# → check：✅ 裁定 48 条 / 承诺 1088 条 / 节点 2889 个
# → graph：✅ 契约 14 / 映射 82 / 类型 1769 / 解析失败 0
```

## 五、本轮踩到的三个坑（写进下一轮提醒）

1. **两席都是真客户端时堆叠不会自己结算**。上行意图只把能力入栈（`⏳ 优先权归玩家1`），没人让过优先权 ⇒ 服务端永远不结算，表象是"服务端没接受意图"。GUI 用例必须显式推进结算链（`Invoke(game,"ResolveStackTop")`，弃牌窗要循环推进直到 `PeekPendingRequest` 出现）。**不要靠延长等待**。
2. **`GuiInputSmokeTests.cs` 用不了裸 `CardZone`**：该文件没有 `using Script.Enums;`，必须写 `Script.Enums.CardZone`，否则 CS0103。
3. **手牌基线要取在 `PlayCard` 之后、且用相对值**：目标是自己时本卡离手那 1 张不算弃牌；真实对局 P2 手里还有发牌的 6 张，写死"4 → 2"必红。

## 六、结构登记自检

- 限本批 5 张卡：重复节点 0、缺承诺 0、承诺越界 0；`Managed` 卡每个真实节点（含 `Cards/ExtraCost`）都有承诺。
- `Cards/ExtraCost` **只能写 `cardRuleKey`**，带 `effectId` 会让 export 直接失败（`Cards/*` 节点不是能力节点）。
- XG015／XG025 从 `Pending` 转 `Managed`：转之前先确认两个节点路径在 `coverage.json` 的 `nodes[].path` 里真实存在。

## 七、仍待查证／交回

| 项 | 状态 |
| --- | --- |
| 全量回归 | **本轮未跑**。工作区同时存在另一路的并行改动（选座等待／洗混表现／WM033·WM045 GUI），全量结果不能归因本批；建议在并行改动合入后按 `TEST_TIMEOUT=2700` 后台跑一次 |
| 契约证据轴 | 只做到 `export-only`；要构成"卡片场景验收"需在全量或定向跑后 `record-evidence` + `verify-evidence` |
| `TestAudit_承诺落地清单`（JC／XQ） | 既有红，属全量回归修复分工的 D03，不在本批 |
| XG015 退场/装备原语 | 本轮未报红（`Param` 为空只拦装备的分支已实测），若后续改动 `TargetValidity` 需重跑 `SCN-XG015-CONFUSION-LANDING-AND-EQUIP-REFUSED` |
