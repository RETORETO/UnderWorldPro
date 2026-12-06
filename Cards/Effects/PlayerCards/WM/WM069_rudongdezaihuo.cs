using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM069 蠕动的灾祸（角色 / 梦魇·梦境·灾难 / 梦境行者 / 费用 4 / 紫2 / 先手调查2·战力2·势力3 / 防御1）。
    ///
    /// 卡文：
    ///   隐秘：+1
    ///     —— 若你赢得本次隐秘对抗，将蠕动的灾祸封印在目标角色上。
    ///   灵体
    ///   触发：当蠕动的灾祸被封印在一个角色上时，若你的资产区具有【紫】，
    ///        该角色的印刷文本框视作空白，且失去所有能力图标直到回合结束。
    ///
    /// 落地十问要点：
    ///  · 第 2 问（关键词）：「隐秘：+1」是**卡数据**（`.tres` 的 `SecretValue = 1`），不是效果条目；
    ///    「灵体」装载成常驻关键字授予（与 CQ025／CQ030 同款写法）。
    ///  · 第 3 问（时机）：隐秘段走 `OnSecretDuelEnded`，由 `WinnerIsSelf` 核对本次胜者。
    ///  · 第 4 问（目标）：「目标角色」＝`Kind = Character` ＋ `NeedsSelection`，卡文没写"本方/敌方"⇒ 不限归属。
    ///  · 第 6 问（强制/可选）：隐秘段可放弃。
    ///  · 第 7 问（原子性）：单一动作，不涉及依赖段。
    ///  · 来源：本次展示牌回牌库底后收集，封印动作锁定归位后的实例版本。
    ///
    /// 封印触发使用事件锁记录的角色宿主，在本回合暂时压制印刷文本和全部能力图标。
    /// </summary>
    public static class WM069_rudongdezaihuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM069_rudongdezaihuo", Build);

        private static void Build(PlayerCardData data)
        {
            // 「灵体」＝常驻关键字授予（完整规则语义见 EffectContractRegistry 的 S04 核过记录）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM069_K_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            // ① 隐秘：+1 —— 若你赢得本次隐秘对抗，将蠕动的灾祸封印在目标角色上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM069_1_SealSelfOnDuelWon",
                CardText = "隐秘：+1，若你赢得本次隐秘对抗，将蠕动的灾祸封印在目标角色上。",
                Timing = EffectTiming.OnSecretDuelEnded,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition
                {
                    // 事件携带本次胜者，落败和平手均不满足。
                    Predicate = "WinnerIsSelf",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 卡文没写"本方/敌方" ⇒ 不限归属，双方角色都可选
                },
                Actions = new Array<EffectAction>
                {
                    // 「将蠕动的灾祸封印在目标角色上」＝自身 → 目标（与 JC100 同一形态）
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌且本方获胜时才触发，可以放弃。结算时从牌库底封印本次展示的牌。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM069_2_BlankSealedHost",
                CardText = "当蠕动的灾祸被封印在一个角色上时，若你的资产区具有【紫】，该角色的印刷文本框视作空白，且失去所有能力图标直到回合结束。",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.SealedZone,
                SealedHostKind = TargetKind.Character,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Condition = new EffectCondition { Predicate = "AssetLoyaltyAtLeast", Param = "颜色:紫,1" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SuppressPrintedTextAndIcons,
                        Args = new Array<string> { "封印宿主" },
                    },
                },
                Duration = "直到回合结束",
            });
        }
    }
}
