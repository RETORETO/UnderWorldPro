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
    ///    地区靠 `NeedsAreaTarget` 取，手牌在宣告时私下选择。进入堆叠后，结算时展示并置入。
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
                        Args = new Array<string> { "类别:角色", "暗藏", "目标地区", "展示", "", "宣告时选择" },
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
                FaqNote = "宣告时确定目标地区与要展示的角色牌（可以选公开角色）；放弃选择则不发动。结算时展示所选手牌并暗藏置入；"
                        + "本方秘社为隐士时再预测 1。",
            });
        }
    }
}
