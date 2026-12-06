using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH035 看护哈拉和林的乌都干（角色 / 人类·法师 / 圣贤 / 费用 2 / 黄忠诚 1 / 鲜血领域 / 调查 1 / 防御 1）。
    ///
    /// 卡文（以 `BH035_kanhuhalahelindewudougan.tres` 原文为准）：
    /// **【暴露】非资产
    ///   现身触发：从游戏外寻找一张名为无名尸体的牌，将该牌置于本方墓地。**
    ///
    /// 落地要点（严格按 `BH-R03` 裁定 A）：
    ///  · ① `【暴露】非资产`（`BH035_1_NonAssetIfExposed`）：`KeywordEffects.NonAsset()` 叠加
    ///      `PrereqSpec{ Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1 }`（与 `BQ010`/`BQ073` 同源）；
    ///  · ② 现身触发（`BH035_2_UncoverCreateCorpseToGrave`）：
    ///      - `Timing = EffectTiming.UncoverTrigger` ＋ `Forced = false`；
    ///      - 动作 `CreateCardToGraveyard{"XQ046_wumingshiti", "1"}`：按真实实体卡模板 `XQ046_wumingshiti`（`无名尸体`）
    ///        无上限动态实例化 1 张，拥有者为发动者，直接置入本方墓地并经正常入墓通道广播 `OnEnterGraveyard`。
    /// </summary>
    public static class BH035_kanhuhalahelindewudougan_Effects
    {
        /// <summary>「无名尸体」实体玩家卡模板 UID（`Cards/Data/PlayerCards/XQ/XQ046_wumingshiti.tres`）。</summary>
        public const string NamelessCorpseTemplateUid = "XQ046_wumingshiti";

        public static void Register()
            => CardEffectFactory.Register("BH035_kanhuhalahelindewudougan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH035_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "本方秘社上有【暴露】标志时本卡具有「非资产」（不可用于建立资产基础行动）；无【暴露】时可正常建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ② 现身触发：从游戏外寻找一张名为无名尸体的牌，将该牌置于本方墓地（BH-R03 裁定 A）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH035_2_UncoverCreateCorpseToGrave",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.CreateCardToGraveyard,
                        Args = new Array<string> { NamelessCorpseTemplateUid, "1" },
                    },
                },
                Duration = "瞬时",
                CardText = "现身触发：从游戏外寻找一张名为无名尸体的牌，将该牌置于本方墓地。",
                FaqNote = "BH-R03 裁定 A：每次现身触发无上限按 `XQ046_wumingshiti`（无名尸体）模板动态创建 1 张实体牌，拥有者为发动者，直接置入本方墓地并按正常墓地通道广播 `OnEnterGraveyard`。",
            });
        }
    }
}
