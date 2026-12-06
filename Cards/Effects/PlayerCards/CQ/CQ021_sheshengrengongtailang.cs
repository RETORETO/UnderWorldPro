using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ021 舍生刃恭太郎 效果（角色，费用 4 ＋ 红忠诚 1；人类/武士/修行；防御 2）。
    /// 卡文：**【隐秘】声望　【隐秘】威名
    ///        触发：每当你抓牌时，在舍生刃恭太郎上放置一个［黑刀］能力图标标志。
    ///        死亡触发：若本方秘社上有【隐秘】，抓X张牌。X等于舍生刃恭太郎上［白刀］和［黑刀］能力图标数量之和。**
    ///
    /// 本轮落地 ①②③④（④ 于 2026-11-19 按 A2／A14 裁定补齐）：
    ///  ①② 【隐秘】声望 / 【隐秘】威名 —— 照 CQ037（【隐秘】领袖/传闻）的成熟写法：
    ///      `Continuous` ＋ `PrereqSpec = CouncilMark(隐秘)` ＋ `Grants:Keyword`。
    ///      声望比传闻多一步：卡面**固有**关键字不会被 `_triggerTemplates` 合成，
    ///      故必须**再显式挂一条 `Renown()` 触发条目**并带同一前提（否则只有计数、没有触发）。
    ///  ③ `OnDraw` ＋ `TriggerBySelf` ＋ `PlaceCounter{"黑刀","1","自身"}`。
    ///      · `TriggerBySelf` ＝"抓牌的是本卡控制者"（先例 JC080）；对手抓牌不触发。
    ///      · `Forced=false`：卡文起头「触发：」不是「强制触发：」（§8.3.3 起头四字）。
    ///      · 卡文写了「**标志**」二字 ⇒ 是**放标志**（`Counters`），不是 `Gain` 直接加图标。
    ///  ④ `OnCardDied` ＋ `CouncilMarkAtLeast{隐秘,1}` ＋ `Draw{$X}`，
    ///      X ＝ `计数:图标:白刀,黑刀:自身:死亡快照`。
    ///      · **A2**：卡面原文就是「死亡触发」，TRES 无误（不是排版残留）。
    ///      · **A14**：图标标志的效果就是 "+1 该能力图标" ⇒ `IconCountRule.CountOnCard` 现在并读
    ///        `Counters` 里的图标标志（此前"图标数"只读印刷＋授予账本 ⇒ ③④ 会彻底脱节）。
    ///      · 死亡时 `ResetToBaseState` 已清空 `Counters` 与账本 ⇒ 走**死亡快照**口径（同 JC124 的时点）。
    /// </summary>
    public static class CQ021_sheshengrengongtailang_Effects
    {
        /// <summary>「［黑刀］能力图标标志」的标志名（卡文原文；标志名是任意字符串，无需登记）。</summary>
        public const string BlackBladeMarker = "黑刀";

        public static void Register()
            => CardEffectFactory.Register("CQ021_sheshengrengongtailang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】声望 —— 前提：本方秘社上有【隐秘】标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ021_1_RenownIfSecret",
                CardText = "【隐秘】声望",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有声望；标志消失即失去（计数与触发同时失效）。",
            });

            // ①-b 声望的**触发形态**：固有关键字不会被 `_triggerTemplates` 合成，必须显式挂一条
            var renownTrigger = KeywordEffects.Renown();
            renownTrigger.EffectId = "CQ021_1b_RenownTriggerIfSecret";
            renownTrigger.CardText = "【隐秘】声望（势力对抗结束后，本地区声望角色较多的一方 +1 势力标志）";
            renownTrigger.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Secret,
                Amount = 1,
            };
            data.EffectDataList.Add(renownTrigger);

            // ② 【隐秘】威名 —— 同上前提；触发形态由关键词合成通道提供（同 CQ037 传闻）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ021_2_WeiMingIfSecret",
                CardText = "【隐秘】威名",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】威名",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有威名。",
            });

            // ③ 每当你抓牌时，在本卡上放一个［黑刀］能力图标标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ021_3_PlaceBlackBladeOnDraw",
                CardText = "触发：每当你抓牌时，在舍生刃恭太郎上放置一个［黑刀］能力图标标志。",
                Timing = EffectTiming.OnDraw,
                Forced = false,                       // 「触发：」非「强制触发：」（§8.3.3）
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { BlackBladeMarker, "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有**本卡控制者**抓牌才触发（`TriggerBySelf`）；对手抓牌不触发。"
                        + "一次抓多张也只在广播的这一次触发里放**一个**标志（卡文「每当你抓牌时」是按事件，不是按张数）。",
            });

            // ④ 死亡触发：本方秘社有【隐秘】⇒ 抓 X 张，X＝本卡［白刀］＋［黑刀］图标数量之和
            //
            // 【A2·2026-11-19 用户裁定】卡面原文就是「**死亡**触发：…」——不是排版残留，
            // 也不是"接在③后面的第二段"。用户已确认 TRES 原文如此。
            //
            // 【A14·2026-11-19 用户裁定】③ 放的是**能力图标标志**（有「标志」二字 ⇒ 放标志，不是 `Gain`），
            // 而标志的效果就是"+1 战斗能力图标" ⇒ X **要**把标志算进来（见 `IconCountRule.CountOnCard`）。
            // ⚠ 本卡死亡时已进墓地，`ResetToBaseState` 清空了 `Counters` 与授予账本 ⇒ 必须读
            //   **死亡瞬间快照**（`计数:图标:…:自身:死亡快照`），否则本卡自己放的标志会静默丢失。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ021_4_DeathDrawByIconCount",
                CardText = "死亡触发：若本方秘社上有【隐秘】，抓X张牌。"
                         + "X等于舍生刃恭太郎上［白刀］和［黑刀］能力图标数量之和。",
                Timing = EffectTiming.OnCardDied,
                Forced = false,                       // 「死亡触发：」非「强制触发：」（§8.3.3）
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                // X ＝ 本卡死亡瞬间的［白刀］＋［黑刀］图标数（印刷 ＋ 死亡时残留的图标标志）
                ValueExpr = "计数:图标:白刀,黑刀:自身:死亡快照",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "$X", "自己" } },
                },
                Duration = "瞬时",
                FaqNote = "X 只数［白刀］和［黑刀］两类图标，**不含**其他图标；本卡上放过的黑刀标志算在 X 里"
                        + "（A14：一个［黑刀］图标标志＝一个战斗能力图标）。死亡结算时读死亡瞬间快照，"
                        + "不是读墓地里的空壳。X＝0 时不抓牌（合法结果，不是失败）。",
            });
        }
    }
}
