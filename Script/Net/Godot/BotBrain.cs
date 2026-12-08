using System;
using System.Collections.Generic;
using Script.Enums;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【对战自动机 · 路线B】**Bot 决策大脑**（纯逻辑，不依赖 Godot / 网络 / 单例）。
    ///
    /// 定位：给"客户端侧 Bot"（<see cref="SmartBotClient"/>）提供两件事——
    ///   ① `DecideAction`：在我的行动窗口里，从**当前快照**挑一条**意图**（出牌 / 建立资产 / 让过）；
    ///   ② `DecideChoice`：收到服务端 `ChoiceRequest` 时，回一条**合理默认**的 `ChoiceResult`。
    ///
    /// 为什么能"不做规则判定"：快照里的 `GameSnapshot.View`（`GameViewSnap`）是**服务端用生产规则函数
    /// 算好的合法性投影**（`PlayTargets` / `ActivatableUids` / `AbilityTargets` / `AreaAbilities`）。
    /// 本大脑只做"读投影 + 选一条 + 猜经济"，把"这条到底合不合法"交给服务端裁决（非法⇒`IntentResult.Error`
    /// ⇒客户端把它拉黑，见 `SmartBotClient`）。这样规则实现永远只有服务端一份，Bot 不会与规则分叉。
    ///
    /// 纪律：本类**绝不修改任何状态**，只读参数并返回决策；同样的输入必须得到同样的输出（便于单测）。
    /// </summary>
    public static class BotBrain
    {
        /// <summary>一条计划中的意图。`Key` 用于上层做"被拒绝就拉黑本轮别再试"的去重键。</summary>
        public struct PlannedAction
        {
            public PlayerIntent.Kind Kind;
            public string[] Args;
            public string Key;
        }

        /// <summary>
        /// 【目标阵营】这张牌应当作用在**哪一边**的卡上。投影 `PlayTargets` 只回答"合法候选有哪些"，
        /// 答不出"哪个候选对我有利" —— 于是 Bot 会拿 `TargetUids[0]`，而那条大概率是敌方角色
        /// （候选池按争夺区顺序排，先手玩家的角色往往在前）。
        ///
        /// 用户实测（2026-11-06）："事务卡的目标不分敌我" —— 光能盾（为目标角色防止所有伤害）
        /// 被套到**敌方**角色上，等于白送一张牌。UWM 的对应做法见 `engine/bot-effect-forecast.mjs:102`
        /// （`sign = enemy ? 1 : -1`，逐候选按"伤害对方 / 增益己方"打分），本枚举就是那个 `sign`。
        /// </summary>
        public enum TargetSide
        {
            /// <summary>不限（默认 = 旧行为）：目标取投影的第一个合法候选。</summary>
            Any = 0,
            /// <summary>只打**本方**卡（增益 / 保护类：+防御、给关键字、防止伤害…）。</summary>
            Own = 1,
            /// <summary>只打**敌方**卡（去除 / 干扰类：消灭、伤害、回手、封印、遏制…）。</summary>
            Enemy = 2,
        }

        /// <summary>
        /// 一张手牌"打出时目标"的形态。**由调用方从卡模板读**（`BotPlayProfile.Describe`：读 `TargetRules` /
        /// `EffectData.Target` / `MultiTargetSlots`），本类只消费结论，不复制规则。
        ///
        /// 为什么需要它：服务端投影 `PlayTargets` 只回答"**此刻**有哪些合法卡目标"，
        /// 答不出"这张牌**本来**要不要目标"。需要目标而此刻没有候选时，`TargetUids` 同样是空
        /// ⇒ 会被误当成"无目标卡"裸打出去，而服务端 `PlayCard` 只在 `targetUid/targetCardUid`
        /// **非空时**才校验合法性 ⇒ **不拦**。结果是：卡进堆叠、结算时目标缺失、效果白丢
        /// （2026-11-06 用户实测："BOT 可以在没有目标的情况下打出需要目标的事务"）。
        /// </summary>
        public struct PlayTargetInfo
        {
            /// <summary>该卡打出时**必须**带一个目标（卡或地区）。真值且拿不到候选 ⇒ 不许裸打。</summary>
            public bool RequiresTarget;

            /// <summary>目标只可能是**地区**（角色落点 / `TargetRules` 只声明 Area）⇒ Bot 自己填 `Args[1]`。</summary>
            public bool AreaOnly;

            /// <summary>服务端会接管"打出前选择"（多目标槽 / 选择一项 / 玩家目标）⇒ 裸打合法，服务端回环收目标。</summary>
            public bool ServerDriven;

            /// <summary>
            /// 这张牌打出去**什么都不会发生**（事务卡没有已实现/已声明的"打出结算"效果）。
            ///
            /// 判据来自效果注册表（`CardEffectFactory.IsRegistered` + 有没有 `OnSorceryCast` 条目），
            /// 不是规则判定：卡进了堆叠、结算时一条效果都没有 ⇒ 直接进墓地。
            /// 典型来源＝卡包尚未实现（只有 `.tres` 卡面文本、无 `Cards/Effects/...` 构造函数），
            /// 例如 2026-11-06 实测的 山火 / 安宁 / 破除（BQ、LC 包未实现）。
            ///
            /// 处置：**永远不打**，留在手里当"建立资产"的费用来源（一张废纸最合适的用处）。
            /// 依据 UWM 的结构：它把"能不能打"和"打了有没有用"一起算在 `actionEffectForecast`
            /// 里（`supported`＝该效果能否作用到目标上），分值 ≤ 0 的候选根本不会进候选表；
            /// 对应到 UWPro 就是"没有效果 ⇒ 没有候选"。
            /// </summary>
            public bool Effectless;

            /// <summary>
            /// 目标该打**哪一边**（见 <see cref="TargetSide"/>）。默认 `Any` ＝保持旧行为。
            ///
            /// 只在"这张牌的目标**是卡**"（而不是地区）时有意义：`Own` 时从 `PlayTargets.TargetUids`
            /// 里挑控制者＝自己的候选，`Enemy` 时挑别人的；**一个合口味的都没有 ⇒ 这张牌现在不打**
            /// （留在手里当建立资产的燃料，而不是把增益套给对面）。
            /// 判定来源＝`BotPlayProfile.InferTargetSide`（读效果动词的极性，照 UWM 的
            /// `removalEffects` / 无副作用动词白名单）。
            /// </summary>
            public TargetSide Side;
        }

        /// <summary>
        /// 决定"此刻该发什么意图"。返回 null ＝ **此刻不该动作**（不是我的优先权 / 正在等决策 / 已无窗口）。
        ///
        /// 行动窗口内的优先级（MVP）：
        ///   ① 服务端投影给了"卡目标"的手牌 → 打出（`Args = {uid, null, 卡目标}`）；
        ///      **目标按阵营挑**（增益卡取本方、去除卡取敌方，见 <see cref="PlayTargetInfo.Side"/>），
        ///      全都不合胃口 ⇒ 这张先不打（旧实现在这里把增益套给敌方角色，2026-11-06 用户实测）；
        ///   ② 落点是**地区**的卡（角色/附属）→ 打出（`Args = {uid, 地区 UID}`，逐个地区试）。
        ///      **投影 `PlayTargets` 只含卡目标**，地区必须自己填；漏了这一路角色牌永远打不出去，
        ///      整局就只能"建立资产 → 让过"（2026-11-05 用户实测症状，已由 `TestActionPlaysCharacterIntoArea` 守住）；
        ///   ③ 其余手牌 → 尝试无目标打出（无目标法术在这里成功；**需要目标却无候选的牌在这里被挡掉**，
        ///      否则会裸打出去白烧一张，见 <see cref="PlayTargetInfo"/>）；
        ///   ④ 发动场上已就绪的能力（服务端投影 `ActivationAbilities.Activatable` 已是全门禁结论）；
        ///   ⑤ 还有"建立资产"次数 → 建立资产（先烧"打出去也没效果"的废牌，再挑最贵的）；
        ///   ⑥ 否则让过（仅在我的优先权且该阶段允许让过时）。
        /// 三路出牌都要过 `Effectless` 门：事务卡没有已实现效果时打出去只有"白烧一张"（见该字段）。
        /// </summary>
        /// <param name="costOf">手牌 UID → 印刷费用（null/&lt;0 视为未知，按"付得起"处理）。可空。</param>
        /// <param name="excluded">本轮已被服务端拒绝、不要再试的动作键集合（见 <see cref="PlannedAction.Key"/>）。可空。</param>
        /// <param name="categoryOf">手牌 UID → `CardCategory` 位掩码（来自卡模板）。
        /// 用来区分"落点是**地区**的卡（角色/附属）"与"落点是**卡**或无目标的事务卡"——
        /// 投影 `PlayTargets` **只含卡目标**，地区目标必须由调用方在 `Args[1]` 显式给，缺了角色牌就打不出去。</param>
        /// <param name="abilityIsSafe">(来源卡 UID, EffectId) → 这条能力"能不能盲发"。
        /// 服务端的 `Activatable` 只保证**合法**（费用/次数/代价候选都有），不保证**划算**：
        /// 带"牺牲一个角色/弃一张手牌/移除标志"作为代价的能力照样是合法的，盲发会拿真卡去换。
        /// 故由调用方按卡模板逐条判定（拒绝的跳过）。null ＝ 不做该筛（仅用于纯逻辑用例）。</param>
        /// <param name="powerOf">手牌 UID → 该卡的**势力值**（`PlayerCardData.Power` + 先手加成）。
        /// 只用于"角色该落在哪个地区"的打分——投影里没有卡面势力图标数，
        /// 不给就按 1 估（UWM 的 `districtScore` 用的正是卡的真实图标数）。</param>
        /// <param name="playTargetOf">手牌 UID → 该卡"打出时目标"的形态（见 <see cref="PlayTargetInfo"/>）。
        /// 只用来回答两件投影答不出的问题：
        ///   ① 这张牌**本来**需不需要目标（投影的 `TargetUids` 为空既可表示"无目标卡"，也可表示"需要但没有候选"）；
        ///   ② 目标是**地区**还是卡（"选择目标地区"的事务卡也要把地区填进 `Args[1]`，不只是角色/附属）。
        /// 拿不到模板/返回 null 时按"不筛"处理（交服务端裁决，保持旧行为）。
        /// null ＝ 不做该筛（纯逻辑用例用）。</param>
        public static PlannedAction? DecideAction(
            GameSnapshot snap, int seat, Func<string, int?> costOf = null, ICollection<string> excluded = null,
            Func<string, int> categoryOf = null, Func<string, string, bool> abilityIsSafe = null,
            Func<string, int> powerOf = null, Func<string, PlayTargetInfo?> playTargetOf = null)
        {
            if (snap == null || seat <= 0) return null;

            // 第 0 回合·调度：必须由客户端主动上报（不走 ChoiceRequest）。优先于"优先权"判断，因为此时 Priority=0。
            if ((TurnManager.TurnPhase)snap.CurrentPhase == TurnManager.TurnPhase.Mulligan)
                return new PlannedAction
                {
                    Kind = PlayerIntent.Kind.MulliganReport,
                    Args = Array.Empty<string>(),
                    Key = "mulligan",
                };

            if (snap.PriorityPlayerId != seat) return null;   // 不是我的窗口
            if (snap.PendingInput != null) return null;        // 服务端在等我的决策回包，先别发意图

            bool Excluded(string key) => excluded != null && excluded.Contains(key);
            var hand = HandCards(snap, seat);
            int availableMana = AvailableMana(snap, seat);
            var phase = (TurnManager.TurnPhase)snap.CurrentPhase;

            // 【行动步骤口径】**角色/附属/事务卡的正面打出只在自己的行动步骤里合法**：
            // 先手 → `ActionFirst`，后手 → `ActionSecond`（`TurnManager.CanEnterBasicActionMask` 的 ③，
            // 与 `ActivateEligibility` 的「行动」窗口同一判据，见 制作指南/行动效果.md）。
            //
            // 为什么必须在这里挡：服务端对「非自己行动步骤」的出牌会拒绝，而**建立资产只要求"处于行动阶段"**
            // （`EstablishAsset` 用 `IsActionPhase()`）⇒ 后手在 `ActionFirst` 拿到优先权时**只能建立资产**。
            // 旧实现不知道这条，会把每一张手牌挨个撞一遍（拒 → 拉黑 → 换牌 → 再拒），整局看起来就是
            // "只会建立资产"（2026-11-06 实测根因：玩家2 在 ActionFirst 连发 5 次 PlayCard 全部被拒）。
            //
            // 这是"读快照字段"，不是重写规则：能不能打仍由服务端裁决，这里只决定**要不要现在试**。
            bool isMyActionStep = snap.FirstPlayerId == seat
                ? phase == TurnManager.TurnPhase.ActionFirst
                : phase == TurnManager.TurnPhase.ActionSecond;

            // 【堆叠必须为空】`CanEnterBasicActionMask` 的第 ① 条就是"堆叠空"——角色/附属/默认事务卡
            // 都属 A 档，堆叠非空时打出必被拒（2026-11-06 冒烟实测：`堆叠=1` 时连撞两次）。
            // 只有声明了「响应」的事务卡（C 档）才能插堆叠，而投影不下发"这张是否响应卡"，
            // 所以 MVP 一律不插队：堆叠非空只让过，等结算完再打。这是"宁可不打，也不白撞"。
            bool stackEmpty = snap.Stack == null || snap.Stack.Count == 0;

            // 发动场上已就绪的能力（不分阶段，行动阶段与对抗窗口都用得上）。
            // 【参照 UWM `engine/bot-policy.mjs:890` 的 `availableActions` 枚举 + `abilityTargets` 取目标】
            // 差别在于 **Bot 端不算规则**：UWPro 的投影 `ActivationAbilities[i].Activatable` 已经是
            // `ActivateEligibility.CheckActivateEffect` 的全结论（费用 / 次数上限 / 横置自身 / 代价候选 /
            // 目标地区候选 / 目标卡候选 / 阶段排除 / 前置谓词 全在内，见 `ActivateEligibility.cs:80-150`），
            // 所以这里只需挑一条盲发；发出去被拒就走黑名单换下一条。
            // UWM 那边要自己算 `a.cost` / `a.timing` / `available`，正是因为它没有这份服务端结论。
            PlannedAction? AbilityAction()
            {
                foreach (var ab in CollectAbilities(snap, abilityIsSafe))
                {
                    string key = "act:" + ab.Uid + ":" + ab.EffectId + (ab.Target != null ? "@" + ab.Target : "");
                    if (Excluded(key)) continue;
                    return new PlannedAction
                    {
                        Kind = PlayerIntent.Kind.ActivateAbility,
                        Args = ab.Target == null
                            ? new[] { ab.Uid, ab.EffectId }
                            : new[] { ab.Uid, ab.EffectId, ab.Target },
                        Key = key,
                    };
                }
                return null;
            }

            // 【目标形态】投影答不出"这张牌本来要不要目标"，由调用方按卡模板给结论（见 `PlayTargetInfo`）。
            //  · `NeedsArea`：这张牌的目标是**地区** ⇒ 自己填 `Args[1]`（角色落点；"选择目标地区"的事务卡同理）；
            //  · `AllowsBarePlay`：**能不能不带任何目标就打出**。需要目标而此刻没有候选时，
            //    服务端 `PlayCard` 只校验"给了的目标合不合法"，**不校验"该给却没给"** ⇒ 裸打会被接受，
            //    卡进堆叠、结算时目标缺失、效果白丢。所以这里必须自己挡（2026-11-06 用户实测症状）。
            // 【一次决策内缓存】**每帧都会重跑 `DecideAction`**，而下面的三路出牌 + 建立资产
            // 会对同一张牌反复问形态（读模板 + 枚举效果）。不缓存的话每帧几十次分配，
            // 长时间对局里纯属给 GC 添活。缓存键＝手牌 UID，值可以是 null（拿不到模板也要记住）。
            var shapeCache = new Dictionary<string, PlayTargetInfo?>();
            PlayTargetInfo? ShapeOf(string uid)
            {
                if (playTargetOf == null) return null;
                if (shapeCache.TryGetValue(uid, out var cached)) return cached;
                var info = playTargetOf(uid);
                shapeCache[uid] = info;
                return info;
            }

            bool NeedsArea(string uid)
            {
                var info = ShapeOf(uid);
                if (info.HasValue)
                {
                    if (info.Value.ServerDriven) return false;   // 服务端接管：别把地区硬塞进去
                    if (info.Value.AreaOnly) return true;
                }
                return NeedsAreaLanding(uid, categoryOf);            // 旧判据（角色/附属类别），保持原行为
            }

            bool AllowsBarePlay(string uid)
            {
                if (playTargetOf == null) return true;               // 没给形态信息 ⇒ 不筛（交服务端裁决）
                var info = ShapeOf(uid);
                if (!info.HasValue) return true;                      // 拿不到模板 ⇒ 同样交服务端
                return info.Value.ServerDriven || !info.Value.RequiresTarget;
            }

            // 【打出去等于白烧】事务卡没有已实现效果 ⇒ 服务端照收、结算时一条效果都没有、直接进墓地。
            // 这不是"被拒"，也不会有任何回报，唯一正确处置是**根本不打**（留作建立资产 fuel）。
            bool Effectless(string uid)
            {
                if (playTargetOf == null) return false;              // 无形态信息 ⇒ 不筛
                var info = ShapeOf(uid);
                return info.HasValue && info.Value.Effectless;
            }

            bool IsTaskArea(string uid) => categoryOf?.Invoke(uid) == (int)CardCategory.QuestLand;

            // 【目标阵营：本方 / 敌方】投影只给"合法候选"，不给"对谁有利"。
            // 事务卡的候选池是**双方**的卡（`LegalityProjection.Build` 的 candidates 不按控制者过滤），
            // 而 `TargetUids[0]` 按争夺区枚举顺序排 —— 经常是敌方角色。旧实现直接取第一个，
            // 于是"光能盾（为目标角色防止所有伤害）"被套到敌方角色上、白送一张牌
            // （2026-11-06 用户实测："事务卡的目标不分敌我"）。
            //
            // 判据口径照 UWM `bot-effect-forecast.mjs:102`：它对每个候选算 `sign = enemy ? 1 : -1`，
            // 去除类 × 敌方 / 增益类 × 本方才是正收益。我们只需要那一步的结论：**该打哪一边**。
            // 能不能打、这个候选合不合法，仍完全由服务端裁决（这里只决定"从哪一头开始试"）。
            Dictionary<string, int> controllerMap = null;
            int ControllerOf(string uid)
            {
                if (snap?.Zones == null) return -1;
                controllerMap ??= BuildControllerMap(snap);
                return controllerMap.TryGetValue(uid, out int c) ? c : -1;
            }

            // 按阵营挑一个候选；`null` ＝ 有候选但**没有一个是我想要的**（那就这张牌先别打）。
            string PickBySide(string uid, List<string> targets)
            {
                if (targets == null || targets.Count == 0) return null;
                var side = ShapeOf(uid)?.Side ?? TargetSide.Any;
                if (side == TargetSide.Any) return targets[0];       // 不限阵营 ⇒ 旧行为
                bool anyKnown = false;
                foreach (var t in targets)
                {
                    int c = ControllerOf(t);
                    if (c <= 0) continue;                            // 归属未知（未投影）⇒ 不替它下结论
                    anyKnown = true;
                    bool mine = c == seat;
                    if (side == TargetSide.Own ? mine : !mine) return t;
                }
                // 一个控制者都没投影（快照精简/旧服务端）⇒ 退回旧行为，别因为"查不到"就把牌憋在手里。
                return anyKnown ? null : targets[0];
            }

            if (phase == TurnManager.TurnPhase.ActionFirst || phase == TurnManager.TurnPhase.ActionSecond)
            {
                var playTargets = CollectPlayTargets(snap);
                var areas = AreaUids(snap);

                // ①~③ 出牌三路：**仅在自己的行动步骤、且堆叠为空时尝试**（见上方说明）。
                if (isMyActionStep && stackEmpty)
                {
                    // 核心区能否重打由权威名单决定；卡可能需要另付休整费用。
                    if (snap.View?.CorePlayUids is { Count: > 0 } coreUids)
                    {
                        foreach (string uid in coreUids)
                        {
                            if (string.IsNullOrEmpty(uid)) continue;
                            foreach (var area in OrderAreasForLanding(snap, seat, uid, areas, powerOf))
                            {
                                string key = "play:" + uid + "@" + area;
                                if (Excluded(key)) continue;
                                return new PlannedAction
                                {
                                    Kind = PlayerIntent.Kind.PlayCard,
                                    Args = new[] { uid, area },
                                    Key = key,
                                };
                            }
                        }
                    }

                    // 任务牌自行成为地区，无需选现有地区，保留到能够正常打出的行动步骤。
                    foreach (var card in OrderByCost(hand, costOf))
                    {
                        string key = "play:" + card.Uid;
                        if (!IsTaskArea(card.Uid) || Excluded(key) || !Affordable(card.Uid, costOf, availableMana)) continue;
                        return new PlannedAction
                        {
                            Kind = PlayerIntent.Kind.PlayCard,
                            Args = new[] { card.Uid },
                            Key = key,
                        };
                    }

                    // ① 服务端已给出合法"卡目标"的手牌：直接打出，目标按**阵营**挑（见 `PickBySide`）。
                    foreach (var card in OrderByCost(hand, costOf))
                    {
                        if (Excluded("play:" + card.Uid)) continue;
                        if (Effectless(card.Uid)) continue;          // 打出去什么都不会发生
                        if (!playTargets.TryGetValue(card.Uid, out var targets) || targets == null || targets.Count == 0) continue;
                        if (!Affordable(card.Uid, costOf, availableMana)) continue;
                        // 有候选但全都"帮对面"（增益卡只剩敌方角色 / 去除卡只剩自家卡）⇒ 这张先别打。
                        string pick = PickBySide(card.Uid, targets);
                        if (pick == null) continue;
                        return new PlannedAction
                        {
                            Kind = PlayerIntent.Kind.PlayCard,
                            Args = new[] { card.Uid, null, pick },
                            Key = "play:" + card.Uid,
                        };
                    }

                    // ② 目标是**地区**的卡（角色 / 附属 / "选择目标地区"的事务卡）：投影只给"卡目标"，
                    //    地区必须显式给 ⇒ 逐个地区试。没有被拒过的地区按落点打分取第一个；
                    //    被拒（戒严 / 地区不存在等）记在 key 里，下次换下一个。
                    foreach (var card in OrderByCost(hand, costOf))
                    {
                        if (!Affordable(card.Uid, costOf, availableMana)) continue;
                        if (Effectless(card.Uid)) continue;          // 打出去什么都不会发生
                        if (playTargets.TryGetValue(card.Uid, out var t) && t != null && t.Count > 0) continue; // ① 已处理
                        if (!NeedsArea(card.Uid)) continue;
                        // 去除类事务卡（Side=Enemy）⇒ 该挑**敌方势力最厚**的地区，而不是"我方最厚"的
                        // （落点打分是给角色进场用的：角色越多越好；事务卡反过来，敌人越多越值得打）。
                        bool hitThem = (ShapeOf(card.Uid)?.Side ?? TargetSide.Any) == TargetSide.Enemy;
                        foreach (var area in OrderAreasForLanding(snap, seat, card.Uid, areas, powerOf, hitThem))
                        {
                            if (area == card.Uid) continue;
                            string key = "play:" + card.Uid + "@" + area;
                            if (Excluded(key)) continue;
                            return new PlannedAction
                            {
                                Kind = PlayerIntent.Kind.PlayCard,
                                Args = new[] { card.Uid, area },
                                Key = key,
                            };
                        }
                    }

                    // ③ 其余手牌：尝试无目标打出（无目标法术/资产就在这里成功）。
                    //
                    // 【判据必须是"有目标"而不是"有条目"】服务端投影对**每一张**手牌都会给一条
                    // `PlayTargets`（`SourceUid` 齐全，`TargetUids` 可能为空——无目标卡就是这样）。
                    // 旧实现用 `playTargets.ContainsKey(uid)` 当"① 已处理过"的判据 ⇒ 目标为空的无目标牌
                    // 全被误跳，一张都打不出去（2026-11-06 实测：面壁苦修被拒后手上有 1 费的光能盾/山火，
                    // Bot 却直接让过，整局仍退化成"只会建立资产"）。
                    //
                    // 【但"空目标"≠"无目标卡"】需要目标而此刻无合法候选的牌，`TargetUids` 同样是空；
                    // 裸打它服务端照样接受（只在给了目标时才校验），于是白烧一张牌。
                    // ⇒ 只有"本来就不需要目标"或"服务端会接管收目标"的牌才允许裸打（`AllowsBarePlay`）。
                    foreach (var card in OrderByCost(hand, costOf))
                    {
                        if (Excluded("play:" + card.Uid)) continue;
                        if (Effectless(card.Uid)) continue;                // 打出去什么都不会发生
                        if (playTargets.TryGetValue(card.Uid, out var t2) && t2 != null && t2.Count > 0) continue;  // ① 真的处理过
                        if (NeedsArea(card.Uid)) continue;                 // 已在 ② 处理过（地区都试完了）
                        if (!AllowsBarePlay(card.Uid)) continue;           // 需要目标却没有候选 ⇒ 不许裸打（白烧一张牌）
                        if (!Affordable(card.Uid, costOf, availableMana)) continue;
                        return new PlannedAction
                        {
                            Kind = PlayerIntent.Kind.PlayCard,
                            Args = new[] { card.Uid },
                            Key = "play:" + card.Uid,
                        };
                    }
                }

                // ④ 发动场上已就绪的能力（排在建立资产之前：能力是"现在就有收益"，资产是"下一回合的资源"）。
                //    能力有自己的窗口门禁（`ActivateWindow`：快速 / 行动 / 触发），由服务端投影判定，这里不挡。
                var abilityAction = AbilityAction();
                if (abilityAction != null) return abilityAction;

                // ⑤ 建立资产（还有次数时）。**挑最贵的、先烧打不出去的牌**——
                //    资产是把这张手牌变成费用来源，拿最便宜的牌去换等于把"能打的牌"换成 1 点费用，
                //    越换越没牌可打（旧实现挑最便宜，实测手感就是"每回合只会建资产"）。
                //    最优先烧"打出去也没有任何效果"的废牌：它们只剩费用价值。
                if (EstablishCharges(snap, seat) != 0)
                {
                    foreach (var card in OrderByCostDesc(hand, costOf))
                    {
                        if (IsTaskArea(card.Uid)) continue;
                        if (!Effectless(card.Uid)) continue;
                        if (Excluded("asset:" + card.Uid)) continue;
                        return new PlannedAction
                        {
                            Kind = PlayerIntent.Kind.EstablishAsset,
                            Args = new[] { card.Uid },
                            Key = "asset:" + card.Uid,
                        };
                    }
                    foreach (var card in OrderByCostDesc(hand, costOf))
                    {
                        if (IsTaskArea(card.Uid) && !Excluded("play:" + card.Uid)) continue;
                        if (Excluded("asset:" + card.Uid)) continue;
                        return new PlannedAction
                        {
                            Kind = PlayerIntent.Kind.EstablishAsset,
                            Args = new[] { card.Uid },
                            Key = "asset:" + card.Uid,
                        };
                    }
                }
            }

            // ④ 非行动阶段（对抗窗口等）：快速行动类能力只在这里能用。
            //    免让过的自动推进阶段（StartReset/EndRecover/EndPassTurn）一律不插手，交给服务端自己推进。
            var windowAbility = PhaseAllowsPass(phase) ? AbilityAction() : null;
            if (windowAbility != null) return windowAbility;

            // ⑥ 让过：只要是我的优先权、且该阶段不是"免让过自动推进"的步骤。
            if (PhaseAllowsPass(phase) && !Excluded("pass"))
                return new PlannedAction { Kind = PlayerIntent.Kind.Pass, Args = Array.Empty<string>(), Key = "pass" };

            return null;
        }

        /// <summary>
        /// 回答一条服务端决策请求（永不返回 null —— 总给一条回包，避免服务端按超时挂起）。
        /// 策略是"安全默认"：能付就付、能选就选第一个、多选按最小合法数量、可跳过就跳过。
        /// </summary>
        public static ChoiceResult DecideChoice(ChoiceRequest req, GameSnapshot snap, int seat, Func<string, int?> costOf = null)
        {
            var r = new ChoiceResult { RequestId = req?.RequestId };
            if (req == null) { r.Cancelled = true; return r; }

            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.Concede:
                    // 永不投降
                    r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.PayOrTap:
                    r.Pay = req.PayAllowed;
                    r.Cancelled = false;
                    return r;

                case ChoiceRequest.Kind.SelectPlayer:
                    if (req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0) r.SelectedPlayerId = req.OptionPlayerIds[0];
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectCounter:
                case ChoiceRequest.Kind.TextInput:
                    // 指示物类别 / 卡名：候选在 OptionLabels（不是 UID）
                    if (req.OptionLabels != null && req.OptionLabels.Count > 0) r.SelectedUid = req.OptionLabels[0];
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectEffectMode:
                    if (req.OptionLabels != null && req.OptionLabels.Count > 0) r.SelectedIndices.Add(0);
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectTriggerOrder:
                    // 把所有触发按当前顺序放进堆叠（不放会丢掉这次触发）。
                    if (req.OptionUids != null)
                        for (int i = 0; i < req.OptionUids.Count; i++) r.SelectedIndices.Add(i);
                    return r;

                case ChoiceRequest.Kind.CombatInvestigation:
                    {
                        // 胜者分配牌库顶 X 张：取前 X 张置顶（其余服务端按原序置底）。
                        int x = Math.Max(1, req.Amount > 0 ? req.Amount : req.SelectCount);
                        if (req.OptionUids != null)
                            foreach (var u in req.OptionUids) { if (r.SelectedUids.Count >= x) break; r.SelectedUids.Add(u); }
                        return r;
                    }

                case ChoiceRequest.Kind.CombatStrength:
                    AssignCombatDamage(req, snap, costOf, r);
                    return r;

                case ChoiceRequest.Kind.CurbMarks:
                    AssignCurbMarks(req, r);
                    return r;

                case ChoiceRequest.Kind.AreaAllocation:
                    // 【NP79·2026-11-21】按地区分配一个总量（CQ014②）：Bot 只求"合法且确定"。
                    AssignAreaAllocation(req, r);
                    return r;

                case ChoiceRequest.Kind.TieBreak:
                    r.Cancelled = false;   // 确认破平（不取消）
                    return r;

                case ChoiceRequest.Kind.Prediction:
                    // 不选＝全部按原序置底（合法且省事）
                    r.Cancelled = false;
                    return r;

                case ChoiceRequest.Kind.DeckBottomOrder:
                    // 【6-1】归位顺序：按服务端给的默认顺序（＝当前场上顺序）原样回包。
                    // 不这么做的后果：Bot 座位会一直等到 60s 超时，双 Bot 对局/自动回归每次赢取地区都卡一分钟。
                    r.Cancelled = false;
                    if (req.OptionUids != null)
                        foreach (var u in req.OptionUids) r.SelectedUids.Add(u);
                    return r;

                case ChoiceRequest.Kind.NumberInput:
                    r.SelectedAmounts.Add(Clamp(req.NumberDefault, req.NumberMin, req.NumberMax));
                    return r;

                case ChoiceRequest.Kind.SelectMulligan:
                    // 保留整手（不换牌）
                    r.Confirmed = true;
                    return r;

                case ChoiceRequest.Kind.InspectCards:
                    r.Cancelled = false;   // 确认查看
                    return r;

                case ChoiceRequest.Kind.MultiTargetSlot:
                    if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                    else if (req.SlotOptional) r.SelectedUid = "";   // 可留空的槽：留空
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.ConfirmTargets:
                    r.Confirmed = true;
                    return r;

                case ChoiceRequest.Kind.FieldMultiPick:
                    {
                        int want = req.MultiMinCards > 0 ? req.MultiMinCards : 1;
                        if (req.MultiMaxCards > 0) want = Math.Min(want, req.MultiMaxCards);
                        if (req.OptionUids != null)
                            foreach (var u in req.OptionUids) { if (r.SelectedUids.Count >= want) break; r.SelectedUids.Add(u); }
                        if (req.MultiAreaRequired && req.OptionAreaUids != null && req.OptionAreaUids.Count > 0)
                            r.SelectedAreaUids.Add(req.OptionAreaUids[0]);
                        r.Confirmed = true;
                        return r;
                    }

                case ChoiceRequest.Kind.SelectZoneCard when req.SelectCount > 1:
                    if (req.OptionUids?.Count >= req.SelectCount)
                    {
                        for (int index = 0; index < req.SelectCount; index++)
                            r.SelectedUids.Add(req.OptionUids[index]);
                        r.Confirmed = true;
                    }
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectHandCards:
                    {
                        // 【张数以下限为准】`NumberMin` 才是"必须选几张"；`SelectHandCards` 上 `Amount` 通常没填。
                        // 旧实现只看 `Amount`（缺省 0 ⇒ 当 1 张）⇒ 手牌上限要求弃 3 张时只弃 1 张，
                        // 服务端认为仍超上限 → 重新询问 → 弃牌循环原地打转（无决策 UI 的座位更是直接请求风暴，
                        // 2026-11-06 实测整局停滞）。
                        // 非强制（"弃任意数量"/"展示任意数量"）⇒ 下限为 0，一张都不选是合法且最省的选择。
                        int need = req.NumberMin > 0 ? req.NumberMin : (req.ForceChoice ? Math.Max(1, req.Amount) : 0);
                        if (req.NumberMax > 0) need = Math.Min(need, req.NumberMax);

                        if (need > 0 && req.OptionUids != null && req.OptionUids.Count > 0)
                        {
                            // 弃牌时的取舍：**先弃最贵的**（当回合基本吃不下，等于废牌；
                            // 与"建立资产先烧最贵的"同一口径）。不指定用途的强制多选按原序取。
                            var order = req.OptionUids;
                            if (req.HandCardsPurpose == ChoiceRequest.HandCardsPurposes.HandLimitDiscard && costOf != null)
                            {
                                order = new List<string>(req.OptionUids);
                                order.Sort((a, b) =>
                                {
                                    int ca = costOf(a) ?? int.MaxValue, cb = costOf(b) ?? int.MaxValue;
                                    return cb.CompareTo(ca);
                                });
                            }
                            foreach (var u in order) { if (r.SelectedUids.Count >= need) break; r.SelectedUids.Add(u); }
                            r.SelectedUid = r.SelectedUids.Count > 0 ? r.SelectedUids[0] : null;
                        }
                        r.Confirmed = true;
                        return r;
                    }

                case ChoiceRequest.Kind.ForceChoice:
                    if (req.OptionUids != null && req.OptionUids.Count > 0)
                    {
                        string pick = null;
                        foreach (var u in req.OptionUids) if (u == "__optpay_yes") { pick = u; break; }
                        r.SelectedUid = pick ?? req.OptionUids[0];
                        r.Cancelled = false;
                    }
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectActivationCost when req.NumberMax > 0 && req.OptionMaxAmounts?.Count > 0:
                    int remaining = req.NumberMax;
                    for (int i = 0; remaining > 0 && i < req.OptionUids.Count && i < req.OptionMaxAmounts.Count; i++)
                    {
                        int paid = Math.Min(remaining, req.OptionMaxAmounts[i]);
                        if (paid <= 0) continue;
                        r.SelectedUids.Add(req.OptionUids[i]);
                        r.SelectedAmounts.Add(paid);
                        remaining -= paid;
                    }
                    r.Cancelled = remaining != 0;
                    return r;

                default:
                    // SelectTarget / SelectHandCard / SelectDeckCard / SelectZoneCard / SelectActivationCost / ...
                    if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                    else r.Cancelled = true;
                    return r;
            }
        }

        // ==================== 内部工具 ====================

        /// <summary>
        /// 卡 UID → 控制者（`ZoneCardRef.ControllerId`）。**一次决策内只建一次**（每帧都会重跑 `DecideAction`）。
        ///
        /// 为什么用控制者而不是拥有者：结附/控制权转移（JC129 操控心智）之后"这张卡听谁的"由控制者决定，
        /// 阵营判据必须与控制者一致，否则会把已经抢过来的敌方角色当成敌人再打一遍。
        /// 快照里查不到（隐藏占位/未投影）时由调用方按"归属未知"跳过，不擅自归类。
        /// </summary>
        private static Dictionary<string, int> BuildControllerMap(GameSnapshot snap)
        {
            var map = new Dictionary<string, int>();
            if (snap?.Zones == null) return map;
            foreach (var z in snap.Zones)
                if (z?.Uid != null) map[z.Uid] = z.ControllerId;
            return map;
        }

        private static List<ZoneCardRef> HandCards(GameSnapshot snap, int seat)
        {
            var list = new List<ZoneCardRef>();
            if (snap?.Zones == null) return list;
            foreach (var z in snap.Zones)
                if (z != null && z.Zone == CardZone.Hand && z.ZoneOwnerId == seat && !z.IsHidden)
                    list.Add(z);
            return list;
        }

        private static Dictionary<string, List<string>> CollectPlayTargets(GameSnapshot snap)
        {
            var map = new Dictionary<string, List<string>>();
            if (snap?.View?.PlayTargets == null) return map;
            foreach (var pt in snap.View.PlayTargets)
                if (pt?.SourceUid != null) map[pt.SourceUid] = pt.TargetUids ?? new List<string>();
            return map;
        }

        /// <summary>
        /// 可作为"打出落点"的地区 UID 列表（快照里的 `AreaCards`；补 `AreaMarks` 以防前者缺项）。
        ///
        /// 为什么必须由快照给：地区的权威游标/注册表都在服务端，客户端只拿到投影。
        /// 顺序按快照顺序（服务端 `_areas` 的枚举顺序），保证同一局面下 Bot 的选择确定。
        /// </summary>
        private static List<string> AreaUids(GameSnapshot snap)
        {
            var list = new List<string>();
            var seen = new HashSet<string>();
            if (snap?.AreaCards != null)
                foreach (var a in snap.AreaCards)
                    if (!string.IsNullOrEmpty(a?.Uid) && seen.Add(a.Uid)) list.Add(a.Uid);
            if (snap?.AreaMarks != null)
                foreach (var m in snap.AreaMarks)
                    if (!string.IsNullOrEmpty(m?.AreaUid) && seen.Add(m.AreaUid)) list.Add(m.AreaUid);
            return list;
        }

        /// <summary>
        /// 该手牌打出时**是否需要一个落点地区**（角色 / 附属）。
        ///
        /// 判据来自卡模板类别（调用方从 `ClientCardManager` 取），**不是**规则判定：
        /// 服务端的"这个目标能不能打"仍由 `IsLegalPlayTarget` 等生产函数决定，这里只决定
        /// "把地区 UID 填进 `Args[1]` 还是填卡目标进 `Args[2]`"。事务卡/任务卡的落点不由地区表达。
        /// </summary>
        private static bool NeedsAreaLanding(string uid, Func<string, int> categoryOf)
        {
            if (categoryOf == null) return false;
            int cat = categoryOf(uid);
            return (cat & (int)CardCategory.Character) != 0 || (cat & (int)CardCategory.Attachment) != 0;
        }

        /// <summary>
        /// 按"这一张落下去能换来什么"给地区排序（降序；同分保持快照顺序，保证同一局面下选择确定）。
        ///
        /// 口径来自 UWM `engine/bot-policy.mjs:356` 的 `districtScore` 里与"落点"有关的两条：
        ///   ① `star &lt;= theirStar &amp;&amp; star + gainStar &gt; theirStar` ⇒ **这一张就能翻盘**，加分；
        ///   ② `- max(0, star - theirStar - 1)` ⇒ **已经领先 2 点以上还继续堆**，扣分（该去抢别的地区）。
        /// `gainStar` 就是这张卡的势力值（UWM 读卡面图标数）；UWPro 由调用方的 `powerOf` 从卡模板给
        /// （`PlayerCardData.Power` + 先手加成），拿不到时按 1 估。
        /// UWM 还有 `region.points`（地区分值）这一项，UWPro 的 `AreaMarkSnap` 没有对应字段 ⇒ 未纳入。
        /// 这是"近似"而不是"另立口径"：真正能不能落仍由服务端裁决，Bot 只决定试哪一处先试。
        /// </summary>
        /// <param name="hitThem">
        /// **换一套打分**：为 true 时按"敌方势力厚、我方势力薄"排序，供**去除类事务卡**
        /// （"选择目标地区，把该地区上的…"）择地。落点打分是给角色进场用的（我方越多越值得加人），
        /// 事务卡正好相反 —— 敌人越密越值得打。默认 false ⇒ 既有角色落点逐字不变。
        /// </param>
        private static List<string> OrderAreasForLanding(
            GameSnapshot snap, int seat, string cardUid, List<string> areas, Func<string, int> powerOf,
            bool hitThem = false)
        {
            var result = new List<string>(areas);
            if (snap?.AreaMarks == null || snap.AreaMarks.Count == 0) return result;   // 没下发标记就不排序（保持快照序）

            int gain = powerOf != null ? Math.Max(1, powerOf(cardUid)) : 1;

            var marks = new Dictionary<string, int[]>();
            foreach (var m in snap.AreaMarks)
            {
                if (m?.AreaUid == null) continue;
                marks[m.AreaUid] = seat == 1 ? new[] { m.P1, m.P2 } : new[] { m.P2, m.P1 };   // [我方, 对方]
            }

            var order = new List<(string uid, int idx, double score)>();
            for (int i = 0; i < result.Count; i++)
            {
                double score = 0;
                if (marks.TryGetValue(result[i], out var mk))
                {
                    int mine = mk[0], theirs = mk[1];
                    if (hitThem)
                    {
                        // 去除类事务卡：只问"哪儿敌人最厚、自己人最少"。
                        // **不套**下面那两项边际收益 —— 它们是"加人抢地"的口径（已经领先 ≥2 就别再堆），
                        // 套到去除上会把"敌人堆成 4 而我们空着"的地区判成负分（实测：那正是最该打的地方）。
                        score = theirs * 2 - mine;
                    }
                    else
                    {
                        if (mine <= theirs && mine + gain > theirs) score += 6;          // ① 这一张就能翻
                        score += Math.Min(gain, Math.Max(0, theirs - mine)) * 0.5;       // 缩小差距
                        score -= Math.Max(0, mine - theirs - 1);                         // ② 已领先 ≥2 别再堆
                    }
                }
                order.Add((result[i], i, score));
            }
            order.Sort((a, b) =>
            {
                int c = b.score.CompareTo(a.score);
                return c != 0 ? c : a.idx.CompareTo(b.idx);
            });

            var sorted = new List<string>(order.Count);
            foreach (var x in order) sorted.Add(x.uid);
            return sorted;
        }

        /// <summary>一条"现在就能发"的能力（来源卡 + EffectId + 可选卡目标）。</summary>
        private struct AbilityPick
        {
            public string Uid;
            public string EffectId;
            public string Target;
        }

        /// <summary>
        /// 从投影里挑出"此刻能盲发"的能力：`Activatable` 为真、需要目标时有候选、且调用方的安全筛放行。
        ///
        /// 顺序＝投影顺序（服务端 `EnumerateViewerFieldCards` 的争夺区→附属区→秘社区顺序），
        /// 同层内按卡在区内的枚举序，故同一局面下选择确定。被服务端拒过的 key 由上层拉黑跳过。
        /// </summary>
        private static IEnumerable<AbilityPick> CollectAbilities(GameSnapshot snap, Func<string, string, bool> abilityIsSafe)
        {
            var view = snap?.View;
            if (view?.ActivationAbilities == null || view.ActivationAbilities.Count == 0) yield break;

            // (来源卡, EffectId) → 服务端给的第一条合法卡目标
            var targets = new Dictionary<string, string>();
            if (view.AbilityTargets != null)
                foreach (var t in view.AbilityTargets)
                {
                    if (t?.SourceUid == null || t.EffectId == null) continue;
                    if (t.TargetUids == null || t.TargetUids.Count == 0) continue;
                    targets[AbilityKey(t.SourceUid, t.EffectId)] = t.TargetUids[0];
                }

            foreach (var ab in view.ActivationAbilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.SourceUid) || string.IsNullOrEmpty(ab.EffectId)) continue;
                if (!ab.Activatable) continue;                       // 服务端结论：此刻不可发动（费用/次数/时机/目标/代价）
                string target = null;
                if (ab.NeedsSelection)
                {
                    // 需要选目标却没有候选 ⇒ 发出去必被拒。跳过（不是"随便塞一个"）。
                    if (!targets.TryGetValue(AbilityKey(ab.SourceUid, ab.EffectId), out target)) continue;
                }
                if (abilityIsSafe != null && !abilityIsSafe(ab.SourceUid, ab.EffectId)) continue;
                yield return new AbilityPick { Uid = ab.SourceUid, EffectId = ab.EffectId, Target = target };
            }
        }

        /// <summary>(来源卡, EffectId) 的复合键。用不可见分隔符避免卡 UID 里含冒号时撞键。</summary>
        private static string AbilityKey(string uid, string effectId) => uid + "\u0001" + effectId;

        private static int AvailableMana(GameSnapshot snap, int seat)
        {
            if (snap?.Players != null)
                foreach (var p in snap.Players)
                    if (p != null && p.PlayerId == seat) return p.AvailableMana;
            return 0;
        }

        private static int EstablishCharges(GameSnapshot snap, int seat)
        {
            if (snap?.Players != null)
                foreach (var p in snap.Players)
                    if (p != null && p.PlayerId == seat) return p.EstablishAssetCount;   // -1＝未下发，按"有次数"处理
            return -1;
        }

        private static IEnumerable<ZoneCardRef> OrderByCost(List<ZoneCardRef> hand, Func<string, int?> costOf)
        {
            var copy = new List<ZoneCardRef>(hand);
            copy.Sort((a, b) =>
            {
                int ca = CostOf(a.Uid, costOf) ?? int.MaxValue;
                int cb = CostOf(b.Uid, costOf) ?? int.MaxValue;
                if (ca < 0) ca = int.MaxValue;
                if (cb < 0) cb = int.MaxValue;
                return ca.CompareTo(cb);
            });
            return copy;
        }

        /// <summary>按费用**从贵到便宜**排（用于"建立资产"：优先把手上的废牌换成费用）。</summary>
        private static IEnumerable<ZoneCardRef> OrderByCostDesc(List<ZoneCardRef> hand, Func<string, int?> costOf)
        {
            var copy = new List<ZoneCardRef>(hand);
            copy.Sort((a, b) =>
            {
                int ca = CostOf(a.Uid, costOf) ?? -1;
                int cb = CostOf(b.Uid, costOf) ?? -1;
                return cb.CompareTo(ca);
            });
            return copy;
        }

        private static int? CostOf(string uid, Func<string, int?> costOf) => costOf?.Invoke(uid);

        private static bool Affordable(string uid, Func<string, int?> costOf, int availableMana)
        {
            if (costOf == null) return true;
            int? c = costOf(uid);
            if (c == null || c < 0) return true;     // 费用未知 → 交给服务端裁决
            return availableMana >= c.Value;
        }

        private static bool PhaseAllowsPass(TurnManager.TurnPhase p)
        {
            // 免让过自动推进的三个步骤不需要（也不接受）让过。
            return p != TurnManager.TurnPhase.StartReset
                && p != TurnManager.TurnPhase.EndRecover
                && p != TurnManager.TurnPhase.EndPassTurn
                && p != TurnManager.TurnPhase.Mulligan;
        }

        /// <summary>
        /// 战斗对抗的伤害分配（`Kind.CombatStrength`：`Amount` 点伤害分给 `OptionUids`）。
        ///
        /// 算法形状来自 UWM `engine/bot-policy.mjs:625` 的 `damage()`：**按"价值 / 剩余生命"排序，逐个补足致命伤害**，
        /// 余量再倒给第一个目标。旧实现是"每个目标先各 1 点"，结果是**一个都打不死**（伤害摊平成瘙痒）。
        ///
        /// **方向必须反过来（重要，与 UWM 不同）**：UWM 那份是"败者给自己的人分伤"（尽量少亏），
        /// 而 UWPro 这条请求是**推给胜者**、候选是**败方**的卡（`CombatManager.cs:292-307`：
        /// `PlayerId = winner`，`OptionUids = CollectStrengthTargets(areaUid, loser)`）
        /// ⇒ 目标是"尽量杀掉对方最值钱的卡" ⇒ 按价值/生命 **降序**取。
        /// </summary>
        private static void AssignCombatDamage(ChoiceRequest req, GameSnapshot snap, Func<string, int?> costOf, ChoiceResult r)
        {
            if (req?.OptionUids == null || req.OptionUids.Count == 0) return;
            int remaining = Math.Max(0, req.Amount);
            if (remaining <= 0) return;

            var order = new List<(string uid, int idx, double ratio, int hp)>();
            for (int i = 0; i < req.OptionUids.Count; i++)
            {
                string uid = req.OptionUids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                int hp = RemainingHp(snap, uid);
                double value = TargetValue(uid, snap, costOf);
                order.Add((uid, i, value / Math.Max(1, hp), hp));
            }
            if (order.Count == 0) return;
            order.Sort((a, b) =>
            {
                int c = b.ratio.CompareTo(a.ratio);
                return c != 0 ? c : a.idx.CompareTo(b.idx);
            });

            // 第一轮：只打**能一击致死**的目标（价值/生命比最高的先死），保证伤害不浪费在"打不死"的目标上。
            var spent = new Dictionary<string, int>();
            foreach (var t in order)
            {
                if (remaining <= 0) break;
                if (t.hp > remaining) continue;                 // 打不死 ⇒ 第一轮先跳过
                // 取 min 而不是直接用 hp：即便哪天上游把"打不死"的过滤改掉，也不会分配出超过 Amount 的伤害
                // （负例实测：直接写 hp 会给出 5 点伤害，总额溢出到 5）。
                int take = Math.Min(t.hp, remaining);
                spent[t.uid] = (spent.TryGetValue(t.uid, out int had0) ? had0 : 0) + take;
                remaining -= take;
            }
            // 第二轮：还有余量 ⇒ 全部倒给比值最高的那个（打成残血也是收益，不会白流）。
            if (remaining > 0)
            {
                string sink = order[0].uid;
                spent[sink] = (spent.TryGetValue(sink, out int had) ? had : 0) + remaining;
                remaining = 0;
            }

            foreach (var t in order)
            {
                if (!spent.TryGetValue(t.uid, out int amount) || amount <= 0) continue;
                r.SelectedUids.Add(t.uid);
                r.SelectedAmounts.Add(amount);
            }
        }

        /// <summary>
        /// 目标卡的**剩余生命**＝`CurrentDefense - Damage`（都来自快照投影）。
        /// 快照里查不到/未下发（≤0）时按 1 处理：宁可当作"一点就能打死"，也不要因为缺字段把伤害全倒给同一个目标。
        /// </summary>
        private static int RemainingHp(GameSnapshot snap, string uid)
        {
            if (snap?.Zones != null)
                foreach (var z in snap.Zones)
                {
                    if (z == null || z.Uid != uid) continue;
                    if (z.CurrentDefense <= 0) break;
                    return Math.Max(1, z.CurrentDefense - z.Damage);
                }
            return 1;
        }

        /// <summary>
        /// 目标卡的"价值"（用于比较该先杀谁）：印刷费用 → 当前势力 → 1。
        /// 费用由调用方从卡模板给（`costOf`）；拿不到就用快照里的 `CurrentPower` 兜底，
        /// 两者都没有时一律 1（＝退化成"按剩余生命升序杀"）。
        /// </summary>
        private static double TargetValue(string uid, GameSnapshot snap, Func<string, int?> costOf)
        {
            int? cost = costOf?.Invoke(uid);
            if (cost.HasValue && cost.Value > 0) return cost.Value;
            if (snap?.Zones != null)
                foreach (var z in snap.Zones)
                    if (z != null && z.Uid == uid && z.CurrentPower > 0) return z.CurrentPower;
            return 1;
        }

        private static void AssignCurbMarks(ChoiceRequest req, ChoiceResult r)
        {
            if (req.OptionUids == null || req.OptionUids.Count == 0) return;
            int remaining = Math.Max(0, req.Amount);
            for (int i = 0; i < req.OptionUids.Count && remaining > 0; i++)
            {
                int cap = (req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count) ? req.OptionMaxAmounts[i] : remaining;
                int take = Math.Min(remaining, Math.Max(0, cap));
                if (take <= 0) continue;
                r.SelectedUids.Add(req.OptionUids[i]);
                r.SelectedAmounts.Add(take);
                remaining -= take;
            }
        }

        /// <summary>
        /// 【NP79】"按地区分配一个总量"的 Bot 决策：
        ///  · **至多**语义（`AmountIsMax`，如生成指示物）⇒ **每个地区各 1 个**，凑到 `Amount` 为止
        ///    （与引擎无网关时的 `AreaAllocationRule.DeterministicPlan` 同一形态，便于两边日志对照）；
        ///    若这样还不够 `AmountMin`（例如 `AmountMin` 大于地区数），再用贪心补齐。
        ///  · **恰好**语义 ⇒ 直接贪心填满（与遏制同款）。
        /// </summary>
        private static void AssignAreaAllocation(ChoiceRequest req, ChoiceResult r)
        {
            if (req.OptionUids == null || req.OptionUids.Count == 0) return;
            if (!req.AmountIsMax) { AssignCurbMarks(req, r); return; }

            int budget = Math.Max(0, req.Amount);
            for (int i = 0; i < req.OptionUids.Count && r.SelectedUids.Count < budget; i++)
            {
                int cap = (req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count) ? req.OptionMaxAmounts[i] : budget;
                if (cap <= 0) continue;
                r.SelectedUids.Add(req.OptionUids[i]);
                r.SelectedAmounts.Add(1);
            }
            int need = Math.Max(0, req.AmountMin);
            int got = 0;
            foreach (var v in r.SelectedAmounts) got += v;
            if (got < need)
            {
                r.SelectedUids.Clear();
                r.SelectedAmounts.Clear();
                AssignCurbMarks(req, r);
            }
        }

        private static int Clamp(int v, int lo, int hi)
        {
            if (hi > 0 && v > hi) v = hi;
            if (v < lo) v = lo;
            return v;
        }
    }
}
