using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ025 伥虎 效果（角色，费用 4 ＋ 蓝忠诚 1；猫/诅咒；方碑序列）。
    /// 卡文：**【隐秘】灵体　进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的诅咒牌获得+2。
    ///        触发：每当本地区的一个敌方角色死亡时，从本方牌库或墓地中寻找一张名为伥鬼的角色牌，
    ///        将该牌封印在伥虎上。若从牌库中寻找，则洗牌。**
    ///
    /// 本轮落地 ①②③：
    ///  ① 【隐秘】灵体 → 持续授予 `Keyword=灵体` ＋ `PrereqSpec=CouncilMark(隐秘)`
    ///     （`KeywordEffects` 无 `Spirit()` 工厂，手写口径与 TK005/TK030 同源）。
    ///
    ///  ② 进场触发：`NextSecretDuelBonus{2, "子类别:诅咒"}` **然后** `SecretDuel` ——
    ///     NP45 之后一次性加成可以带筛选：只有本次**展示的那张牌**是诅咒时才 +2，否则不计入（且照旧消费掉）。
    ///
    ///  ③ 死亡触发：`OnCardDied` ＋ 谓词 `DiedEnemyCharacterInSourceArea`（NP44 新谓词：角色 ∧ 敌方 ∧ 本地区，
    ///     读死亡瞬间的**地区快照** `AreaAtDeathOrNow`）＋
    ///     `Search{"卡名:伥鬼","封印","自身","牌库或墓地"}`（检索本体本来就有通道）。
    ///     「若从牌库中寻找，则洗牌」由 `Search` 的既有收尾完成（墓地范围不洗，与卡文一致）。
    /// </summary>
    /// </summary>
    public static class CQ025_changhu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ025_changhu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ025_1_SpiritIfSecret",
                CardText = "【隐秘】灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "有【隐秘】标志时才具有灵体：被分配普通伤害时本地区本方领域图标数多于敌方则防止（创伤不防止）。",
            });

            // ② 进场触发：本次隐秘对抗中你所展示的诅咒牌 +2，然后进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ025_2_SecretDuelWithBonus2ForCurse",
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的诅咒牌获得+2。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // NP45：Args[1]＝筛选，只有本次展示牌命中"诅咒"才 +2（顺序不可颠倒，同 CQ037③）
                    new EffectAction
                    {
                        Verb = ActionVerb.NextSecretDuelBonus,
                        Args = new Array<string> { "2", "子类别:诅咒" },
                    },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "加成只加**本次展示的那张**诅咒牌；展示的是别的牌就不加（一次性窗口照旧消费）。",
            });

            // ③ 死亡触发：本地区敌方角色死亡 → 从牌库或墓地找伥鬼并封印在本卡上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ025_3_SealChangguiOnEnemyDeathInArea",
                CardText = "触发：每当本地区的一个敌方角色死亡时，从本方牌库或墓地中寻找一张名为伥鬼的角色牌，"
                         + "将该牌封印在伥虎上。若从牌库中寻找，则洗牌。",
                Timing = EffectTiming.OnCardDied,
                Forced = false,   // 卡文只写"触发"，无"强制"⇒ 可选（与 CQ034/CQ037 同口径）
                Condition = new EffectCondition { Predicate = "DiedEnemyCharacterInSourceArea" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                // 宿主＝自身：来源离场（被消灭/被封印带走）后"封印在伥虎上"无处可落 ⇒ 结算前校验身份不变，
                // 与 TK009 同一处理（不放水成"随便找个地方放"）。
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // Args：[筛选, 去向, 附加, 范围]
                        //  · `卡名:伥鬼`（XG025）——卡文写"名为伥鬼的角色牌"，牌库/墓地里同名者唯一；
                        //  · 去向 `封印`＋附加 `自身` ⇒ `ApplySearchDestination` 的"封印"分支把宿主解析成本卡；
                        //  · 范围 `牌库或墓地` ⇒ 走 `ResolveUnionSearchSync/Async`（牌库支路自带洗牌）。
                        Args = new Array<string> { "卡名:伥鬼", "封印", "自身", "牌库或墓地" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只在**本地区**敌方**角色**（不含暗藏者）死亡时触发；牌库找到要洗牌，墓地找到不洗。",
            });
        }
    }
}
