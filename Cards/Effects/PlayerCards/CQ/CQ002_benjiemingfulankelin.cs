using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ002 本杰明·富兰克林 效果（角色，费用 8 ＋ 黄忠诚 1；人类/法师/化身；帷幕守望）。
    /// 卡文：**进场触发：自你牌库顶的四张牌中寻找任意数量的法术牌，将这些牌展示后置于你的手中，
    ///        然后将其余的牌洗回牌库。若你的隐秘等级高于敌方玩家，则改为从牌库顶的八张牌中寻找。
    ///        触发：当你打出一张法术牌时，对目标角色造成1点伤害。**
    ///
    /// 两条都已落地：
    ///  ① 进场触发（`EnterTrigger`）：牌库顶受限检索，上限 4／8 随「隐秘等级高于对手」变化，
    ///     数量任意（可 0），选中的牌公开揭示后入手，其余洗回牌库。依赖 `NP41` 的两项扩展：
    ///     `Args[3]="牌库顶:N|M:条件"`（条件式上限）与 `Args[6]="任意数量"`（上限＝候选数、下限 0）。
    ///  ② 反应触发（`OnCardPlayed`）：本方打出的**法术牌**（事件卡门禁 `类别:事务;子类别:法术`）
    ///     → 对目标角色造成 1 点伤害（目标不限地区、不限阵营，卡文只写"目标角色"）。
    /// </summary>
    public static class CQ002_benjiemingfulankelin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ002_benjiemingfulankelin", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 牌库顶 4（条件满足则 8）张中寻找任意数量的法术牌 → 展示 → 入手 → 其余洗回
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ002_1_EnterSearchTopDeckSorcery",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                                  // 卡文无「强制触发」⇒ 可选（8.3.3）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选] ; [去向] ; [附加] ; [范围] ; [谁] ; [可选?] ; [数量]
                        Args = new Array<string>
                        {
                            "类别:事务;子类别:法术",          // 「法术牌」＝事务卡且当前子类别含「法术」（与②同一口径）
                            "手牌",
                            "展示",                            // 卡文「将这些牌展示后置于你的手中」
                            "牌库顶:4|8:隐秘等级高于敌方玩家",  // 条件不成立＝4，成立＝8
                            "自己",
                            "",
                            "任意数量",                        // 0..候选数 张都可以
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：自你牌库顶的四张牌中寻找任意数量的法术牌，将这些牌展示后置于你的手中，" +
                           "然后将其余的牌洗回牌库。若你的隐秘等级高于敌方玩家，则改为从牌库顶的八张牌中寻找。",
                FaqNote = "①范围是**先切牌库顶 4／8 张再在其中筛选**，超出这个范围的同名牌取不到；" +
                          "②「任意数量」含 0 张（选 0 张也照样洗牌）；③上限看的是**牌库顶的张数**，" +
                          "不是法术牌的张数——牌库顶 4 张里只有 1 张法术时最多拿 1 张；" +
                          "④「隐秘等级高于敌方玩家」只在结算当时判一次（`CouncilMarks.SecretLevelHigher`，" +
                          "严格高于，相等不算）；⑤卡文无「强制触发」⇒ 触发可选，不发动则什么都不做、也不洗牌。",
            });
            // ② 打出一张法术牌 → 对目标角色造成 1 点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ002_2_DamageOnSorceryPlayed",
                Timing = EffectTiming.OnCardPlayed,
                EventCardFilter = "类别:事务;子类别:法术",   // 收集阶段：事件卡须是本方打出的法术牌
                EventCardRelation = "本方",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    CanTargetSelf = true,     // 十问 §4.4：卡文未写「其他」，默认允许指定自身
                    NeedsSelection = true,
                    AllAreas = true,          // 卡文没有"本地区"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                CardText = "触发：当你打出一张法术牌时，对目标角色造成1点伤害。",
                FaqNote = "「法术牌」＝事务卡且当前子类别含「法术」；只认**本方**打出的牌。" +
                          "目标可以是任意地区的角色（不限敌我）。暗藏者与无防御力的卡不受伤害（引擎通则）。",
            });
        }
    }
}
