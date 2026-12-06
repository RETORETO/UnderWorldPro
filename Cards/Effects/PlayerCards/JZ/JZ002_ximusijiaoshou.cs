using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ002 西姆斯教授 效果（角色 / 人类·学者，`Cost = 3`）。
    /// 卡文：**进场触发：从你的牌库中寻找一张空间法术牌，将该牌封印在西姆斯教授上，然后洗牌。**
    ///
    /// · 「空间法术牌」＝ **子类别**筛「空间」**且**「法术」（不是领域！卡库里 `CQ003 空间转移术`、`JC005 裂界术`
    ///   等卡的 `SubCategories` 是 `["法术","空间"]`，`空间` 和 `法术` **都**是子类别）。
    ///   ⚠ 不能只写 `子类别:空间`：JZ004 传送门 的子类别是 `["法器","空间"]`（附属卡），
    ///   只按"空间"筛会把它当合法候选（用户 2026-11-23 报障：检索窗里出现法器）。
    ///   正确写法是两段 AND：`子类别:空间;子类别:法术`（`;`＝AND，`,`＝OR）。
    ///   ⚠ 不要写成 `领域:星空`：领域是魔法领域（心灵/神圣/星空/死亡/鲜血），与"空间"不是一回事。
    /// · 去向 `"封印"` ＋ 附加 `"自身"` ⇒ 封印在西姆斯教授自己身上（与 JC109 同款）。
    /// · 「然后洗牌」由 `Search` 内置（检索落地后自动洗牌），**不再另写 Shuffle 动作**。
    /// · `RequireSourceVersionUnchanged`：把牌库的牌封印到自身 ⇒ 自身若已离场/翻面/易主，本条不结算。
    /// </summary>
    public static class JZ002_ximusijiaoshou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ002_ximusijiaoshou", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ002_1_EnterSearchSpaceSpellSealSelf",
                CardText = "进场触发：从你的牌库中寻找一张空间法术牌，将该牌封印在西姆斯教授上，然后洗牌。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]：去向＝封印，附加＝"自身"（宿主＝西姆斯教授本身）
                        // 【JZ-T03·2026-11-23】「空间**法术**牌」是**两段 AND**，不能只写「子类别:空间」：
                        // 卡库里 JZ004 传送门 的子类别也是「法器／空间」（它是附属），只写空间会把它当合法候选。
                        // `DeckSearchFilter` 的 `;` ＝ 段间 AND、`,` ＝ 段内 OR ⇒ 两段都用子类别即可
                        //（`法术`/`空间` 在数据里都是子类别，正例 JZ006 时空浪潮＝法术／空间）。
                        Args = new Array<string> { "子类别:空间;子类别:法术", "封印", "自身", "牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时从牌库找一张「空间」法术牌封印在自己身上并洗牌；没有合法牌则只洗牌。",
            });
        }
    }
}
