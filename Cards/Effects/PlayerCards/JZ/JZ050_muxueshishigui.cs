using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ050 木血食尸鬼 效果（角色 / 不死生物·食尸鬼，`Cost = 2`，方碑序列）。
    /// 卡文：现身触发：从你的牌库中寻找一张【死】领域的角色牌，将该牌置于你的墓地，然后洗牌。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 3 问：「**现身**触发：」⇒ `Timing = UncoverTrigger`（暗藏者翻正面时；进场时若直接正面进场
    ///    不走这条，与既有"现身/进场两回事"的口径一致）；
    ///  · 第 4 问：**不取目标**（从牌库"寻找"是检索，不是选目标）⇒ `NeedsSelection = false`；
    ///  · 检索三件事全在 `Search` 一条动作里：
    ///      `[筛选, 去向, 附加, 范围, 谁, 可以?, 数量]` =
    ///      `["领域:死亡;类别:角色", "墓地", "", "", "", "", "1"]`
    ///    —— 筛选里**必须写"死亡"而不是卡面的【死】**（`DeckSearchFilter.TryParseDomain` 只认
    ///    心灵/神圣/星空/死亡/鲜血 五个全名，写"死"会 fail-closed 一条都搜不到）；
    ///    去向"墓地"＝抽出来后**直接进墓地**（不是手牌）；`Search` 落地后**自动洗牌**，卡文"然后洗牌"不用另写。
    /// </summary>
    public static class JZ050_muxueshishigui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ050_muxueshishigui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ050_1_UncoverSearchDeathToGraveyard",
                CardText = "现身触发：从你的牌库中寻找一张【死】领域的角色牌，将该牌置于你的墓地，然后洗牌。",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围(缺省整库), 谁(缺省自己), 可以?, 数量]
                        Args = new Array<string>
                        {
                            "领域:死亡;类别:角色", "墓地", "", "", "", "", "1",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "现身时从**你自己的牌库**找一张【死亡】领域的角色牌，直接放进你的墓地，然后洗牌。"
                        + "找不到也照样洗牌。",
            });
        }
    }
}
