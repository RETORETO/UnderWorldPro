using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ038 天之丛云 效果（**附属**，费用 4 ＋ 神圣领域忠诚 1；武器／装备／圣物；副名 三神器）。
    /// 卡文：**非资产　结附于目标人类角色　持续：受此结附的角色获得［黑刀］［黑星］，并获得声望。
    ///        触发：当受此结附的角色离场时，将天之丛云移回其拥有者手上，然后若本方秘社上有【隐秘】，抓一张牌。**
    ///
    /// 三条：
    ///  ① 非资产（`KeywordEffects.NonAsset()`，作用于**本附属自身**）；
    ///  ② 结附目标＝`Character` ＋ 当前子类别「人类」
    ///     · 卡文只写"目标人类角色"⇒ **不加** `Friendly`。同包的 CQ023 断钢剑写的是"本方人类角色"，
    ///       两张卡不是一回事，照抄会把敌方人类角色挡在候选外；
    ///     · 读**实例当前子类别**（`CurrentSubCategory`），不读印刷口径——被改写成人形的角色也应可结附；
    ///     · 单条 `TargetRule` 内多个 `Restrictions` 是 AND（多条 `TargetRule` 才是 OR）。
    ///  ③ 持续授予**宿主**［黑刀］［黑星］＋声望（`GrantToHost`，先例 CQ023／JC073）。
    ///     · 图标与属性成对写（`Icon` ＋ `Attribute`），与既有授予通道一致；
    ///     · 声望只写 `ContinuousGrants` 即可：`KeywordEffects.RuntimeTriggerTemplates()` 会给**运行期授予**
    ///       的关键字合成触发形态（`RenownRule` 注释明写"卡面固有或运行期授予"），
    ///       不需要像卡面固有【声望】那样另加一条 `Renown()`。
    ///  ④ 触发：当**受此结附的角色**离场时 → 本卡移回拥有者手牌，然后若本方秘社上有【隐秘】抓一张。
    ///     · 「受此结附的角色」＝`EventCardIsAttachHost`（事件卡须是本卡的结附宿主）；
    ///     · `Scope = AttachTarget`：本附属在结附状态下生效（同 CQ023 的写法）；
    ///     · 两条时机 `OnCardLeft` ＋ `OnCardDied`：宿主死亡时附属按 §10.2.2「随宿主一并离场（进墓地）」，
    ///       若只挂非死亡离场，本卡最重要的功能（宿主被打死→武器回手）永远触发不了。判据见工单 NP67 §3；
    ///       死亡**不**广播 `OnCardLeft`，不会重复触发；
    ///     · 回手走 `MoveToZone{"自身","手牌"}`（`CM.MoveCardToHand`，进**拥有者**手牌）。
    ///       **不用** `Bounce`：那个只认 `target`，而本条动作没有目标；
    ///     · 「然后若…抓一张牌」＝动作级 `RequirePredicate`（`CouncilMarkAtLeast|隐秘,1`），不满足只跳过抓牌，
    ///       回手照常发生。
    /// </summary>
    public static class CQ038_tianzhicongyun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ038_tianzhicongyun", Build);

        /// <summary>「宿主离场／死亡 → 本卡回手 → 若秘社有【隐秘】抓一张」的动作组（两条时机共用）。</summary>
        private static Array<EffectAction> BounceSelfThenDrawIfSecret() => new Array<EffectAction>
        {
            new EffectAction
            {
                Verb = ActionVerb.MoveToZone,
                // [对象=自身, 目的区=手牌]
                Args = new Array<string> { "自身", "手牌" },
            },
            new EffectAction
            {
                Verb = ActionVerb.Draw,
                Args = new Array<string> { "1" },
                // 动作级条件：「然后若本方秘社上有【隐秘】」——不满足只跳过这一步，不回滚回手
                RequirePredicate = "CouncilMarkAtLeast|隐秘,1",
                // 【CQ-F12·2026-11-30】卡文是「回手，**然后**若…抓一张」⇒ 抓牌属从属段：
                // 回手没做成（未登记完成）时不得抓。旧实现没标从属 ⇒ 回手失败也白抓一张。
                ThenDependent = true,
            },
        };

        private static EffectData HostLeaveEffect(string effectId, EffectTiming timing, string cardText, string faqNote)
            => new EffectData
            {
                EffectId = effectId,
                CardText = cardText,
                Timing = timing,
                Scope = ZoneScope.AttachTarget,
                EventCardIsAttachHost = true,          // "受此结附的角色"
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = BounceSelfThenDrawIfSecret(),
                Forced = false,
                Duration = "瞬时",
                FaqNote = faqNote,
            };

        private static void Build(PlayerCardData data)
        {
            // ② 结附于目标人类角色（唯一一条 TargetRule：单个 Kind ＋ 多个 Restrictions 是 AND）
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CurrentSubCategory },
                    Param = "人类",
                },
            };

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ038_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 宿主获得［黑刀］［黑星］与声望
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ038_2_GrantToHost",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］［黑星］，并获得声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：受此结附的角色获得［黑刀］［黑星］，并获得声望。",
                FaqNote = "授予落在**结附的角色**上（不是本附属）；宿主离场或被重新结附时随持续登记一起撤销。",
            });

            // ④ 宿主离场 → 本卡回手 → 若秘社有【隐秘】抓一张
            // 【A13·2026-11-19 用户裁定】「离场」＝ 任意形式"争夺区 → 非争夺区"（**含死亡**），
            // 外加"正面翻面为背面"。死亡现在同样广播 `OnCardLeft`（`ZoneManager.MoveToGraveyard`）⇒
            // 只保留这一条时机即可；原先另挂的 `OnCardDied` 副本已删除（否则同一次死亡会回手两次）。
            data.EffectDataList.Add(HostLeaveEffect(
                "CQ038_3_BounceOnHostLeave",
                EffectTiming.OnCardLeft,
                "触发：当受此结附的角色离场时，将天之丛云移回其拥有者手上，然后若本方秘社上有【隐秘】，抓一张牌。",
                "「离场」按 A13 裁定覆盖：回手／回牌库／进计分区／**死亡**／正面翻面为背面。"
                + "抓牌那一步的条件读**来源卡控制者**的秘社，本卡回手不影响它。"));
        }
    }
}
