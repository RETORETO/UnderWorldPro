using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ010 朱苏德拉·纳匹什提姆（吸血鬼/法师；王座会；费用 8；副名「永劫的智者」）。
    /// 卡文：**【暴露】领袖
    ///        进场触发：你抓一张牌，目标玩家弃一张手牌。你的秘社上每有一个【隐秘】，就重复一次该过程。
    ///        准备步骤触发：若你的手牌数量比所有其他玩家都多，在目标地区上放置一个本方势力标志。**
    ///
    /// 三条：
    ///  ① 【暴露】领袖 → `KeywordEffects.Leader()` ＋ `PrereqSpec=CouncilMark(暴露,1)`。
    ///     依据 A11 裁定「`【X】` **只管紧邻词条**」⇒ 本卡的「领袖」要有【暴露】标志才成立
    ///     （与 CQ027「【暴露】非资产」同一写法；CQ034「非资产 【隐秘】传闻」的"非资产"无前缀 ⇒ 无条件）。
    ///  ② 进场触发 → `Draw{1,自己}` ＋ `Discard{1, 目标玩家, 自选}`，整段按秘社上的【隐秘】数**重复**。
    ///     · 卡文只写"进场触发"、无「强制触发」起头 ⇒ `Forced=false`（规则书 8.3.3）；
    ///     · 「目标玩家」＝入堆叠时选定的那一位（`_currentTargetPlayerId`）。
    ///       本作恒两人 ⇒ 唯一其他座位即敌方，声明 `TargetRestriction.Enemy` 收窄候选，
    ///       避免把"目标玩家"误选成自己（那会变成"自己抓一张、自己弃一张"）；
    ///     · 「每有一个【隐秘】就重复一次该过程」＝**整段**（抓＋弃各再一遍），不是只重复弃牌。
    ///       落地为 `RepeatExpr="计数:秘社标志:隐秘:自己"`（`EffectData.RepeatExpr`，本批新增）——
    ///       取值走 `EffectValueResolver`，与 WM025「X＝本方秘社上【隐秘】的数量」**同一份实现**；
    ///       没有【隐秘】时值为 0 ⇒ 只执行原本一遍（这是合法局面，不是"条件不成立"）。
    ///  ③ 准备步骤触发 → 条件 `手牌多于所有其他玩家` ＋ `PlaceToken{势力标志, 1, 目标地区}`。
    ///     · 时机 `OnTurnStarted`（准备步骤，先例 CQ034/JC055/CQ027）；
    ///     · 卡文写的是"所有**其他**玩家"，不是"对手"⇒ 用新谓词 `手牌多于所有其他玩家`
    ///       （遍历每个其他座位、**严格**多于；两人局与「手牌多于对手」结论相同，但语义对得上卡面）；
    ///     · 地区由发动者选（卡文"**在目标地区**上"），落点选择器写 `目标地区`。
    /// </summary>
    public static class CQ010_zhusudelanapishentimu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ010_zhusudelanapishentimu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】领袖（前缀只修饰紧邻词条 ⇒ 要有【暴露】标志才是领袖）
            var leader = KeywordEffects.Leader();
            leader.EffectId = "CQ010_1_LeaderIfExposed";
            leader.CardText = "【暴露】领袖";
            leader.ContinuousPrereq = "本方秘社有【暴露】标志";
            leader.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            leader.FaqNote = "A11 裁定：`【暴露】` 只修饰紧邻的「领袖」；秘社上没有【暴露】标志时本卡不是领袖" +
                             "（不参与「同一控制者至多 1 个领袖」的唯一性约束，也不因超限被牺牲）。";
            data.EffectDataList.Add(leader);

            // ② 进场触发：抓一张 + 目标玩家弃一张，按秘社【隐秘】数重复整段
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ010_2_EnterDrawDiscardRepeatPerSecret",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                            // 卡文无「强制触发」起头 ⇒ 可选（8.3.3）
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    // 「你抓一张牌」＝来源控制者抓（不是"目标玩家抓"）
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } },
                    // 「目标玩家弃一张手牌」＝入堆叠时选定的那位，由**弃牌者自己**选弃哪张
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "自选" } },
                },
                // 「每有一个【隐秘】，就重复一次该过程」＝整段再跑一遍（抓＋弃）
                RepeatExpr = "计数:秘社标志:隐秘:自己",
                Duration = "瞬时",
                CardText = "进场触发：你抓一张牌，目标玩家弃一张手牌。你的秘社上每有一个【隐秘】，就重复一次该过程。",
                FaqNote = "重复的是**整段过程**（先抓、再弃），不是只重复弃牌。目标玩家在**打出/进场那一刻**选定，" +
                          "重复时不重新选人。「你」＝本卡控制者。抓牌会广播 OnDraw（" +
                          "抓牌触发类效果照常响应），弃牌照常触发弃牌时机。",
            });

            // ③ 准备步骤触发：手牌最多 ⇒ 目标地区放一个本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ010_3_PrepareStepTokenIfMostCardsInHand",
                Timing = EffectTiming.OnTurnStarted,       // 准备步骤（先例 CQ034 / JC055 / CQ027）
                Forced = false,                            // 卡文无「强制触发」⇒ 可选
                Condition = new EffectCondition { Predicate = "手牌多于所有其他玩家" },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    // [标志名, 数量, 省略, 落点＝目标地区]
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：若你的手牌数量比所有其他玩家都多，在目标地区上放置一个本方势力标志。",
                FaqNote = "「比所有其他玩家都多」是**严格**多于（与任一位持平即不满足）。" +
                          "判的是**准备步骤那一刻**的手牌数，不是触发收集时的手牌数。",
            });
        }
    }
}
