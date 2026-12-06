using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC004 卡德兰大王（角色 / 吸血鬼，费用 7，战力 3/先手 1/防 3）。
    /// 卡文：**领袖 混乱 进场强制触发：每位玩家各弃一张手牌，然后各牺牲一个角色，一个附属，
    ///       一个暗藏者和一个资产。**
    ///
    /// ① 「领袖」＝ `KeywordEffects.Leader()`（规则级唯一性由 `LeaderRule.EnforceOnEntry` 消费）。
    /// ② 「混乱」＝ `KeywordEffects.Confusion()` + **本批新增的规则** `ConfusionEntryRule`，
    ///    在 `ZoneManager.MoveToArea` 唯一进场出口落地（用户 2026-11-07 口径）：
    ///    「**持续效果**，具有混乱的角色进入地区时**不论有没有选择目标地区，还是现身触发，
    ///    还是通过别的卡置入地区，都随机进入地区（**还是有概率随机进入原本的地区**）」。
    ///    混乱随机落点排除戒严地区，落点为空地区时依然正常进场。
    ///    暗藏派遣不判定混乱。正面入场沿用运行授予与印刷关键词检查。
    /// ③ 「进场强制触发」＝ `EffectTiming.EnterTrigger` + `Forced=true`：
    ///    「每位玩家各弃一张手牌」＝ `Discard{"1","每位玩家"}`（弃牌者由各自决定）；
    ///    「然后各牺牲一个角色，一个附属，一个暗藏者和一个资产」＝ 4 条
    ///    `SacrificeChoice{种类,"每位玩家"}`（按先手优先顺序逐个问、最后一起牺牲）。
    ///    卡文有「**然后**」⇒ 按用户 2026-10-28 口径（动作默认互不影响，唯一例外是「然后」），
    ///    后四个牺牲动作全部标 `ThenDependent = true` 且**连续到尾**：弃牌段未完整执行就不牺牲。
    ///    （注意与 LC010/LC016 的「句号分隔」区分：那两句之间不是从属段，才不标。）
    /// </summary>
    public static class LC004_kadelandawang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC004_kadelandawang", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "LC004_1_Leader";
            data.EffectDataList.Add(leader);

            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "LC004_1_Confusion";
            data.EffectDataList.Add(confusion);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC004_2_EnterEachPlayerDiscardAndSacrifice",
                Timing = EffectTiming.EnterTrigger,
                Forced = true,                    // 「进场**强制**触发」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "每位玩家" } },
                    new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色", "每位玩家" }, ThenDependent = true },
                    new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "附属", "每位玩家" }, ThenDependent = true },
                    new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "暗藏者", "每位玩家" }, ThenDependent = true },
                    new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "资产", "每位玩家" }, ThenDependent = true },
                },
                Duration = "瞬时",
                CardText = "领袖 混乱 进场强制触发：每位玩家各弃一张手牌，然后各牺牲一个角色，一个附属，一个暗藏者和一个资产。",
                FaqNote = "混乱＝正面进入地区或现身时随机决定落点；暗藏派遣不生效。随机池（含原本地区，有概率不变）；不能随机进入戒严地区；"
                        + "混乱只改变进场落点。进场触发为强制；"
                        + "卡文『然后』＝从属段：弃牌段未完整执行则四个牺牲动作整段跳过。",
            });
        }
    }
}
