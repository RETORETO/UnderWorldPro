using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM063 黑市（附属 / 领地）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   持续：若敌方秘社上有【隐秘】，则敌方玩家也可以发动黑市的能力。
    ///   行动2，弃一张事务牌：抓一张牌。
    ///   行动1，弃一张角色牌。遏制2。
    ///   行动1，弃一张附属牌：在目标角色上放置一个［黑刀］能力图标标志。
    ///
    /// 落地十问要点：
    ///  · 「敌方玩家也可以发动」是**有前提**的双向发动 ⇒ 每条激活效果写
    ///    `BothSidesPrereq = "秘社标志:隐秘:1"`（判**发动者自己**的秘社；控制者发动不看此前提）。
    ///    它不是一条独立效果（没有自己的时机/动作），所以不单独占一条 `EffectData`。
    ///  · 「弃一张X牌」是**代价**：`CardCost{FromZone="手牌", Count=1, Filter="类别:X", AsDiscard=true}`
    ///    —— `AsDiscard` 走 `TurnManager.DiscardCards` 唯一弃牌出口（会广播 `OnDiscard`），
    ///    弃不出 ⇒ 直接拒绝发动（不是先结算再想办法）。
    ///  · 「遏制2」＝ `Curb{"2","对手"}`（由被遏制者分配移除，与 `RemoveToken` 的"直接移除"不同）。
    ///  · 「［黑刀］能力图标标志」是**标志**（不是图标授予）⇒ `PlaceCounter{"黑刀","1","目标"}`，
    ///    与 JZ012 同一写法。
    /// </summary>
    public static class WM063_heishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM063_heishi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // ① 行动2，弃一张事务牌：抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM063_1_DiscardSorceryDraw",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Cost = 2,
                BothSidesPrereq = "秘社标志:隐秘:1",
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    Count = 1,
                    Filter = "类别:事务",
                    Mandatory = true,
                    AsDiscard = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "行动2，弃一张事务牌：抓一张牌。敌方秘社有【隐秘】时对手也能发动（费用由发动者付）。",
            });

            // ② 行动1，弃一张角色牌：遏制2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM063_2_DiscardCharacterCurb",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Cost = 1,
                BothSidesPrereq = "秘社标志:隐秘:1",
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    Count = 1,
                    Filter = "类别:角色",
                    Mandatory = true,
                    AsDiscard = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Curb, Args = new Array<string> { "2", "对手" } },
                },
                Duration = "瞬时",
                FaqNote = "行动1，弃一张角色牌：遏制2（由被遏制者按地区分配移除两个势力标志）。",
            });

            // ③ 行动1，弃一张附属牌：在目标角色上放置一个［黑刀］能力图标标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM063_3_DiscardAttachmentPlaceBlackBlade",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Cost = 1,
                BothSidesPrereq = "秘社标志:隐秘:1",
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    Count = 1,
                    Filter = "类别:附属",
                    Mandatory = true,
                    AsDiscard = true,
                },
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "黑刀", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "行动1，弃一张附属牌：在目标角色身上放置一个［黑刀］能力图标标志（可叠加、可被搬移）。",
            });
        }
    }
}
