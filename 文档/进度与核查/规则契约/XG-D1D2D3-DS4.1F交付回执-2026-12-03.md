# XG · D1／D2／D3 · DS4.1F 交付回执（2026-12-03）

依据 `XG下一轮十问分工-2026-12-03.md`（固定基线 `0a89adea`）。制作前已读《卡文落地十问》《测试规范》《新增工作接入门禁》，
下列所有断言口径取自卡文与这三份文档，不取自现有实现。

新增用例全部落在独立套件 `Script/Tests/XgNextRoundDsTests.cs`；共同的承诺、受管范围与 ChoiceSpec 只追加本批卡号的独立条目，
能复用现有登记位置的复用（XG022／XG038 的 `Cards/UniqueField` 沿用历史条目，只把本批场景并入其 `requiredScenarios`）。

## 一、结论总表

| 工单 | 卡 | 状态 | 场景 |
| --- | --- | --- | --- |
| D1 | XG009 | **完成** | `SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION` |
| D1 | XG010 | **完成** | `SCN-XG010-TWO-ACTIVATIONS-HOSTS-AND-NAMES` |
| D1 | XG012 | **完成** | `SCN-XG012-HOST-GRANTS-AND-REATTACH` |
| D2 | XG014 | **完成** | `SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER` |
| D2 | XG017 | **完成** | `SCN-XG017-PUBLIC-RENOWN-AURA-AND-PLAN-ADVANCE` |
| D2 | XG022 | **完成** | `SCN-XG022-SLOW-SECRET-FAMOUS-AND-NAMED-SEARCH` |
| D3 | XG026 | **完成** | `SCN-XG026-GUARD-WHITE-STAR-AND-SACRIFICE-BARRIER` |
| D3 | XG028 | **完成** | `SCN-XG028-PREP-MILL-GRAVE-PICK-AND-UNTAP` |
| D3 | XG038 | **完成** | `SCN-XG038-SECRET-WITHDRAW-NO-EQUIP-AND-ENTER-DUEL` |
| D3 | XG045 | **完成** | `SCN-XG045-RENOWN-MODES-ATTACH-SIDE-AND-TAP-COST` |

10 张卡在 `规则/受管范围.json` 均登记 `Managed`，38 个节点各有且仅有一条承诺。
`accept-work --base 0a89adea` 仍被**基线自身**的红挡住（见 §五），与本批代码无关。

## 二、用例与覆盖点

十问口径统一为：**真实资源**（真 `.tres` 卡 + 真随机源 + 真洗牌器）／**选择窗口**（`PendingGateway` 抓真实
`ChoiceRequest` 并逐项断言候选与 `RequestKind`）／**生产入口**（`PlayCard` / `ActivateAbilityWithChoicesAsync` /
`DoPrepare` / `DiscardCards` / `MoveToCard`，不直调结算函数）／**正反例成对**。

| 卡 | 真实资源 | 生产入口与选择窗口 | 正例 / 反例 | 关键断言 |
| --- | --- | --- | --- | --- |
| XG009 | `XG009_disiqiansanbaiershicichangshi`、`XG007_yuxianqie`（余弦切）、`WM093_weimuzhihou` | WM093 真实对抗能力 → `SelectHandCard`（双方展示）→ 奖励窗 → `SelectDeckCard`（检索） | 正：展示后检索并置顶；反：另起一局只走快速行动 | 洗牌**恰好 1 次**（`CountingRandomSource.Shuffles`）；落点＝`PeekDeckOf` 第一张；`RevealLog` 登记展示；反例不弹检索窗、洗牌 0 次 |
| XG010 | `XG010_*`、`BQ040_xianxue`（鲜血）、`BQ041_chuyong`（初拥） | 两条激活各走 `ActivateAbilityWithChoicesAsync` → `SelectTarget`（宿主）→ `SelectDeckCard`（按名） | 反：吸血鬼能力指人类宿主（拒、不扣费、不横置）；正：0 费与 5 费各一条 | 宿主候选按子类别分开；鲜血窗不含初拥、初拥窗不含鲜血；附属真的结附在所选宿主上；各洗 1 次 |
| XG012 | `XG012_shouxingbianhua` + 两个吸血鬼角色 | 结附后 `ActivateAbilityWithChoicesAsync(..., "XG012_3_Reattach", 新宿主)` | 无隐秘／有隐秘两态；重新结附前后 | 宿主得［白刀］［黑刀］＋蝙蝠类别；【隐秘】机动**只在**本方秘社有隐秘时成立；实付 2；旧宿主整组授予**全部撤销** |
| XG014 | `XG014_xiumiezhe`、`BQ108_shanhuo`（灾难） | 正面打出的实付；`OnCardPlayed` 触发 → `SelectTarget`（已毁灭地区） | 0／1／2 个已毁灭地区 ⇒ 4／2／0 费；非灾难牌不触发 | 减费读**实付**不读报价字段；「混乱」落点仍在争夺区；时间标志落在本卡；候选**只含已毁灭地区** |
| XG017 | `XG017_zhuanjiayantaohui`、`WM010_jihuasaergongzhidi`（计划）、`JC076_wudaosengren`（声望角色） | 持续光环读 `HasIcon`／防御力；`EnterTriggerOther` → `SelectTarget`（本方计划） | 正：声望角色进场推进 1；反：非声望角色进场不触发 | 光环**排除自身**；敌方声望角色不受影响；无【暴露】则无声望；推进写进「推进标志」 |
| XG022 | `XG022_matutapadukeni`、光能盾 | 进场（迟缓）；`DiscardCards`（传闻）；`SelectDeckCard`（具名检索） | 无隐秘 ⇒ 横置进场；有隐秘 ⇒ 失去迟缓；入墓正反两态 | 【隐秘】传闻把本卡封印到所选角色（`SealedZone` + `SealedBy`）；实付横置后具名检索、展示、入手、洗 1 次；同控制者两张同名只留 1 张（独有身份） |
| XG026 | `XG026_kanchangdashou`、`JC089_duxuezuzhou`（非装备诅咒） | `CharacterActivated` 牺牲自身 ⇒ 目标本方附属 | 反：敌方附属被拒；正：本方附属成功 | 「护卫」走**属性**通道（`GetAttribute("护卫")==1`，与 `HasGuard` 无关）；［白星］只认本方势力标志；被拒时**不牺牲自己**（目标合法性在代价之前）且零扣费；成功 ⇒ 入墓、−1 费、目标附属 `HasGuard` |
| XG028 | `XG028_weijinpinlinshishourongsuo`、`JC070_qianxinxiushi` | `DoPrepare`（磨牌）；`AttachmentActivated` → `SelectTarget`（墓地角色） | 有隐秘 ⇒ 重置；无隐秘 ⇒ 保持横置 | 准备阶段只磨**一张**且是**你**的牌库顶；窗口只列本方墓地**角色**牌（事务牌与敌方墓地不入）；实付 2 且横置；**目标丢失时只有"置入手牌"段跳过，"重置"照常**（独立段） |
| XG038 | `XG038_mianyinmaogaoxing`、`JC020_yinbidefeidao`（装备）、`JC102_yaohuo`（事务牌） | 真打出进场的隐秘对抗 → 两个 `SelectHandCard` | 撤回正反；装备／事务牌正反；平手不抓牌 | 独有身份只留 1 张；装备与事务牌**都不能打它**而能打对照角色；对抗平手无奖励窗；手牌账＝展示牌**回牌库底**（`baseHand + (高?1:0)`） |
| XG045 | `XG045_toubantoutiao`、`JC070`／`JC080`／`JC011`（有实现的声望角色） | `AttachmentActivated` → `SelectEffectMode`（模式）→ `FieldMultiPick`（三张横置） | 只结附本方秘社（对手秘社被拒且卡留手牌）；模式 0／1 双向；三张反例（只答 2）／正例 | 模式 0 给探针声望、模式 1 压掉 `JC070` 印刷声望，各付 1 且横置自身；`MultiMin=MultiMax=3`，候选**不含**已横置的 `JC076`／探针／附属自身；答满 3 张 ⇒ 三张横置、敌方秘社 `Exposed==1`、本方 `==0` |

### 首版红出来、值得记下的口径

- **`ActivateAbilityWithChoicesAsync` 返回的 Task 不能 `.GetAwaiter().GetResult()`**：真发动会开窗并挂起 ⇒ 永久阻塞。
  正确姿势是 `_ = ...Async(...); Pump(game);`（`Pump` 内 40 次 `ResolveStackTop`）。
- **隐秘对抗的步骤①会各置顶入手一张**，不是「抓牌」。余弦切若压在顶，对抗一开始就被搬走 ⇒ 检索零命中（假红）。
- **展示牌对抗后回牌库底**，不是回手牌；**手牌恰 1 张时 `SecretDuelPickShownAsync` 直接钦定、不开窗** ⇒ 要验「秘密展示」必须给每方 ≥2 张。
- **护卫 ≠ 屏障**：「护卫」走属性通道（`GetAttribute`），`HasGuard` 是屏障字段，`HasActiveKeyword("护卫")` 不成立。
- **`FieldMultiPick` 候选不足 N 张时直接返回 false、不开窗** ⇒ 反例必须「候选充足但只答 2 张」，否则验不到 fail-closed。
- **激活门禁顺序**：目标合法性（含 `Friendly` 限制）在代价之前 ⇒ 敌方附属被拒时**不会先牺牲自己**。
- **`Probe` 造的牌不能真打出**（缺 `.tres`、缺印刷费用）⇒ 凡需真打出的一律真卡。

## 三、结构登记

| 项 | 数量 | 说明 |
| --- | --- | --- |
| `规则/受管范围.json` · `cards` | 10 | 每张 `status: Managed`（承诺 × 真实场景齐备后才登记） |
| `规则/受管范围.json` · `nodes` | 38 | 取自 `coverage.json` 的 `nodes[].path`；XG022 的 `Cards/UniqueField`、XG038 的同名节点沿用既有条目 |
| `规则/卡片验收承诺.json` | 38 | 每个节点恰 1 条；其中 2 条复用历史 `EXP-XG022-HISTORICAL-UniqueField`／`EXP-XG038-HISTORICAL-UniqueField`（只把本批场景并入 `requiredScenarios`） |
| `Script/Tests/ChoiceSpecsJC.cs` | 7 张卡 | 新增 XG012／XG014／XG017／XG026／XG028／XG045；XG038 原「能力待制作」条目替换为实卡条目。`Kind` 只写实测到的，未观察到的留 `null` 并在 `Note` 写明服务端在 `targetUid` 为空时才开 `SelectTarget` |

自检：`节点数 38 / 重复节点 [] / 缺承诺 [] / 多承诺 []`。

### 额外披露：补了 8 条 `Cards/DeckRestriction` 承诺（非本批卡）

`RuleManagementExportTests.TestValidation_真实输入零违规` 在基线上就红，逐条查证后是 Codex 上一批新增的
`Cards/DeckRestriction` 节点只落了部分承诺：`MSLC01`／`MSLC02` 已被上一批接入，`MSLC03`–`MSLC06`、`MSWM01`／`MSWM02`
（均 `Managed`）缺承诺。这 8 条都会阻塞整条导出链，因此按**已有真实场景**补齐（`SCN-MSLC0x-DECK-RESTRICTION`、
`SCN-MSWM0x-DECK-FACTION-EXEMPTION`，用例在 `P5CouncilRestrictionTests`／`MswmCouncilTests`），语义按卡文写。
**语义归属 LC／WM 批次，请 Codex 复核；本批没有改这些卡的代码与场景。**

## 四、测试命令与结果

| 日志 | 命令（`工具/build-and-test.sh <名>`） | 结果 |
| --- | --- | --- |
| `logs/xgds-d1d2d3-final.json` | `--only=XgNextRoundDsTests,ChoiceSpecAuditTests` | **2 套件 / 21 通过 / 0 失败 / 引擎错误 0**，`TEST_EXIT=0` |
| `logs/xgds-accept.json` | `--only=XgNextRoundDsTests,ChoiceSpecAuditTests,EffectLedgerAuditTests,WmModalityAuditTests` | 4 套件 / 31 通过 / 0 失败，`TEST_EXIT=0` |
| `logs/xgds-choicespec.json` | `--only=ChoiceSpecAuditTests` | 1 套件 / 11 通过，`TEST_EXIT=0` |
| `logs/xgds41f-d1d2d3d*.json` | `python -X utf8 工具/规则契约.py export --run-id xgds41f-d1d2d3d` | 卡 667 / 节点 2889 / **裁定 0 · 承诺 0 · 覆盖 0**；场景绑定 1678、缺口队列 0 |

`check` 结构面已绿（“✅ 校验通过：裁定 48 条 / 承诺 1029 条 / 能力节点 2889 个”“✅ 生成物与当前输入一致、产物完好”），
影响图自检通过（契约 14 / 映射文件 81 / 类型 1752 / 解析失败 0）。

## 五、已知红与阻塞（均在基线侧，不是本批引入）

1. **3 项证据轴过期**（`coverage.json` 覆盖 1433 节点 vs 迁移清单 1439、两轴不同批）——`check` 尾部固定报，属历史遗留。
2. **`accept-work --base 0a89adea` 结构轴 BLOCKED**：在基线干净检出里，`受管卡的场景
   SCN-WM027-SEARCH-ANSWERER-LOCKED`／`SCN-WM027-INVALID-OR-STALE-SEARCH-REPLY` **既没有用例绑定、也不在缺口队列**。
   这两条场景的用例在当前工作区才补上（`WmGapCardTests`），基线提交里没有 ⇒ 基线自检必红。
   归档证据：`logs/admission-baseline-failures/0a89adea.../`。该红只能由基线的归属方（WM027 批次／Codex）处理。
3. **偶发 `ERROR_USER_MAPPED_FILE`**：导出写 `生成/*.csv|json` 时被外部进程短暂映射，表现为 `IOException`
   随机落在不同产物上，**直接重试即过**（同一 `export` 第二次成功）。不是产物或代码问题。

## 六、交回 Codex / 未做

- 本批 10 张卡的**卡面验收**已完成；若后续动到共享原语、锁、结算时点或真实客户端协议，仍按分工文档交回 Codex。
- XG038 进场对抗的**奖励段**在平手场景下不出现，`Kind` 未观察 ⇒ ChoiceSpec 里没有登记这一条，留待有胜者场景时补。
- `MSLC*`／`MSWM*` 的 8 条 `DeckRestriction` 承诺语义请 LC／WM 批次复核。
