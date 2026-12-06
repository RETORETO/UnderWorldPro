using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ028 冥想者 效果（角色，人类/僧侣，圣贤，费用 2）。
    /// 卡文：**进场触发：从你的牌库中寻找一张修行牌，将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶。**
    ///
    /// 实现（全部走既有 `Search` 原语，无需新增参数）：
    ///  · 筛选 `子类别:修行`——"修行"是本作**附属卡的子类别**（XQ032 面壁苦修等三张，
    ///    `CategoryFlag=4`/`SubCategories=["修行"]`），既不是类别也不是关键字，故用 `子类别:`；
    ///  · 去向 `Args[1]="牌库顶"`——该去向**自己完成洗牌**（先洗再放顶），与卡文"将你的牌库洗牌，
    ///    **然后**…置于你的牌库顶"的顺序一致；若沿用通用"落位→收尾洗牌"，刚放上去的牌会被洗走
    ///    （DQ001 沉没的废墟踩过这个坑，`ApplySearchDestination` 里已按此收口）；
    ///  · 展示 `Args[2]="展示"`——`HasArg(action,"展示")` ⇒ 落位后 `RevealCardPublicly`，
    ///    对手看到顶牌是什么（卡文"展示该牌"是公开信息，不是"检视"）；
    ///  · `Args[3]` 范围缺省＝整库（卡文"从你的牌库中"，不是"牌库顶 N 张"）；
    ///  · `Args[4]` 缺省＝自己（只有自己找自己的牌库）。
    ///
    /// 未写"可以"（`Args[5]`）⇒ 强制检索：无匹配也要洗牌（卡文"将你的牌库洗牌"是无条件的）。
    /// </summary>
    public static class XQ028_mingxiangzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ028_mingxiangzhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ028_1_SearchPracticeToDeckTop",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加…, 范围(缺省整库), 谁(缺省自己), 可以?, 数量(缺省1)]
                        Args = new Array<string> { "子类别:修行", "牌库顶", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "先洗牌再把找到的修行牌放回牌库顶（洗牌发生在置顶之前），并对双方展示该牌。",
            });
        }
    }
}
