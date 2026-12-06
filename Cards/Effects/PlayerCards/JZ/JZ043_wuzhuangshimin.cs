using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ043 武装市民 效果（角色 / 人类，`Cost = 2`，国家机构）。
    /// 卡文：公开 只能打出在城市地区。 进场触发：在本地区的目标角色上放置一个锁定标志。
    ///      若该角色上已有锁定标志，则改为对其造成1点伤害。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 2 问：**公开**＝关键词，走 `KeywordEffects.Public()`（手牌区持续，被看到/须公开）；
    ///  · 第 3 问：「出场限制：**只能打出在城市地区**」不是触发、不是激活，而是**打出合法性**——
    ///    走 `EffectData.PlayAreaSubCategory = "城市"`（唯一判据 `EffectEngine.IsLegalPlayAreaTarget`，
    ///    打出侧权威复检与免费打出候选枚举同源）。地区子类别来自**地区模板** `SubCategories`
    ///    （DQ003 京都 / DQ004 伦敦 等 20 个地区带「城市」），不是本卡自己的子类别；
    ///  · 第 4 问：目标＝**本地区**的目标角色（`IsLocalZone = true`）；卡文没写"另一个"⇒ 允许指定自己；
    ///  · 第 7 问：「若该角色上已有锁定标志，**则改为**对其造成1点伤害」＝**条件式二选一**，
    ///    走 `EffectCondition.BranchPredicate` + `ElseBranch`，**不是**两条独立效果：
    ///      · 成立（已有锁定标志）→ `Actions` ＝ `DealDamage{1}`；
    ///      · 不成立（没有）      → `ElseBranch` ＝ `PlaceCounter{锁定标志,1}`。
    ///  · ⚠ `BranchPredicate` 必须是**分支**而不是 `Predicate`：后者在**收集阶段**求值，
    ///    那时还没有目标（JC004 踩过——整条触发在收集阶段被当作不满足而丢掉）。
    /// </summary>
    public static class JZ043_wuzhuangshimin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ043_wuzhuangshimin", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "JZ043_K_Public";
            data.EffectDataList.Add(pub);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ043_1_EnterLockOrDamage",
                CardText = "进场触发：在本地区的目标角色上放置一个锁定标志。若该角色上已有锁定标志，则改为对其造成1点伤害。",
                Timing = EffectTiming.EnterTrigger,
                // 「只能打出在城市地区」：打出合法性判据（不参与任何结算）。
                // 放在本效果上只是"卡上有一个效果声明它"，消费点是 `IsLegalPlayAreaTarget`。
                PlayAreaSubCategory = "城市",
                Condition = new EffectCondition
                {
                    Predicate = "Always",              // 门禁恒真（收集阶段不得按"目标状态"过滤）
                    BranchPredicate = "目标具有标志",   // 分支：对**已选定目标**求值；成立 → Actions
                    Param = "锁定标志",
                    ElseBranch = new Array<EffectAction>
                    {
                        // 目标身上还没有锁定标志 → 放一个
                        // 【JZ-RF05·2026-11-23】`Args[2]` 必须显式写 `"目标"`：`PlaceCounter` 的对象**缺省＝自身**
                        //（`ArgAt(action, 2, "自身")`），省略后会把标志放到武装市民自己身上（用户实测：目标没拿到、
                        //  来源自己 +1）。卡文「在**本地区的目标角色**上放置」＝目标，不是自身。
                        new EffectAction
                        {
                            Verb = ActionVerb.PlaceCounter,
                            Args = new Array<string> { "锁定标志", "1", "目标" },
                        },
                    },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,      // "本地区"
                    NeedsSelection = true,
                    CanTargetSelf = true,    // 卡文未写"另一个" ⇒ 允许指定自身
                },
                Actions = new Array<EffectAction>
                {
                    // 已有锁定标志 → 改为造成 1 点伤害
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "只能打出在城市地区。进场时选本地区一个角色：他身上**没有**锁定标志 → 放一个；"
                        + "**已有**锁定标志 → 改为对他造成 1 点伤害（二选一，不是两者都做）。",
            });
        }
    }
}
