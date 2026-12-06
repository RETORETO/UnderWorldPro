using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH007 拳击手（角色 / 人类·运动员 / 猎魔人 / 费用 1 / 红忠诚 1 / 战力 1 / 防御 1）。
    ///
    /// 卡文：**公开　威名　快速行动1：拳击手获得［黑刀］直到回合结束。**
    ///
    /// 落地十问要点：
    ///  · ①「公开」＝ `KeywordEffects.Public("BH007_1_Public")`（手牌期生效，不可被秘密派遣为暗藏者）；
    ///  · ②「威名」＝ 同时声明无条件持续关键字授予（`BH007_2a_WeiMingKeyword`，供 `HasInherentKeyword`/
    ///    `HasActiveKeyword`/`关键字:威名` 筛选读取）＋ `KeywordEffects.WeiMing()`（`BH007_2b_WeiMing`，
    ///    战斗对抗获胜后在本地区放 1 枚本方势力标志，须未横置、广播窗口去重、非强制；
    ///    `TriggerRegistry` 对 `HasUnconditionalInherentKeyword("威名")` 会跳过运行期合成，不会双触发）；
    ///  · ③「快速行动1：拳击手获得［黑刀］直到回合结束。」＝ `CharacterActivated` ＋ `ActivateWindow = "快速"`
    ///    ＋ `Cost = 1`（不横置、无每回合次数限制）＋ `Gain{"黑刀", "1", "自身"}`（`ApplyGain` 自动双通道写入
    ///    `Icon:黑刀` 与 `Attribute:战斗`，`Duration = "直到回合结束"` 到期自动还原）。
    /// </summary>
    public static class BH007_quanjishou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH007_quanjishou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public("BH007_1_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ②-a 威名（固有关键字声明，供关键字查询/筛选）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH007_2a_WeiMingKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：威名（战斗对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                CardText = "威名",
                FaqNote = "固有威名关键字声明；触发本体由 BH007_2b_WeiMing 承担，`TriggerRegistry` 不重复合成。",
            });

            // ②-b 威名（战斗获胜触发本体）
            var weiMing = KeywordEffects.WeiMing();
            weiMing.EffectId = "BH007_2b_WeiMing";
            data.EffectDataList.Add(weiMing);

            // ③ 快速行动1：拳击手获得［黑刀］直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH007_3_QuickGainBlackBlade",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 1,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑刀", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "直到回合结束",
                CardText = "快速行动1：拳击手获得［黑刀］直到回合结束。",
                FaqNote = "仅需支付 1 点费用（不横置、不限每回合发动次数）；获得 1 个［黑刀］（+1 战力）至回合结束；"
                        + "入堆叠后若本卡离场或翻面（版本变动）则不再授予。",
            });
        }
    }
}
