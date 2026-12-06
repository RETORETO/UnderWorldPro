using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM052 隐居（事务卡 / 策略）。
    ///
    /// 卡文：
    ///   隐秘：若本方秘社为隐士，+5
    ///   行动：从你手中展示一张角色牌，然后将其以暗藏者状态置于目标地区。若本方秘社为隐士，预测1。
    ///   [FAQ] 隐居的行动能力可以展示带公开关键词的角色牌。
    ///
    /// 落地十问要点：
    ///  · 「隐秘：**若**…，+5」是**条件式隐秘值**，写在卡数据（`SecretValueConditional` ＋
    ///    `SecretValueCondition="秘社是=隐士"`），**不是效果**——数据侧已就位，本侧不重复声明。
    ///  · 「以暗藏者状态置于目标地区」＝ `PlaceHandCardToArea{"类别:角色","暗藏","目标地区","展示"}`，
    ///    地区靠 `NeedsAreaTarget` 取；**展示**是卡文写明的，必须给（不展示会变成"偷偷放"）。
    ///  · 「若本方秘社为隐士，预测1」是**动作级条件**（`RequirePredicate`），不是整条效果的门禁：
    ///    秘社不是隐士时照样要放卡，只是不预测（写成 `Condition.Predicate` 会让整条不发动）。
    ///  · FAQ：展示**公开**角色牌也合法 ⇒ 筛选串只写 `类别:角色`，不加"非公开"。
    /// </summary>
    public static class WM052_yinju_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM052_yinju", Build);

        private static void Build(PlayerCardData data)
        {
            // 行动：展示手中角色牌 → 暗藏置于目标地区（隐士时额外预测1）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM052_2_PlaceHandCharacterCovert",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceHandCardToArea,
                        Args = new Array<string> { "类别:角色", "暗藏", "目标地区", "展示" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "1" },
                        // 「若本方秘社为隐士」⇒ 动作级条件；预设值取 `EffectValueResolver` 的同一套谓词白名单
                        RequirePredicate = "秘社是",
                        RequireParam = "隐士",
                    },
                },
                Duration = "瞬时",
                FaqNote = "行动：从手中展示一张角色牌（公开角色牌也可以），以暗藏者状态放到目标地区；"
                        + "本方秘社为隐士时再预测 1。",
            });
        }
    }
}
