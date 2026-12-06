using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ081 凋零食腐怪（角色 / 不死生物·食尸鬼·植物 / 费用 3 / 死亡领域 / 方碑序列 / `SecretValue = 1` 已在 .tres）。
    /// 卡文：**隐秘：+1，在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。
    ///        进场触发：将你墓地中的一张角色牌置于你的牌库底，若你如此做，消灭目标附属。**
    ///
    /// 实现要点：
    ///  ① 隐秘后续句：`Timing = OnSecretDuelEnded`（参与门禁由引擎内建，只扫本次展示牌并豁免生效区判定），
    ///     动作 `MillTopToGraveyard{"1","自己"}`。
    ///  ② 进场触发：目标为场上任意附属（`TargetKind.Attachment`, `NeedsSelection = true`），
    ///     动作链：`MoveToZone{"我方墓地:类别:角色","牌库底","正面","自己"}`（NP51）
    ///     → `Destroy{"目标"}`（`ThenDependent = true`，「若你如此做」：墓地无角色牌时不消灭目标附属）。
    /// </summary>
    public static class BQ081_diaolingshifuguai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ081_diaolingshifuguai", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：+1，在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ081_1_Mill1AfterSecretDuel",
                CardText = "隐秘：+1，在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "1", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "隐秘能力值 +1 由 `.tres` 的 `SecretValue = 1` 提供；仅当本卡作为展示牌参与本次隐秘对抗（含平手）后触发磨 1。",
            });

            // ② 进场触发：将你墓地中的一张角色牌置于你的牌库底，若你如此做，消灭目标附属
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ081_2_EnterGraveCharToDeckBottomThenDestroyAttachment",
                CardText = "进场触发：将你墓地中的一张角色牌置于你的牌库底，若你如此做，消灭目标附属。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "我方墓地:类别:角色", "牌库底", "正面", "自己" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Destroy,
                        Args = new Array<string> { "目标" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "前段为本方墓地选一张角色牌置入牌库底，后段标 `ThenDependent = true`：墓地无角色牌或未完成置底时，不消灭目标附属。",
            });
        }
    }
}
