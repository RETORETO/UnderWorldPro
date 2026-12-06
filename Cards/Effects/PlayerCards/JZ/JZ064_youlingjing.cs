using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ064 幽灵鲸 效果（角色 / 灵体，`Cost = 5`）。
    /// 卡文：**灵体** 触发：当**另一个**本方灵体角色**进场**或**一张本方灵体角色牌被封印**时，
    ///       将你牌库底的一张牌置于手中。
    ///
    /// ① 「灵体」＝持续关键字（与 JC105 / JZ015 同款手写，`KeywordEffects` 里没有 `Spirit()`）。
    ///
    /// ② 「触发：当 A 或 B 时」——**一个动作、两个入口**，拆成两条 `EffectData`（`EffectData.Timing` 只能填一个）：
    ///  · A：`EnterTriggerOther`（"角色进场"的旁观看法）＋ `EventCardFilter="关键字:灵体;类别:角色"`
    ///    ＋ `EventCardRelation="本方"` ＋ `EventCardExcludeSelf=true`（"**另一个**"）；
    ///  · B：`OnSealed`（唯一发点 `TurnManager.SealCard`；**事件卡＝被封印的那张牌**，不是宿主）
    ///    ＋ 同一个筛选串 ＋ `EventCardRelation="本方"`。
    ///    【JZ064·2026-11-26 用户裁定】**必须加 `EventCardExcludeSelf`**：用户口径"JZ064 的效果要求
    ///    **其他**卡被封印，自己被封印是不能触发的"。此前不加的理由是"被封印的永远不是本卡自己"，
    ///    这个前提本身就是错的（本卡在争夺区一样能被封印），实测封印自己会照常触发（探针复现）。
    ///    同时把 `ObserveSelfSealOnField` 撤掉：那个开关的唯一用途就是让"自己被封印"通过生效区判定，
    ///    留在这里只会让下一个改这张卡的人以为"自封是设计内行为"。
    ///  · 关键字筛选走 `DeckSearchFilter` 的 `关键字:` 段（**运行期授予 ∪ 模板固有**）——
    ///    进场那一帧 `RegisterPersistent` 还没跑，靠模板固有兜住（`HasInherentKeyword`）。
    ///  · 动作 ＝ `DrawFromBottom{"1","自己"}`（"将你**牌库底**的一张牌置于手中"）。
    ///    ⚠ 不是 `Draw`：`Draw` 抓牌库顶且算"抓牌"（会触发 OnDraw/抓牌步数限制）；
    ///    `DrawFromBottom` 才是牌库底，口径见 JC049。
    /// </summary>
    public static class JZ064_youlingjing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ064_youlingjing", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ064_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            // ②-A 另一个本方灵体角色**进场**
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ064_2_SelfTriggerOnOtherSpiritEnter",
                CardText = "触发：当另一个本方灵体角色进场时，将你牌库底的一张牌置于手中。",
                Timing = EffectTiming.EnterTriggerOther,
                Forced = false,
                EventCardFilter = "关键字:灵体;类别:角色",
                EventCardRelation = "本方",
                EventCardExcludeSelf = true,          // "**另一个**"
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrawFromBottom,
                        // 「**置于手中**」不是抓牌 ⇒ 必须带 `不计抓牌`（与 JC049／WM037 同口径）。
                        // 漏了它：`DrawFromBottomForPlayer(…, countAsDraw:true)` 会被 JZ066 的
                        // 「非抓牌步骤双方不能抓牌」接住 ⇒ 触发照常入栈、牌却一张都拿不到（用户实测）。
                        Args = new Array<string> { "1", "不计抓牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "别的本方灵体角色进场时，从牌库底拿一张牌进手（不触发抓牌相关效果，"
                        + "也不受「非抓牌步骤不能抓牌」限制）。",
            });

            // ②-B 一张本方灵体角色牌**被封印**
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ064_3_SelfTriggerOnOwnSpiritSealed",
                CardText = "触发：当一张本方灵体角色牌被封印时，将你牌库底的一张牌置于手中。",
                Timing = EffectTiming.OnSealedOther,
                SealedCardMustBeSpirit = true,
                Forced = false,
                EventCardFilter = "类别:角色",
                EventCardRelation = "本方",
                EventCardExcludeSelf = true,          // 【2026-11-26 用户裁定】自己被封印不触发（"其他卡"）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrawFromBottom,
                        // 同上：卡文是「置于手中」，不是抓牌（JZ066 在场时仍须生效）。
                        Args = new Array<string> { "1", "不计抓牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本方灵体角色牌被封印时，从牌库底拿一张牌进手（不触发抓牌相关效果，"
                        + "也不受「非抓牌步骤不能抓牌」限制）。封印解除（离场/赢取地区送库底）不算。",
            });
        }
    }
}
