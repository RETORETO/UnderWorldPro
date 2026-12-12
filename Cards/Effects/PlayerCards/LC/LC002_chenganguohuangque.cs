using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC002 程安国，"黄雀" 效果（角色 / 人类·间谍，费用 4，战力 2，防 1，领域 0）。
    /// 卡文：**威名 隐匿 创伤袭击1 触发：当一个印刷费用大于或等于5的敌方角色进入本地区时，
    ///       若程安国，"黄雀"在暗藏者状态，你可以令其现身，且不需支付其费用，但仍需满足其忠诚需求。**
    ///
    /// 实现 1/2/3/4 四条：
    ///  · 「威名」＝ `KeywordEffects.WeiMing()`（战斗获胜后本地区放 1 枚势力标志；须未横置；非强制）。
    ///  · 「隐匿」＝ `KeywordEffects.Stealth()`（不能从手牌付费正面打出到争夺区）。
    ///  · 「创伤袭击1」＝ `KeywordEffects.TraumaStrike(1)`（**B4 新增**）：与 `Strike(1)` 同构，
    ///    唯一差别是 `DealDamage` 的第二参数为 `"创伤"`。
    ///    **用户 2026-11-07 口径**："创伤袭击1 **代表这是一个造成创伤而不是普通伤害的袭击1**"
    ///    —— 于是「袭击1 + 额外1创伤」那种两段读法被否掉（效果量只有 1 点）。
    ///  · 第 4 条（**B6**）：敌方「印刷费用≥5 的角色」进入**本地区**时，若本卡仍是暗藏者，
    ///    可**免付费**现身（但**仍需满足忠诚需求**）。
    ///    三个原语都是纯加：`EventCardSameAreaAsSelf`（收集期"本地区"门禁，基准取触发快照）、
    ///    `EventCardFilter="类别:角色;费用>=5"`（复用 `DeckSearchFilter` 印刷费用区间）、
    ///    `TriggerCovertMode=CovertOnly`（"若…在暗藏者状态"）、`UncoverRequiresLoyalty`（免付费但查忠诚）。
    /// </summary>
    public static class LC002_chenganguohuangque_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC002_chenganguohuangque", Build);

        private static void Build(PlayerCardData data)
        {
            // 【C-S5】补固有 `Continuous{Keyword="威名"}` 声明供 `HasActiveKeyword`/`本地区有本方威名角色` 判定；
            // `TriggerRegistry` 对无条件固有关键字跳过运行期合成，仅触发下方 `LC002_1_WeiMing` 一次。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC002_1a_WeiMingKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：威名（战斗对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                CardText = "威名",
                FaqNote = "固有威名关键字声明；触发本体由 LC002_1_WeiMing 承担，`TriggerRegistry` 不重复合成。",
            });

            var weiming = KeywordEffects.WeiMing();
            weiming.EffectId = "LC002_1_WeiMing";
            data.EffectDataList.Add(weiming);

            var stealth = KeywordEffects.Stealth();
            stealth.EffectId = "LC002_2_Stealth";
            data.EffectDataList.Add(stealth);

            // 创伤袭击1：袭击的伤害类型改为**创伤**
            var traumaStrike = KeywordEffects.TraumaStrike(1);
            traumaStrike.EffectId = "LC002_3_TraumaStrike1";
            data.EffectDataList.Add(traumaStrike);

            // 第 4 条：敌方高费角色进入本地区 ⇒ 免费现身（仍查忠诚）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC002_4_FreeRevealOnBigEnemyEnter",
                RequireSourceVersionUnchanged = true,
                // 旁观进场（事件卡是"进场的那个敌方角色"，不是本卡自己）
                Timing = EffectTiming.EnterTriggerOther,
                ObserveCrossAreaMove = true,
                // 「若程安国…在暗藏者状态」：翻面之后就再也不该触发
                TriggerCovertMode = CovertTriggerMode.CovertOnly,
                EventCardFilter = "类别:角色;费用>=5",   // 印刷费用 ≥5 的角色
                EventCardRelation = "敌方",              // 敌方（同时天然排除自身）
                EventCardSameAreaAsSelf = true,          // 进入**本地区**
                UncoverRequiresLoyalty = true,           // 免付费，但仍需满足忠诚需求
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 「你可以令其现身」＝可选；效果驱动的翻面不收费 ⇒ 免付费天然成立
                    new EffectAction { Verb = ActionVerb.Uncover, Args = new Array<string> { "自身" }, Optional = true },
                },
                Duration = "瞬时",
                FaqNote = "敌方印刷费用≥5 的角色进入本卡所在地区（包括从另一地区移动来）时，若本卡仍是暗藏者，可免付费现身；" +
                          "现身仍需满足忠诚需求（不满足则不收集/不翻面）。",
            });
        }
    }
}
