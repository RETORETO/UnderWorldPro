using Godot;
using Godot.Collections;
using Script.Game.Entities;

namespace Script.Data.Effects
{
    /// <summary>动作原语（EffectAction.Verb）。未实现的执行器后续补全，枚举值保留即可。</summary>
    public enum ActionVerb
    {
        // 基础姿态
        Tap,            // 横置
        Untap,          // 重置
        Latent,         // 【P1】潜伏：将目标（缺省来源）翻面为暗藏者（SetCovert(true)）
        Uncover,        // 【P1】现身：令目标（缺省来源）由暗藏者状态翻面揭示（CardManager.RevealCard，含进场/现身触发）
        Flicker,        // 【JZ·2026-11-10 用户口径】闪烁：目标角色**潜伏 → 立刻现身**，净结果正面。
                        // 实现＝同一个动作内串联 `SetCovert(true)` → `CardManager.RevealCard`（**一次结算、不分窗口**）：
                        // 中间态该发生的事照常发生（`OnLatent` 广播、版本号两次刷新、附属被消灭离场、
                        // 指示物/伤害/临时授予在现身时重置），末尾**照常触发现身（`UncoverTrigger`）**。
                        // 见 `EffectEngine.cs` 的 `case ActionVerb.Flicker` 与规则书 §17.1.0。
        // 存亡/位移
        Destroy,        // 消灭
        Bounce,         // 移回拥有者手牌/牌库
        Move,           // 移动至另一地区（机动）
        Sacrifice,      // 牺牲（自毁换效果）
        // 属性/图标增减
        Gain,           // 获得属性/图标（+X防御、［黑刀］等）
        Lose,           // 失去属性/图标
        // 结附/封印/遏制
        Attach,         // 来源结附于 Args[0] 宿主（目标/自身/本方秘社）；宿主缺失则失败，ThenDependent 后段不执行。
        Seal,           // 【P2】封印（Args: [被封印者来源, 宿主, 附加]，见 ActionVerb 注释）
        Curb,           // 【P4】遏制X（Args: [X（缺省1）, 被遏制者（缺省"对手"/"自己"）]，见 ActionVerb 注释）
        // 搜牌/展示/洗牌
        Search,         // 【P2】从牌库检索（Args: [筛选, 去向, 附加, 范围]，见 ActionVerb 注释）
        Reveal,         // 展示
        Shuffle,        // 【P2】洗牌（Args: [对象: 自己/对手]）
        // 资源/费用
        Pay,            // 支付费用（名誉点等）
        Discard,        // 【P2】弃牌：手牌 → 墓地（Args: [张数, 弃牌者, 选择方式]，见 ActionVerb 注释）
        PrepareUpkeep,  // 准备步骤维护：支付N费用，否则横置来源（JC068 阿格斯IV二选一）
        // 伤害
        DealDamage,     // 造成伤害
        PreventDamage,  // 防止伤害
        // 标志/指示物
        PlaceToken,     // 放置标志/指示物（地区势力标记）
        RemoveToken,    // 移除标志/指示物
        PlaceCounter,   // 【P3】在卡上放置标志/计数器（Args: [标志名, 数量, 对象]，见 ActionVerb 注释）
        AdvancePlan,    // 【WM077③·用户 2026-11-28 口径】把**目标计划推进 N**（＝在其上放 N 个「推进标志」）。
                        // Args：[数量（缺省 1，支持 `$X`）, 对象（`"目标"` 缺省 / `"自身"`）]
                        // ⚠ 与 `TurnManager.AdvancePlan`（**标准行动能力**）不是一回事：本动词是**效果结算**，
                        //   不收 1 点法力、不看行动权/行动阶段（行动窗口由 `EffectData.ActivateWindow` 管）。
                        // 用户口径三条（推翻 2026-11-10 的"效果推进不查 CanAdvance"）：
                        //   ① 目标**不限本方**（卡文写"本方"时只用来限制来源自身）；
                        //   ② **必须**满足 `PlayerCardData.CanAdvance`，否则本动作不执行、不留标志；
                        //   ③ 放标志**必须**经 `CardManager.AddCounter` ⇒ 照常广播 `OnMarkerPlaced`
                        //      （"达成推进 N 时"类触发全靠它）。
                        // 目标须是**已结附的计划**（`AttachedZone`）：手牌里的计划同样 `CanAdvance=true`，
                        // 但推进标志在手牌上没有意义。
        GenerateToken,  // 生成 token/附属
        // 对抗（特殊原语，接入 CombatManager/InvestigationManager）
        Investigate,    // 调查对抗
        Strength,       // 战斗对抗（对齐 CombatType.Strength）
        Power,          // 势力对抗
        // 胜负
        Win,            // 【NP74·2026-11-21】"你**赢得本地区**"（CQ033 ②）：Args 空。
                        // ⚠ 语义是**赢取地区**（走 `AreaManager.RequestAreaWin` → `AreaWon` 堆叠 →
                        // 广播赢取触发 → 计分 → 区内卡归位 → 换新地区），**不是**判局胜利。
                        // 地区取"本次结算的目标地区"，缺省回退来源卡所在地区；赢取者＝来源卡控制者。
                        // 结算期堆叠非空 ⇒ 动作只登记，由收尾点（堆叠清空）兑现，**不要**直接改地区归属字段。
        LowerVictoryThreshold, // 【DQ012 武陵源·2026-11】"本局游戏中，你获胜所需的分数减少 N"：
                        // Args：[N]（**正数**＝减少量）。作用对象＝效果来源的**控制者**（"你"），
                        // 逐玩家累计（`PlayerManager.AddVictoryThresholdDelta(playerId, -N)`），底限 1 分。
                        // ⚠ 与 `Win` 的区别：`Win` 是**立即判定胜负**，本动词只调**门槛**（下次 `CheckGameOver` 生效）。
        // 资源/抽牌
        Draw,           // 抓牌（从牌库顶加入手牌）
        BribeOrSacrifice, // 【P3·K22/A12】JC128 替罪羊："**除非目标玩家选择并移除 N 个他所拥有的势力标志，否则该玩家牺牲一个角色**"。
                        // Args：[N, 牺牲种类(缺省"角色")]。口径（A12）：**标志不足 N 个 → 必须牺牲**（不问）；
                        // 标志足够 → 询问目标玩家（确认＝移除 N 个标志〔复用 `CurbRule` 的"由他按地区分配"〕；取消＝走牺牲路线）；
                        // **没有角色时也可以选牺牲路线 → 此时什么都不付出**。
        SacrificeChoice, // 【P3·K22·多玩家/对手侧】"由**指定玩家自己选择**牺牲"（口径 A11/A12）：
                        // Args：[种类(角色/附属/资产/暗藏者), 谁(每位玩家/目标玩家/自己/对手), 地区(任意/本地区/目标地区)]
                        //  · **每位玩家**＝按先手优先顺序逐个让该玩家自选，**先选的被记录后选者可见**，最后**一起牺牲**（原子锁期间不分先后）；
                        //  · 无合法候选的玩家**跳过（什么都不付出）**；牺牲＝死亡（`ResolveDeath(Sacrifice)`，照常触发死亡时机）。
        GrantTemporaryMana, // 【P3·K19】获得 N 点**临时费用**（Args：[数量]）。口径（用户 2026-09 §7.4b A26）：
                        // 本作没有"有色费用"，临时费用是**无色费用**、支付时**优先花费**、**任意步骤结束时清除**（JC115）
        DrawFromBottom, // 取牌（从牌库底加入手牌）。Args：[数量] + 可选 `"不计抓牌"`（＝**不广播 OnDraw**，
                        // 供 FAQ 明写"并不算抓牌"的效果用，如 JC049 深渊细语"将你牌库底的两张牌置于手中"）
        Predict,        // 【P4】预测X：检视牌库顶 X 张，任意数量置顶/底（Args: [X]，见 ActionVerb 注释）。
                        // `X` 可写：常量 `"3"` / `"图标:黑眼,白眼"`（按该玩家正面角色的这些图标求和）/
                        // **`"卡上标志:时间标志"`**（JZ030：X＝**本卡自己**身上该标志数，死亡触发时走 `CountersAtDeath` 快照）
        PutToArea,      // 【P3·C】把**目标牌**（如你墓地中的角色牌）放进"本次结算的目标地区"（Args: [朝向, 附加子类别]，见下）
        PayOptional,    // 【K11】可选支付：弹**数值输入框**问"是否支付 N"（Args: [默认金额, 最小, 最大]，见下）
        MoveToZone,     // 【P3·G】把某张牌移到**指定区域**（Args: [对象, 目的区, 朝向]，见下）
        Inspect,        // 【P3·H】检视（**私密**查看）某张牌：Args: [对象(目标/自身)]，见下
        GainControl,    // 【P3】获得控制权（JC129"你获得目标敌方角色的控制权直到回合结束"）：Args: [对象, 期限]，见下
        DestroyOnTarget,// 【P3·K2 扩展】消灭"目标卡上"的整组卡（JC013/JC017）：Args: [集合(附属/封印牌), 归属(任意/本方/对手)]，见下
        SkipAreaCombat, // 【P3·K18】令**目标地区本回合**略过指定对抗（JC118 停战协议）：Args: [对抗名清单]，见下
        ReplaceIcon,    // 【P3·K20】把某卡上的指定**能力图标**换成另一种（**图标替换＝属性替换**，JC106）：Args: [来源图标清单, 目标图标, 对象]，见下
        RevealTopAndTakeIfCostIs, // 【K1·JC083】展示来源控制者牌库顶一张；印刷费用等于 Args[0] → 置入手牌（**不算抓牌**），否则置入牌库底
        SacrificeSelfOptional,    // 【JC114】"**你可以…并牺牲本卡，若你如此做…**"：可选的牺牲自身（弹 0/1 窗口）；
                                  // 牺牲 → `ResolveDeath(Sacrifice)` 并继续后续动作；不牺牲 → 后续动作整段跳过（链式中止）
        TransformForm,            // 【P3·K4】施加**实例级形态**（JC027/JC028）：Args: [对象(自身/目标), 期限(常驻/直到回合结束)]；
                                  // 形态内容取自本效果的 `EffectData.FormChange`（见 `FormChangeSpec`；只改实例、不改印刷类别）
        RevealSealedAndQueueFreePlay, // 【JC119】展示"刚由封印回手"的全部牌 → 由控制者选一张 → 登记**免费打出**
                                      // （走正常打出流程：`PlayCard(freePlay:true, asIfQuick:true)`＝免费+视作快速+忠诚照常校验）
        PayOrSacrificeSelf,       // 【P3·K21·JC064】"**支付 N，否则牺牲本卡**"：Args: [金额]；
                                  // 可支付 → 弹 0/1 窗口由玩家选（支付 / 牺牲）；**不可支付 → 直接牺牲**（不询问）；
                                  // 无 UI → 兜底"能付就付"
        UnsealToArea,             // 【秘社批次】从**封印区**（或墓地）取一张由玩家选定的牌，置入**本次结算的目标地区**。
                                  // Args：[来源区（`"封印区"` 缺省 / `"墓地"`）, 朝向（`"正面"` 缺省 / `"暗藏"`）,
                                  //        宿主（`"自身"` 缺省＝来源卡上的封印牌 / `"任意"`）, 筛选（`DeckSearchFilter` 语法，可空）,
                                  //        归属（`"由我操控"` 可空）, 目的地（`"目标地区"` 缺省 / `"本地区"`＝来源卡此刻所在争夺区）]
                                  // ⚠ `Args[5]` 是【NP47·2026-11-17】补的：卡文"…**并置于本地区**"（CQ009 结束步骤触发）
                                  // 在结束步骤没有"目标地区"可锁，旧实现只能判"推不出目标地区"让动作失效。
                                  // 语义：候选＝"符合筛选的来源区卡"；由玩家选一张（单机 `（已删除的）IGameUIHooks.PromptPickCard`、
                                  // 联机 `Kind.SelectZoneCard`、无 UI 确定性兜底取首候选）；选中后**先解除封印关系**
                                  // （`SealedBy`/`SealedCards`/`IsSeal` 一并清），再走 `CardManager.MoveCardToArea`
                                  // （照常广播进场触发），最后按"归属"改写控制者。
                                  // 覆盖 MSJC010③（令一张封印在貘组上的角色牌正面进场到目标地区、由你操控）与
                                  // MSJC016②（令你墓地中的目标【死】领域角色牌正面进场到目标地区）。
        DestroyWithMinCounters,   // 【秘社批次·MSJC013②】"消灭**所有其上有三个或更多时间标志**的角色和附属，
                                  // **然后每有一个…因此法被消灭，就抓一张牌**"（用户口径：按**实际**被消灭数）。
                                  // Args：[标志名（缺省 `"时间标志"`）, 门槛N（缺省 3）]。
                                  // 语义：集合＝**全部争夺区**内（角色∪附属，不限敌我）其上该标志 ≥ N 且未在死亡流程中的卡；
                                  // 先快照集合 → 逐张 `CardManager.DestroyInstance`（走死亡统一出口）→ 按**实际消灭数** `Draw`。
                                  // 与"动作序列逐个执行"分开成**一个**动词：卡文要求"消灭**然后**按数量抓牌"，
                                  // 数量依赖消灭的实际结果，拆成两条动作无法携带该中间量。
        DestroyAllWithCostAtMost, // 【XQ 批H5·2026-11-03】"消灭**所有**印刷费用**小于或等于 X** 的某类卡"（群体、全场、不限敌我）。
                                  // 覆盖 XQ050 电磁风暴「行动：消灭所有印刷费用小于或等于 X 的附属」。
                                  // Args：[费用上限（数字；通常写 `"$X"`，由 `ValueExpr` 求值后替换）,
                                  //        集合（`"附属"` 缺省 / `"角色"` / `"角色和附属"`）, 归属（`"任意"` 缺省 / `"本方"` / `"对手"`）]
                                  // 语义：先快照候选（附属＝`AttachedZone` ∪ 争夺区 `IsAttached`，与
                                  // `CollectSacrificeChoiceCandidates` 的「附属」口径同源；角色＝争夺区正面角色）→
                                  // 逐张 `CardManager.DestroyInstance`（死亡统一出口，照常广播死亡时机）→ 实际消灭数记入动作结果。
                                  // ⚠ 与 `DestroyWithMinCounters` 的分工：那条按**卡上标志数**筛，本条按**印刷费用**筛；
                                  //    两者的集合/口径不同，别互相改写（新规 D：已测原语只加不改）。
                                  // 上限为负（`$X` 未取到值）⇒ **动作无效**（fail-closed，绝不当成"上限 0"去误杀）。
        DestroyAll,               // 【JZ037·2026-11-10】"消灭**所有**角色、暗藏者和附属"（**无条件**、群体、全场、不限敌我）。
                                  // 覆盖 JZ037 终焉「行动：消灭所有角色、暗藏者和附属，毁灭所有地区」。
                                  // Args：[集合（`"角色和附属"` 缺省 / `"角色"` / `"附属"`）, 归属（`"任意"` 缺省 / `"本方"` / `"对手"`）]
                                  // 语义：与 `DestroyAllWithCostAtMost` **同源同口径**（附属＝`AttachedZone` ∪ 争夺区 `IsAttached`；
                                  // 角色＝争夺区 `CategoryFlag` 含 Character —— **暗藏者是翻面的角色卡，`CategoryFlag` 不变**，
                                  // 故天然含"暗藏者"，与卡文"角色、暗藏者和附属"一致）→ 先快照 → 逐张
                                  // `CardManager.DestroyInstance`（死亡统一出口，照常广播死亡时机）→ 实际消灭数记入动作结果。
                                  // ⚠ 与 `DestroyAllWithCostAtMost` 的唯一差别＝**不按印刷费用筛**；两条各留一份
                                  //（"条件筛"与"无条件全灭"在卡文上是两件事，合并会让后者被迫传一个假上限）。
        PlaceHandCardToArea,      // 【秘社批次·MSJC015①】从**手牌**选一张符合条件的牌，**展示**后放进**目标地区**。
                                  // Args[5]="宣告时选择" 令事务在付费入栈前私下锁定手牌，结算才展示和放置（WM052）。
                                  // Args：[筛选（`DeckSearchFilter` 语法，如 `"类别:角色"`）, 朝向（`"暗藏"` 缺省 / `"正面"`）,
                                  //        目的地（`"目标地区"` 缺省，取 `targetAreaId`）, 附加（含 `"展示"` 时公开揭示）]
                                  // 语义：候选＝该控制者手牌中命中的牌；由玩家选一张（单机 `（已删除的）IGameUIHooks.PromptPickCard`、
                                  // 联机 `Kind.SelectHandCard`、无 UI 确定性兜底取首候选）；先 `RevealCardPublicly`（若声明展示）、
                                  // 再 `SetCovert(朝向==暗藏)`、最后 `CardManager.MoveCardToArea`（照常广播进场触发）。
                                  // 覆盖 MSJC015①"从手中展示一张角色牌，然后将其以暗藏者状态置于该地区"。
        MillTopToGraveyard,       // 【秘社批次】把你**牌库顶的 N 张牌置于你的墓地**（**不是**"消灭"、不触发死亡）。
                                  // Args：[数量（缺省 1）]。覆盖 MSJC016 颂亡者①"将你牌库顶的三张牌置于你的墓地"
                                  // 与其"触发：第一个回合的准备步骤开始时…"、以及 016② 的"行动3…将牌库顶一张置于墓地"。
                                  // 实现经 `TurnManager.RemoveCardFromDeckOf` + `ZoneManager.MoveToGraveyard`（唯一收口）。
        PutCardOnDeckTop,         // 【秘社批次】把**某张牌**置于你**牌库顶**。Args：[对象（`"目标"` 缺省 / `"自身"`）]。
                                  // 覆盖 MSJC017②"将你墓地中的目标灵体角色置于你的牌库顶"（目标＝`Kind=Graveyard` 锁定的牌）。
                                  // 实现经 `TurnManager.ReturnCardToDeck(ownerId, uid, toTop: true)`。
        RemoveCounter,            // 【XQ 批1·2026-10-31】从**某张卡**上移除指定标志（与 `PlaceCounter` 对称）。
                                  // 覆盖 XQ018 计时人「在目标角色或附属上放置**或移除**一个时间标志」、
                                  // XQ032 面壁苦修「移除至少四个冥想标志」；全库 24 张需要（WM8 BH6 BQ3 JC2 CQ1 XG1）。
                                  // Args：[标志名（必填）, 数量（`"全部"` 缺省 / `"N"`）, 对象（`"自身"` 缺省 / `"目标"`）]
                                  // ⚠ 与 `RemoveToken` 的分工：`RemoveToken` 只管**地区势力标志**（`AreaManager`），
                                  // 本动词只管**卡上的标志**（`CardInstance.Counters`）。两者不是同一份数据，别混。
                                  // 实际移除数记入动作结果（`上一条动作数量`），用于"移除后按实际数抓牌"。
        ShuffleIntoDeck,          // 【XQ 批1·2026-10-31】把**一组卡**洗入其拥有者的牌库（不是"洗牌"，是"洗**入**"）。
                                  // 覆盖 XQ002 轮回秘仪「将其和墓地所有牌洗入其拥有者牌库」、
                                  // XQ033 慈悲「该地区上所有具［黑刀］［白刀］的角色洗入其拥有者牌库」；
                                  // 全库 10 张（BQ5 WM2 XG1 XQ2）。与 `Shuffle` 的区别：`Shuffle` 只洗已在那里的牌，
                                  // 不改区域；本动词先做**区域移动**（进牌库）再洗。
                                  // Args：[来源（`"自身"` 缺省 / `"目标"` / `"目标玩家墓地"` / `"目标地区角色"`）, 筛选串（空＝不限）]
                                  // 目的地恒为**该卡的拥有者**牌库（卡文"洗入**其拥有者**的牌库"）。
                                  // 逐张走 `TurnManager.ReturnCardToDeck`（唯一收口），最后对涉及的牌库各洗一次。
                                  // 洗入数量记入动作结果。
        CopyCounter,              // 【XQ 批2·2026-10-31】在**同一张卡**上再放一个"与它身上已有标志**同类别**"的标志。
                                  // 覆盖 XQ021 臣服于命运「选择目标具有指示物标志的角色、附属或暗藏者，**在其上**放置一个
                                  // **相同类别**的指示物标志」；全库 2 张（XQ1 CQ1）。
                                  // Args：[对象（`"目标"` 缺省 / `"自身"`）, 标志名（空＝自动取该卡身上的唯一类别）, 数量（缺省 1）]
                                  // ⚠ **多类别时不许猜**：卡文没写"选哪个类别"，若该卡身上同时有 2 种以上标志且没显式写标志名，
                                  // 本动词**报错不执行**（fail-loud）。要么让作者在 Args 里写明，要么等"由玩家选标志类别"的窗口。
                                  // 实际放置数记入动作结果（`上一条动作数量`）。
        SecretDuel,               // 【隐秘对抗·用户 2026-10-31】**进行一次隐秘对抗**（＝一个**动作组合**，不是新对抗类型）。
                                  // 语义固定为四步（唯一实现 `Script/Manager/SecretDuelRule.cs`）：
                                  //  ① 双方各将牌库顶一张牌**置入手牌**——**不是抓牌**（不广播 OnDraw、不因牌库空判负、
                                  //     该动作没做成也不影响后续）；
                                  //  ② 双方各**秘密**展示一张手牌（全部选完才同时公开）；**经过①后仍无手牌**的一方存在
                                  //     ⇒ 本次隐秘对抗**跳过、不结算**（其余情形照常参与）；
                                  //  ③ 比较「印刷费用 ＋ 隐秘能力值（`PlayerCardData.SecretValue`）」，**大者获胜**；相等 ⇒ 无人获胜；
                                  //  ④ 获胜方**二选一**：给**己方秘社**放 1 个【隐秘】，或给**对手秘社**放 1 个【暴露】
                                  //     （落点唯一收口 `CouncilMarks.Add`，含隐秘↔暴露等量抵消）。
                                  // 展示牌在奖励处理完毕后**回各自牌库底**（规则书 12.4；只处理"仍在手牌里的那一张"）。
                                  // Args：可选的本次展示加成，每项为 `加成|归属|筛选|数值`。
                                  // 加成只在本动作触发的对抗中使用，对抗跳过时流失。代价由 `EffectData.Cost`/`ExtraCost` 表达。
                                  // 闸口：`EffectData.Condition` 等照常；本动词**自己**处理"无人获胜/跳过"两种空结果，不报错。
        EachPlayerPick,           // 【地区卡批次2·2026-11】**每位玩家各自挑一张自己的牌并立即处置**（用户口径 2026-11-02）：
                                  // 卡文出处：DQ002 佛罗伦萨「每位玩家**可以**各将一个由其操控的暗藏者翻面」／
                                  //   DQ009 死者之城「每位玩家令**各自墓地**中的一张角色牌正面进场」／
                                  //   DQ025 日月潭「每位玩家各选择一个其所操控的位于其他地区的角色，移回其拥有者手中」。
                                  // Args：[来源区, 筛选, 必须/可以, 处置, 地区范围]
                                  //  · `Args[0]` 来源区：`争夺区`（缺省）/ `墓地` / `手牌` / `牌库`
                                  //  · `Args[1]` 筛选：`DeckSearchFilter` 语法（空＝不限），如 `类别:附属`
                                  //  · `Args[2]` 强制度：`必须`（缺省，有候选就得选）/ `可以`（每人先问"是否执行"，
                                  //    拒绝＝该玩家什么都不做；**无网关时按"不执行"**，与动作级 `Optional` 同口径）
                                  //  · `Args[3]` 处置：`回手`（缺省，`ReturnCardToHand`）/ `翻面`（`RevealCard`，免费用现身）/
                                  //    `进场`（放进本次结算的目标地区 `targetAreaId`，正面）/ `入手`（加入其手牌）
                                  //  · `Args[4]` 地区范围（仅来源区＝争夺区有意义）：`任意`（缺省）/ `其他地区`（排除
                                  //    本次结算的目标地区；赢取触发里"其他地区"＝除被赢取地区以外的地区）
                                  // 顺序：**玩家优先权（先手优先）**，与 `SacrificeChoice` 的"每位玩家"同口径（用户 2026-11-02 拍板）。
                                  // 每位玩家**选定即落地**并推一次结算收尾（服务端据此推快照）⇒ 后一位能看到前一位的选择。
        EachPlayerRevealTop,      // 【地区卡批次2·2026-11】"每位玩家各**展示其牌库顶牌**，按印刷费用是否满足条件，
                                  // **可以**将其置于某处，否则洗回牌库"（DQ011 拉斯维加斯）。
                                  // Args：[条件, 满足时去向, 不满足时去向, 附加]
                                  //  · `Args[0]` 条件：`偶数`（缺省）/ `奇数` / `等于:N`
                                  //  · `Args[1]` 满足时去向：`资产区`（缺省）/ `手牌`
                                  //  · `Args[2]` 不满足时去向：`洗回牌库`（缺省，`ReturnCardToDeck` + 洗牌）/ `牌库底`
                                  //  · `Args[3]` 附加：含 `"必须"` 时不再询问（缺省＝问"是否置于该处"，拒绝亦按"不满足"处理）
                                  // 费用口径：**印刷费用**（`PlayerCardData.Cost`）；无费用（`Cost &lt; 0`）视为偶数（DQ011 FAQ）。
                                  // 顺序：玩家优先权；每位玩家处理完即推一次结算收尾。
        ShuffleCovert,            // 【地区卡批次2·2026-11】**洗混**同一地区内同一玩家的多个暗藏者（DQ004 伦敦）：
                                  // 卡文"若有玩家在同一地区操控多个暗藏者，则将这些暗藏者洗混"——洗混的是**暗藏者的身份顺序**，
                                  // 实现＝在该地区区域列表内**随机重排这些暗藏者的相对次序**（不改变归属/区域/数量）。
                                  // Args：[地区范围]：`所有地区`（缺省）/ `本地区`（来源所在地区 = `targetAreaId`）。
                                  // 只处理"同一玩家 ≥2 个暗藏者"的分组（1 个或 0 个无可洗混）。
        EachPlayerFreePlaceFromHand, // 【地区卡批次3·2026-11-02】**每位玩家可各从手中"直接放置"一张角色/附属牌进场**
                                  // （DQ029 华盛顿 D．C．赢取触发）。用户口径（2026-11-02）：
                                  //  · 效果入堆叠后**按玩家优先权顺序**逐位询问；每位先问"是否放置"（选否＝跳过该玩家）；
                                  //  · 选是 → 再选**一张手牌** → 再按该牌的合法目标选目标
                                  //    （角色 → 选一个**地区**，正面置于该地区；附属 → 选**合法结附目标**，可以是卡或地区）；
                                  //  · **不支付费用、不检查忠诚**（`PlayCard` 不参与）；
                                  //  · 结算时**任意一张卡的版本号改动** ⇒ 只有**那一张**不置入，其它照常（逐张独立判定）；
                                  //  · UI/交互参考 JC119 的"选牌 → 再选目标"两段式，但走**效果结算**通道（不是免费打出）。
                                  // Args：无（保留空数组，便于将来加"只允许角色/只允许附属"的限制）。
        MoveAllCounters,          // 【XQ 批L·2026-11-04】**把源卡上的全部标志整组搬到另一张卡**（不是"放一个"）。
                                  // 实时来源可在 Args[2] 指定只移动一种标志；省略时移动所有允许移动的类别。
                                  // 覆盖 XQ020 灵魂通道「将目标角色或附属上的**所有**指示物标志，移动到**另一个**由相同玩家
                                  // 操控的目标角色或附属上」；全库 1 张。
                                  // Args：[来源（`"目标"` 缺省 / `"自身"`）, 目的（`"目标"` / 槽序号 `"2"`；缺省读第 2 个卡槽）]
                                  // 语义：快照来源卡 `Counters`（**全部类别**，含时间标志/冥想标志等）→ 逐个累加到目的卡 →
                                  //       来源卡清零。目的卡已同类别标志时**累加**（不是覆盖）。
                                  // 与 `CopyCounter` 的分工：那条在**同一张卡**上补一个同类别标志，本条是**跨卡移走全部**。
                                  // 空来源（无任何标志）⇒ 动作无效但**不报错**（卡文"移动所有"允许为 0）。
                                  // 搬移数记入动作结果（`上一条动作数量`）。
                                  // ⚠ 目的卡由"第 2 个卡槽"给出（与 `Move{"目标","目标2所在地区"}` 同一槽定位口径）；
                                  //   该槽标 `ReferenceOnly=true`（只作参照，不对它单独跑动作序列）。
        ScheduleTurnEndLatent,    // 【XQ 批L·2026-11-04】**登记"本回合结束时，若该卡仍在场则潜伏"**。
                                  // 覆盖 XQ009 临时征召「在回合结束时，若因此效果进场的角色仍然在场，将其潜伏」；全库 1 张。
                                  // Args：[对象（`"目标"` 缺省 / `"自身"`）]
                                  // 语义：**不是触发、不入堆叠**——由 `TurnManager.DoPassTurn` 在 `OnTurnEnded` 广播
                                  // **之前**调用 `EffectEngine.ApplyTurnEndLatents()` 一次性兑现
                                  // （与 `RevealSelfAtNextPrepare`→`ProcessNextTurnReveals` 同款"直接执行"口径）。
                                  // 为什么要显式登记、而不是"回合结束再扫场找标记"：卡文限定对象是**该次效果翻面的那一张**，
                                  // 场上可能有多张同名牌，扫场无法区分。卡在回合结束前已离场 ⇒ 自动跳过（＝"仍然在场"条件）。
                                  // 「潜伏」本身仍走 `Latent` 同一套门禁（`IsOnField` ＋ `IsFlipBlocked`）。

        ReturnDiedThisTurnToHand, // 【XQ 批M·2026-11-04】**把"本回合中死亡的某类角色"从墓地移回其拥有者手中**。
                                  // 覆盖 XQ030 阿瓦隆岛的迷雾「将所有本回合中死亡的【圣贤】角色从墓地移回其拥有者的手中」；
                                  // Args：[子类别（缺省 `"圣贤"`）]。
                                  // 判定三件套：① 在**墓地**；② `DiedTurn == TurnManager.TurnCount`（本回合死的，
                                  // 由 `CardManager.ResolveDeath` 写入的时间戳，见 `CardInstance.DiedTurn`）；
                                  // ③ 死亡时或当前具有该子类别（`HadSubCategoryAtDeath` 优先）。
                                  // 去向＝**拥有者**的手牌（不是控制者）：`CardManager.ReturnCardToHand` 内部按 `OwnerId`。
                                  // 不判"是否角色"以外的东西：非角色牌即使带该子类别也不取（卡文写的是"角色"）。

        RememberCardName,         // 【XQ 批M·2026-11-04】**把玩家说出的卡名记到本卡上**（XQ026 通缉令）。
                                  // 与 `EffectData.ChooseCardName` 配套：前置阶段弹 `Kind.TextInput` 让玩家说名字，
                                  // 本动词把结果写进 `CardInstance.NamedCardName`（后续触发按它比对事件卡名）。
                                  // Args：[对象（`"自身"` 缺省 / `"目标"`）]——"记在谁身上"。
                                  // 没取到名字（取消/无 UI）⇒ 动作无效（前置阶段已按 fail-closed 让整条效果不发动）。

        TerminateStackPlay,       // 【XQ 批M·2026-11-04】**终止堆叠中"正在打出的卡"**（XQ004 抹除现实）。
                                  // Args：[对象（`"目标"` 缺省）]——目标必须是**卡片型堆叠条目**的卡实例。
                                  // 口径（用户 2026-11-04）：
                                  //  · **只终止卡的打出**——行动/触发产生的**效果型条目**一律不可选、也不受影响
                                  //    （判定＝`StackEntry.IsCard`；FAQ"不可选择因能力置入场上的卡"同理：那些卡从不入堆叠）；
                                  //  · **整个效果不结算**，不是"目标丢失还能部分结算"——卡片型条目整条摘除；
                                  //  · 被终止的卡置于**其拥有者**的墓地（`MoveCardToGraveyard`，走区域移动、**不是死亡**）；
                                  //  · **打出事件仍算发生**——已因"打出"而入堆的其它触发照常结算，本动词不回滚它们。

        RemoveTrauma,             // 【XQ 批LC·2026-11-07】**移除卡上的创伤标记**（LC019 外科医生 / LC020 心理咨询师 / LC010 圣公会教堂）。
                                  // 「移除该角色上的所有/一个创伤标志」：创伤自 2026-11-16 起就是 `Counters` 里的真标志
                                  // （`CardInstance.TraumaMarkCounter`＝「创伤标志」，每个使防御上限 -1）⇒ 实现走 `CardManager.RemoveCounter`
                                  // （重算上限）。本动词保留独立语义是因为卡文写的是"创伤"、且要记 `RecordActionOutcome`。
                                  // Args：[对象（`"自身"` 缺省 / `"目标"`）, 数量（`"全部"` 缺省 / `"N"`＝移除 N 点，LC010「一个」＝`"1"`）]。
                                  // 纯「加」：新动词 + 可省略的第 2 参，不影响任何既有动作。
        TakeAllMatchingFromGraveyard, // 【LC015·2026-11-08】把**某位玩家墓地中所有命中筛选**的牌置于其**拥有者手中**。
                                  // 覆盖 LC015 莲月合一「若江月封印在其上，将你墓地中的**所有**法术牌和阴牌置于你的手中」。
                                  // Args：[筛选（`DeckSearchFilter` 语法，空＝不限；LC015＝`"子类别:法术,阴"`）,
                                  //        玩家（`"自己"` 缺省＝来源卡控制者 / `"对手"` / `"任意"`＝双方墓地都算）]
                                  // 语义：先**快照**候选（回手会改 `CurrentZone`，不能边遍历边改集合）→ 逐张
                                  // `CardManager.ReturnCardToHand`（走离场/归属重置的唯一收口）→ 实际回手数记入动作结果。
                                  // ⚠ 与 `EachPlayerPick`（每位玩家**挑一张**）、`ReturnDiedThisTurnToHand`（**本回合死亡**的
                                  //    某子类别角色）分工不同：本条是"**某玩家墓地 + 任意筛选 + 全部**"，三者不可互相改写。

        DestroyArea,              // 【毁灭地区·2026-11-08 用户口径】"毁灭指在地区上**放置一个毁灭标志**"（战斗外独立动作）。
                                  // Args：[对象（`"目标"` 缺省＝`targetAreaId` / `"本地区"`＝来源所在地区 / `"所有"`＝场上所有地区
                                  //        / `"目标所在地区"`＝**已选定目标卡所在地区**〔JZ040/JZ036：结附地区的附属给别处角色放
                                  //        标志时，"该地区"是**目标**的地区，不是来源的地区〕）]。
                                  // 语义三件（全在 `AreaManager.AddDestroyMark` 里，唯一收口，本动词不自己数标志）：
                                  //  ① 每地区**最多 1 个**毁灭标志——已有则本次**不增加**（不是"消灭地区"）；
                                  //  ② 地区被赢取时标志**随地区卡进计分区**，每个 **-1 分**（`PlayerManager.GetScoreTotal`）；
                                  //  ③ 标志存在**地区卡实例**的 `Counters["毁灭标志"]` 上（与地区同生共死，UI 按地区卡重画）。
                                  // 实际**新毁灭**的地区数记入动作结果（`上一条动作数量`），供"每有一个…因此法被毁灭"类取值；
                                  // 声明了 `RequirePredicate` 时由外层先判（如 JZ036「然后若该地区有四个或更多时间标志」）。
        TransformCard,            // 【转变·2026-11-08 用户口径】"转变是卡**直接变为另一张卡**（如 MSJZ02 → ZHMSJZ02），
                                  // 失去原来的效果、获得新的效果；**再次转变则变回原来的卡**"。
                                  // Args：[对象（`"自身"` 缺省 / `"目标"`）]。
                                  // 实现唯一收口＝`CardManager.TransformCard`（实例级双面账本：UID/归属/所在区/结附封印/
                                  // 卡上标志/伤害创伤全部**保留**；卡名/费用/子类别/领域/属性/效果清单**切换**）。
                                  // 另一面来源：卡数据的 `AlternateFormPath` / `AlternateFormUid`（见 `CardTemplateLookup`）。
                                  // ⚠ 与 `TransformForm`（JC027/JC028 的**实例级形态覆盖**）**不是同一件事**：
                                  //    那条只改类别/卡名覆盖与印刷效果失活，仍是同一张印刷卡；本条换的是**整张卡面**。
        BecomeCopy,               // 【CQ005·2026-11-30 用户裁定"复制只改变卡片实例，不改模板"】
                                  // "换生灵马克西姆成为目标角色的复制品，但其名称仍为换生灵马克西姆，且仍然具有此能力。"
                                  // Args：[对象（`"自身"` 缺省＝成为复制品的那张卡 / `"目标"`）,
                                  //        复制来源（`"目标"` 缺省＝被复制的那个目标 / `"自身"`）,
                                  //        保留（`"此能力"` 缺省＝保留正在结算的这一条 / `"无"`）]
                                  // 语义：按**来源卡的模板**（`PlayerCardData`，不是它的运行期状态）造实例私有副本挂到对象上
                                  // ⇒ 效果／能力图标／子类别／魔法领域／副卡名／费用／类别全部随目标，
                                  // **卡名、编号与独有卡名仍是自己的**（用户同日追加「卡名和独有卡名都不复制」）；
                                  // 卡上标志、伤害/创伤、横置、朝向、控制者、所在区、结附封印关系**一律不动**（模板上没有这些，
                                  // 天然不复制）。实现收口＝`CardInstance.ApplyCopyOf` → `PlayerCardData.CloneForCopy`。
                                  // 生命周期：离场即回印刷面；版本号变动不作废（与 `TransformCard` 的"翻面即变回"不同）。
                                  // ⚠ 与 `TransformCard` 的区别：那条换的是**这张卡自己**的另一面，本条换成**另一张卡的外观与效果**。
        DrawTo,                   // 【抓至·2026-11-10】"**抓牌直到**手牌有 N 张"（WM053 等）。
                                  // 与 `Draw` 的区别：`Draw` 是"抓 N 张"（固定张数），本条是"补到手牌 N 张"（**目标手牌数**）。
                                  // Args：[目标手牌数（缺省 0 ⇒ 动作无效）/ 谁（`"自己"` 缺省 / `"对手"` / `"双方"` / `"每位玩家"`）]。
                                  // 语义：已达/超过 N ⇒ **一张不抓且不算失败**（"至"是上限语义，不是"必须抽到"）；
                                  //      需补张数走 `TurnManager.DrawCardsForPlayer`（牌库空/重洗/判负全由它收口，本动词不自己数牌）。
        InvertInvestigationUntilTurnEnd,
        NextSecretDuelBonus,      // 【隐秘对抗·下一次展示加成】"**下一次**隐秘对抗中你所展示的{筛选}牌获得+N"。
                                  // Args：[数值] 或 [数值, 筛选]。筛选走 `DeckSearchFilter` 语法（`子类别:诅咒` /
                                  // `子类别:吸血鬼,法师,魔宠`），**不写筛选＝本方下一次对抗总值 +N**。
                                  // 语义：登记到"下一次对抗"，在评分时按**本次展示的那张牌**是否命中筛选决定是否计入；
                                  // 无论命中与否都**消费掉**（一次性窗口不留到下一场）。
                                  // 与持续型 `EffectData.SecretDuelShownBonusFilter` 的分工：那条是"每次对抗都加"。
                                  // 【NP45·2026-11-16】实施前只有"总值 +N"，没有筛选位。
        DenyKeywordUntilTurnEnd,
        RandomHandDisposition,
        RandomDestroyLowestCost,
        SacrificeAndReturnGroup,
        TransferIconsUntilTurnEnd,
        PlacePowerInMatchingAreas,
        RememberSubCategory,
        BounceAreaAndClearMarkers,
        TrackFriendlyDeathsUntilTurnEnd,
        ReplaceCouncil,
        ReturnTargetAttachmentFromGraveyard,
        ReattachTarget,
        DestroyLowestCostCharacter,
        PlaceCountersFromDeath,
        PayOrTerminateCausePlay,
        SuppressPrintedTextAndIcons,
        // 【MSWM01·2026-12-01】"本局游戏中，所有你拥有的{筛选}角色牌额外具有{X}类别"：
        // Args：[子类别, 筛选(DeckSearchFilter，可空＝任意角色), 范围(争夺区 缺省/含墓地+手牌+牌库)]。
        // 归属基准＝**本效果的控制者**（结算期可能被"每位玩家/该玩家"覆盖）。
        // 与持续性授予（`ContinuousGrants` / `CouncilStaticGrant`）的分工：本条是**一次性写入实例**，
        // 换区/翻面会随 `ResetToBaseState` 清掉——需要"本局永久"的卡要配一条同样条件的持续授予做自愈
        // （MSWM01 就是这样：本条给当下在场的角色立刻生效，静态授予负责换区后补回）。
        GrantSubCategoryToOwned,
        // Args：[子类别, 筛选, 范围(争夺区 缺省/其它＝各区)]

        // 【MSWM03③·2026-12-01】条件潜伏：若"本次发动的代价牌"（`_paidCardCostCard`，
        // `PayCardCost` 支付时记录）命中 Args[0] 筛选（缺省 `子类别:罪犯`）→ 令目标潜伏；
        // 不命中 ⇒ 纯条件分支不成立（**不** MarkActionIneffective，不算失败）。
        // 卡文"若所弃的是罪犯牌，则令因发动该能力而横置的罪犯角色潜伏"。目标缺省＝效果目标。
        LatentIfCostCard,
        // Args：[筛选(缺省 子类别:罪犯)]

        // 【MSWM04④·2026-12-01】行动0"二选一"：免费打出一张印刷费用≤X的手牌（免付费、仍需忠诚，
        // 复用 JC119 `EnqueueFreePlay` 通道），**或** 令一个印刷费用≤X的本方**暗藏**角色现身
        // （免付费天然成立、仍需忠诚，走 `RevealCard`）。X＝Args[0] 取值式（缺省 `计数:秘社标志:复苏标志:自己`）。
        // 候选合并成一个选择窗（`SelectZoneCard`，按钮式选卡）；无候选 ⇒ 无事发生（记日志）；
        // 无网关 ⇒ 确定性兜底取第一个候选（检索 A53 同款 fail-safe）。
        FreePlayOrUncover,
        // Args：[X取值式(缺省 计数:秘社标志:复苏标志:自己)]
        RememberPrintedCost,
        RememberMagicDomain,
        TransferSealedCard,
        PlaceOwnedPowerOnAttachment,
        CopyPlayedSpell,
        /// <summary>
        /// 【BH 批3·BH053 晨光熹微】本回合全局禁止所有暗藏者现身（登记 `TimedMod{Kind="BlockAllCovertReveal"}`，
        /// 接入 `EffectEngine.IsRevealBlocked` 并在回合结束由 `ExpireTurnEndEffects` 自动清理）。
        /// 仅阻止暗藏者→正面（现身），不阻止正面→暗藏者（潜伏）。
        /// </summary>
        BlockAllCovertRevealUntilTurnEnd,
        /// <summary>
        /// 【BH 批4·BH017/BH035（BH-R03 裁定 A）】从游戏外按具名卡模板动态实例化并置入墓地（无上限）。
        /// Args：[模板 UID（如 `"BQ040_xianxue"` / `"XQ046_wumingshiti"`）, 数量（缺省 1）, 归属（`"自己"` 缺省 / `"对手"`）]。
        /// 拥有者＝发动者（来源控制者），初始区标为 `CardZone.Exiled`（避免误判从牌库/手牌入墓），
        /// 经 `ZoneManager.MoveToGraveyard(..., GraveyardEntryCause.Effect, byEffect: true)` 正常广播 `OnEnterGraveyard`。
        /// </summary>
        CreateCardToGraveyard,

        /// <summary>
        /// 【BH/BQ 饮血批·2026-12-06】「饮血 N」共享引擎动作：
        /// 严格按卡文括注：「将至多 N 张本方墓地中和/或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上」。
        /// Args：[数量 N（缺省 "1"）, 对象（"自身" 缺省 / "目标" / "所有槽" / "事件卡和自身"）]。
        /// 匹配条件统一走 `DeckSearchFilter.Matches("名称:鲜血", c)`（同时兼容 `BQ040_xianxue` 与 `XQ014_xianxue`）；
        /// 同步与联机网关路径均完整支持，含目标在场正面吸血鬼校验、版本锁、`ZoneManager.AttachAndRegister` 与多目标串行防重。
        /// </summary>
        DrinkBlood,

        /// <summary>
        /// 【MSBQ01 龙之欢宴·MS-R01 裁定 B】常规入堆叠触发结算：将本方角色离场时结附于其上、
        /// 先按正常规则进入墓地且此刻仍在墓地并版本号匹配的「鲜血」附属从墓地移至来源秘社封印区
        /// （响应期间已离开墓地或版本号不匹配的对应「鲜血」逐张跳过）。
        /// </summary>
        SealLeftAttachedBloodToSelf,

        /// <summary>略过本回合下一次非抓牌步骤的实际抓牌。多份登记共同消费。</summary>
        SkipNextDrawOutsideDrawStep,
        /// <summary>展示牌库顶三张，按手牌、目标角色封印、墓地的顺序分配可用牌。</summary>
        RevealDeckTopToHandSealAndGrave,
        /// <summary>检索牌库顶范围并封印在入栈目标上。Args 为范围、张数、赢得本效果中的隐秘对抗时增加的张数。未选牌随机置底。</summary>
        SearchDeckTopSealToTarget,
        /// <summary>展示牌库顶牌，可将其中的角色置入目标地区，并登记其回合末潜伏。</summary>
        RevealTopOptionalCharacterEntryThenLatent,
        /// <summary>本局内禁止本效果的控制者抓牌（BQ015）。</summary>
        BlockDrawForMatch,
        /// <summary>按指定数量从触发控制者的核心区移除休整标志。</summary>
        RemoveOwnCoreRestMarkers,
        WinMatch,
        /// <summary>逐轮选择牌类别、展示牌库顶，命中置入手牌，否则置入墓地。</summary>
        RevealRepeatedCategoryToHandOrGrave,
        ReturnGraveCardToBottomOrSacrificeSource,
        /// <summary>从入栈目标玩家的秘社实际移除一个标志，再在本方秘社放置一个同类标志。</summary>
        TakeTargetPlayerCouncilMarker,
        PreventDestructionUntilTurnEnd,
        /// <summary>在具有指定地区子类别的地区内，为敌方角色和暗藏者放置标志。</summary>
        PlaceCounterOnEnemiesInAreaType,
        RemoveTimeOrRevealFacility,
        TransformAttachmentIntoArea,
        EachPlayerRememberCharacterSubCategory,
        EntrantsOpponentMayPayToDraw,
        /// <summary>执行本方选定核心角色的【核心】能力。</summary>
        InvokeCoreAbility,
        /// <summary>选择本次发动的【核心】能力所需目标，交给下一条动作使用。</summary>
        ChooseInvokedCoreTarget,
        /// <summary>将本方核心从核心区放置进本地区或移回本方手牌。</summary>
        MoveCoreFromCoreArea,
        /// <summary>移除自身一枚护盾标志，尝试终止令自身成为目标的确切堆叠条目。</summary>
        SpendShieldToTerminateCause,
        /// <summary>引发打出者可支付指定费用，阻止本效果后续的从属动作。Args[0] 为费用。</summary>
        PayToPreventFollowup,
        /// <summary>终止宣告时选定并锁定的堆叠条目，可作用于卡牌或能力。</summary>
        TerminateSelectedStackEntry,
        ReplaceCoreFromCatalog,
        AffectCoreAndTentacleAreas,
        /// <summary>将结算控制者的墓地迁为本局持久的集团总部区。</summary>
        OpenGraveyardHeadquarters,
        AnnounceCoreAbilityInvoked,
        EachPlayerSacrificeAssetBatch,
        TapFriendlyAttachmentsForCount,
        RevealUntilCharacterAndReattachSource,
        SacrificeTargetHostAttachmentToTerminate,
        GrantDeathTriggerUntilTurnEnd,

    }

    /// <summary>单个动作原语及其参数。
    /// 继承 RefCounted（而非 GodotObject）：效果数据由卡片 C# 脚本构建并挂入 EffectDataList，
    /// 不序列化进 .tres（故无需 Resource）；但 RefCounted 提供引用计数，避免 GodotObject
    /// 在 GC 时被误回收导致 EffectDataList 元素失效。无 [Export] 即不进 .tres。</summary>
    /// <remarks>
    /// 【P2】`Discard` 的 Args 约定：
    ///  · `Args[0]` = 张数（缺省 1）
    ///  · `Args[1]` = 弃牌者：`"自己"`（缺省，= source 控制者）/ `"对手"`（= 其对手）/ `"双方"`（各弃）
    ///  · `Args[2]` = 选择方式：`"自选"`（缺省，由**弃牌者自己**选）/ `"随机"` / `"由施术者指定"`（JC114：施术者从弃牌者手牌中选）
    ///  · 单张选择的 `Args[3]="可以不弃"` 允许在选牌窗内直接放弃。未弃牌时阻断从属动作（CQ026、BQ028）。
    ///  · `Args[4]` 可为选择窗限定候选，使用 `DeckSearchFilter` 语法（BQ028「类别:附属」）。
    ///
    /// 【P2】`Seal` 的 Args 约定（被封印者 → 宿主）：
    ///  · `Args[0]` = 被封印者来源：`"自身"`（缺省，= source）/ `"目标"`（= target，如 JC009 把目标角色封在自己身上）
    ///    / `"牌库顶"`（= 控制者牌库顶，如 JC099/JC108）/ `"整个牌库"`（= 控制者牌库中的全部牌，如 BQ015）
    ///    / `"手牌"`（由控制者从自己手牌中选一张，如 JC119）
    ///  · `Args[1]` = 宿主：`"目标"`（缺省，= target，如 JC100/JC110 把自身封在目标角色上）/ `"自身"`（= source）
    ///  · `Args[2]` = 附加：可含 `"背面朝上"`（JC119：对手不能检视该封印牌）
    ///
    /// 【P2】`Search` 的 Args 约定：
    ///  · `Args[0]` = 筛选（`;` 段之间为 **AND**，段内 `,` 为 **OR**）：`费用&lt;=2` / `费用&gt;=3` / `子类别:法术,书籍`
    ///    / `类别:角色` / `关键字:灵体` / `组织:王座会` / `卡名:xxx`
    ///  · `Args[1]` = 去向：`"手牌"`（缺省）/ `"进场"`（正面置于来源所在地区）/ `"暗藏进场"`（以暗藏者状态置于来源所在地区）
    ///    / `"结附"`（宿主候选**由被检索卡自身的 TargetRules 给出，由玩家选**，见下）/ `"封印"`（宿主取 `Args[2]`：`自身`/`目标`）
    ///  · `Args[2]` = 附加（去向参数，见上；『结附』去向的 `"按目标规则"` = 走"玩家选宿主"分支，JC051）
    ///    `"同时展示"`（DQ010）用于各自从牌库可选检索一张入手。先逐席私选，全部锁定后统一展示、入手和洗牌。
    ///  · `Args[3]` = 范围：`"牌库"`（缺省，整库）/ `"牌库顶:N"`（如 JC032 的 6 张）
    ///    / `"牌库顶:N|M:条件谓词"`（**NP41**：条件成立取 M、否则取 N，如 CQ002「牌库顶四张，若隐秘等级高于敌方玩家则改为八张」）
    ///    / `"墓地"`（＝本方墓地，不摘牌库、不洗牌）/ `"牌库或墓地"`（由玩家二选一）。
    ///    ⚠ 「牌库顶」是**先切前 N 张再筛**，不是先筛再截断——见 `CollectSearchMatches`。
    ///
    ///  · `Args[5]` = 可选性：`"可以"` ⇒ 卡文写"**可以**寻找"时才放开取消（缺省＝强制，A53）。
    ///  · `Args[6]` = 数量：`"至多3"` / `"恰好3"` / `"3"`（缺省＝1 张强制取满）
    ///    / `"任意数量"`（**NP41**：上限＝候选张数、下限 0，如 CQ002「寻找**任意数量**的法术牌」）。
    ///    多于 1 张且去向为 `手牌`/`进场`/`暗藏进场` 时走多选窗；其余去向降为 1 张并打日志。
    ///  · `Args[4]` = **谁**（【地区卡批次·2026-11】）：`"自己"`（缺省）/ `"对手"` / `"双方"` / `"每位玩家"`
    ///    / `"目标玩家"`，解析统一走 `EffectEngine.ResolvePlayerSide`（`每位玩家` ≡ `双方`，先手优先）。
    ///    **每位玩家各自检索自己的牌库、自己挑、洗自己的牌库**，逐位串行（先手优先）。
    ///    卡文出处：DQ001/DQ021/DQ027/DQ028「**每位玩家**从他的牌库中寻找一张牌…」。
    ///  · 去向 `"牌库顶"`（【地区卡批次·2026-11】）：把检索到的牌置于其**拥有者牌库顶**（DQ001 沉没的废墟）。
    ///    `Args[2]="展示"` 先洗牌再展示（WM077）；`Args[2]="展示后洗牌"` 先展示选中的牌，再洗牌并置顶（BQ003）。
    ///    ⚠ 该去向**自己**先洗牌再放顶（卡文"将他的牌库洗牌，然后将该牌置于其牌库顶"），
    ///    调用方不得在收尾再洗一次，否则刚放上去的牌会被洗进牌库。
    ///  语义：**检索后必定洗牌**（卡文"然后洗牌"），找不到也洗（用户确认）；**检索一律强制、不可取消**
    ///  （【A53·2026-09 用户拍板】8 张 JC 检索卡卡文都没有"你可以寻找"，原"可以放弃取牌"口径作废）。
    ///
    ///  其中 `结附` 去向的宿主解析（**【A53·2026-09 用户拍板修订】**，JC051『结附于合理的目标』口径）：
    ///   · `Args[2]="地区"` → 显式结附「来源所在地区」（原语义保留）；
    ///   · 本次结算**已有显式 target**（效果声明了目标且已选中）→ 结附该 target（原语义保留）；
    ///   · 否则（检索类效果的常态：无目标）→ 候选＝**被检索卡自身的 `TargetRules` 给出的合法宿主**
    ///     （如检索到 JC012『结附于本方秘社』→ 候选为本方秘社；判定与打出阶段**同一实现**
    ///     `CardManager.MatchesRule` = 粗筛大类 + `TargetValidity.CheckRestrictions`；候选确定性顺序＝
    ///     秘社（P1→P2）→ 争夺区卡 → 附属卡），**由玩家从候选中选择**：
    ///     单机 `（已删除的）IGameUIHooks.PromptPickCard`（不可取消）／联机 `ChoiceRequest.Kind.SelectTarget`；
    ///     **仅 1 个候选时直接结附**（无可决策空间），无 UI（headless/测试）时确定性兜底取第一个；
    ///   · 该卡只声明 `Kind=Area` 规则（结附于地区）时结附「来源所在地区」；
    ///   · **无合法宿主 → 按"无合法目标"处理**：不结附、牌**放回拥有者牌库**（牌库不因此少牌），随后照常洗牌。
    ///
    /// 【P2】`Shuffle` 的 Args 约定：`Args[0]` = `"自己"`（缺省）/`"对手"`。
    ///
    /// 【P3】`PlaceCounter` 的 Args 约定（**在"卡上"放标志/计数器**，区别于 `PlaceToken` 的地区势力标记）：
    ///  · `Args[0]` = 标志名（如 `"时间标志"` / `"锁定标志"` / `"哲人石标志"`）
    ///  · `Args[1]` = 数量（缺省 1）
    ///  · `Args[2]` = 对象：`"自身"`（缺省，= source）/ `"目标"`（= target）
    ///  实现经 `CardManager.AddCounter` 收口（会广播 `OnMarkerPlaced`，供"当指示物被放置时"的触发使用）。
    ///
    /// 【WM077③】`AdvancePlan` 的 Args 约定（**推进目标计划**，与 `PlaceCounter{"推进标志"}` 的分工见枚举注释）：
    ///  · `Args[0]` = 数量（缺省 1；可写 `$X` 走动态值，如"推进 X"）
    ///  · `Args[1]` = 对象：`"目标"`（缺省，= target）/ `"自身"`（= source）
    ///  门禁（用户 2026-11-28 口径）：对象须在 `AttachedZone`（已结附的计划）**且**卡面 `CanAdvance`；
    ///  **不限控制者**（目标可以是对方的计划）。失败 ⇒ 动作不执行并记 `NotPerformed`，绝不留半个标志。
    ///
    /// 【K11】`PayOptional` 的 Args 约定（**可选支付**＝玩家自己决定付不付/付多少）：
    ///  · `Args[0]` = 默认/建议金额（缺省 1）；`Args[1]` = 允许最小值（缺省 0）；`Args[2]` = 允许最大值（缺省＝默认金额）；
    ///  语义（用户 2026-09 口径）：弹出**数值输入框**（输入 N）+ "支付"/"不支付" → 支付则扣 N 点无色费用并继续后续动作；
    ///  **不支付/N=0/费用不足 → 不扣费并置链式中止**（"若你如此做…"的后续动作整段跳过）。
    ///  与 `Pay` 的区别：`Pay` 是"能付则付"（不询问，旧行为保留）；本动词**一定要问玩家**。
    ///  实现：单机 `（已删除的）IGameUIHooks.PromptNumberInput`；联机 `ChoiceRequest.Kind.NumberInput`（回包 `SelectedAmounts[0]`）。
    ///
    /// 【P3·G】`MoveToZone` 的 Args 约定（**把某张牌移到指定区域**，用于"成为一个资产/移回手上"等去处转换）：
    ///  · `Args[0]` = 对象：`"自身"`（缺省，= source）/ `"目标"`（= target）/ `"牌库顶"`（来源控制者牌库顶一张）；
    ///  · `Args[1]` = 目的区：`"资产区"`（缺省）/ `"争夺区"`（落点＝`targetAreaId`，缺省来源所在地区）/ `"手牌"` / `"牌库底"`；
    ///  · `Args[2]` = 朝向：`"正面"`（缺省）/ `"暗藏"`（仅对争夺区有意义）。
    ///  · `Args[3]` / `Args[4]` / `Args[5]` = 可选补充位（见各卡；`Args[5]` 现有两种身份锁：
    ///    `"锁定死亡对象"`＝死亡事件对象身份，`"锁定墓地对象"`＝登记的墓地实例仍在墓地且未变版，见 CQ031③）。
    ///  支持卡：JC126 产业扩张（牌库顶 → 你的资产区，成为资产）、JC120 庄严圣像（赢取本地区时自身 → 资产区）。
    ///  注：进入资产区后即按区域被视作"资产"（`CardManager.MapInstanceToTargetKind` 按区域映射；
    ///  费用来源 `PlayerManager.GetAvailableMana` 亦按"资产区未横置卡数"计）。
    ///
    /// 【P3·H】`Inspect` 的 Args 约定（**检视**＝私密查看某张牌，不改变任何状态）：
    ///  · `Args[0]` = 对象：`"目标"`（缺省，= target）/ `"自身"`（= source）；
    ///  · 检视者＝效果来源的控制者；**只有他本人可见**（区别于 `Reveal` 的公开展示）。
    ///  单机：`UiNotificationBus.NotifyCardInspected`（View 私下呈现）；联机：`ChoiceRequest.Kind.InspectCards`
    ///  （把该卡的面下发**仅给检视者**，客户端确认后回包）。
    ///  支持卡：JC062 调查档案（检视至多两个目标暗藏者）。
    ///
    /// 【P4】`Curb` 的 Args 约定（**遏制X**＝被遏制者移除他所拥有的 X 个势力标志）：    ///  · `Args[0]` = X（缺省 1）
    ///  · `Args[1]` = 被遏制者：`"对手"`（缺省，= source 控制者的对手）/ `"自己"`
    ///  语义（用户规则）：**X ≥ 该玩家标记总数 → 自动全清（不弹窗）**；
    ///  **X &lt; 总数 → 被遏制者按地区分配**，**每地区上限＝该地区该玩家的标记数**。
    ///  实现见 `CurbRule`（单机 `PromptCurbMarks` / 联机 `ChoiceRequest.Kind.CurbMarks` / 无 UI 确定性兜底），
    ///  底层减法唯一出口为 `AreaManager.RemovePowerMark`。
    ///
    /// 【P4】`Predict` 的 Args 约定（**预测X**）：
    ///  · `Args[0]` = X（缺省 1，即"检视牌库顶 X 张"）
    ///  语义：检视者＝source 的控制者；把任意数量的牌以任意顺序置于**牌库顶**，其余以任意顺序置于**牌库底**。
    ///  实现见 `PredictionRule`：复用调查对抗的取/放通道（`ZoneManager.TakeTopForInvestigation` /
    ///  `ReturnAfterInvestigation`）与分配窗口（`InvestigationWindow`），联机复用 `Kind.Prediction` +
    ///  `OptionUids` / `OptionCardRefs` 字段（回包 `SelectedUids` = 置顶顺序）。
    /// </remarks>
    [GlobalClass]
    public partial class EffectAction : RefCounted
    {
        internal CardInstance CapturedCoreSource { get; set; }
        internal EffectData CapturedCoreAbility { get; set; }
        internal Script.Data.Effects.Contracts.LockedCardRef CapturedCoreTarget { get; set; }
        /// <summary>在群体当前目标上求值，不复用整条效果开头的 X；语法沿用取值器。</summary>
        [Export] public string PerTargetValueExpr { get; set; } = "";
        /// <summary>伤害来源为已选择的第 N 个卡目标槽（1-based，0 使用效果来源）；同为该动作的取值来源。</summary>
        [Export] public int DamageSourceSlot { get; set; }

        /// <summary>
        /// 【NP25·2026-11-20·CQ004】本动作作用于**第 N 个卡目标槽**（1-based，与 `TargetSlots` 下标＋1 对齐；0＝不绑槽）。
        ///
        /// 只在 `EffectData.SequentialSlots == true`（按动作顺序执行）时生效：
        ///  · `N &gt; 0` ⇒ `target` ＝ 第 N 槽选中的卡；该槽未选 / 结算时目标已离场 ⇒ `target = null`
        ///    （动作按各自的空目标分支跳过，**不影响同一效果里的其余动作**）；
        ///  · `N == 0` ⇒ `target = null`（"抓一张牌""洗牌"这类不针对具体卡的动作）。
        ///
        /// 与 `DamageSourceSlot` 的分工：那个只决定"伤害来源是谁"（动词仍作用于统一 `target`）；
        /// 本字段决定"**本动作作用于哪张卡**"。两者都以 1 为起点、都以 0 表示"不用槽"。
        /// </summary>
        [Export] public int TargetSlot { get; set; }
        /// <summary>检索到牌后选择手牌/封印/暗藏进场；封印时再选合法角色宿主。</summary>
        [Export] public bool ChooseSearchDestination { get; set; }
        [Export] public bool AllowDeclineSearchDestination { get; set; }

        /// <summary>动作类型。</summary>
        [Export] public ActionVerb Verb { get; set; }
        [Export] public EffectData GrantedDeathTrigger { get; set; }

        /// <summary>
        /// 【XQ 批B·2026-10-31】**动作级可选**：执行到本动作前先问来源控制者"是否执行"，
        /// 选"不"（或回包取消/超时/非法）⇒ **跳过本动作**，继续后续动作。
        ///
        /// 用途＝卡文中段出现"**你可以**…"而不是整条效果可选（如 XQ008 银弹爆头
        /// 「消灭目标非人类角色。若因此效果消灭的角色是吸血鬼，则**你可以**在其所在地区上放置一个本方势力标志」——
        /// 消灭是强制的，只有"放标志"这一步可选，故**不能**用 `EffectData.Forced = false` 整条放弃）。
        ///
        /// 判定通道（与项目既有口径一致，不复活 `IGameUIHooks`）：
        ///  · 有网关（单机 `LocalMatchLauncher` / 联机服务端）→ `Kind.ForceChoice` 两按钮（"执行"/"不执行"），
        ///    走 `ExecuteVerbAsync` 挂起-续算；
        ///  · **无网关**（headless / 未装配）→ 按"不执行"处理并打日志（fail-closed，**绝不替玩家做决定**）。
        ///
        /// 与 `ThenDependent` 的关系：拒绝可选动作**不算**"动作失败"（不置 `_priorSegmentFailed`），
        /// 故其后的"然后"段照常执行 —— 可选＝玩家主动放弃，不是"该做但没做成"。
        /// </summary>
        [Export] public bool Optional { get; set; } = false;

        /// <summary>动作参数列表（数值/图标/属性类型/区域等，由具体 Verb 解释）。</summary>
        [Export] public Array<string> Args { get; set; } = new Array<string>();

        /// <summary>
        /// 【2026-09·JC048 用户口径】**动作级群体**：本动作对"所属效果 `Target` 声明的群体集合"
        /// **各执行一次**（集合由 `MassTargetPool.Collect` 按同一份 `TargetSpec` 枚举）。
        /// 仅在效果声明 `TargetSpec.MassSequential = true` 时生效；`false`（缺省）＝该动作只执行一次。
        /// 用途：一条效果里表达"先放 1 个标志（一次）→ 再对地区内每个角色各造成伤害（逐个）"。
        /// </summary>
        /// <summary>【2026-10 用户口径·JC114】执行到本动作时**就地呈现"展示/检视"窗并挂起动作链**，
        /// 玩家确认后再继续后续动作（"展示手牌 → 确认 → 继续后续步骤"）。默认 false：保持既有
        /// "整批合并到最外层结算收尾一次呈现"（JC062 等）。单张检索或从手牌置入地区声明公开展示时，
        /// true 表示两个席位确认后才迁移选中的牌。</summary>
        [Export] public bool PauseForConfirm { get; set; } = false;
        [Export] public bool MassInArea { get; set; } = false;

        /// <summary>
        /// 【BQ 批4B·BQ013】动作级群体逐卡筛选（仅在 `TargetSpec.MassSequential = true` 且 `MassInArea = true` 时生效）。
        /// 支持 `;` 分隔的 AND 子句：`"已横置"` / `"未横置"` 按 `CardInstance.IsTapped` 判定，其余子句复用 `DeckSearchFilter.Matches`。
        /// 缺省空串＝对集合内全部卡执行（与既有行为逐字一致）。
        /// </summary>
        [Export, System.ComponentModel.DefaultValue("")]
        public string MassFilter { get; set; } = "";

        /// <summary>
        /// 【2026-09·JC048 用户口径】**动作级"然后若…"条件**（谓词名，复用 `EffectEngine.EvaluateCondition`）：
        /// 空＝无条件；不满足时**跳过本动作**、继续执行后续动作。用于卡文"然后**若**该地区上有三个或更多
        /// 时间标志，**则**牺牲诅咒沙漏"这类"动作序列中途的条件"。
        /// </summary>
        [Export] public string RequirePredicate { get; set; } = "";

        /// <summary>动作级条件参数（与 `EffectCondition.Param` 同格式，如 `"时间标志,3"`）。</summary>
        [Export] public string RequireParam { get; set; } = "";

        /// <summary>
        /// 【2026-10-28 用户口径·唯一传导通道】**本动作属于卡文"然后"（或"若你如此做"）之后的从属段**。
        ///
        /// 总规则（用户原话）：**几乎所有情况下，每个 `EffectAction` 互不影响，一条失败不会影响其他；
        /// 唯一例外是卡文有"然后"——"然后"之前的部分没有完整执行，则"然后"之后的动作不能执行。**
        ///
        /// 所以：
        ///  · `false`（缺省）＝**独立动作**。前面任何动作失败都**不影响**本动作执行（不写＝默认不阻断）。
        ///  · `true` ＝**从属段动作**。"本动作之前（同一动作序列里）任一动作报告失败" ⇒ 本动作跳过。
        ///    声明方式是**照卡文抄**：卡文写"…，然后 X"，则 X（及其后同段动作）置 `true`；
        ///    卡文写"…，若你如此做，X"，X 同样置 `true`（"若你如此做"＝"然后"的同义从属标记）。
        ///
        /// "失败"的定义（只有动词自己能判定，动词内部**显式**标记）：
        ///  · `MarkActionIneffective(...)`：动作"该做但没做成"（封印未落地、潜伏失败、手牌无合格候选…）；
        ///  · `Pay`/`PayOptional`/`SacrificeSelfOptional`：付不出/拒绝支付/可选牺牲没做。
        /// **"无操作对象"不算失败**（例：JC065「然后对手牺牲一个暗藏者。遏制1」——场上没有暗藏者时
        /// 牺牲什么也不做，但遏制1 照常结算，FAQ 明写"即使场上没有暗藏者也可以仅仅为了遏制1 打出"）。
        ///
        /// 标记纪律：从属段必须**连续到尾**（一旦出现 `true`，其后同段动作一律 `true`），
        /// 自检见 `JCEffectSelfAuditTests` 的判据㉛。
        /// </summary>
        [Export] public bool ThenDependent { get; set; } = false;

        /// <summary>
        /// 【P03·2026-11-13】**动作级来源版本限定**：本条动作处理的是**来源卡自己**（`Args` 写 `自身`），
        /// 结算时若来源卡的 `VersionId` 与**入堆叠时的快照**（`StackEntry.SourceVersionId`）不一致
        /// ⇒ **只跳过本条动作**（并置"前段未完整执行"，让同段 `ThenDependent` 后续动作一并跳过），
        /// **其余独立动作照常执行**。
        ///
        /// 为什么不能复用 `EffectData.RequireSourceVersionUnchanged`：那是**整条效果无条件取消**
        /// （`TurnManager.ResolveEntry` 直接 return），会把同一效果里"不碰来源"的动作一起吞掉
        /// （XQ023 的「资产回手」就是这类：它与"本卡变资产"是两件事）。
        ///
        /// 典型场景（本轮 T02 四张卡）：发动代价是**牺牲/弃牌/封印**自己 ⇒ 代价付清后来源已换区、版本号已变；
        /// 入堆叠后对手再用「葬礼」等把它移去牌库/墓地，结算时旧效果若仍按 UID 把"它"从新区域拉回场上，
        /// 就会出现"从牌库复活""把死人拉进资产区"这类越权。
        ///
        /// 缺省 `false` ⇒ 所有旧卡行为逐字不变（**不设全局默认**：是否绑定由每张卡的卡文决定）。
        /// </summary>
        [Export] public bool RequireSourceVersionUnchanged { get; set; } = false;

        /// <summary>
        /// 【JZ034·2026-11-24】`SacrificeChoice` 的**"做成"判据**：本动作必须**真的牺牲到对象**才算完成。
        ///
        /// 为什么需要它：共享口径里"无操作对象不算失败"（见 `ThenDependent` 注释里的 JC065 例子），
        /// `SacrificeChoice` 因此从不记失败 ⇒ 卡文「牺牲另一个本地区的角色，**然后**毁灭本地区」在
        /// 没有合法候选时仍会走到毁灭（JZ034 用户反馈）。
        ///
        /// 只在本位为 `true` 时生效：
        ///  · 所有选择者都没有合法候选 ⇒ `MarkActionIneffective`（`NotPerformed`）；
        ///  · 联机回包选定的候选在回包时已不合法（离场/变版/已在结算中死亡）且没有别的合法候选 ⇒ 同上；
        ///  · 其余情形（有对象被真的牺牲）**不记任何结果**，保持既有"上一条动作"取值语义逐字不变。
        ///
        /// 缺省 `false` ⇒ LC004 这类"每种各牺牲一个、各自独立"的卡不受影响（角色没有不代表附属不能牺牲）。
        /// </summary>
        /// <remarks>
        /// **[DefaultValue(false)] 不是装饰**：`AbilityNodeExporter.Declared` 把所有 `Script.*` 公共属性
        /// 反射进能力节点**指纹**，并跳过"值等于 [DefaultValue]"的属性。少了这个标注，全库每个
        /// `EffectAction` 的指纹都会因为多出 `RequireActualSacrifice=False` 而变化 ⇒ 验收门禁会认为
        /// **所有卡都改了**（实测 1266 个节点指纹变化、474 张卡进必需范围、834 条历史缺口一次性炸出来）。
        /// </remarks>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool RequireActualSacrifice { get; set; } = false;

        [Export, System.ComponentModel.DefaultValue(false)]
        public bool FlickerSourceOnDuelWin { get; set; }
    }
}
