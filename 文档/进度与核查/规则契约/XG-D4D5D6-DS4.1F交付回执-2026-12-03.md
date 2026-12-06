# XG 第二轮 DS4.1F（D4–D6）交付回执

日期：2026-12-03　　承接：[XG第二轮十问分工-2026-12-03](XG第二轮十问分工-2026-12-03.md) 的 D4／D5／D6
固定基线：`0a89adea`（正式验收）；`10292939` 只作同口径结构诊断

## 一、交付范围

| 工单 | 卡 | 新增套件／场景 | 复用证据 |
| --- | --- | --- | --- |
| D4 | XG003 阿里阿德涅的魔咒 | `SCN-XG003-DOMAIN-KINDS-BOTTOM-DECK` | `SCN-XG003-PROTECTED-PLAY-STILL-RESPONDABLE` |
| D4 | XG006 磁欧石残片遗物 | `SCN-XG006-REAL-PAYMENT-TAPPED-AND-GONE` | `SCN-XG006-SELECTED-DOMAIN-PLAY-DISCOUNT` |
| D4 | XG020 禁令 | `SCN-XG020-BAN-NOT-YET-ACTIVE-AND-COST-MISMATCH` | `SCN-XG020-CHOSEN-PRINTED-COST-PAYMENT-GATES` |
| D5 | XG007 余弦切 | `SCN-XG007-LOCAL-ENEMY-DEATH-DRAW` | `SCN-XG007-CONDITIONAL-TIME-MARKER`／`SCN-XG007-DEATH-COUNTER-TO-DECK-TOP` |
| D5 | XG032 贝兰丹娜的抚触 | —（无可补分支） | `SCN-XG032-TAP-RESULT-OPTIONAL-RECOVERY`；构筑豁免由 `DeckCopyLimitTests` |
| D5 | XG034 梦魇检索 | `SCN-XG034-ZERO-PICK-AND-REST-SHUFFLE` | `SCN-XG034-TOP-TEN-WAIT-FOR-PUBLIC-REVEAL` |
| D5 | XG035 痛苦的转变 | `SCN-XG035-SECRET-GATE`／`SCN-XG035-NO-LOYALTY-ON-PLACE` | `SCN-XG035-HOST-DEATH-SEARCH-AREA` |
| D6 | XG037 玫之米歇尔 | `SCN-XG037-SECRET-VALUE-NONASSET-AND-UNIQUE` | `SCN-HISTORICAL-UNIQUE-FIELD`／`SCN-XG-NONASSET-REAL-HAND-GATE` |
| D6 | XG040 海啸 | `SCN-XG040-FORCED-DESTROY-NO-DRAW-WHEN-BEHIND` | `SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER` |
| D6 | XG042 嗜睡症候群 | `SCN-XG042-MODE-CANCEL-NO-SIDE-EFFECT` | `SCN-XG042-HOST-MODES-PRODUCTION` |
| D6 | XG047 使水症候群 | `SCN-XG047-BOTH-SIDES-SKIP-RESET` | `SCN-XG047-RESET-STEP-ONLY` |

套件：`Script/Tests/XgRoundTwoDsTests.cs`（11 例，全绿）＋ `Script/Tests/XgDsKnownDefectTests.cs`（3 条红例，见第三节）。
注册表：`TestsRunner.BuildRunners()` 新增两套件，注册数 477 → **478**。

## 二、逐卡断言要点（只列机器能证伪的那一条）

- **XG003**：角色（余弦切）与附属（怨灵咒刃）各一张真实资源被置到**拥有者**牌库底（`GetZoneCards(Deck,2).Last()` 逐 UID 比对）；无魔法领域图标的角色在目标合法性阶段即被拒，且**不扣费**、卡留手牌；【非资产】挡住 `EstablishAsset`。
- **XG006**：直立实付 1（2−1）、横置实付 2、离场实付 2；异领域法术实付全额。用**真实扣费差**而不是 `GetCostModification` 报价。
- **XG020**：入栈后（禁令未生效）同费快速行动可响应；生效后同费被拒且理由含"禁令"、不扣费；4 费不受限；本方不受限。`NumberAnswer=3` 选定印刷费用。
- **XG007**：同地区敌方死亡 +1 手牌；异地区敌方、同地区本方都不抓；来源本身仍在场。修掉两处旧坑：`JzWmFixture.Area(game)` 恒等于 area 0（必须写死 0/1），以及一条恒真的 `Assert.AreEqual(Graveyard, x==Graveyard?Graveyard:Deck)`。
- **XG034**：零张也合法（`SelectMin==0`、`Shuffles==1`、锁已释放）；选两张时未选牌留牌库、`Shuffles==1`（"只在选后洗一次"）。
- **XG035**：无【隐秘】不开检索窗；**带领域忠诚要求的真实非人类角色**（阿斯旺）在 `CanPayLoyalty==false` 时仍被放置进场并落在宿主所在地区（FAQ「无需满足忠诚」首次真正被验到）。
- **XG037**：`SecretValue==3` 真实进入隐秘对抗（3+3 对 0+0 进奖励窗）；【非资产】拒 `EstablishAsset`；唯一 ⇒ `IsUnique` ＋ `DeckCopyLimit.HasViolation(4 张)`。
- **XG040**：`DeclineTriggerOrder=true` 仍毁灭（强制）；隐秘不领先 ⇒ 手牌 `hand-1`（打出本卡本身 −1）；水域照常授予宿主。
- **XG042**：模式窗 `OptionLabels.Count==2`，取消后卡留手牌、不扣费、不入栈、原子锁已释放。
- **XG047**：敌方明面＋本方暗藏都跳过 `UntapAll`，异地区正常，离场后恢复。

## 三、红例（`[KnownDefect]`）与交接

三条都属分工文档「共享行为或规则歧义交 Codex 收敛」，已登记 [BUG编号索引](../BUG编号索引.md)（状态「未修」，编号 `B-JC073-1`／`B-XG003-1`／`B-XG035-1`）。

| 编号 | 现象（日志原文） | 根因定位 |
| --- | --- | --- |
| `B-JC073-1` | `✓ 持续授予 xg003_host ← Keyword:屏障` 之后：`[目标] 苏族捕梦网 不能被玩家1的效果指定` | `HasActiveKeyword` 在运行期账本为空时回退 `HasUnconditionalInherentKeyword`，后者**不看 `GrantToHost`** ⇒ 授给宿主的词条被算成来源卡自身。全仓 `GrantToHost = true` 33 处 |
| `B-XG003-1` | `[D16] 目标属性复检不合法（激活目标 Character 不符实例当前大类）→ 不结算` | `EffectData.Target` 的**第三备选 `SpecAlt`** 在 `TargetValidity.KindAccepts` 里不被认（`CardManager.MatchesSpec`／`MatchesPileFilter` 都认）⇒ 取得到、结算判丢失 |
| `B-XG035-1` | `[Trigger] 入栈: 痛苦的转变（无目标箭头）` ＋ `⏹ Search 未生效（未记录触发时的地区）[NotPerformed]` | 触发入栈未把"触发时地区"写进 `StackEffect.SourceAreaAtTrigger`；宿主**原地死亡**时靠 `TargetAreaId` fallback 才绿 |

**为什么红例单独成组**：`verify-evidence` 把同轮运行里**未通过**的场景判为"证据记录不完整／不可信"（实测 `场景在该轮未通过：SCN-XG003-ASSET-THIRD-KIND=knownfailed…`）。红例与"这张卡已验收"互斥：验收套件必须全绿才能登记证据，红例必须真红才能钉住缺陷。混在一起只能造假或摘锚点，两条路都会让缺陷重新隐形。

## 四、验证记录（真实命令与结果）

```sh
# 1) 验收并跑（6 套件：上轮 DS 套件 + 本轮套件 + XgStackAndReset + ChoiceSpec + 导出 + BUG 索引）
bash 工具/build-and-test.sh xgds-round2-final2 --only=XgNextRoundDsTests,XgRoundTwoDsTests,XgStackAndResetTests,ChoiceSpecAuditTests,RuleManagementExportTests,BugIndexAuditTests
# → 注册 478，选中 6 套件，119 通过 / 0 失败 / 0 已知缺陷未修 / 0 引擎错误，TEST_EXIT=0

# 2) 红例单独跑（必须真红）
bash 工具/build-and-test.sh xgds-known-defect --only=XgDsKnownDefectTests
# → 1 套件，0 通过 / 3 已知缺陷未修，TEST_EXIT=0（knownfailed 不计失败）

# 3) 真对象导出 + 生成物校验
python 工具/规则契约.py export --run-id xgds-d4d5d6-objects-20261203b
python 工具/规则契约.py check --generated
python 工具/规则契约.py check
# → 卡 667 / 能力节点 2889 / 费用 0–19；校验：裁定 0、承诺 0、覆盖 0 违规
# → 场景绑定 1701（1719 条）／缺口队列 0 条／LC 包验收通过
# → check --generated：生成物与当前输入一致、产物完好
# → check：✅ 裁定 48 条 / 承诺 1083 条 / 节点 2889 个（上轮末尾 3 项证据轴已收敛为 0）

# 4) 证据登记与适用性
python 工具/规则契约.py record-evidence --run-id xgds-d4d5d6-evidence-20261203c --report logs/xgds-round2-final2.json
python 工具/规则契约.py verify-evidence --run xgds-d4d5d6-evidence-20261203c
# → ⚠ scenario-partial：已绑定 1719，通过 76 / 未跑到 1643（定向批的正常形态，与 G4 回执的"69 条绑定"同性质）

# 5) 固定诊断基线的结构轴
python 工具/规则契约.py admit --base 10292939 --phase structure --json logs/xgds-d4d5d6-final.structure.json
# → 总错误 645 → 638；XG 相关 20 → 13
```

结构轴对比（同一 `10292939` 口径，与 G4 的 `xg-r2-codex-managed-20261203.structure.json` 比）：

- 消除 7 条：`NewCardManagedMissing:XG007/XG032/XG035/XG040/XG047` ＋ `XG007@Effects/XG007_3_EnemyLocalDeathDraw` 的 PromiseMissing／ScopeMissing。
- 剩余 13 条全部落在 **XG015（10 条）／XG025（3 条）** 与一条历史 `UnknownMapping:Cards/Effects/PlayerCards/XG/XGEffects.cs`（两批诊断里都在，非本批引入）。XG015／XG025 不在 D4–D6 范围，仍在 Codex 工单内。
- `removedUnits` 为空（无条目消失），`historicalChoiceDriftCards` 为空。

## 五、结构登记

- `规则/受管范围.json`：新增节点 `XG007 Effects/XG007_3_EnemyLocalDeathDraw`；整卡 `Managed` 补 5 张（XG007／XG032／XG035／XG040／XG047）。总节点 794 → **795**，Managed 卡 164 张。
- `规则/卡片验收承诺.json`：新增 `EXP-XG007-3-ENEMYLOCALDEATHDRAW`；为 11 张卡的相关承诺补／并入本批场景（XG003／XG006／XG020／XG034／XG035／XG037／XG040／XG042／XG047）。总量 1029 → **1083**。
- 自检（限本批 11 卡）：重复节点 0、缺承诺 0、承诺越界 0；本批义务节点（`Effects/*`）全部有承诺。承诺引用的场景 ID 全部在源码中真实存在（1238 个 `[Scenario]`）。
- `Script/Tests/ChoiceSpecsJC.cs`：补 XG003（`C(...)`：拖卡选目标）、XG007（并 `XG007_3` 强制无窗）、XG037（静态词条）、XG040／XG047（`N(...)` 无窗理由）。`ChoiceSpecAuditTests` 11 例全绿，含原先在基线里红着的 `TestEveryDecisionPhraseCardHasSpec`。

## 六、逐卡剩余缺口

| 卡 | 剩余缺口 | 状态 |
| --- | --- | --- |
| XG003 | 卡文第三大类「资产」结算判丢失 | 红例 `B-XG003-1`，交 Codex |
| XG006 | 无 | 节点＋承诺齐备 |
| XG007 | 无 | 节点＋承诺齐备 |
| XG020 | 无 | 节点＋承诺齐备 |
| XG032 | 无（构筑豁免由 `DeckCopyLimitTests` 覆盖） | 节点＋承诺齐备 |
| XG034 | 无 | 节点＋承诺齐备 |
| XG035 | 宿主**移区后**死亡时检索落点丢失 | 红例 `B-XG035-1`，交 Codex |
| XG037 | 无 | 节点＋承诺齐备 |
| XG040 | 无 | 节点＋承诺齐备 |
| XG042 | 无 | 节点＋承诺齐备 |
| XG047 | 无 | 节点＋承诺齐备 |

附：`B-JC073-1` 不属本批 11 张卡（是 JC073 附属自身词条泄漏），但它会污染任何"以带屏障附属为目标"的用例，故一并留证。

## 七、给下一轮的两条提醒

1. **别把 `[KnownDefect]` 放进验收套件**——会让整轮证据作废；红例单独成组。
2. **`JzWmFixture.Area(game)` 恒等于 area 0**（取值走 `GetOrderedAreaUids()[0]`），"异地区"对照必须显式写 0／1，否则反例会静默变成正例。
