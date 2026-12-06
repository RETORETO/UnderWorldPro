# XQLC 卡文「落地十问」全面合规体检计划（2026-11-10）

> **任务来源**：腾讯文档《隐秘世界电子版UWRO测试文档》「XQ+LC测试」子表（sheet_id=`tvtdkd`）人工实测
> 发现若干「十问里已规定、但代码仍违反」的 BUG。用户要求：**不止表格里写出的几条**，
> 而是对 **XQLC 全范围（XQ001–052 + LC001–030，共 82 张）** 做「是否符合卡文十问」的全面排查；
> 量大可分批。部分 BUG 属遗留/UI 动画类，**不需效果系统修改**，需在结论里区分。

---

## 一、三种资料的关系（已核对）

| 资料 | 覆盖 | 性质 | 局限 |
|---|---|---|---|
| `制作指南/卡文落地十问.md` | 判据定义 | **标准** | 只讲"该读出哪些决定"，不替代码背书 |
| `文档/进度与核查/XQLC卡文核查台账.md` | **XQ001–052 + LC001–030 全 82 张** | 代码 ↔ 卡文**结构/语义**对账（B1–B3 已完成，修 21 张模态） | 自己标注 **问9 决策窗/置灰、问5/6 额外费用 UI** 为 🟡 未做；**未验证真实对局中的作用对象/筛选行为** |
| 腾讯文档「XQ+LC测试」子表 | 43 张（XQ 31 + LC 12）+ MSLC03/05 | **人工对局实测** tracker | 只记录 5 条显式 BUG；**39 张 XQLC 卡从未真机跑过** |

**结论**：台账做的是"静态结构对账"，而实测 BUG 全落在台账没覆盖的 **问4（对局中的作用对象/筛选）** 与 **问9（决策窗）** 两个维度。
这正是"十问已规定、代码仍违反"的根源——不是十问没写，而是**验证只做了半数维度**。

---

## 二、实测表 5 条显式 BUG 的归因（已逐条读码定位）

| 卡 | 实测 BUG | 十问归位 | 代码实况 | 归类 |
|---|---|---|---|---|
| **XQ002** 轮回秘仪 | 打出没有让人选择目标玩家 | 问4 取目标 + 问9 决策窗 | `Target{Kind=Player, NeedsSelection=true}` **数据正确**，但事务卡打出流程未开"选玩家"窗 | **需修（流程/窗口）** |
| **XQ007** 圣水 | ①门槛错误 ②屏障角色不受影响（不取对象效果本应能打屏障角色） | 问4 作用对象 | `MassMode=AllInArea` + `HasMagicDomainIcon`；屏障(Guard) 被群体/非指定效果错误排除 | **需修（引擎级：屏障×群体语义）** |
| **XQ008** 银弹爆头 | ①可消灭人类角色 ②非吸血鬼也提示放标志 | 问4 子类别筛选 + 问9 条件可选窗 | `NotCurrentSubCategory("人类")` 未生效；`RequirePredicate=LastActionCardSubCategory/吸血鬼` 未拦住可选窗 | **需修（筛选 + 谓词窗）** |
| **XQ006** 入梦的费南迪尔 | 领袖 B 由命令放入对方地区后，不能选其牺牲 | 无（与 XQ006 卡文无关） | 明确标注"遗留领袖BUG"，属**领袖机制全局**问题 | **遗留（不在本批范围）** |
| **XQ004** 抹除现实 | 堆叠中有卡无法打出 | 问3/问9（疑似） | 卡自身 `StackCard` 目标正确；疑为堆叠期能否响应的引擎流程问题 | **待裁定（需真机确认是否真 BUG）** |

> ⚠ 5 条里 **3 条是真·十问违规**（XQ002/007/008），1 条遗留、1 条待裁定。
> 这三条恰好都通过了台账的"结构对账"——证明**只读代码不跑对局**会漏掉问4/问9。

---

## 三、盲区：从没真机跑过的 39 张

**XQ 缺 21 张**：XQ003, 005, 012, 013, 014, 016, 017, 023, 024, 027, 028, 029, 033, 034, 039, 040, 041, 042, 046, 051, 052
**LC 缺 18 张**：LC003, 005, 006, 011, 012, 013, 017, 019, 020, 021, 022, 023, 024, 025, 026, 027, 028, 029

---

## 四、体检方法（按十问分维度，抓台账未覆盖的三块）

| 维度 | 是否已覆盖 | 体检动作 |
|---|---|---|
| 问1 主体类别 | ✅台账已对账 | 抽查（结构断言已有） |
| 问2 关键词装载 | 🟡 仅靠 `JCContinuousGrantAuditTests` | **补扫**：卡文写"灵体/领袖/公开/声望/威名/袭击N" ⇒ 必须有 `Continuous+Grant`（防 JC105 类漏人） |
| 问3 时机/模态 | ✅台账已修 21 张 | 抽查回验（防回归） |
| **问4 取目标/限定词/`IsLocalZone`/`CanTargetSelf`** | 🟡 结构对账过，**对局中筛选/屏障未验** | **重点**：逐卡确认筛选串真实生效（子类别/阵营/地区/屏障/自身） |
| 问5/6 费用（强制/可选/减免） | 🟡 结构过、**UI 形态未验** | 结构 + 关键卡 UI 抽查 |
| 问7/8 切段/原子/排序 | ✅台账已对账 | 抽查 |
| **问9 决策窗（弹不弹/候选/置灰）** | 🟡 **台账明确未做** | **重点**：逐卡确认该弹的窗弹了、候选正确、置灰正确 |
| 问10 原子锁 | ✅引擎层 | 不逐卡 |

**两条执行线**
1. **自动层（低成本、可门禁化）**：扩 `Script/Tests/XQLCCardTextAuditTests.cs`，把问1/问2/问5/6 的可结构化判据补成断言（现有仅 ①②③④⑤ 模态/目标/地区）。
2. **人工层（机器判不了）**：问4 对局筛选 + 问9 决策窗，逐卡读码 + 真机/用例佐证，产出"违规/遗留/UI动画/待裁定"四分类。

---

## 五、分批（按覆盖优先级，每批 ~10–12 张）

| 批次 | 范围 | 重点 | 状态 |
|---|---|---|---|
| **A0** | 实测表 5 条显式 BUG（XQ002/004/006/007/008） | 归因与分类 | ✅ 已完成（见 §二） |
| **A1** | 实测表其余 XQ 卡（XQ001/009/010/011/015/018/019/020/021/022/025） | 回验问4/问9 是否也有同款漏洞 | ✅ 已完成（见 §六） |
| **A2** | 实测表其余 XQ 卡（XQ026/030/031/032/035/036/037/038/043/044/045/047/048/049/050） | 同上 | ⏳ |
| **A3** | 实测表 LC 卡（LC001/002/004/007/008/009/010/014/015/016/018/030） | 同上（秘社/创伤机制） | ⏳ |
| **B1** | XQ 盲区 21 张 | 全维度十问（重点问2/4/9） | ⏳ |
| **B2** | LC 盲区 18 张 | 全维度十问（重点问2/4/9） | ⏳ |

**每批产出**：`卡号 | 卡文要点 | 违反的问 | 证据(文件:行) | 归类(需修/遗留/UI动画/待裁定)`，追加进本文件 §六。

---

## 六、逐批结论（滚动追加）

### Batch A0（XQ002/004/006/007/008）
见 §二。**3 真违规 / 1 遗留 / 1 待裁定。**

### Batch A1（XQ001/009/010/011/015/018/019/020/021/022/025，11 张）
逐卡读实现 + 对卡文：**结构/语义全部对得上，无新违规**。
- XQ001 `Continuous+AbilityLockInArea`（对：写 Static 会静默失效）；XQ009 `Uncover+ScheduleTurnEndLatent`；XQ010 `OnDiscard+Graveyard+DiscardCausedByEnemy`（已完成致因归因）；XQ011 `OnMove+Tap→Destroy[ThenDependent]+DefenseAtLeast`；XQ015 `Continuous+OwnedSubCategoryRule`；XQ018 `UncoverTrigger+Modes`（模式内目标）；XQ019 `HandZone 激活+BoardMarkerAtLeast`；XQ020 `TargetSlots+SameControllerAsSlot+ReferenceOnly`；XQ021 `ExtraCost.SacrificeCharacter+HasCounter("*")+CopyCounter 留空`；XQ022 `Continuous+BlockPlayCategory+ActivatableByBothSides`；XQ025 `Continuous+DeployCovertCostPlus`。
- ⚠ 但 XQ002 同类"玩家目标窗"疑点需覆盖 XQ012/XQ038（见 §六-1 的牵连卡）。

### §六-1 系统性根因（本轮实证，按影响面排序）

**① 屏障 × 群体/不取对象 —— 已确认（XQ007 第二条的真正根因，波及其他卡）**
- 证据链：`MassTargetPool.Collect → MatchesOne → TargetValidity.CheckRestrictions`（`MassTargetPool.cs:108`）
  → `CheckRestrictions` 第 254 行**无条件**调 `IsBarrierBlocking`（`TargetValidity.cs:250-258`）。
- 后果：任何 `MassMode.AllInArea` 效果取集合时，**敌方屏障角色被当成非法目标剔除**——而屏障规则只应拦"**被指定为目标**"，
  群体/不取对象效果必须能命中屏障角色。实测 XQ007「不取对象效果可以对屏障角色生效」正是这一条。
- **受影响卡（目标为「角色」的 `MassMode.AllInArea`）**：**XQ007 圣水、XQ024 防暴警察、LC018 防暴构装体·九**。
- **不受影响（已排除误报）**：XQ027 定点清除行动（目标＝暗藏者，背面不提供屏障，`HasActiveKeyword("屏障")` 为 false）；
  XQ045 破颅而出（单目标 `NeedsSelection=true`，屏障拦截本就是正确行为）。
- **修复方向**：`CheckRestrictions` 增加"是否为目标指定"入参；`IsBarrierBlocking` 仅当 `targeting==true` 时生效；
  `MassTargetPool.MatchesOne` 以 `targeting=false` 调用。这样一次性修好全部群体卡。

**② 玩家目标窗（XQ002）—— 数据正确、流程缺环**
- 证据：`XQ002_lunhuimiyi.cs:39-44` `Kind=Player / NeedsSelection=true` 结构正确；缺陷在**事务卡打出流程未开"选玩家"窗**。
- **同型卡**（`Kind = TargetKind.Player`）：XQ002 轮回秘仪、XQ012 暴躁血仆、XQ038 金特·易卜拉欣。
  XQ012/038 是触发类（走触发目标选择），XQ002 是事务卡打出类——**打出侧**的玩家选择窗是本次要补的缺口。

**③ XQ008 银弹爆头 —— 两条"实现看着对、对局仍错"，需定向复现**
- ③-a「可消灭人类」：`NotCurrentSubCategory` 判定本身正确（`TargetValidity.cs:318-323` 命中即 false）；
  故怀疑落在**目标候选枚举/客户端合法性投影**走了另一条不套该限制的路径 → 需写定向 repro 定位（筛选串/LocalZone/AllAreas 组合）。
- ③-b「非吸血鬼也弹放标志」：`LastActionCardSubCategory` 谓词实现 fail-closed 且校验动词=`Destroy`（`EffectEngine.cs:9287-9322`）；
  怀疑点是 `_lastActionCard` 在"本次 Destroy 未产出（目标丢失/屏障剔除）"时**残留上一次值**，或挂起续算绕过 `ClearActionOutcome`。
  注释②自己也点了"目标为空不 RecordActionOutcome ⇒ 残留"——需补一条"本次未消灭则必不弹"的负例。

> 结论：**5 条实测 BUG 里，3 条（XQ002/007/008）是真·十问违规**；其中 XQ007 是**引擎级、波及全部群体卡**，
> 优先级最高。XQ006 属遗留领袖机制、XQ004 疑引擎流程，均不在"卡文十问"范围。


---

## §七 全量体检结果（2026-11-10 夜，修正 §六 的"只有 3 张"结论）

> **起因**：用户指出"我只测了 6 张就撞上 3 张违规"，质疑 82 张只剩 3 张不合理。
> **结论：上一轮"系统性违规已覆盖完"的说法不成立**——当时只做了关键词维度反查（`Kind=Player`/`MassMode`/`AllAreas`），
> 没有逐张核"声明字段 ↔ 卡文措辞"，也没有核引擎字符串判定。本轮补做后，**确认 9 张卡命中 7 类缺陷**，
> 其中 **3 类是共享引擎缺陷**（一处引擎错＝多张卡连坐）。

### 7.1 覆盖方式（可复现）

| 层 | 做法 | 覆盖 |
|---|---|---|
| 卡文 | 从 `.tres` 的 `Effects = Array[String]` 取权威卡文（不读注释） | 82/82 |
| 结构指纹 | 提取 `Timing/PlayTiming/Target/Kind/KindAlt/MassMode/Restrictions/TargetRules/Condition/ExtraCost/ThenDependent/Duration/ActivateWindow/MaxUsesPerTurn` | 82/82 |
| 机械差分 | 目标种类缺口、额外费用缺口、「然后」缺 `ThenDependent`、群体词缺 `MassMode`、关键词缺授予、附属缺 `TargetRules`、事务卡档位、激活窗口措辞 | 82/82 |
| 逐行读码 | 对差分命中 + 高风险卡逐张读全文 | 26 张 |

> 脚本落在 `.workbuddy/tmp/`（`mk_digest.py` / `check_kw2.py` / `check3.py` / `check_play.py` / `check_win.py` / `check_timing.py`）。

### 7.2 确认缺陷清单（按影响面排序）

| # | 层 | 缺陷 | 命中卡 | 依据 |
|---|---|---|---|---|
| **E1** | 引擎 | **屏障在群体集合中被误拦**（屏障只应拦"被指定为目标"） | XQ007、XQ024、LC018 | `MassTargetPool.cs:108` → `TargetValidity.cs:254` 无条件 `IsBarrierBlocking` |
| **E2** | 引擎 | **`ActivateWindow.Contains("行动")` 把「快速行动」误判成行动档** | XQ007、XQ030、XQ039 | `EffectEngine.cs:14704`、`ActivateEligibility.cs:118`；写「快速」的 8 张正常，写「快速行动」的 3 张被锁成"仅自己行动步骤+堆叠为空" |
| **E3** | 引擎 | **事务卡打出路径没有「选玩家」窗** | XQ002 | `Kind=Player` 只接通了激活/触发路径（`TurnManager.cs:1706`、`:2717`），打出路径仍是"拖到场上卡" |
| **C1** | 卡数据 | **附属无 `TargetRules` ⇒ 根本打不出** | XQ025 监控探头 | `PlayerCardData.GetRequiresTarget()` 对附属恒 true；`CardManager.IsLegalPlayTarget` 空表逐条不匹配 ⇒ 恒 false（XQ042/LC010 注释亦明写此约束） |
| **C2** | 卡数据 | **「快速行动」写成默认 MainPhase + `LimitToActionPhaseOnly=true`**（十问 §三-4 点名错法） | XQ008 | `XQ008.cs:39` 与卡文「只能在行动阶段打出 快速行动」自相矛盾 |
| **C3** | 卡数据 | **「永恒」关键词零实现** | LC015 | `KeywordEffects` 无 `Eternal`，全库无消费点（与「迟缓」同类：写了也无人读） |
| **C4** | 卡数据 | **XQ008 非人类筛选**（用户实测可消灭人类） | XQ008 | `NotCurrentSubCategory` 实现本身正确（`TargetValidity.cs:318-323`）⇒ 根因在候选枚举/投影侧，需定向 repro |
| **C5** | 卡数据 | **XQ008 非吸血鬼也弹放标志**（用户实测） | XQ008 | `Optional` 在 `ActionConditionMet` 之后才问（`EffectEngine.cs:2192/2215`），故疑点在 `_lastActionCard` 残留，需负例锁定 |

### 7.3 已排除的假阳性（避免重复排查）

| 曾疑 | 结论 |
|---|---|
| XQ021 缺暗藏者大类 | 无误：`IncludeCovert=true` |
| XQ027「所有地区」写成 `AllInArea` | 无误：同时写了 `AllAreas=true`，`MassTargetPool:46` 有显式分支 |
| XQ033「该地区所有角色」未用 `MassMode` | 无误：`ShuffleIntoDeck{"目标地区角色"}` 自带地区集合 |
| XQ032/XQ037/XQ019 缺条件门禁 | 无误：写在 `EffectData.Condition`（我的首版指纹正则漏了该字段） |
| XQ028/XQ044/XQ048「然后洗牌」缺 `ThenDependent` | 无误：`Search` 动词内部完成洗牌（FaqNote 已说明） |
| LC002「进入本地区」未限地区 | 无误：`EventCardSameAreaAsSelf=true` |
| 「直到回合结束」类增益变永久 | 无误：XQ007/029/039/LC003/012/014 的 `Duration` 全部到位 |
| 「每回合只能发动一次」缺失 | 无误：XQ005/029/035/LC014 均 `MaxUsesPerTurn=1` |

### 7.4 仍需真机才能判的（静态核不出）

1. **问9 窗口形态**：该弹 `SelectPlayer`/`SelectTarget` 还是 `ForceChoice`、按钮是否置灰（`LegalityProjection` 投影是否齐字段）。
2. **问4 结算期丢失**：`TargetVersionId` 在翻面/移动后的丢失判定（XQ005 踩过）。
3. **E1 修复后的反向验证**：必须能证明"去掉修复 ⇒ 屏障角色又被群体排除"。

---

## §八 修复批次与结论修正（2026-11-10 深夜，全部落码 + 反向验证通过）

> 用户指令：「按这个顺序修复直到这几个BUG全部修复」（E2 → E1 → C1 → E3）。
> 本轮把这四条**改到引擎/卡数据里**，并逐条做**反向验证**（把修复撤掉 ⇒ 对应守门用例必须变红）。
> 同时**撤回了 §七 的两条误判**（C2/C3），并给出 C4/C5 的实测结论。

### 8.1 已修（4 条，全部有反向验证）

| # | 缺陷 | 改法 | 落点 | 反向验证 |
|---|---|---|---|---|
| **E2** | `ActivateWindow.Contains("行动")` 把「**快速行动**」误判成行动档 ⇒ XQ007/XQ030/XQ039 的能力被锁成"仅自己行动步骤 + 堆叠为空"，**完全失去响应能力** | 抽出**唯一分类器** `ActivateEligibility.IsQuickActionWindow / NeedsActionWindow`（先看"快速"，再看"行动"；空串语义由调用方给），三个消费点（`ActivateEligibility:118`、`EffectEngine:14704`、`EffectEngine:12428`）统一改走它 | `Script/Manager/ActivateEligibility.cs`、`EffectEngine.cs` | 还原成 `Contains("行动")` ⇒ 4 条用例里 **3 条红**（分类矩阵 / 端到端 / 数据侧） |
| **E1** | 屏障在**群体集合**里被误拦（屏障只该拦"被指定为目标"）⇒ "消灭所有角色"打不到敌方屏障角色（XQ007 实测） | `TargetValidity.CheckRestrictions(..., bool isTargeting = true)`：只有 `isTargeting` 才判屏障；`MassTargetPool.Collect` 两处传 `isTargeting: false`（**多目标槽/单目标取目标仍为 true**） | `Script/Manager/TargetValidity.cs`、`MassTargetPool.cs` | 改回 `isTargeting: true` ⇒ **2 条全红**（含真实卡 XQ007） |
| **C1** | XQ025 监控探头缺 `TargetRules` ⇒ **可选宿主超出卡文**（`GetAllowedTargets()` 走类别默认，给出 角色/附属/秘社/地区/暗藏者 5 种，而服务端 `IsLegalPlayTarget` 对空规则一律 false ⇒ "能点、点了打不出"） | 补 `TargetRule.Make(TargetKind.Area)`（与 XQ042 幻华同款） | `Cards/Effects/PlayerCards/XQ/XQ025_jiankongtantou.cs` | 删掉该段 ⇒ **红**（"可选宿主应只有地区，实际 5 种"） |
| **E3** | 事务卡"目标玩家"在**打出路径**没有选择窗：`PlayCard` 无玩家目标参数 ⇒ 5.y2 恒按候选首位（2 人局＝对手）替玩家做主（XQ002 实测） | ① `TurnManager.PlayCard(..., int targetPlayerId = -1)` 采纳玩家选定值并**按同一候选池权威复检**；② 新增 `GetPlayPlayerTargetCandidates` / `PlayWithPlayerTargetAsync`（网关下发 `Kind.SelectPlayer`）；③ `PlayerActionService.TryBeginPlayerTargetPlayOnline` + `GodotIntentRouter` 接管 | `Script/Manager/TurnManager.cs`、`PlayerActionService.cs`、`Script/Net/Godot/GodotIntentRouter.cs` | 让 `PlayCard` 忽略该形参 ⇒ **2 条红**（选自己却洗了对手墓地 / 非法玩家被静默改选） |

**C1 的结论修正（重要）**：§七 写的"XQ025 是死牌、根本打不出"**不成立**——
`GetAllowedTargets()` 在 `TargetRules` 为空时对附属有**类别默认推导**，所以卡能打出去（落地区）。
真缺陷是**宿主范围错**：卡文只允许"结附于目标地区"，而默认推导还允许结附到角色/附属/秘社/暗藏者
（界面会列出这些候选，服务端又一律拒 ⇒ 点了没反应）。修复后 `GetAllowedTargets()` 恰为 `[Area]`。

### 8.2 撤回的误判（2 条，附证据）

| # | §七 的说法 | 实测 | 依据 |
|---|---|---|---|
| **C2** | "XQ008 把『快速行动』写成默认 `MainPhase` + `LimitToActionPhaseOnly=true`" | **不是缺陷**：`PlayTiming` 与**卡牌打出窗口无关**；打出档位由 `TurnManager` 的 A/B/C 档决定，`LimitToActionPhaseOnly=true` 正是 **B 档**（限行动阶段、不需堆叠空、有优先权即可 ⇒ 即卡文的"只能在行动阶段打出 快速行动"）。写 `PlayTiming.Response` 反而会进 C 档（任意时机） | `TurnManager.cs:5346-5390` 档位表；XQ008 文件头的作者注释已写明该口径 |
| **C3** | "「永恒」关键词零实现" | **不是缺陷**：「永恒」由 `StaticKind.Eternal` + `EternalCardRule` + `ZoneManager.MoveToGraveyard` 的**替代式**实现（"不会因任何能力置入墓地"完整落地），LC015 的数据也已声明；「唯一」走 `IsUnique=true`（构筑限制） | `Script/Manager/EternalCardRule.cs`、`ZoneManager.cs:496-523`、`LC015*.cs:55` |

> 教训：机械差分里"关键词未落地"的判据是**按实现名猜**（`Eternal(`），而项目的关键词有
> `KeywordEffects.*`（授予式）与 `StaticKind.*` + 独立 Rule 类（替代式/静态式）两条落地路径。
> 以后查关键词必须先看 `Script/Manager/*Rule.cs` 与 `StaticKind` 枚举，别只 grep 一个函数名。

### 8.3 C4/C5（XQ008 用户实测两条）：当前代码**不可复现**，已加 5 条真实卡守门

用**真实卡模板 + 正式打出路径**（`PlayerActionService.PlayCard` + 真实网关 + 堆叠结算）跑了 5 个场景，**全绿**：

| 用例 | 断言 | 结果 |
|---|---|---|
| `TestC4_HumanTargetRejected` | 人类角色既不是合法目标（取目标阶段），也打不出（服务端复检） | ✅ |
| `TestC4_NonHumanDestroyed` | 非人类角色（只带"法师"）可被消灭 | ✅ |
| `TestC5_NoMarkerPromptForNonVampire` | 消灭"法师" ⇒ **不**问"放势力标志" | ✅ |
| `TestC5_MarkerPromptForVampire` | 消灭"吸血鬼" ⇒ **必须**问 | ✅ |
| `TestC5_SecondShotNoMarkerForNonVampire` | **同局连打两发**：第一发吸血鬼（问）→ 第二发法师（不问） | ✅ |

> 结论：XQ008 的"非人类筛选"与"吸血鬼判定"在当前代码里是对的，用户实测的两条要么是**旧构建**、
> 要么是更特殊的棋盘（例如目标是由效果改写过子类别的角色）。这 5 条用例现在是该卡的回归门禁：
> 一旦有人把 `NotCurrentSubCategory` 或 `LastActionCardSubCategory` 改坏，会立刻红。
> 2026-11-11 补：再加一条**反向顺序**序列（法师→吸血鬼）与一条**有效类别**判据（见 §8.5.1），
> 覆盖"问过一次就缓存 / 改写后仍按印刷类别判"两类此前无人测的形态。

### 8.4 测试与回归

- 新增套件 4 个（`Script/Tests/XQLCFixBatchTests.cs`）：
  `XQLCQuickActionWindowTests`(4) / `XQLCBarrierMassTests`(2) / `XQLCPlayPathTests`(4) / `XQ008ShotTests`(5)
- 反向验证：E2→3 红 / E1→2 红 / C1→1 红 / E3→2 红（每次均先 `dotnet build` 再单套件跑）
- 全量回归共跑 3 轮（**同一份引擎代码**）：
  · 第 1 轮：**320 个套件段 / 2836 用例 / 失败 0 / 引擎错误 0**，末行 `>>> 全部逻辑正确性测试通过`；
  · 第 2、3 轮：各有 **2 条不同的** UI 泵帧用例偶发红（`OpponentAttachAnimTests` / `GuiInputSmokeTests` /
    `ArenaZoneChangeAnimTests` / `PartialRebuildTests`），**单独重跑即绿**（同一二进制），
    印证为"第一张手牌是哪张 / `PumpUntil` 15s 超时"型 flaky，与本批无关；
  · 本批 4 个新套件 15 条用例在每轮全绿。

### 8.5 E1 / E2 / C1 / C4 / C5：旧用例为什么查不出，该补什么（2026-11-11 补记）

> 与 §十 批 2 的结论互补。批 2 的病是「**声明对了、没接到调用链**」；
> 这一批的病是「**接线是对的、测的维度不对**」——每条都能指出"哪个套件本可以抓到、差在哪一格"。

| # | 旧覆盖长什么样（实际查证） | 差的那一格（真正盲点） | 结构性原因 | 需补的用例 |
|---|---|---|---|---|
| **E1** 屏障×群体 | 12 个测试文件有屏障断言，但**方向完全一致**：全是"屏障必须把卡**排除**"（典型 `JCBugfixBatchTests.TestBug5b_真实结附流程下屏障拦住袭击` 断言宿主不在袭击候选里） | `P3MassTests` 是唯一密集测 `MassTargetPool.Collect` 的套件（自己/濒死/暗藏/地区各一条），但**池里从来没放过一张带屏障的卡** | `CheckRestrictions` 同时服务"取目标"与"群体收集"两种语义，参数化前**没有"调用方意图"这个维度** ⇒ 任何单方向断言都绿 | ① 交叉矩阵：屏障 ×{单目标/多目标槽/群体·AllInArea}×{敌方/本方}，每格**两个方向**（该拦 / 该放）；② 边界：屏障挂在横置/暗藏者上（生效区） |
| **E2** 「快速行动」误判 | `ActivateWindow` 全库 24 处取值，其中 **3 处写「快速行动」**，但都在 `P3AtomicDecisionLockTests` / `P3FieldZoneGateTests` 里当**无关夹具**，且阶段/优先权都摆成合法态 ⇒ 字符串取什么值都过 | 缺陷在**门禁分类**（"这个时机能不能发动"），旧用例一次都没问过这个问题（它们问的是原子锁 / 暗藏门禁） | `ActivateWindow` 是**字符串**，判定用 `Contains("行动")`——子串包含对"快速行动"这种复合词天然错；字符串契约没有枚举化，新写法就是新坑 | ① 分类矩阵（4 种写法＋空串两义）✅；② 同卡只改窗口的端到端对照 ✅；③ **数据侧全卡扫描**（新卡写错立即红）✅；④ **源码契约**"引擎里不得再出现裸 `Contains("行动")`"✅——这条防的是"以后换个文件又写一遍" |
| **C1** 附属 `TargetRules` 为空 | `ChoiceSpecAuditTests` 会读 `TargetRules` 生成选择窗；`ChoiceSpecsJC:319` 注释**明写**"结附目标由 `TargetRules` 在打出时选定" ⇒ 约束写在代码里、**没写成断言** | `GetRequiresTarget()` 对附属恒 `true`、`GetAllowedTargets()` 空表走**类别默认推导**（5 种宿主）⇒ 卡**能打出去**，只是宿主超范围。语义错，但没有任何断言看得见 | 缺省值"友好"（不报错、能跑）掩盖了"声明缺失"。**字段一旦有 fallback，就必须有一条用例断言"fallback 不该被用到"** | ① 审计判据 ⑨（17 张附属 `TargetRules` 非空）✅ 已反向验证；② 建议加强为**精确集合断言**（宿主集合恰等于卡文那一种，而不只是非空）；③ 表驱动：附属卡 × 期望 `TargetKind` 集合 |
| **C4** XQ008 人类被消灭 | **已有** `XQCardBatchBTests.TestXQ008_人类角色不是合法目标`：真实卡 + `PlayerActionService.PlayCard` + 堆叠结算，断言人类留在场 | 这条**如果 bug 存在就会红**。它绿着 ⇒ 当前代码里"人类不可被选为目标"是成立的，本批补的 5 条**不是补漏，是把"不可复现"钉成回归门禁** | 用户现象与代码不符 ⇒ 差异只可能在**未被覆盖的形态**（例如取目标后子类别被改写）或**构建版本** | ① 目标子类别在"取目标 → 结算"之间被改写（读的是 `CurrentSubCategory`，这条**确实没人测**）；② 现象对不上时的流程判据：先核对构建 / 是否拿到旧 dll（本仓库有"只跑 TestsRunner 拿到旧程序集"的前科） |
| **C5** 非吸血鬼也弹"放标志" | 旧用例只测"第一发就是吸血鬼" | `Optional` 是在 `ActionConditionMet` **之后**才问，`_lastActionCard` 残留只可能在**同局连续两次**暴露 ⇒ 单发用例永远看不到 | 状态机残留类缺陷**必须用"同一局内的序列"测**，单次调用测不出来 | ① 同局两发（吸血鬼→法师）✅ `TestC5_SecondShotNoMarkerForNonVampire`；② 建议再加"第一发目标被反制/无效"（不产生 `_lastActionCard`）的序列 |

**这五条的统一教训（与 §十 的五条并列，不重复）**

1. **两个各自正确的套件，交叉点就是盲区**。E1 的屏障套件和群体套件都绿、都"对"，错的是没人把两个维度乘起来。⇒ 判据按**维度乘积**设计（屏障×目标形态），不要按卡设计。
2. **字符串型契约 = 表驱动 + 源码契约 双保险**。`Contains` 判子串在中文复合词上必错；只加行为用例挡不住"另一处又写一遍"，必须有 grep 型契约。
3. **字段有 fallback ⇒ 必须断言"fallback 没被用到"**。`GetAllowedTargets()` 的类别默认推导让"忘了写 `TargetRules`"不报错，只表现为"能点、点了没反应"。
4. **状态残留类缺陷只能用序列测**（C5 的第二发），单次调用天然打不到。
5. **现象不可复现时，交付物是"钉结论的门禁 + 环境核对流程"，不是改代码**。硬改代码去"修"一个不存在的缺陷，比不改更危险。

#### 8.5.1 落地结果（2026-11-11，代码已写）

| 建议项 | 落地为 | 反向验证（撤掉被守的东西） |
|---|---|---|
| ① E1 交叉矩阵 | `BarrierTargetSemanticsMatrixTests`（3 例）：`{被指定/按条件扫}×{敌方/本方|来源未知}` 矩阵 + 真实 `MassTargetPool.Collect` 必须含敌方屏障 + **精筛仍生效**（防修过头） | 去掉 `isTargeting &&` ⇒ **2 红**（矩阵 + 群体集合），第三条仍绿（正是"修过头"守卫） |
| ③ C5 序列 | `TestC5_ReverseOrder_MarkerAppearsOnSecondShot`（法师→吸血鬼，与既有"吸血鬼→法师"配成一对） | —— 序列对照本身即判据：单向序列测不出"问过一次就缓存" |
| ④ C1 精确集合 | `AttachFallbackNotUsedTests`（3 例）：全库附属 `TargetRules` 非空（违规卡一次列全）/ fallback **存在性**（成因证据）/ 真实卡 XQ025 宿主恰为 `[Area]` | 删 XQ025 的 `TargetRules` ⇒ 红（批 1 已验证）；删任意附属声明 ⇒ 全库扫描点名 |
| 新增：C4 有效类别 | `SubCategoryEffectiveFilterTests`（2 例）：改当前子类别后"非人类"筛选必须跟着变 + 源码契约禁 `CurrentSubCategories.Contains` | 注入一行直读实例集合 ⇒ **契约红** |
| 新增：入口穷举 | `CandidateEntryExhaustiveTests`（2 例）：三条候选拼装都必须含 `CardZone.Stack, 0`（含行为用例覆盖不到的 `ArenaOl` 兜底）；且不得按单控制者过滤 | 删 `ArenaOl` 的那一行 ⇒ **红并点名文件** |

> 🔴 **本批又踩一个假红**：全库扫描附属时首版**没调 `CardEffectFactory.EnsureEffects`**，
> 结果 17 张附属全部被报"没声明宿主"——因为 `TargetRules` / `EffectDataList` 是**卡自己的 .cs 在运行期构造**的，
> raw `.tres` 里本来就是空的。**扫卡数据前必须先注入效果**，否则报的是"注入前的空壳"，不是真缺陷。
> （这类"假红"和"假绿"一样危险：它会诱导你去改本来正确的卡。）

#### 8.5.2 「结算快照 / 丢失目标」两条口径落成用例（2026-11-11 晚）

> 起因是我在 §8.5 末尾问了两件事：① C4 要不要把"结算期再校验子类别"锁死；② C5 要不要构造
> "第一发目标被无效"。用户答了两句，把两个问号都消掉了——不是新增语义，是**机制本来就有名字**。

| 用户口径 | 代码里的对应 | 我原来问错的点 |
|---|---|---|
| 「事务卡**执行期间**的判据就是**结算快照**」 | 入栈时 `StackManager.Push` 登记 `TargetVersionId`；`CaptureTargetSnapshot` 另记**来源侧**两项（发动地 / 发动时控制者）。结算走 `TurnManager.IsTargetLost` 四段：①实例在否 ②版本号比对 ③`TargetValidity.Check` 复检"不刷版本号"的条件 ④属性复检 | 我把它当成"要不要新增一次校验"的问题；其实是**既有链路就是判据**，我要做的只是把它钉成用例 |
| 「目标结算前离场不是按**丢失目标**处理吗」 | 是。`ResolveKind.EventToGraveyard`：目标丢失 ⇒ **只跳过结算**、事务卡直接进墓地；`Destroy` 从未执行 ⇒ `RecordActionOutcome` 不登记 `_lastActionCard` ⇒ "若消灭的是吸血鬼"条件不成立 ⇒ 不弹标志 | 我原本想造"目标被反制/无效"这种新场景，其实**不需要**：走既有丢失链即可 |

**新增用例**（`XQLCFixBatchTests.XQ008ShotTests`，6 → 9 例）

| 用例 | 锁什么 | 反向验证 |
|---|---|---|
| `TestC4_入栈后被改写为人类_结算必须判不合法` | 入栈后把目标改写成人类（**不刷版本号**）⇒ 只能由第③段 `TargetValidity.Check` 接住 ⇒ 按丢失跳过：目标不死、事务卡进墓地 | 把第③段的 `!valid && !PassesAnyDeclaredTargetDesc(...)` 换成 `if (false)` ⇒ **红**（目标被错杀），3 个用例中只有它红 ⇒ 定位准确 |
| `TestLostTarget_目标结算前离场_按丢失跳过且不弹标志` | 吸血鬼目标结算前回手 ⇒ 事务卡进墓地、目标留在手牌、**不弹标志** | —— 见下面的诚实说明：这条守的是**丢失处置**，不是"结算被拦下" |
| `TestLostTarget_目标结算前翻面_必须拦下结算` | 目标翻面（仍在争夺区，理论上会被 `Destroy` 杀掉）⇒ 结算被拦下：原地留场、卡进墓地、不弹标志 | **三层守卫，摘一层不红**（见下） |

🔴 **两条实测教训（都是"我以为"被数据打脸）**

1. **"离场"那条守不住"结算被拦下"**：`Destroy` 对不在争夺区的卡本来就无效，所以目标回手后
   即便丢失判定全失效，目标也不会死 ⇒ 该用例对链路的约束比看上去弱得多。**要测"拦截"，目标必须留在
   原区域**（所以补了翻面那条）。
2. **翻面那条有三层守卫，单独摘一层不红**：① `IsTargetLost` 第③段 `CheckZoneAndFace` 的
   `!includeCovert && IsCovert`；② 引擎 `ValidateTargetAtResolve` 的版本号比对；③ 同方法末尾的
   **大类复检**（暗藏者映射为 `Covert ≠ Character`）。实测：摘 ① 的消费点仍绿、再摘 ② 仍绿（③ 接住）。
   这不是缺口，是**纵深防御**——但注释里若写"摘掉即红"就是假话，所以用例注释已改成真相，
   并注明"要单独反向验证必须三层同时摘"。

**顺带纠正一处过期注释**：`TargetValidity` 类注释原先写"子类别变更由 `BumpVersion` 覆盖"，
与实现**相反**——`CardInstance` 的子类别授予/撤销路径明确不调 `BumpVersion`（2026-08-15 JC030 定案：
"子类别合法性由 `TargetValidity.Check` 结算时实时复检"）。已改写为：**本类在子类别这一维上是主判定，
不是补充判定，改那几个分支等于改规则**；只有翻面/离场/夺控换边才刷版本号（夺控按 `SourceControllerId` 快照比敌我）。

> 调试提示：`🎯 [目标锁定] ... 记录入栈快照：版本号=-1` 是**正常现象**——该打印发生在 `Push` **之前**，
> 真正的版本号由 `StackManager.Push` 紧接着登记。别把这条日志当成"版本号没记上"去改代码（我差点就去改了）。

---

## §九 B1/B2 盲区 39 张逐卡体检（2026-11-11 凌晨）

> **范围**：从没真机跑过的 39 张——XQ 21 张（003/005/012/013/014/016/017/023/024/027/028/029/033/034/039/040/041/042/046/051/052）
> ＋ LC 18 张（003/005/006/011/012/013/017/019/020/021/022/023/024/025/026/027/028/029）。
> **方法**：先扩自动判据（见 9.3），再逐卡读完整实现对齐"卡文措辞 → 数据落点"。**39/39 全部读完**。

### 9.1 结论总览

| 归类 | 张数 | 卡号 |
|---|---|---|
| **无需改（结构/语义全对）** | 34 | 其余全部 |
| **曾中同款引擎缺陷、已随 §八 修复** | 2 | **XQ024**（E1 群体屏障）、**XQ039**（E2 快速行动） |
| **依赖"副名"维度未落地** | 1 | **LC003** |
| **语义待用户裁定** | 1 | **LC028** |
| **原语缺口（可选目标槽）** | 1 | **XQ029** |
| **合计** | **39** | |

> **关键**：这 39 张里 **0 个新的编码缺陷**，但**不是**"盲区恰好干净"——XQ024 与 XQ039 正是
> E1/E2 这两个**共享引擎缺陷**的连坐卡（一处引擎错、多张卡同时错）。
> 前一轮实测 6 张撞 3 张的"高命中率"由此得到解释：命中来自**共享引擎**，不是每张卡各自写错。
> 修完引擎后，同一批缺陷在盲区里已经不再出现，所以盲区"看起来全对"。

### 9.2 三处具体发现

**① LC003 希妲·克伦泽「另一个副名为『猛禽』战术小组的目标角色」——副名维度全库未落地**

| 项 | 内容 |
|---|---|
| 卡文 | 撤回 行动，横置：另一个副名为“猛禽”战术小组的目标角色获得机动直到回合结束。 |
| 实现 | `Restrictions=[TargetRestriction.SubCardName]` + `Param="猛禽"`（`LC003_*.cs:41`） |
| 判据 | `TargetValidity.cs:317-318`：`t.PlayerTemplate?.SubCardName != param` ⇒ false |
| 实测 | **全库 `Cards/Data/**.tres` 里 `SubCardName` 赋值数 = 0** ⇒ 判定恒失败 ⇒ 候选恒空 |
| 同根卡 | JZ009 指挥官谢尔盖（检索副名猛禽）、WM013 指挥车（减费条件）、MSJZ01 猛禽战术小组（构筑需 15 张副名猛禽） |
| 归类 | **依赖未制作卡组**（非编码错）。「猛禽战术小组」这一整组副名卡在 `Card.xml` 741 个卡块里**没有独立卡块** ⇒ 数据源就没有这批卡 |

> 处置建议：等该卡组制作时**同时**补 `SubCardName="猛禽"` 并回填 LC003 的判据；
> 现阶段 LC003 的"授予机动"实际不可发动，应写入《原语需求-LC》作为**待制作依赖**，而不是改判据绕过。

**② LC028 刑讯「不能被响应」——语义两读，待裁定**

| 读法 | 出处 | 落地状态 |
|---|---|---|
| A：这张牌**不能在响应窗口打出**（禁止 C 档） | `文档/规则书/06_行动优先权和堆叠.md:55`「卡文『不能被响应』即禁止 C 档」 | **已成立**：`PlayTiming.NonResponsive` ≠ `Response` ⇒ `TurnManager:5375` 落 A 档 |
| B：**对手不能响应该牌**（禁止别人插队） | `原语需求-JZ.md:150` ④、`原语需求-WM.md:614` 均登记为「缺」，`CannotBeResponded` **零命中** | **未落地** |

> 代码事实：`PlayTiming.NonResponsive` 在 `Script/` 里**只有枚举定义、零消费点**
> （唯一引用是 `LCCardBatchATests` 的断言）。所以读法 A 只是"碰巧成立"（落到默认 A 档），
> 并非由该枚举驱动；读法 B 完全没做。
> 按《卡文落地十问》判据㉔「卡文本身歧义 ⇒ 必须回问，不得自行择一」⇒ **交用户裁定**。

**③ XQ029 阿塔科拉安魂师——可选目标槽在激活路径未接线**

- 卡文「…**然后你可以**将任一玩家墓地中的目标角色置于其拥有者的牌库底」⇒ 目标本应**可选**。
- 实现按"目标必需"落地（`NeedsSelection=true`），代码注释已自述缺口。
- 后果：墓地没有角色牌时，**连"获得黑眼+声望"这半条也发不动**（`ActivateEligibility` 判"无合法目标"）。
- ⚠ **台账不一致**：`原语需求-XQ.md:80` 把 XQ029 标成 `✅`，与代码注释矛盾 ⇒ 应改回 `🟡`。

### 9.3 自动判据扩容（`XQLCCardTextAuditTests` 6 → 10 条）

原 6 条覆盖问3（Forced）、问4（CanTargetSelf / IsLocalZone）。本轮补 4 条，**覆盖全部 82 张**（不止 39 张）：

| 判据 | 内容 | 落点依据 | 检查面 | 反向验证 |
|---|---|---|---|---|
| **⑥** 词条装载（问2） | 卡面**前缀区**印了某词条 ⇒ 必须真装载：公开/隐匿/隐秘/迟缓/传闻/暴露/撤回/灵体/领袖/非资产/**屏障**/**护卫**/机动/杀伤/声望（+声望须显式 `OnPowerCombatEnded`） | `HasInherentKeyword` 只读 `EffectDataList`，无自动装载 | 全 82 | 命中 1 张误报（XQ043「灵体」是筛选条件，与 JC109 同型）⇒ 已精确豁免到「词」粒度 |
| **⑦** 打出档位（问3） | 只印「快速行动：」⇒ 必须 `PlayTiming.Response`、**不得** `LimitToActionPhaseOnly`；同时印「只能在行动阶段打出」的按 B 档豁免 | 十问 §三-4；反例 JC063/065/074 | 19 张含"快速行动"，其中 18 张受检 | ✅ **注入 LC027 改成"快速行动" ⇒ 红** |
| **⑨** 附属宿主（问4） | 附属卡（且非 `CannotBePlayedNormally`）`TargetRules` 不得为空 | `IsLegalPlayTarget` 空表恒 false，而 `GetAllowedTargets` 有类别默认推导（C1 教训） | 17 张附属 | ✅ **删 XQ042 的 `TargetRules` ⇒ 红** |
| **⑩** 行动N=费用N（问5） | 卡文「行动N / 快速行动N / 墓地行动N」⇒ 必须有 `Cost == N` 的激活效果 | JC024/JC033/JC069 口径 | 13 处「行动N」 | ✅ **把 XQ039 的 `Cost=2` 改 0 ⇒ 红** |

> **⑩ 的一个真实教训（已写进测试注释）**：首版用 `PrefixZone`（第一个「：」之前）扫，
> XQ039 的「快速行动2」在**第二个能力段**里 ⇒ 注入违规**测不出来**（假绿）。
> 改为扫整段卡文后才命中。**判据的扫描范围必须由"卡文最长可能形态"决定，不能想当然用前缀区。**

### 9.4 附录：逐卡对照速查（39 张，只列非平凡判据）

| 卡 | 卡文要点 | 数据落点 | 判定 |
|---|---|---|---|
| XQ003 | 快速行动：横置目标角色 | `PlayTiming.Response`；无筛选（卡文没写地区/阵营） | ✅ |
| XQ005 | 领袖 触发：本方法师进场→横置目标；每回合一次 | `Leader()`；`EnterTriggerOther`+`EventCardFilter=类别:角色;子类别:法师`+`本方`；`MaxUsesPerTurn=1`；`CanTargetSelf=true`（"另一个"修饰触发源） | ✅ |
| XQ012 | 死亡触发：目标玩家弃一张手牌 | `OnCardDied`+`EventCardMustBeSelf`；`Kind=Player`；`Discard{"1","目标玩家","自选"}` | ✅ |
| XQ013 | 结附本方秘社；至多一个道途；吸血鬼图标全换黑刀 | `Council+Friendly`；`StaticKind.UniquePathAtMostOne`；`IconRewrites{4源→黑刀, Victim=AllyCharactersOfSubCategory}` | ✅ |
| XQ014 | 结附吸血鬼角色；+1防御与黑刀 | `CurrentSubCategory=吸血鬼`；`GrantToHost`；`防御+1 / Icon黑刀 / 战斗+1`（黑刀图标**不折算数值**，两通道必须都写） | ✅ |
| XQ016 | 公开 进场触发：另一个本方角色翻面 | `Public()`；`EnterTrigger`；`Friendly`+`CanTargetSelf=false`（"另一个"） | ✅ |
| XQ017 | 死亡触发：抓一张然后弃一张 | `OnCardDied`+`EventCardMustBeSelf`；`Draw→Discard` + `ThenDependent` | ✅ |
| XQ023 | 公开 撤回 快速行动2，横置：本方资产回手，自身进资产区 | `Public()+Withdraw()`；`CharacterActivated`+`ActivateWindow=快速`+`Cost=2`+`ActivateCondition=横置本角色`（引擎按 token 消费）；`Asset+Friendly`+`Bounce→Tap自身→MoveToZone资产区` | ✅ |
| **XQ024** | 公开 进场触发：本地区印刷费用≤3 的角色翻面 | `MassMode=AllInArea`+`Filter="费用<=3"`（`DeckSearchFilter` **印刷费用**）；`CanTargetSelf=true`（自身费用4 天然不入） | ✅ 曾受 **E1** 影响 |
| XQ027 | 行动：消灭所有地区的所有暗藏者 | `Kind=Covert`（**不是** Character+IncludeCovert）；`AllInArea`+`AllAreas`；不筛阵营（FAQ 明写敌我双方） | ✅ |
| XQ028 | 进场：检索修行牌→洗牌→展示→置牌库顶 | `Search{"子类别:修行","牌库顶","展示"}`；`Args[5]` 缺省＝**强制**检索（与卡文无"可以"一致） | ✅ |
| **XQ029** | 快速行动1：获得黑眼与声望，然后**可以**把墓地角色置牌库底；每回合一次 | `Gain`×2+`MoveToZone{…牌库底…拥有者}`+`Optional`+`MaxUsesPerTurn=1` | ⚠ 见 9.2③ |
| XQ033 | 行动：选择地区，该地区有黑刀**和**白刀图标的角色洗入牌库 | `Kind=Area`；`"图标:黑刀,白刀"`（段内 `,`＝OR，用户 2026-11-09 裁定并集） | ✅ |
| XQ034 | 快速行动：抓一张 / 手牌触发：弃掉时付1抓一张 | `PlayTiming.Response`；`OnDiscard`+`Scope=Graveyard`+`EventCardMustBeSelf`+`Pay→Draw[ThenDependent]`（`OnDiscard` 唯一出口是"手牌→墓地"⇒"从手牌"天然成立） | ✅ |
| **XQ039** | 结附本方秘社；快速行动横置：下一张方碑牌-1；快速行动2横置：墓地角色牌置牌库顶 | `Council+Friendly`；①`Cost=0`+`Gain{费用减少,…,组织:方碑序列,一次性,打出,现身}`；②`Cost=2`+`Graveyard+Friendly+类别:角色` | ✅ 曾受 **E2** 影响 |
| XQ040 | 行动2，横置：抓一张，然后将一张手牌封印在目标角色上 | `CharacterActivated`+`行动`+`Cost=2`+`横置本角色`；`Draw→Seal{手牌,目标}[ThenDependent]`；`CanTargetSelf=true` | ✅ |
| XQ041 | 灵体 触发：被封印在角色上时抓一张 | `灵体`=`Continuous+AreaZone+Grant`；`OnSealed`+`Scope=SealedZone`+`TriggerBySelf` | ✅ |
| XQ042 | 结附目标地区；撤回；进场触发抓一张 | `TargetRule(Area)`；`Withdraw()`（Scope 已修为不声明，走默认 AttachTarget）；`EnterTrigger`+`Draw` | ✅ |
| XQ046 | 公开（+FAQ：防0进场即死） | 仅 `Public()`；FAQ 不是效果 | ✅ |
| XQ051 | 公开 声望 进场触发：本回合本地区略过战斗对抗 | `Public()+RenownKeyword()+Renown()`；`SkipAreaCombat{"战斗"}`（只跳战斗，不照抄 JC118 的三项） | ✅ |
| XQ052 | 持续：构筑时数量不限 | `UnlimitedDeckCopies=true`（卡名级豁免；`DeckCopyLimitTests` 已守门） | ✅ |
| LC003 | 撤回 行动横置：另一个副名猛禽的目标角色获得机动 | `SubCardName=猛禽` | ⚠ 见 9.2① |
| LC005 | 若资产区具【圣】，本地区另一个目标角色 +1 防御标志 | `DomainLoyaltyAtLeast{圣,1}`（写在 `Condition`＝收集期拦截）；`IsLocalZone`+`CanTargetSelf=false`；`PlaceCounter{防御力标志}`（真指示物，用户裁定） | ✅ |
| LC006 | 触发：受到**创伤**时抓两张 | `OnTrauma`（与 `OnDamaged` 互斥，`selfOnlyTiming` 已含） | ✅ |
| LC011 | 赢得其参与的调查对抗→本回合本地区略过战斗；黄昏地区⇒屏障 | `OnInvestigationWon`+`WinnerIsSelfInSameAreaWithSelfParticipating`；`SkipAreaCombat{"战斗"}`；`PrereqSpec{AreaHasSubCategory,黄昏}`+`Grant 屏障` | ✅ |
| LC012 | 快速行动横置：本地区另一个本方角色+1防直到回合结束 | `ActivateWindow=快速`+`横置本角色`；`Friendly`+`IsLocalZone`+`CanTargetSelf=false`；`Gain{防御,1,目标}`+`Duration=直到回合结束` | ✅ |
| LC013 | 快速行动：预测1抓1；可封印于目标黄昏地区 | `TargetRule(Area)`+`PlayTiming.Response`+`PlayAreaSubCategory=黄昏`；`Seal{自身,目标地区}`+`Optional`；"威胁进度-1"按 FAQ 省略 | ✅（自封后 **不再收进墓地**：`TurnManager:3983` 尊重效果落点） |
| LC017 | 屏障 准备步骤触发：墓地法术/阴牌封印在自身，然后预测1 | `Barrier()`；`OnTurnStarted`；`Seal{墓地,自身,"",子类别:法术,阴}`+`Predict[ThenDependent]` | ✅ |
| LC019 | 公开 行动2：移除本地区目标角色所有创伤 | `Public()`；`Cost=2`+`行动`；`IsLocalZone`+`CanTargetSelf=true`；`RemoveTrauma` | ✅ |
| LC020 | 进场触发：同上 | `EnterTrigger`+同目标+`RemoveTrauma` | ✅ |
| LC021/022 | 公开 护卫1 | `Public()+Guard(1)`（属性通道，`GuardNeeds`/`GuardAllocationRule` 消费） | ✅ |
| LC023 | 现身触发：横置自身和本地区目标角色 | `UncoverTrigger`；`Tap{自身}+Tap{目标}`；`IsLocalZone`+`CanTargetSelf=true`（判据㉕） | ✅ |
| LC024 | 进场触发：预测2，然后抓一张 | `Predict{"2"}→Draw{"1"}[ThenDependent]` | ✅ |
| LC025 | 结附人类角色；黑刀和创伤1 | `CurrentSubCategory=人类`；`GrantToHost`；`Icon黑刀+Attribute战斗+Attribute创伤` | ✅ |
| LC026 | 结附本方人类角色；行动1牺牲本卡：横置宿主再造成1创伤／**墓地行动**1横置名为无知路人的本方角色：回手 | `Friendly+CurrentSubCategory`；①`牺牲本卡`+`Cost=1`+`Tap{结附宿主}`+`DealDamage{1,创伤}[ThenDependent]`；②`Scope=Graveyard`+`CardCostSpec{Filter="名称:无知路人",UntappedOnly}`（`名称:`＝**完整卡名相等**，不会误中 XQ052「无知路人（女）」） | ✅ |
| LC027 | 非资产 行动：对目标角色造成1创伤 | `NonAsset()`；`MainPhase`（A档）；`DealDamage{1,创伤}` | ✅ |
| LC028 | 非资产 刑讯不能被响应；行动：消灭目标暗藏者 | `NonResponsive`；`TargetRule(Covert)` | ⚠ 见 9.2② |
| LC029 | 快速行动 选择一项：本方角色回手／获得2名誉点 | `Modes` 两项；模式2 `Kind=None` ⇒ `PlayModeCardAsync:4902` 不取目标（无本方角色也能选）；名誉点＝秘社指示物（用户 2026-11-08 口径） | ✅（注：无网关时退回 `PlayCard` 只走模式1，属全局"模式卡单机限制"） |

### 9.5 顺手确认的两处"看着像缺陷、实测不是"

| 疑点 | 结论 |
|---|---|
| XQ014 / LC025 的「黑刀」为什么同时给 `Icon` 和 `Attribute:战斗 +1`？是否双计？ | **不是双计**：`Icon` 只表达"具有该图标"（`HasIcon`/展示/判定），**不折算数值**；数值必须另有 `Attribute:战斗`（JC019 镇魔枪原注释已写明，两通道缺一必错） |
| XQ024「印刷费用≤3」会不会被减费效果影响？ | **不会**：`DeckSearchFilter` 的「费用」取 `PlayerTemplate.Cost`＝**印刷费用**（`DeckSearchFilter.cs:15/:299`），与实例当前费用无关 |

### 9.6 本批未覆盖（如实登记）

1. **问9 决策窗的"呈现形态"**：只验证了"目标种类 → 候选枚举 → 弹窗通道"都通（Graveyard/Asset 走 `TargetZonePool`，
   Player 走 E3 新流程），**没有**逐卡核对按钮文案/置灰/排序。
2. **问4 结算期 `TargetVersionId` 丢失**：静态核不出，需真机。
3. **单机（无网关）路径**：模式卡（LC029/JC063 等）退回 `PlayCard` 只走第一个模式，属全局既有口径，未纳入本批。


### 9.7 回归

- 全量：**306 套件 / 2845 用例**（＝基线 2841 ＋ 本批新增 4 条判据）· 失败 1 · 崩溃 0 · 引擎错误 0。
- 唯一失败 `GuiInputSmokeTests.TestHitProbe_争夺区卡几何命中`（断言"推快照后客户端投影同步成争夺区"）
  是**已知 4 个 flaky 之一**；同一二进制单独重跑 **11/0 全绿** ⇒ 与本批无关。
- `XQLCCardTextAuditTests` 单跑 **10/0**；三次注入式反向验证（⑦ LC027 文本 / ⑨ XQ042 `TargetRules` /
  ⑩ XQ039 `Cost`）均按预期变红，验完全部还原并重编译。

---

## §十 批 2：用户实测四条缺陷（2026-11-11 凌晨）

> 本批全部来自用户真机报障，四条都在**引擎装配层**，不在卡数据。
> 每条都做了注入式反向验证（撤掉修复 ⇒ 对应用例必须变红），撤销后共 **8 条红**，还原后 15/15 全绿。

### 10.1 四条修复

| # | 报障 | 根因（一句话） | 落点 |
|---|---|---|---|
| **XQ004** | 堆叠里明明有卡，打出「终止目标堆叠中的卡牌」却判**无合法目标** | 候选池**三处**（服务端投影 / JC119 免费打出 / 联机兜底）都只拼「争夺区+附属+秘社+资产+墓地」，**唯独漏了堆叠区** | `LegalityProjection.cs` / `TurnManager.GetLegalPlayTargetUids` / `ArenaOl` 兜底候选，各补 `GetZoneCards(CardZone.Stack, 0)` |
| **LC028** | 「不能被响应」没生效 | `PlayTiming.NonResponsive` **只有枚举、零消费点**（唯一引用是测试断言）⇒ 字段写什么都一样 | 新增 `TurnManager.IsStackLockedByNonResponsivePlay()`；三个消费点：`PlayCard` 3.8 门禁、`ActivateEligibility.CheckActivateCore`、`EffectEngine.ActivateAbility` |
| **XQ029** | 墓地没有角色牌时整条能力发不动 | 「然后你**可以**」的目标被当成**必需** ⇒ 激活门禁判"无合法目标" | 新增 `TargetSpec.Optional`（目标可选）；激活门禁放行、`ActivateAbility` 2.5 步放行、结算靠既有 `ThenDependent` 跳过从属段 |
| **领袖** | P2 的领袖被放进 P1 地区后，P1 **选不到它**牺牲 | 「命令」类效果走 `MoveToArea(card, 地区, 本方id)`，其中 `TransferOwnership` 把**控制者改成本方** ⇒ 本方凭空多一个领袖；而含规则钩子的那段被 `if (fromZone != AreaZone)` 包住 ⇒ **争夺区→争夺区**的夺控换边整段不检查，永远等不到牺牲窗口 | `MoveToArea` 记下 `fromController`，在 `else` 分支**仅当控制者真的变了**时补调 `OnCardEnteredArea` |

**领袖这条的口径必须按规则书 16.3.10**：「同一**控制者**场上至多 1 个拥有领袖的角色」——
双方各自 1 个领袖**共处同一地区是完全合法的**。候选池按 `ControllerId` 收集本身没错，
错的是"夺控后没人重查"。⚠ 曾一度按"同地区只能有一个领袖"实现（因为报障文字说"P1 的地区"），
结果打断了既有用例 `TestP4_领袖_双方各算一个`（双方领袖同区共存），**已撤回**：
用户说的"玩家1的地区"是口语描述**落点**，不是"地区归属玩家"——地区槽位（`AreaInfo`）根本没有归属字段。

**LC028 的语义按用户 2026-11-11 裁定落地**（两种旧读法都不是）：

> 「这个效果在堆叠内还没有结算前，不能把行动/快速行动/事务卡打出加入堆叠，**但是可以触发效果**」
> 追加澄清：「也拦**激活效果（行动效果）**，**只有触发效果不拦**」

⇒ 打出（全档位）与激活（`ActivateAbility`）都锁；触发（`TriggerRegistry` → `RunTriggerPhase`）天然不经过这两个门禁，**不需要白名单**。`freePlay`/`asIfQuick`（效果驱动的打出，如 JC119）放行。

### 10.2 反向验证（撤销修复 ⇒ 变红）

| 撤销项 | 变红的用例 |
|---|---|
| `LegalityProjection` 的 Stack 行 | `TestXQ004_投影含堆叠卡` |
| `GetLegalPlayTargetUids` 的 Stack 行 | `TestXQ004_免费打出候选含堆叠卡` |
| `PlayCard` 3.8 门禁 | `TestLC028_锁住新卡打出` |
| `ActivateEligibility` 的锁 | `TestLC028_激活效果也被拦` + `TestLC028_触发通道不消费锁` |
| `XQ029` 的 `Optional = true` | `TestXQ029_空墓地仍可发动` + `_发动成功` |
| `MoveToArea` else 分支的夺控补偿 | `TestLeader_超限时牺牲刚进场的那个`（撤掉后 P1 悄悄持有 2 个领袖、无人收敛，正是用户报障形态） |

### 10.3 ⚠ 为什么之前这些用例查不出来（本批最重要的结论）

四条缺陷有一个**共同的结构性原因**：旧用例断言的都是「**声明**」与「**单一入口的正常路径**」，
而缺陷全部长在「**装配链**」——声明对了、但没接到实际调用链上，测试照样全绿。

| 缺陷 | 旧用例在测什么 | 为什么查不出 |
|---|---|---|
| XQ004 | `TestXQ004_结构_堆叠卡目标与终止动词`：`Target.Kind == StackCard`、`IsZonePileKind(StackCard)`、`CardPickChannel` 走卡面窗 | 全是**声明层**。真正决定"玩家能不能点"的是**投影里那张 candidates 列表**——它由三段手写 `AddRange` 拼起来，"漏一个区"在结构断言里完全不可见。`IsZonePileKind` 为 true 反而制造了"堆叠已支持"的错觉 |
| LC028 | `LCCardBatchATests`：`PlayTiming == NonResponsive` | 这是**同义反复**：断言"字段等于我写的枚举"。而该枚举在 `Script/` 里**零消费点**——字段写什么、甚至删掉，用例都绿 |
| XQ029 | 无（只有台账里一句"已知缺口"） | 缺陷只在**空墓地**这一前置下暴露；夹具习惯"先摆好目标再测效果"，天然绕开 0 候选。**边界没测 = 没测** |
| 领袖 | `P4LeaderTests` 已有 **15 条**，覆盖进场超限/非领袖不受影响/双方各算一个/收敛到 1/进场触发照常… | 15 条**全部**走"从非场地区进场"（`fromZone != AreaZone` ⇒ 钩子触发）。用户的场景是**已经在场的卡被夺控换边**（`else` 分支，钩子被跳过）⇒ 规则一次都没跑。另外"按控制者收集候选"本身是对的，坏的是没人重查 |

**统一教训（可直接当判据用）**：

1. **"能力存在" ≠ "能力被接到调用链上"**。凡"某区域/某类别可作为目标"的卡，必须有一条用例**从真实入口**取候选并断言非空（见 10.4 ①②）。
2. **标记/词条类断言必须配"消费点存在性"**。`Keywords`/`PlayTiming`/`StaticKind` 写对了但引擎不读，等于没做（见 10.4 ③）。
3. **同一状态变化有几条路径能产生？** 挂规则前先列全（进场/跨区移动/形态迁移/翻面/夺控），每个入口各一条（见 10.4 ④）。
4. **边界（0 候选 / 0 资源 / 0 手牌）优先于正常路径**：可选性、容错性类的缺陷只在边界暴露。
5. **报障文字不是规则文本**。「玩家1的地区」这种口语要先落到**规则书条文**再动手（16.3.10 明确按**控制者**计）。
   本批曾据口语实现"同地区唯一"，把正常对局里"双方领袖同区"判成超限，被既有用例当场抓住 ——
   **既有用例变红时，先怀疑自己的规则读法，而不是改既有用例**。

### 10.4 需要补的用例（四类新判据，已部分落地）

| 类型 | 判据 | 本批落地 |
|---|---|---|
| ① **入口可达性** | 对每张"以某区域为目标"的卡：造一张该区的卡 → 断言**三条真实入口**（`LegalityProjection.PlayTargets` / `GetLegalPlayTargetUids` / 联机兜底候选）都能取到它。表驱动，卡号→区域 | `XQ004StackTargetTests`（3 例，含端到端真打出） |
| ② **消费点存在性 + 行为** | 卡面写了某词条/时机 ⇒ 必须有生产代码消费它（源码契约：`Script/Manager` 里出现该判定），且有一条行为用例证明"真拦/真放" | `LC028CannotBeRespondedTests`（6 例：锁打出 / 普通卡不锁 / 解锁 / 激活也被拦 / 触发通道零消费 / 真实打出后锁生效） |
| ③ **零候选边界** | 每个 `NeedsSelection` 的能力补一条"候选为 0"的行为用例；声明 `Optional` 的断言"能发动且只结算前半段" | `XQ029OptionalTargetTests`（3 例：空墓地可发动 / 空墓地真发动 / 有角色仍能选） |
| ④ **入口穷举** | 同一语义（进入地区/离场/死亡）列出**所有**产生它的函数，每个入口一条；新增入口必须同步加 | `LeaderCrossSideSacrificeTests`（3 例：收集口径 / **夺控换边后由 `MoveToArea` 自己的钩子收敛** / 仅同地区不夺控时**不得**裁决） |

> ④ 的第三例是**反向守卫**：它锁住"双方领袖可以共处一个地区"这条规则书口径，
> 防止将来又有人把"选不到 B"误读成"同地区冲突"而去加过度规则。

> 后续可把 ①③ 做成**表驱动总表**（卡号 × 目标区 × 入口），新增卡自动纳入；
> ② 适合做成源码契约（grep 判据），成本最低、覆盖面最大。

### 10.5 顺手记录：一处**测试夹具**陷阱

写 XQ004 用例时首版"堆叠里有卡"是 `ZoneManager.MoveToStack(card)` —— **不够**：
`_stack` 只是区域标记，而引擎认的是 `StackManager` 里的 `StackEntry`（`IsCard`）。
少了条目，结算日志出现 `剩余0`、`TerminateStackPlay` 判"不在堆叠里"。
⇒ 造"堆叠中有卡"必须先 `MoveToStack` **再** `StackManager.Push(new StackEntry(...))`。

---

## §十一 批3：用户实测 11 条（2026-11-12）

> 11 条里 4 条是**引擎/数据**缺陷（已修 + 守门），7 条落在**客户端/表现层**或需规则裁定。
> 分组依据不是"哪张卡"，而是"缺陷长在哪一层"——同层的一起修，才不会修一张漏三张。

### 11.1 逐条诊断

| 卡 | 用户描述 | 根因（查证落点） | 状态 |
|---|---|---|---|
| **XQ009** | 顺序错误：恢复步骤里才翻面，应先翻面再到弃牌 | `ApplyTurnEndLatents()` 挂在 `DoPassTurn`（移交先手）。阶段顺序是 `EndCleanup`(结束) → `EndRecover`(恢复·手牌上限弃牌) → `EndPassTurn`(移交) ⇒ 翻面必然晚于弃牌 | ✅ 移到 `DoCleanup` 开头（早于 `OnTurnEnded`） |
| **XQ009** | 需要角色仍在场（版本号无变化），当前版本号变了也翻面 | 兑现门禁只判 `IsOnField`，没判"还是不是同一次进场"。闪烁/回手再进场/翻面/形态迁移都能让卡"仍在争夺区"却已不是那次进场 | ✅ 登记时记 `VersionId`，兑现时不一致即跳过 |
| **XQ010** | 自己夺控的对手 XQ012，其死亡触发丢 XQ010 竟能触发（不属于"对手的卡牌或能力"） | 死亡触发在卡**已进墓地之后**结算；`MoveToGraveyard` 会 `TransferOwnership(card, OwnerId)` 把控制者**重置成拥有者** ⇒ 致因算回 P2 ⇒ `DiscardCausedByEnemy` 误判 | ✅ 新增 `CardInstance.LastControllerBeforeDeath` + `EffectEngine.AttributionController`（只用于致因） |
| **XQ015** | 没失去人类类别 | 服务端规则正确（`HasSubCategory` 走外部钩子的 `Removed` 分支）；缺口在**快照投影**：`RemovedSubCategories` 只填了「压制层」，而 XQ015 的"抹掉人类"是**外部钩子**返回的 `Removed` ⇒ 客户端按「模板固有 ∪ 已下发」重建时把人类加回来 | ✅ 投影补「印刷类别 − 有效集合 ⇒ Removed」 |
| **XQ015** | 刚打出时按 `~` 不刷新吸血鬼类别，打下一张才刷新 | 客户端要靠**快照**才重建卡面；`SetOwnedCategoryRule` 里只发了本地 `UiNotificationBus`（服务端无 View），登记发生在结算中途，结算末未再推一次 | ⬜ 待办（推快照时机，需真机确认不影响中间态） |
| **XQ008** | 结算 XQ008 时「是否放标记」窗与 XQ012 的触发排序窗**同时**弹出 | XQ008 结算里消灭 XQ012 → 死亡触发**立即**开排序窗（未走 `BeginTriggerBatch` 缓冲），而 XQ008 自己的后续动作（放标记）还在跑 ⇒ 两窗并存 | ⬜ 待办（方案：整个效果结算包成触发批次，或 `IsAtomicLocked` 期间触发入缓冲；触及触发核心，需单独一轮 + 真机） |
| **XQ008** | 放置势力标志后没刷新地区 UI | `PlaceToken` 落地区后缺一次地区面板刷新（力量/标志数展示） | ⬜ 待办（表现层） |
| **XQ020** | 存在满足条件的「不结附于地区的附属」时开了 CAT2 | `CardPickChannel.IsCat1` 对 `Attachment` 大类判 false ⇒ 附属候选一律走卡面网格窗（CAT2）；而"结附于地区"与"结附于角色"在窗口形态上应当一致 | ⬜ 待办（表现层开窗分类） |
| **XQ020** | 选了两个不同玩家的卡（非法目标）后，打出的卡停在手牌区外不回手 | 打出被服务端拒绝后，客户端缺"回滚到出手前位置"的收尾 | ⬜ 待办（表现层回滚） |
| **XQ020** | 打出后取消，UI 卡在手牌区外不回手 | 同上：取消路径没有复用手牌归位 | ⬜ 待办（表现层回滚） |
| **领袖** | P1 有领袖 A，P2 的领袖 B 被 MOVE 进 P1 地区并**夺控给 P1**，P1 选不到 B 牺牲 | 规则成立（B 归 P1 ⇒ 超限）；缺口在决策通道：**请求早于快照** ⇒ 客户端拿旧投影开窗（那张卡还挂在原地区，点不到），且回包为空时**静默兜底** | ✅ 已修（先推快照再问 + 补归因日志；`UniqueRule` 同款）；见 11.2 |

### 11.2 领袖：用户澄清后的定论（2026-11-12 二次反馈）

用户澄清：**P1 场上有领袖 A，P2 用 MOVE 把领袖 B 送进 P1 的地区，B 被夺控给 P1**。
运行日志证实了这一点：

```
[EffectEngine] ✓ 持续授予 范·弥尔顿 ← Keyword:领袖          ← B（JC023，P2 的卡）
[领袖] 玩家1 领袖数 2 > 1（德莫斯提尼，大魔法师、范·弥尔顿）  ← A 与 B 同时在 **P1** 的候选里
[领袖] 规则牺牲：范·弥尔顿（玩家1）                          ← 紧接着就直接兜底牺牲了
```

⇒ 上一轮列出的"读法乙"成立：**B 归 P1 ⇒ P1 真有两个领袖 ⇒ 必须问玩家**。
规则口径不变（16.3.10 按**控制者**计），"双方各 1 个共处一地区"仍然合法、不裁决——这两件事别混。

**真根因不在规则，在决策通道的两个缺口：**

| # | 缺口 | 为什么表现为"UI 上选不到那张卡" |
|---|---|---|
| ① | `AskViaGatewayAsync` 在 `RequestChoice` **之前没有推快照** | 领袖裁决由 `MoveToArea` 的进场触点**同步**调起：此刻服务端状态已改（B 已在本地区、已夺控给 P1），但客户端拿到的还是**旧投影**——那张卡在界面上仍挂在原地区/原归属。于是窗口要求选它，场上却"看不见/点不到"，高亮位置也是错的 |
| ② | 回包为空（超时 / 取消 / 无会话）时**静默**兜底 | 日志只有"规则牺牲"，完全无法区分"没网关 / 超时 / 玩家取消 / 越权"。用户报"选不到"时日志与现象对不上，就是这段静默造成的（用户原话："LOG 可能无法体现"） |

**修法**（`LeaderRule.AskViaGatewayAsync`，`UniqueRule` 同款一处不改会复发）：

1. `RequestChoice` 之前调 `ee.TurnManagerRef?.NotifyResolutionSettled()`——先把这次移动投影下发，
   再问玩家（同一条 transport 保序）。
2. `picked == null` 时打印归因（网关未回包 / 玩家取消），不再静默。

**守门**：`Script/Tests/XQLCBugBatch3Tests.cs` 新增 `LeaderGatewayChoiceTests`（2 例）

| 用例 | 锁什么 | 反向验证 |
|---|---|---|
| `TestLeader_有网关时必须先同步投影再问且候选含被移动来的B` | ① 必须下发 `Kind.SelectTarget`、文案含"领袖"；② 候选**含 A 与被 MOVE 来的 B**；③ **快照通知早于提问**；④ 玩家选 A ⇒ 牺牲 A（不是兜底选 B） | 摘掉 `NotifyResolutionSettled()` ⇒ **红**（实际顺序 `ask→push`，正是客户端旧投影开窗的形状） |
| `TestLeader_未夺控仅同地区_不得发裁决请求` | 反例守卫：只移动不夺控 ⇒ 两个领袖共处一地区合法，**不得弹任何窗** | —— 防将来又有人把"选不到 B"误读成"同地区唯一"（上一轮我就这么错过一次） |

**客户端侧同源的一处静默失败**（`ArenaOl.OpenOnlineFieldTargetSelection`）：
候选 UID 解析成实例时，**找不到实例的会被静默丢弃**（`if (inst != null) candInsts.Add(inst)`），
于是高亮与命中集合都少一张，玩家只会觉得"这张点不了"。现在改为：只要有候选在本地投影里找不到实例，
就打印错误并**退回通用决策面板**（按卡名列按钮），把选择权交回玩家，而不是硬撑一个点不动的场点通道。
（触发条件与上面 ① 同源：请求早于快照到达时，客户端确实还没有那张刚被 MOVE/夺控的卡的实例。）

> 🔴 **PM `move` 的第 5 个参数就是"目标玩家"**：`move 2 <B> 1` ＝ 移进地区1、**归属仍是 P2**（不裁决）；
> `move 2 <B> 1 1` ＝ 移进地区1 **并夺控给 P1**（超限、要裁决）。复现本 bug 必须用后者。

### 11.3 本批守门用例（5 条，全绿 + 反向验证）

| 套件 | 用例 | 反向验证 |
|---|---|---|
| `XQ009TurnEndLatentOrderTests` | ① 源码契约：`DoCleanup` 必须调 `ApplyTurnEndLatents`、`DoPassTurn` 不得调；② 正例：登记后未变动 ⇒ 会潜伏；③ 负例：登记后版本号变（正→背→正，仍在场）⇒ 不潜伏 | 三处同时摘 ⇒ ①②③ 中 ①③ 红、② 仍绿（正例本来就是"不变则潜伏"） |
| `XQ010DiscardAttributionTests` | ① 夺控后死亡：`LastControllerBeforeDeath`＝夺控者(1)，且 `ControllerId` 已被重置为拥有者(2)；② 本方卡死亡：死前控制者仍为本方 | 摘掉 `MoveToGraveyard` 的记录 ⇒ 两条都红 |
| `XQ015SnapshotSubCategoryTests` | 投影必须下发「吸血鬼」（`SubCategories`）且把「人类」放进 `RemovedSubCategories` | 摘掉补齐块 ⇒ 红 |

> 🔴 写 `XQ015` 用例时踩到一个坑：只设 `ExternalSubCategoryOverride` 不够——
> `EffectiveSubCategories` 枚举"额外类别"走的是**另一个钩子** `ExternalSubCategoryAdds`
> （生产环境由 `CardManager.CreateCardInstance` 同时装这两个），只设前者会得到"人类没了、吸血鬼也没出现"。
