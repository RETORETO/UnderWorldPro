# LC 原语需求清单（逐卡 · 制作依据）

> **用途**：LC 包（洛城惊变）30 张卡的**原语依赖**一览。做卡前先查本表：`✅已有` 的直接落地，
> `⬜缺` 的先补原语。逐效果完成状态见 `效果台账/玩家卡-LC.md`。
>
> **口径**：卡数按正文口径（剥离括号补充说明，与 `JCEffectSelfAuditTests.StripParens` 一致）。
> **普查日期**：2026-11-07（按「三分类批次 + 全量降频」新流程的普查一步）。

---

## 一、三分类总览

| 类 | 定义 | 张数 | 处理方式 |
|---|---|---|---|
| **A 零新原语** | 纯套用已有动词/关键词/时机 | 16 | 一次 10~15 张批量做，只跑快速门禁 `--only=LC批A,Audit` |
| **B 需新原语** | 依赖未定义关键词/新触发时机/新动作 | 13 | 原语先定语义+负例，卡随后批量 |
| **C 复杂机制** | UI 级 / 区域级持续能力 | 1 | 单独立项 |

---

## 二、新关键词（规则书 16 章 / 引擎均未定义，**语义必须用户拍板，不臆造**）

> 规则书 `16_关键词规则.md` 只定义了 17 个词条（机动/公开/隐匿/撤回/非资产/屏障/杀伤/声望/威名/领袖/道途/灵体/遏制/预测/袭击/XX标志/不能被装备结附）。
> 下列词条在 LC 卡文与全库多包（BQ/CQ/JZ/TK/WM）中高频出现，但 **Card.xml、规则书、引擎均无语义定义**。

| 关键词 | 全库出现 | LC 命中 | 卡文线索（推断，待确认） |
|---|---|---|---|
| **护卫 N** ✅ **已落地 2026-11-07** | ~15+ 张（BQ053/059、CQ017、JZ044、WM005…） | LC007 先人魂魄、LC014 米达伦、LC021 保镖、LC022 退役军人、LC030 海雕 | ✅ **用户 2026-11-07 口径**：持续效果。某地区玩家**战斗分配伤害**时，若对手有「护卫 N」角色，**只有先给该角色分配满 N 点伤害，才能把伤害分配给其他角色**；多个护卫 N 角色＝**这些角色都被分配了（各 N 点）伤害后**，才能分配其他角色；这些护卫角色都要**能正常分配伤害**（不会因多个护卫角色而卡死分配）。机制级，战斗伤害分配约束。**落地见 §8**（含 2026-11-07 追加的三条边界：只约束伤害／横置仍生效／创伤不计入） |
| **创伤 N**（作为关键词）✅ **已落地 2026-11-07** | 多张 | LC002 黄雀（创伤袭击1）、LC016 江月（创伤1）、LC018 构装体（获得创伤3）、LC025 匕首（获得创伤1） | ✅ **用户 2026-11-07 口径**：持续能力。**战斗伤害获胜时，可以把最多 N 点伤害变为创伤**；一个地区内多个创伤角色**数值叠加**。**UI 改造战斗对抗获胜窗口**：有创伤效果角色参与战斗并获胜时，分配伤害窗内出现带 -/+ 的输入框，可设定「多少伤害变创伤」，默认值＝min(总战斗伤害, 总创伤值)、且不得超过这两个值；有按钮切换「分配创伤模式」；伤害分完还有创伤未分配→自动切创伤模式，反之自动切伤害模式；**创伤与伤害全部分配后才能点确认**；卡面原「被分配x点伤害」若另有创伤则增一行「被分配X点创伤」。机制级，战斗伤害转化 + UI。**⚠ 分配守恒与 +/- 置灰规则见 §七（用户 2026-11-07 追加，实现时必须照此判定，别凭直觉写）**。**落地见 §7.6** |
| **混乱** ✅ **已落地（含 2026-11-22 复核）** | 多张（JC064/133 FAQ 提及） | LC004 卡德兰大王 | 持续效果：具有混乱的角色**每一次进入地区**（从手牌打出／翻面现身／`move` 命令／别卡置入／墓地回场）都随机决定落点；**原先指定的落点不作数**，随机池＝当前全部地区（含原地区 ⇒ 有概率不变），不能随机进入戒严地区。争夺区→争夺区的机动不重掷；暗藏派遣不判定。**「因混乱进入仅有自身单独存在的地区须消灭自身」是错误解读，2026-11-22 已删除** |
| **永恒** | 1 张 | LC015 莲月合一 | FAQ 已明：「若此卡已置入场中，不会因任何能力置入墓地（但此卡在堆叠中可被抹除现实指定）」 |
| **先兆** | 1 张 | LC014 米达伦 | 「手牌行动，先兆（从手中展示此牌）」——手牌行动的一种修饰（先展示再发动） |
| **护盾 N** | 多张 | —（LC 暂未见） | 与「护盾标志」相关（「护盾标志。X 等于该角色牌的印刷费用」），全库 BQ/CQ 等有「杀伤4 护卫4 护盾2」 |
| **传闻** | 少量 | — | 「非资产 传闻 混乱 护盾1」 |
| **不能移动** | 少量 | — | 「【暴露】非资产 混乱 不能移动」 |

---

## 三、新触发时机 / 动作 / 谓词（引擎缺口）

> ✅ **2026-11-08 状态更新（收尾）**：本表是**批B 当时的缺口快照**（保留作判据来源，不要删）。
> 表内缺口**已全部落地**——受创伤/受伤害时机、免付费现身、可变费用减免、墓地行动、先兆、创伤袭击、
> 复活到死亡地、持续检视牌库顶、LC015 的免付费＋免忠诚与**永恒**，详见 **§十**。
> 卡包内不再是"卡等原语"，而是**原语等新卡**（`⬜ 未开始 0`，见《效果台账/玩家卡-LC》）。

| 原语 | LC 命中 | 说明 |
|---|---|---|
| **受创伤时触发**（`OnTrauma` 类时机） | LC006 瓦尔德修士「当受到创伤时抓两张牌」 | 引擎有 `DealDamageToInstance(..., isTrauma)` 收口，但无「受创伤」广播时机 |
| **受伤害时触发 + 反弹创伤** | LC007 先人魂魄「受到伤害时，对本地区另一目标造成等量创伤」 | `DamageRedirect` 是「改道」（伤害改去别人），本卡是「受了伤害后反弹等量创伤」——不同 |
| **复活**（死亡后移回场上原地区） | LC009 辟邪十字架「宿主死亡→移回场上原地区并横置」 | 可复用 `LastDeathAreaUid`（XQ 批B 已立），但「从墓地回场原地区」无专用动词 |
| ~~**计数结附**（每有 N 个 X 附属结附）~~ | ~~LC030 海雕~~ | ✅ **已落地 2026-11-07**：`EffectValueResolver` 新增计数表达式 `计数:结附附属:子类别:主体`，配 `ContinuousPrereqSpec.ScaleExpr` 用（线性叠加）。⚠ 与「若结附有 X 则 +N」的**布尔**前提（`PrereqKind.HasAttachedSub`，LC018）是两回事，别混 |
| **持续检视牌库顶**（UI 级） | LC001 西比尔「持续：随时检视牌库顶牌」 | `Predict` 是一次性「看 X 张重排」、`Inspect` 是一次性「私密看某张」，都不是「持续可见牌库顶」——C 类 |
| **SacrificeChoice 多类别**（待确认） | LC004 卡德兰大王「各牺牲一个角色、一个附属、一个暗藏者和一个资产」 | 需确认 `SacrificeChoice` 是否支持一次多类别 |
| **免付费现身**（`Uncover` 无免付费分支） | LC002 黄雀「令其现身，且不需支付其费用，但仍需满足其忠诚需求」 | 现有 `UncoverTrigger` 是「无偿现身」的通用路径，但「印刷费用≥5 的敌方角色进入本地区」这个触发条件的细粒度筛选未开 |
| **可变费用减免**（−N，N 随横置数变） | LC008 破除「每横置一个僧侣，所需费用减少 1」 | 现有四种 `ExtraCostKind` 都是二值代价，表达不了「可选任意数量、每个减 1」 |
| **墓地行动**（从墓地发动的激活能力） | LC026-3 莫洛托夫鸡尾酒「墓地行动1，横置一个名为无知路人的本方角色：……」 | `ActivateEligibility` 只有手牌分支。⚠ ≠ `PlayableFromGraveyard`（那是"从墓地**打出**"），这里是"在墓地里**发动激活能力**" |
| **先兆**（手牌行动的前置展示修饰） | LC014 米达伦「行动，先兆（从手中展示此牌），2：……」 | 全库零命中。语义＝发动前先把这张手牌公开展示（让对手看见），再走正常手牌行动流程 |
| **创伤袭击 N**（复合词条） | LC002 黄雀「创伤袭击1」 | 全库只有独立的 `Kill(n)`（杀伤）与 `Trauma(n)`（创伤），没有合成词条。「创伤袭击1」有两种读法（「创伤1 + 袭击1」／「袭击时造成 1 点创伤」），**需用户拍板** |

---

## 四、逐卡清单（30 张）

`状态`：`✅A`＝零新原语；`🟡B`＝需新原语；`🔴C`＝复杂机制。

| 卡号 | 卡名 | 卡面要点 | 需要的原语 | 状态 |
|---|---|---|---|---|
| LC001 | 西比尔 | 持续：随时检视牌库顶牌 | **持续检视牌库顶**（UI 级） | 🔴C |
| LC002 | 程安国「黄雀」 | 威名 隐匿 创伤袭击1；敌方高费角色进场时现身（免费用、仍需忠诚） | **创伤袭击 N** + `EnterTriggerOther` + `Uncover` | 🟡B |
| LC003 | 希妲「渡鸦」 | 撤回；行动横置：给「猛禽」副名目标机动 | `Withdraw` + `Tap` + `Gain(机动)`（副名筛选待核） | 🟡 **卡面正确、数据缺依赖**（B2 体检 2026-11-11）：`TargetRestriction.SubCardName="猛禽"` 判定本身正确，但**全库 `.tres` 的 `SubCardName` 赋值数＝0** ⇒ 候选恒空、能力不可发动。「猛禽战术小组」这组副名卡在 `Card.xml` 741 个卡块里没有独立卡块 ⇒ **待该卡组制作时一并补副名数据**（同根：JZ009/WM013/MSJZ01） |
| LC004 | 卡德兰大王 | 领袖 混乱；进场强制触发：各弃1手牌、各牺牲角色+附属+暗藏者+资产 | **混乱** + `SacrificeChoice` 多类别 | 🟡B |
| LC005 | 教堂执事 | 若资产区有【圣】，给本地区另一目标 +1防标志 | `PlaceCounter` + 条件 | ✅A |
| LC006 | 瓦尔德修士 | 受创伤时抓两张牌 | **受创伤触发** | 🟡B |
| LC007 | 先人魂魄 | 灵体 护卫1；受伤害时反弹等量创伤 | **护卫** + **受伤害触发+反弹创伤** | 🟡B |
| LC008 | 破除 | 额外费用横置僧侣减费；消灭非人类非天使 | 费用减免 + `Destroy` | ✅A |
| LC009 | 辟邪十字架 | 结附；僧侣减费；宿主死亡→复活回原地区 | **复活** | 🟡B |
| LC010 | 圣公会教堂 | 结附地区；本方僧侣光环 +1防；移除创伤标志+预测 | `IsAura` + `RemoveCounter` + `Predict` | ✅A |
| LC011 | 荒野长老 | 赢调查对抗略过战斗；黄昏地区屏障 | `OnInvestigationWon` + `SkipAreaCombat` + `Barrier` | ✅A |
| LC012 | 阿瓦隆隐士 | 快速行动横置：给本地区本方目标 +1防 | `Gain` + `Tap` | ✅A |
| LC013 | 远古先祖的回应 | 预测1 抓牌 威胁进度-1；封印黄昏地区 | `Predict`+`Draw`+`Seal`（威胁进度战役专用） | ✅A |
| LC014 | 米达伦 | 灵体 唯一 屏障 手牌行动先兆；防止目标圣贤伤害 | **先兆** + 防伤害 | 🟡B |
| LC015 | 莲月合一 | 结附秘社 唯一 永恒 屏障；封印名为江莲/江月；免费用；回收法术阴牌 | **永恒** + `Search(名称:)`+`Seal` + 费用减免 + 回收 | 🟡B |
| LC016 | 江月 | 创伤1；准备步骤检索法术阴牌置墓洗牌+放势力标志 | **创伤 N** + `Search`+`Shuffle`+`PlaceToken` | 🟡B |
| LC017 | 江莲 | 屏障；准备步骤封印墓地法术阴牌+预测 | `Seal` + `Predict` | ✅A |
| LC018 | 防暴构装体九 | 秘社限定 唯一；结附武器则获得创伤3；死亡触发 AOE | **创伤 N** + `OnCardDied` + AOE | 🟡B |
| LC019 | 外科医生 | 公开 行动2：移除目标所有创伤标志 | `RemoveCounter` | ✅A |
| LC020 | 心理咨询师 | 进场触发：移除目标所有创伤标志 | `RemoveCounter` | ✅A |
| LC021 | 称职的保镖 | 公开 护卫1 | **护卫** | 🟡B |
| LC022 | 退役军人 | 公开 护卫1 | **护卫** | 🟡B |
| LC023 | 安格鲁「荆棘」 | 现身触发：横置自身和目标 | `UncoverTrigger` + `Tap` | ✅A |
| LC024 | 林中女巫 | 进场触发：预测2 抓牌 | `Predict` + `Draw` | ✅A |
| LC025 | 白银匕首 | 结附人类；持续获得黑刀+创伤1 | `Attach` + `Gain` + **创伤 N** | 🟡B |
| LC026 | 莫洛托夫鸡尾酒 | 结附；牺牲横置+造成创伤；墓地行动移回手 | `Attach`+`Sacrifice`+`DealTrauma`+`MoveToZone` | ✅A |
| LC027 | 狙击 | 非资产；行动造成1创伤 | `DealTrauma` | ✅A |
| LC028 | 刑讯 | 非资产 不能被响应；消灭暗藏者 | `PlayTiming.NonResponsive` + `Destroy` + **`TurnManager.IsStackLockedByNonResponsivePlay`** | ✅ **已落地（2026-11-11 批2，用户裁定）**：堆叠里有声明该条的卡未结算时，**打出与激活都不允许**，**只有触发效果不拦**。判据统一收口 `TurnManager.IsStackLockedByNonResponsivePlay`，消费点 3 处（`PlayCard` 门禁 / `ActivateEligibility.CheckActivateCore` / `EffectEngine.ActivateAbility`）。同款卡（BH053/BQ015/JZ042/JZ055 等）制作时自动生效。守门 `LC028CannotBeRespondedTests` 6 例 |
| LC029 | 组织营救 | 快速行动选一项：移回手 / 获名誉点 | `Bounce` + 选择一项（名誉点战役专用） | ✅A |
| LC030 | J·罗伯茨「海雕」 | 护卫2；每有一个武器结附 +黑刀 +1防 | **护卫** + **计数结附** | 🟡B |

---

## 五、下一步（待用户拍板）

1. **新关键词语义**：护卫 N / 创伤 N / 混乱 / 永恒 / 先兆（+ 护盾 N / 传闻 / 不能移动）——需用户给语义口径或指向参考文档。
2. **A 类 16 张**无阻塞，可立即批量开工。
3. **全量回归**降频为「每完成 LC 包（或每 2~3 批 / 每次提交前）一次」。

---

## 六、批A 落地进度与再分类（2026-11-07）

> 落地时发现：原判「✅A＝零新原语」的 16 张里，**9 张确实零新原语（＋3 个小原语纯加）已落地**；
> **7 张实际需要新原语 / 战役机制 / 用户澄清**，按「不得据卡文臆造」不予落地，逐卡列明阻塞点。

### 6.1 已落地（编译 + fast 门禁全绿）

| 卡号 | 卡名 | 落地要点 |
|---|---|---|
| LC003 | 希妲"渡鸦" | `Withdraw` + `CharacterActivated(行动,横置)` + `Gain{"机动","1","目标"}`（`SubCardName="猛禽"` 筛选） |
| LC012 | 阿瓦隆隐士 | `CharacterActivated(快速,横置)` + `Gain{"防御","1","目标"}`（本地区本方，排除自身） |
| LC017 | 江莲 | `Barrier` + `OnTurnStarted` + `Seal{"墓地","自身","","子类别:法术,阴"}` + `Predict` |
| LC019 | 外科医生 | `Public` + `CharacterActivated(行动,2)` + `RemoveTrauma{"目标"}`（全清） |
| LC020 | 心理咨询师 | `EnterTrigger` + `RemoveTrauma{"目标"}`（全清） |
| LC023 | 安格鲁"荆棘" | `UncoverTrigger` + `Tap{"自身"}` + `Tap{"目标"}` |
| LC024 | 林中女巫 | `EnterTrigger` + `Predict{"2"}` + `Draw{"1"}`（ThenDependent） |
| LC027 | 狙击 | `NonAsset` + `OnSorceryCast` + `DealDamage{"1","创伤"}` |
| LC028 | 刑讯 | `NonAsset` + `PlayTiming.NonResponsive` + `Destroy{"目标"}`（暗藏者） |
| **LC005** | 教堂执事 | **B 类补谓词后落地（用户 2026-11-07 拍板时机＝进场触发）**：`EnterTrigger` + `Forced` + `Condition{Prereq="DomainLoyaltyAtLeast", Param="圣,1"}` + `PlaceCounter{防御力标志,1,目标}`（**2026-11-09 用户裁定改为真标志**：每个标志提供 +1 防御力，`CardInstance.RebuildAttributeFields` 末尾按 `Counters` 加算、`CardManager.Add/RemoveCounter` 变动后重算；可叠加、可被"移除/搬运标志"取走；不限敌我、排除自身） |

**配套纯加原语**：`DealDamage` 加 `"创伤"` 标记、`Seal` 加 `"墓地"` 来源、`RemoveTrauma` 新动词（含本轮补 `Args[1]` 数量位）。

### 6.3 批 A 收口（2026-11-07）

| 项 | 结果 |
|---|---|
| 用例 | 新增 `Script/Tests/LCCardBatchATests.cs` **24 例**（结构 9 ＋ 行为/负例 11 ＋ LC005 的 4 例），已注册进 `TestsRunner` |
| 台账 | `效果台账/玩家卡-LC.md` 14 条效果标 `✅ 已核查`（本包 62 ⬜ → 48 ⬜ / 14 ✅） |
| 门禁 | `--only=LCCardBatchA` **24/24** 绿；`--tier=fast` 22 套件 / 172 例 / 0 失败 |
| 全量 | `lc_batchA_full2`：260 套件 / 2398 用例 / 725115ms（批A 收口时）；`lc005_full`：261 套件 / 2425 用例 / 737745ms（含 LC005 ＋ `LCEffectSelfAuditTests`）；`lc_trauma_full`：262 套件 / 2441 用例 / 735024ms（含创伤 N ＋ `LCTraumaAllocationTests` 16 例）；**`lc_guard_full`：263 套件 / 2457 用例 / 0 失败 / 引擎错误 0 / 741311ms**（含护卫 N ＋ `LCGuardAllocationTests` 16 例） |
| 负例 | 4 组实测，各自红在预期断言上（见下） |

**负例实测（改坏 → 必须红 → 已还原）**

| 组 | 临时改动 | 红在 |
|---|---|---|
| 1 | `bool isTrauma = false`（去掉 `HasArg("创伤")`） | `TestLC027_造成创伤而不是伤害`「期望 1 实际 0」 |
| 2 | `amtArg` 硬写 `"全部"`（忽略 `Args[1]` 数量位） | `TestRemoveTrauma_数量位只移除指定点数`「期望 2 实际 0」 |
| 3 | 跳过 `FilterSealHandCandidates`（墓地不筛） | `TestLC017_墓地无合格牌则不封印`「期望 Graveyard 实际 SealedZone」 |
| 4 | 同时去掉 LC003 的 `SubCardName` 与 LC012 的 `Friendly` | 结构 2 条 ＋ 行为 2 条共 4 条一起红（各红在自己那一侧，互不掩盖） |
| 5 | `bool okL = true`（`DomainLoyaltyAtLeast` 恒真） | `TestLC005_圣忠诚谓词`「资产区没有【圣】⇒ 不满足」＋ `TestLC005_无圣忠诚不加防`「期望 2 实际 3」 |
| 6 | 领域写死 `MagicDomain.Mind`（忽略 `param`） | `TestLC005_圣忠诚谓词`「有 1 张【圣】⇒ 满足」＋ `TestLC005_进场给目标加防`「期望 3 实际 2」 |
| 7 | LC005 误加 `Restrictions=[Friendly]` | 结构 1 条「没写本方 ⇒ 不限敌我」＋ 行为 1 条「双方角色都在候选里」 |

**两个踩到的假绿陷阱（后续批次照此避开）**

1. **`TargetZonePool.Matches` 判不了「自身」**——它只看单卡属性，不看"这张卡是不是效果来源"。
   「另一个」`CanTargetSelf=false` 必须走候选收集 `CollectUnified(spec, …, source)` 才测得到。
   更隐蔽的一层：拿 LC003 **本体**当"自身"时，它本来就因副名不是「猛禽」被筛掉 ⇒ 断言**假绿**；
   要造一张**同副名**的探针当来源，这条断言才有鉴别力（本批已改成这样）。
2. **创伤打满防御会让卡死亡，进墓地 `ResetToBaseState` 清掉 `Trauma`**——造创伤的探针必须调高 `Defense`
   （本批踩到「前置：目标有 3 点创伤 期望 3 实际 0」，原因是 3 创伤 ≥ 2 防御 ⇒ 当场死亡）。


### 6.2 需再分类（未落地，不臆造）

| 卡号 | 卡名 | 阻塞点 | 建议分类 |
|---|---|---|---|
| ~~LC005~~ | ~~教堂执事~~ | ~~无时机词 + 神圣忠诚谓词~~ | ✅ **已落地**（见 6.1） |
| LC008 | 破除 | "额外费用：横置任意数量本方僧侣、每横置一个减1费"＝新 `ExtraCostKind` | 🟡B |
| LC010 | 圣公会教堂 | 光环"本方**僧侣**"需子类别筛选（`IsAura` 无）；"横置一个**本地区**本方僧侣"代价无本地区限制 | 🟡B |
| LC011 | 荒野长老 | "位于**黄昏地区**"需新 `PrereqKind`（地区子类别）；`OnInvestigationWon`+`SkipAreaCombat`+屏障本身可表达 | 🟡B |
| LC013 | 远古先祖的回应 | "威胁进度-1"战役专用（引擎无）；"封印于目标**黄昏地区**"需地区子类别筛选 | 🟡B（战役） |
| LC026 | 莫洛托夫鸡尾酒 | "墓地行动1"＝从墓地发动的激活能力（`Scope=Graveyard`，≠`PlayableFromGraveyard`）；横置指定名角色代价 | 🟡B |
| LC029 | 组织营救 | 二选一含"获名誉点"＝战役专用（引擎无此资源） | 🟡B（战役） |

---

## 七、创伤分配守恒与 +/− 置灰规则（用户 2026-11-07 追加口径，实现前必读）

> 这一节是「创伤 N」UI 的**判定真源**。做战斗对抗获胜窗口时照此写，不要凭直觉。

### 7.1 点数守恒（总账）

```
创伤可分配点数 + 伤害可分配点数 = 战斗对抗获胜总点数
```

- 即：**转换出来的创伤不是"额外加"的点数，而是从获胜总点数里划转**。
- 设：`WIN`＝本次获胜总点数，`T`＝当前设定的创伤转换点数，`D`＝已分配的伤害点数，`TR`＝已分配的创伤点数。
- 恒等式：`T + (WIN − T) = WIN`，且 `D + TR = WIN`（全部分配完时）。

### 7.2 「+」按钮置灰条件（不能再转换更多创伤）

判据（用**转换值 + 已分配伤害值**表达，与用户口径一致）：

```
T + D ≤ WIN    →  「+」可用
T + D = WIN    →  「+」置灰（已无剩余可分配伤害，再转就没有伤害可分了）
```

- 用户原文场景：「一开始设定转换 0 点创伤、分配了 n 点伤害」⇒ `T=0, D=WIN` ⇒ `T+D = WIN` ⇒ **「+」置灰**。
- 等价说法：「还能加创伤」⇔ 剩余可分配伤害 > 0 ⇔ `WIN − D − T > 0`。

### 7.3 「−」按钮置灰条件（不能再减少创伤）

```
T = TR（已分配创伤点数）  →  「−」置灰
```

- 用户原文场景：「已经分配 n 创伤的时候，转换点数 = n」⇒ `T = TR = n` ⇒ **「−」置灰**。
- 语义：已经分出去的创伤不能再"撤回"成伤害，所以转换值不能低于已分配创伤数。
- 注意 `T` 的下界是 `max(0, TR)`；上界相关的是 7.2。

### 7.4 模式自动切换 / 确认键（重申，与 §二 一致）

- 伤害分配完仍有创伤未分配 ⇒ 自动进入「分配创伤模式」；反之自动回「伤害分配模式」。
- **创伤与伤害全部分配完**（`D + TR = WIN`）后才允许点「确认」。

### 7.5 实现落点提示

- 守恒校验只做**一处**：窗口提交前的统一校验函数，别在多个按钮回调各写一份。
- `+`/`−` 的可用性＝纯函数 `(WIN, T, D, TR) → (canPlus, canMinus)`，与 UI 刷新解耦，便于写负例（把判据改成 `+`/`−` 必须红在预期断言上）。

### 7.6 已落地（2026-11-07）

**一句话**：规则全部收进 `Script/Manager/TraumaAllocationRule.cs` 一个静态类（纯函数、无状态），
UI（`OnlineStrengthWindow`）与服务端（`CombatManager`）**都只调它**，不许各自再判一遍。

| 落点 | 文件 | 职责 |
|---|---|---|
| **唯一判据** | `Script/Manager/TraumaAllocationRule.cs`（新建） | `DefaultConverted`（默认 T）／`MaxConverted`／`CanPlus`／`CanMinus`／`CanConfirm`／`Validate` |
| 关键词授予 | `Script/Data/Effects/KeywordEffects.cs` `Trauma(int amount=1)` | `Continuous`+`Scope=AreaZone`+`ContinuousGrants{Kind="Attribute",Value="创伤"}`（**与 `Kill(n)` 完全同构**） |
| 属性通道 | `Script/Manager/EffectEngine.cs` `Gain` 的 `case "创伤":` | 不改这一句就会掉进 `default` 变成 `Keyword`（`Gain{"创伤"}` 会静默变成授予关键词、数值无效） |
| 上限求和 | `Script/Manager/CombatManager.cs` `TraumaCapacity(areaUid, winner)` | 与 `KillBonus` 同构：按 `ParticipatedInCombat` 过滤（本方＋角色＋**未横置**），同地区求和 |
| 下发 | `Script/Net/IInputGateway.cs` `ChoiceRequest.TraumaCapacity` | `0` ＝ 旧行为（不弹创伤那一路） |
| 回传 | `Script/Net/IInputGateway.cs` `ChoiceResult.SelectedTraumaAmounts` | 与 `SelectedUids` **同序等长**；未回传＝全 0 |
| 结算 | `CombatManager.ResolveStrengthDamageAsync` | 先整理 `plans` → `Validate` **唯一一次**校验 → 不通过**整批拒绝** → 逐卡分**两笔**落地（`isTrauma:false` 后 `isTrauma:true`） |
| UI | `Script/UI/OnlineStrengthWindow.cs` + `Scenes/Net/OnlineStrengthWindow.tscn` | 双池 `_damage`/`_trauma`＋`_converted`；`RefreshAll()` 是**唯一** UI 状态出口；`＋`/`−`/确认一律读纯函数 |
| 卡面 | `Script/UI/CardUI.cs` `SetAllocationDisplay(damage, trauma)` | 两行文本「分配伤害 N 点」「分配创伤 M 点」（旧 `SetDamageAllocation` 保留转调） |
| 回包组装 | `Script/UI/ArenaOl.cs` | 两字典并集 → 逐卡填 `SelectedAmounts`／`SelectedTraumaAmounts`（**同序等长**） |

**两个「不加会出事」的点**

1. **`EffectEngine` 的 `case "创伤":` 不是可选优化**。`Gain` 的属性分支是一串 `case`，落到 `default` 就当关键字处理：
   卡上会显示"创伤 2"，但 `TraumaCapacity` 读属性永远是 0，窗口根本不出现创伤那一栏（**静默失效**，且负例能抓到"期望 2 实际 0"）。
2. **`Validate` 故意不校验"必须正好分完"**。那是 UI 约束（`CanConfirm`）。旧版允许剩余点数**流失**（玩家只分一部分也能确认，
   少分的就没了）——服务端若强制 `D+TR == WIN` 会**改变旧行为**，违反"纯加"纪律。
   所以 `Validate` 只拦**越界**（`T > WIN`／`T > CAP`／`D<0`／`TR<0`／`D+TR > WIN`／`TR > T`），不拦"少分"。

**测试**：`Script/Tests/LCTraumaAllocationTests.cs` **16 例**
＝纯函数判据 7（默认值／`+`／`−`／确认／校验／上下界）＋关键词 3（结构／属性读写／`Gain` 通道）＋上限求和 3（参战未横置／敌方不计／无词条为 0）＋端到端 4（两笔分别落地／创伤超额整批拒绝／伤害超额整批拒绝／无创伤时旧回包行为不变）。

**负例实测（改坏 → 必须红 → 已还原）**

| 组 | 临时改动 | 红在 |
|---|---|---|
| 1 | `CanPlus` 的 `<` 改 `<=` | 等号边界（`T+D == WIN` 时 + 应置灰） |
| 2 | `TraumaCapacity` 改成只看 `ControllerId` | 「期望 2 实际 3」（横置的角色不该提供上限） |
| 3 | `CanConfirm => true` | 「伤害 3 + 创伤 0 = 3 ≠ 4」 |
| 4 | 跳过 `Validate` | 「期望 0 实际 1」＋「期望 0 实际 4」（两笔都被超额接受） |
| 5 | 两笔都写 `isTrauma:false` | 「期望 2 实际 4」（创伤被当伤害记账） |
| 6 | `case "创伤":` 改名 | 「期望 2 实际 0」（属性通道断了） |

**尚未做（后续批次）**：4 张带「创伤 N」的卡（LC002/016/018/025）**还没落卡**——关键词原语已就绪，落卡只是接线。
`CardInstance.Trauma`（规则书 13.1）此前已有的"创伤与伤害并计死亡／不被防止伤害拦截"语义**未动**。

---

## 八、护卫 N 落地记录（2026-11-07）

> §二 那句口径只是"保护型"的骨架。落地前逐条追问了四件事，**用户回答已作为最终口径**记在下面，
> 后续做全库其它包的护卫卡（BQ053/059、CQ017、JZ044、WM005…）一律照此，不要再问一遍。

### 8.1 四条拍板（用户 2026-11-07）

| # | 问题 | 用户回答 |
|---|---|---|
| 1 | 核心语义：保护型（先填满）／资格型（仅可承伤）／两者皆是 | **A 保护型**：「填满才能分配别人」。但**追加一条**——「**仅仅只有伤害需要优先填满护卫，创伤可以无视护卫分配**」 |
| 2 | 已【横置】的护卫是否仍强制先吃伤害 | **仍拦**：「只要在争夺区就生效」（**不套** `ParticipatedInCombat` 的"未横置"口径） |
| 3 | 创伤划转出来的点数算不算"已分满 N" | **不计入**：「只有实打实的伤害算」 |
| 4 | 是否顺带改「地区附属能不能承伤」 | **不改**；并且用户反问"这里有什么矛盾"，核查后确认**没有矛盾**（见 8.2） |

### 8.2 关于 `XG044 街垒` 的核查结论（曾疑为矛盾，实为无矛盾）

卡文：`结附于目标地区 护卫2 持续：街垒可视同角色般被分配战斗伤害，且会因受到致命伤害而被消灭。`
数据：`Defense = -1` ⇒ `CardInstance.HasDefense == false` ⇒ `IsLegalStrengthTarget` 直接返回 false。

**结论**：街垒现在**根本不在承伤候选里**，所以不存在"代码多给了候选"的矛盾；
卡文那句「可视同角色般被分配战斗伤害」是**它自己那条持续效果**该做的事（尚未实现，属 XG 包），
**不是**「护卫」的通用语义。⇒ `IsLegalStrengthTarget` **不动**。

但这条探查反而定下了必须守的护栏：**只有"合法承伤目标"才进护卫判据集合**。
否则一张不能承伤的护卫卡会被要求"先填满 N 点"而永远填不进去 ⇒ 真正的死锁。
`CombatManager.GuardNeeds(targets)` 直接以 `CollectStrengthTargets` 的结果为输入，就是为了这条。

### 8.3 判据与落点

一句话：**规则全部收进 `Script/Manager/GuardAllocationRule.cs`（纯函数），UI 与服务端都只调它。**

| 落点 | 文件 | 职责 |
|---|---|---|
| **唯一判据** | `Script/Manager/GuardAllocationRule.cs`（新建） | `IsSatisfied`／`CanAssignDamage`／`RemainingRequired`／`Validate` |
| 关键词授予 | `KeywordEffects.Guard(int amount=1)` | `Continuous`+`AreaZone`+`ContinuousGrants{Kind="Attribute",Value="护卫"}`（与 `Trauma(n)`/`Kill(n)` 同构） |
| 属性通道 | `EffectEngine.Gain` 的 `case "护卫":` | 漏了会落 `default` 变 `Keyword` ⇒ 属性恒 0 ⇒ **护卫完全不生效**（与当年 `杀伤` 落 default 同一个 bug） |
| 收集 | `CombatManager.GuardNeeds(List<CardInstance> targets)` | 与 `targets` **同序**；只读属性，**不**做未横置过滤；输入必须是合法承伤目标 |
| 下发 | `ChoiceRequest.GuardAmounts`（`List<int>`） | 与 `OptionUids` 同序；空/全 0 ＝ 无约束 ＝ 旧行为逐字一致 |
| 结算复检 | `CombatManager.ResolveStrengthDamageAsync` | 汇总 `dmgByUid`（**只汇总伤害，不加 `tr`**）→ `Validate` → 不通过**整批拒绝** |
| UI | `OnlineStrengthWindow` | `SetGuardNeeds` 注入需求；伤害池的「增加」方向走 `CanAssignDamage`；创伤池**不拦**；卡面第三行显示「护卫N（已分伤害x/N）」；提示行显示"还须分 X 点" |
| 卡面 | `CardUI.SetAllocationDisplay(damage, trauma, extraLine = null)` | 第三行可选；缺省 null ⇒ 与旧文本逐字相同 |

**判据本体的形状**（三条，缺一条就漏）：
1. 目标自己有护卫 ⇒ **恒可**加分（这正是"不互锁"的来源：总伤害 < ΣN 时伤害全落护卫卡上，不会谁都不能分）；
2. 目标没有护卫 ⇒ **所有**护卫目标都必须已分满各自 N 点（不是合计 ΣN）；
3. `Validate` 只拦"还有护卫没满却给非护卫分了"，**不拦少分**（与创伤同一条纪律：旧版允许剩余流失）。

### 8.4 测试

`Script/Tests/LCGuardAllocationTests.cs` **16 例**
＝纯函数 5（无护卫不限制／未填满只能给护卫／多护卫各自填满／剩余求和／服务端复检）
＋关键词 3（结构／属性通道读写／`Gain` 通道）
＋收集口径 3（横置仍生效／只收败方承伤目标／无词条为 0）
＋端到端 5（越权整批拒绝／填满后可分别人／伤害不足全给护卫／创伤无视护卫／创伤不计入填满）。

**负例实测（改坏 → 必须红 → 已还原）**

| 组 | 临时改动 | 红在 |
|---|---|---|
| 1 | `CanAssignDamage` 非护卫分支改 `return true`（取消"先填满"） | 「护卫没填满 ⇒ 非护卫目标不可分」＋「仍不能分给别人」（2 条） |
| 2 | `Validate` 直接 `return null`（关闭服务端复检） | 「护卫 1/2 却给 non-guard 分了 3 点 ⇒ 必须拒绝」＋「整批拒绝 ⇒ 护卫身上也不落地｜期望 0 实际 1」＋「创伤不计入填满｜期望 0 实际 1」（3 条） |
| 3 | `GuardNeeds` 加 `if (c.IsTapped) g = 0;`（误套未横置口径） | 「横置的护卫仍然算｜期望 2 实际 0」 |
| 4 | 复检汇总改成 `dmg + tr`（把创伤算进护卫需求） | 「创伤无视护卫｜期望 2 实际 0」＋「创伤不计入填满｜期望 0 实际 1」（2 条） |
| 5 | `case "护卫":` 改名（模拟落 default） | 「`Gain{"护卫",2}` 记进属性通道｜期望 2 实际 0」 |

### 8.5 尚未做

5 张 LC 护卫卡（LC007/014/021/022/030）**还没落卡** —— 关键词原语已就绪，落卡只差接线
（LC007 还额外缺「受伤害时触发 + 反弹创伤」时机，见 §三；LC030 的计数谓词已在 §九 补上）。
全库其它包的护卫卡同理。

---

## 九、批B 落地记录（2026-11-07）

> **一句话**：13 张 B 类卡落地（7 张全实现、6 张部分实现），配套 **6 个纯加原语**，全部「缺省＝旧行为逐字不变」。
> 另有 7 条效果明确标 ⛔ 阻塞（见 §三 与 `效果台账/玩家卡-LC.md`）。

### 9.1 六个纯加原语（都不改老路径）

| # | 原语 | 落点 | 缺省 | 谁用 |
|---|---|---|---|---|
| 1 | **光环子类别筛选** `EffectData.AuraFilterSubCategory` | `EffectEngine.IsAuraTargetEligible` | `""`＝不限 | LC010 本方**僧侣**光环 |
| 2 | **代价本地区限定** `CardCostSpec.LocalZoneOnly` | `EffectEngine.IsLegalCardCost`（候选与权威复检**共用**一处） | `false`＝不限 | LC010 横置**本地区**僧侣 |
| 3 | **结附子类别前提** `PrereqKind.HasAttachedSub` | `EffectEngine.EvaluatePrereq` | 新枚举值，老卡不引用 | LC018 「若结附有武器」 |
| 4 | **地区子类别前提** `PrereqKind.AreaHasSubCategory` | 同上（内部走 `AreaManager.AreaHasSubCategory`） | 同上 | LC011 「位于黄昏地区」 |
| 5 | **结附计数表达式** `计数:结附附属:子类别:主体` | `EffectValueResolver.CountAttachedSub` | 新语法，旧表达式不受影响 | LC030 「每有一个武器附属」 |
| 6 | **检索去向「墓地」** `Search` 的 `Args[1]` | `EffectEngine.ApplySearchDestination` 的 `case "墓地":` | 其它去向原样 | LC016 「置于你的墓地」 |

**三条必须记牢的判据差别**（写错就静默失效或数值翻倍）

1. **`HasAttachedSub`（布尔） vs `计数:结附附属`（线性）**
   - 「**若**结附有武器**则** +3」⇒ 布尔前提，多把武器**仍是 +3**（LC018）；
   - 「**每有一个**武器附属结附**就** +1」⇒ `ScaleExpr` 线性（LC030）。
   - 两者写成对方都会「看起来能跑」，但一张会少加、一张会多加。
2. **`Attribute:黑刀` 必须与 `Icon:黑刀` 同时写**
   - `Icon` 只管**存在性与展示**，`Attribute` 才管**数值**。只写 `Icon` ⇒ 卡面有黑刀标记但战斗值不变（LC025/LC030 都踩过）。
3. **`LocalZoneOnly` 的候选与复检必须共用同一个判定**
   - `IsLegalCardCost` 同时被「候选收集」和「提交时权威复检」调用。分成两处写 ⇒ 前端能选、提交被拒（或反之绕过约束）。

### 9.2 十三张卡

| 卡号 | 卡名 | 实现 | 要点 / 近似 |
|---|---|---|---|
| LC002 | 程安国「黄雀」 | **部分**（威名 + 隐匿） | 第 3 条「创伤袭击1」、第 4 条「免付费现身」⛔ 阻塞 |
| LC007 | 先人魂魄 | **部分**（灵体 + 护卫1） | 第 3 条「受伤反弹等量创伤」⛔ 阻塞 |
| LC008 | 破除 | **部分**（消灭非人类非天使） | 第 1 条「额外费用每横置减 1」⛔ 阻塞 |
| LC010 | 圣公会教堂 | **全** | 光环 + 本地区僧侣代价 + `RemoveTrauma` + `Predict` |
| LC011 | 荒野长老 | **全** | 动作版 `SkipAreaCombat{"战斗"}`；黄昏地区屏障 |
| LC014 | 米达伦 | **部分**（灵体 + 屏障） | 第 3/4 条「先兆」⛔ 阻塞 |
| LC016 | 江月 | **全** | 创伤1 + 准备步骤检索到墓地 + 放势力标志 |
| LC018 | 防暴构装体九 | **全** | 布尔前提 + 死亡触发 AOE（`DomainLoyaltyAtLeast{"心,2"}`） |
| LC021 | 称职的保镖 | **全** | 公开 + 护卫1 |
| LC022 | 退役军人 | **全** | 公开 + 护卫1 |
| LC025 | 白银匕首 | **全** | 结附人类，宿主获黑刀 + 战斗1 + 创伤1（三通道） |
| LC026 | 莫洛托夫鸡尾酒 | **部分**（牺牲+横置宿主+创伤） | 第 3 条「墓地行动」⛔ 阻塞 |
| LC030 | J·罗伯茨「海雕」 | **全** | 护卫2 + 每武器 +1 黑刀/+1 防（线性） |

**两处踩到的语义陷阱**

1. **`StaticKind.SkipAreaCombat`（持续）≠ `ActionVerb.SkipAreaCombat`（本回合）**
   LC011 是「略过**本地区**的**战斗**对抗步骤」——单次、本回合、只跳战斗这一步。
   套 `StaticKind` ⇒ 变成「只要在场永远不打仗」；参数写 `"调查,战斗,势力"`（照抄 JC118）⇒ 变成「整段对抗阶段全跳」。
   正解：`ActionVerb.SkipAreaCombat` + `Args={"战斗"}` + `Duration="直到回合结束"`。
2. **`MassMode` 属于 `TargetSpec` 不属于 `EffectData`**（写错位置报 CS0117，别在 `EffectData` 里找）。

### 9.3 测试

| 套件 | 例数 | 覆盖 |
|---|---|---|
| `LCCardBatchBTests` | 14 | 结构 8（LC021/022、LC030、LC007、LC018、LC025、LC002、LC016）＋ 原语 4（护卫属性通道／`HasAttachedSub` 布尔不叠加／结附附属按子类别计／`Search` 墓地去向）＋ 端到端 2（LC025 宿主黑刀+创伤、LC030 每武器 +1/+1） |
| `LCCardBatchB2Tests` | 7 | 结构 3（LC010/008/011）＋ 光环四向 1 ＋ 代价候选 1 ＋ 地区前提 1 ＋ 目标筛选 1 |
| `LCCardBatchB3Tests` | 5 | LC011 结构＋行为、LC014 结构、LC026 结构＋行为 |

**负例实测（改坏 → 必须红 → 已还原）：10 组**

| 组 | 临时改动 | 红在 |
|---|---|---|
| B1-1 | `case "护卫":` 改名 | 「`Gain{"护卫",2}` 记进属性通道｜期望 2 实际 0」 |
| B1-2 | LC018 布尔前提误写成 `ScaleExpr` | 「期望 HasAttachedSub 实际 None」＋「期望 3 实际 6」 |
| B1-3 | `case "墓地":` 改名 | 「期望 Graveyard 实际 Hand」 |
| B1-4 | 计数不按子类别筛 | 「期望 1 实际 2」 |
| B1-5 | 黑刀只写 `Icon` 不写 `Attribute` | 「期望 3 实际 2」 |
| B2-1 | 光环不筛子类别 | 「期望 0 实际 1」 |
| B2-2 | 代价不限本地区 | 「期望 1 实际 2」 |
| B2-3 | 地区前提恒真 | 「在普通地区没有屏障」红 |
| B3-1 | `SkipAreaCombat` 参数改成 `"调查,战斗,势力"`（照抄 JC118） | 「只跳战斗｜期望 战斗 实际 调查,战斗,势力」 |
| B3-2 | LC026 `Tap{"结附宿主"}` 改 `Tap{"自身"}` | 「横置受此结附的角色 ⇒ 宿主，不是本卡自己｜期望 结附宿主 实际 自身」 |

### 9.4 结构审计（`LCEffectSelfAuditTests`）新增的 9 条豁免

审计 24 条判据按卡文**字面**匹配，LC 卡文措辞会撞出 8 条误报 + 1 条真错（已改代码）。
豁免键格式 `卡UID|判据|词`，**触发段/行动段的索引号从 0 开始**。

| 键 | 依据 |
|---|---|
| `LC016\|then\|…` | 「然后洗牌」由 `Search` 内置收尾承担，标 `ThenDependent` 反而改动语义 |
| `LC018\|seg\|缺MassSequential` | 「若…则…」是条件连接词，整段只有一个动作，无可顺序 |
| `LC007\|case\|触发写成持续:0` | 缺时机与等量引用（真缺口，卡已标 ⛔） |
| `LC010\|filter\|群体` | 光环不是群体动作 |
| `LC008\|semword\|我方` / `LC010\|semword\|我方` | 本方在本方是**代价集合**／**光环集合**，不是"对敌方"的筛选词 |
| `LC008\|cost\|额外费用` | 缺带 N 的费用种类（卡已标 ⛔） |
| `LC014\|case\|行动写成持续:0` / `LC014\|uses\|每回合一次` | 缺先兆原语（卡已标 ⛔） |
| `LC014\|case\|…`（**真错**） | 段索引写成 3，实际该段是第 0 段 —— 改代码而非加豁免 |

**教训**：先跑审计再写用例，能把「触发写持续 / 行动写持续 / 段数 / 优先级」这类结构问题挡在写测试之前。
本批 9 条里 8 条是卡文字面误报（写豁免并标依据），只有 1 条是真错。

### 9.5 门禁与全量

| 项 | 结果 |
|---|---|
| `--tier=fast` | 22 套件 / 172 例 / 0 失败（注册 **266**＝263 基线 + 3 新套件） |
| `--shard=1/4` | 65 套件 / 678 例 / 0 失败 / 185430ms |
| 全量 | **`lc_batchB_full`：266 套件 / 2483 用例 / 0 失败 / 引擎错误 0 / 745435ms**（基线 263/2457 → +3 套件 / +26 例） |

---

## 十、批B4 / B5 / B6 落地记录（2026-11-07 ~ 11-08）

> 提交（按时间）：`6f52879` 墓地行动+创伤袭击 / `16da9f8` LC009 / `d83b925` LC014 / `0f035b3` LC013 /
> `2e74b67` LC008 / `cb8c8ed8` 混乱 / `c4ff04db` B5 / `ffa6aabf` LC002④ / `721a33ef` LC029 /
> `20c0f3b2` LC001 / 批B7 ＝ LC015。
> **每个新原语都是"纯加"**：新增字段/枚举值，缺省＝旧行为逐字不变。

### 10.1 新原语一览（消费点写清，避免"声明了没人读"）

| 原语 | 位置 | 消费点 | 缺省行为 |
|---|---|---|---|
| `Scope=Graveyard` 的激活能力 | 卡数据 | `ActivateEligibility.HasGraveyardScopedActivation` / `GetEligibleAbilities` / 双击入口 | 无卡声明 ⇒ 候选集不变 |
| `KeywordEffects.TraumaStrike(n)` | `Script/Data/Effects/KeywordEffects.cs` | 与 `Strike` 同构，`DealDamage{…,"创伤"}` | 新工厂，无旧路径 |
| `ExtraCostKind.ConditionalDiscount` ＋ `ConditionSubCategory`/`DiscountAmount` | `EffectData` / `TurnManager.TryResolveExtraCost` | 读**打出时已选目标**（`targetCardUid`） | 其它 `ExtraCostKind` 分支不变 |
| `EffectData.EventCardIsAttachHost` | `TriggerRegistry.PassesEventCardFilter` | 收集期 `self.AttachedTo == eventCard` | false ⇒ 不参与判定 |
| `MoveToZone` 第 5 参 `"死亡地"` | `EffectEngine` | 读 `LastDeathAreaUid` | 旧 4 参调用逐字不变 |
| `EffectData.OmenReveal`（先兆） | `EffectEngine.ActivateAbility` 成功收口 | 门禁/代价全通过后、入堆栈前 `RevealCardPublicly(...,"先兆")` | false ⇒ 不展示 |
| `PhaseGateRule.PreparePhaseName="准备步骤"`（＋审计 `PhaseTokens` 同步） | `PhaseGateRule` | `OnlyPhases` 白名单 | 新增词条 |
| `EffectData.PlayAreaSubCategory` ＋ `EffectEngine.IsLegalPlayAreaTarget` | `EffectEngine` / `TurnManager.GetOrderedAreaUidsForPlay` | 打出权威复检 ＋ 候选枚举（**同一判据**） | 空 ⇒ 不限 |
| `Seal` 宿主写法 `"目标地区"`（`ResolveSeal(..., targetAreaId)`） | `EffectEngine` | 用 `AreaManager.GetAreaInstance` 取地区实例作宿主 | 旧宿主写法不变 |
| `ExtraCostKind.TapAnySubCategory` ＋ `TapSubCategory` | `TurnManager` | 弹窗多选本方僧侣 ⇒ `extraDiscount=N` 且真正横置 | 其它种类不变 |
| **混乱进场落点**（`ConfusionEntryRule` ＋ `KeywordEffects.Confusion()`） | `ZoneManager.MoveToArea`（唯一进场出口） | 随机池**含原地区**、过滤戒严、`IsAloneInArea` ⇒ 消灭自身 | 无「混乱」关键字 ⇒ 完全原样 |
| `GameEvent.OnDamaged` / `OnTrauma` ＋ `EffectTiming` 同名值 | `CardManager.DealDamageToInstance`（写伤害后**立刻**广播） | `TriggerEmitPoints.OnDamagedOrTrauma`；`TriggerRegistry` 自身语义 | 无卡声明 ⇒ 老路径不变 |
| `ValueExpr="事件数量"` 读本次伤害点数 | `EffectValueResolver` | LC007「等量」 | 新表达式 |
| `EffectData.EventCardSameAreaAsSelf` | `TriggerRegistry.MatchesEventCardGate` | 收集期比 `SourceAreaAtTrigger`（快照）与本卡地区 | false ⇒ 不参与判定 |
| `EffectData.UncoverRequiresLoyalty` | `TriggerRegistry`（收集）＋ `EffectEngine` Uncover 分支（结算） | 同源判据 `PlayerManager.CanPayLoyalty` | false ⇒ 既有 Uncover 逐字不变 |
| `StaticKind.AllowInspectOwnDeckTop` ＋ `DeckTopInspectRule` | `EffectData` / `Script/Manager/DeckTopInspectRule.cs`（静态纯函数，同 `CovertInspectRule` 范式） | `GameInitializer.FillDeckTopPeekPlayers` → `GameSnapshot.DeckTopPeekPlayers`；`SnapshotFilter.FilterDeckTopPeek` → `GameSnapshot.DeckTopReveal`（按座位、只填**自己牌库顶**一条）；`ArenaOl.UpdateDeckTopPeek` → `OnlineDeckZone.TopPeekProvider` 悬浮预览 | 无卡声明 ⇒ 名单为空、`DeckTopReveal` 恒 `null`，牌库桶仍全占位 |
| **永恒**（`StaticKind.Eternal`）＋ `EternalCardRule` | `EffectData` / `Script/Manager/EternalCardRule.cs`（静态纯函数） | **唯一收口** `ZoneManager.MoveToGraveyard`（消灭/牺牲/弃置/效果搬运全经此处）⇒ 命中即**替代**为"留在原处"，不广播死亡、不重置状态 | 无卡声明 ⇒ 判定恒 false，老路径逐字不变 |
| `StaticKind.FreeCastSpellAndShadow` ＋ `SorceryFreeCastRule` | `EffectData` / `Script/Manager/SorceryFreeCastRule.cs`（静态纯函数） | `TurnManager.PlayCard`：复用 `freePlay` 通道（费用置 0）＋ **只对本判定**生效的 `skipLoyalty`（跳过 `CanPayLoyalty`） | 无卡声明 ⇒ 恒 false ⇒ 费用/忠诚两条判定逐字不变 |
| `ActionVerb.TakeAllMatchingFromGraveyard` | `EffectAction` / `EffectEngine.ResolveTakeAllMatchingFromGraveyard` | Args `[筛选(DeckSearchFilter), 玩家(自己/对手/任意)]`；先快照再逐张 `CardManager.ReturnCardToHand` | 新动词，无旧路径 |
| 条件谓词 `封印有` | `EffectEngine.EvaluateCondition`（＋审计 `Predicates` 白名单） | `Param`＝卡名（完全相等），读 `CardInstance.SealedCards` 的**静态卡名** | 新谓词，无旧路径 |

### 10.2 三个"必须记住"的口径（踩过）

1. **B5 创伤 ≠ 伤害**（规则书 §13.1）：`OnDamaged` 与 `OnTrauma` **互斥**、绝不互相触发 —— 这同时是
   LC007 反弹链的防死循环闸。`DealDamageToInstance` 的广播必须在**单个目标写完伤害后立刻**发，
   不能等整批分配跑完补发（群体分配由 `BeginTriggerBatch` 合批，不会中途弹窗）。
2. **LC002④ 免付费 ≠ 免忠诚**：忠诚闸必须**两处**（收集阶段拦下 ⇒ 玩家不会选到注定做不成的选项；
   结算阶段权威复检）。收集阶段那处不能省。
3. **`TargetRestriction.Friendly` 要写两遍**：打出阶段的合法性只认**卡级 `TargetRules`**
   （`CardManager.IsLegalPlayTarget`）；效果里的 `Target.Restrictions` 只约束结算取目标。
   只写一处 ⇒ 敌方角色照样能被选中（LC029 实测踩到）。
4. **LC001 顶牌必须走独立字段**：`SnapshotFilter` 把 `CardZone.Deck` 对**双方**全部替换为
   `hidden_` 占位（顺序属隐藏信息）。"看牌库顶"不能往牌库桶里放真卡，否则等于泄露整副顺序；
   故新增 `GameSnapshot.DeckTopReveal`（只对**当前授权座位**填那一条），牌库桶一条都不动。
5. **LC015 免付费 vs LC002④ 免付费是**相反**的两条**：LC002④「不需支付其费用，但**仍需**满足忠诚需求」
   ⇒ 只 `freePlay`、照查忠诚；LC015「**也不需要**符合忠诚需求」⇒ `freePlay` ＋ `skipLoyalty`。
   代码里两者共用 `freePlay` 通道，**区别只在忠诚那一道闸**，改动时别顺手合并。
6. **永恒必须拦在"进墓地唯一出口"**：`ZoneManager.MoveToGraveyard`。不要在各动作里各判一遍
   （消灭/牺牲/弃置/搬运四条路各写一次＝四份判据，迟早分叉）。**0 张是合法结果**同理适用于
   「墓地整组回手」——它不置"动作无效"，否则 `ThenDependent` 链会被误截断。
7. **LC002④ 的"进入本地区"包含「翻面现身」**（用户 2026-11-22 口径）：印刷费用 ≥5 的敌方角色
   在**本地区原地翻正**同样触发。两条现身入口都成立——效果驱动 `CardManager.RevealCard`
   与玩家付费 `TurnManager.RevealCovert`——因为 `RevealCard` 是**进场触发链的薄封装**
   （`EnterTrigger` + `UncoverTrigger` 双广播，D39），旁观进场收集天然覆盖。
   注意方向：暗藏状态**移入**本地区**不**触发（此时它不是"角色"）；触发点是现身那一下。
   守门 `LCCardBatchB4Tests.TestLC002_敌方高费角色翻面现身也触发现身`（含费用 4 边界）。

### 10.3 测试与门禁

| 套件 | 覆盖 | 当前 |
|---|---|---|
| `LCCardBatchB4Tests` | LC026③ / LC002③④ / LC009①② / LC014③④ / LC013 / LC008 / LC004 / LC029 | **34 例** |
| `LCCardBatchB5Tests` | LC006① / LC007③（含 1/3 点两档、互斥链） | **5 例** |
| `LCEffectSelfAuditTests` | 结构审计（B4/B5/B6 新增豁免已标依据） | 23 例 |
| `--tier=fast` | 22 套件 / 172 例 | 全绿 |

负例（改坏 → 必须红在预期断言 → 还原）已实测：
B4-1..20（LC026/LC002/L C009/LC014/LC013/LC008）、B4-21..27（混乱）、B5-1..9（受伤/受创伤）、
B6-1..6（LC002④：本地区/费用阈值/忠诚开关/收集闸/结算闸/可选）、B6b-1..3（LC029）。
⚠ 教训：负例脚本的"预期文案"要按**实际断言消息**写，否则会误报"未如期变红"（B6 首轮踩到）。
