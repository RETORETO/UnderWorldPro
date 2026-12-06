using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG021 计划：幻影英雄 效果（**附属**，费用 1；策略／计划／演出）。
    /// 卡文：**结附于本方秘社　【隐秘】秘密计划　可推进
    ///        行动，牺牲计划：幻影英雄：自你的牌库中寻找一张印刷费用小于X的声望角色牌，
    ///        将其放置进场，且置于地区一，然后洗牌。X等于本附属上的推进标志数量。
    ///        FAQ：因计划：幻影英雄的行动能力置入地区一的角色无需满足忠诚需求。**
    ///
    /// 三段（卡文没有"非资产"）：
    ///  ① 结附于本方秘社 —— `TargetRules{Council, Friendly}`；
    ///  ② 【隐秘】秘密计划 —— `SecretPlan` ＋ `SecretPlanNeedsCovertMark`；
    ///  ③ 可推进 —— `CanAdvance`；
    ///  ④ 行动：牺牲计划 → 从**整库**找「费用 < X 的声望角色牌」→ 正面进场到**地区一** → 洗牌。
    ///
    /// 写法要点：
    ///  · 「牺牲幻影英雄」＝**发动代价** `ActivateCondition="牺牲本卡"`（入堆叠**之前**支付，用户 2026-11-20
    ///    裁定「附属允许在代价层 Sacrifice」）；同通道先例 JZ011／JZ040／LC026；
    ///  · `X` ＝ `ValueExpr = "计数:卡上标志:推进标志:自身:死亡快照"`。**为什么带第 5 段**：代价先付 ⇒
    ///    结算时本卡已在墓地、`Counters` 被 `ResetToBaseState` 清空 ⇒ 只读实时值会得到 X=0（不报错，
    ///    效果看着发动却「什么都没找到」）。推进数只在激活时变，故快照值与牺牲前实时值同数；
    ///  · 「费用**小于** X」＝ 筛选段 `费用<$X`（NP25 给 `DeckSearchFilter` 补的严格比较；此前只有 `<=`/`>=`/`=`）；
    ///  · 「**声望**角色牌」＝ `关键字:声望` ＋ `类别:角色`（关键字读运行期授予 ∪ 模板固有）；
    ///  · 「置于**地区一**」＝ `Args[2]="地区一"`（NP25 在 `ApplySearchDestination` 的「进场」分支补的落点写法，
    ///    与既有的「敌方角色最多地区」同族：落点由卡文指定，不由玩家选）；
    ///  · 「然后洗牌」＝ 检索的**内置收尾**（`Args[1]` 不是「牌库顶」、附加不含「余牌置底」⇒ 照常洗），
    ///    不要另加 `Shuffle` 动作（会把刚进场的牌洗回去）；
    ///  · FAQ「无需满足忠诚」：`Search` 的「进场」走 `CardManager.MoveCardToArea`，**本来就不校验忠诚**
    ///    （只有打出/付费现身才校验），故 FAQ 天然成立，不需要额外数据位。
    /// </summary>
    public static class XG021_jihuahuanyingyingxiong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG021_jihuahuanyingyingxiong", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;
            data.CanAdvance = true;

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG021_4_SacrificeSearchRenown",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Forced = false,
                ActivateCondition = "牺牲本卡",   // 代价：入堆叠前牺牲本附属（不是动作）
                // X＝推进标志数：代价先付 ⇒ 进墓地已被清账 ⇒ 读死亡快照（否则 X=0，检索"费用<0"=空，且不报错）
                ValueExpr = "计数:卡上标志:推进标志:自身:死亡快照",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选＝费用<X 的声望角色] [去向＝正面进场] [附加＝落点地区一] [范围＝整库]
                        Args = new Array<string> { "费用<$X;关键字:声望;类别:角色", "进场", "地区一", "牌库" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动，牺牲计划：幻影英雄：自你的牌库中寻找一张印刷费用小于X的声望角色牌，"
                         + "将其放置进场，且置于地区一，然后洗牌。",
                FaqNote = "X＝本附属上的推进标志数量（代价先付 ⇒ 读死亡快照，与牺牲前同数）。"
                        + "置入地区一的角色**不校验忠诚**（进场不走打出通道）。",
            });
        }
    }
}
