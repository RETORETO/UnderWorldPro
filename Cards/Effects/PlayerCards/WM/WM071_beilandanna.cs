using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM071 贝兰丹娜（角色）。
    ///
    /// 卡文：
    ///   领袖 混乱
    ///   【隐秘】机动
    ///   转生（当该牌从任何区域进入墓地或被封印时，将其洗入其拥有者牌库。）
    ///   结束步骤触发：从你的牌库中寻找一张梦境或梦魇角色牌，你可以将该牌置于手中，或封印在目标角色上，
    ///                 或以暗藏者状态放置于本地区，然后洗牌。
    ///
    /// 本文件承载「领袖」「混乱」「转生」；其余见缺口清单（本批未做）：
    ///  · 「【隐秘】机动」撞上同一个机制缺口：机动属于触发型关键词，触发合成通道不读前提；
        ///  · 「寻找牌 → 三选一去向 → 洗牌」需要多去向搜索交互（现有 `Search` 目标去向单一）。
    /// </summary>
    public static class WM071_beilandanna_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM071_beilandanna", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM071_4_EndSearchDreamCharacter",
                CardText = "结束步骤触发：从你的牌库中寻找一张梦境或梦魇角色牌，你可以将该牌置于手中，或封印在目标角色上，或以暗藏者状态放置于本地区，然后洗牌。",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:角色;子类别:梦境,梦魇" },
                        ChooseSearchDestination = true,
                        AllowDeclineSearchDestination = true,
                    },
                },
            });
            // ① 领袖
            var e1 = KeywordEffects.Leader();
            e1.EffectId = "WM071_1_Leader";
            e1.CardText = "领袖";
            data.EffectDataList.Add(e1);

            // ② 混乱
            var e2 = KeywordEffects.Confusion();
            e2.EffectId = "WM071_1b_Confusion";
            e2.CardText = "混乱";
            e2.FaqNote = "进入地区时由 ConfusionEntryRule 随机决定落点。";
            data.EffectDataList.Add(e2);

            // ③ 转生：当该牌从**任何区域**进入墓地**或被封印**时，将其洗入其拥有者牌库。
            //   拆成两条的唯一理由是 `Scope` 只能写一个生效区：
            //     · 进墓地那条 → 时机 `OnEnterGraveyard`（触点＝`MoveToGraveyard` 唯一出口，
            //       "从任何区域"天然成立），此时卡已在墓地 ⇒ `Scope = Graveyard`；
            //     · 被封印那条 → 时机 `OnSealed`（`TurnManager.SealCard` 先把卡移入封印区再广播）
            //       ⇒ 触发时来源区＝封印区 ⇒ `Scope = SealedZone`。
            //   洗回用既有 `ShuffleIntoDeck{"自身"}`，不新造原语。
            //   **模态（用户 2026-11-30 裁定）：转生属于强制触发** —— 两个入口都 `Forced=true`，
            //   不进"是否发动"排序窗，也不可被放弃（洗回是替换掉"留在墓地/封印区"这件事本身）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM071_3_RebirthFromGraveyard",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                RequireSourceVersionUnchanged = true,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.ShuffleIntoDeck, Args = new Array<string> { "自身" } },
                },
                Duration = "瞬时",
                CardText = "转生（进入墓地时洗入其拥有者牌库）",
                FaqNote = "只响应本卡进入墓地；其他牌入墓不触发。若本卡在结算前已变版，旧触发不洗回新身份。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM071_3b_RebirthFromSealed",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.SealedZone,
                EventCardMustBeSelf = true,
                RequireSourceVersionUnchanged = true,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.ShuffleIntoDeck, Args = new Array<string> { "自身" } },
                },
                Duration = "瞬时",
                CardText = "转生（被封印时洗入其拥有者牌库）",
                FaqNote = "先入封印区再洗回牌库；宿主身上不留这张卡。",
            });

            // ③ 【隐秘】机动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM071_2_ManeuverIfSecret",
                CardText = "【隐秘】机动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 机动同样是**触发型**关键词：卡侧只声明关键词，`ManeuverTrigger + Move` 的触发形态
                    // 由 `KeywordEffects._triggerTemplates`（`{ "机动", Maneuver() }`）合成。
                    // ⚠ 不要在这里再显式添加一条 `KeywordEffects.Maneuver()` 条目——那会和合成通道**各收一次**
                    //    （双触发），而且显式条目**带不了**这里的秘社标志前提。
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有机动；标志消失即失去（对抗阶段不再提供移动窗口）。",
            });
        }
    }
}
