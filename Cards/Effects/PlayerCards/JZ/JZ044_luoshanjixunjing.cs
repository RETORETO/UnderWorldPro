using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ044 洛杉矶巡警 效果（角色 / 人类·警察，`Cost = 3`，国家机构）。
    /// 卡文：公开 护卫1 只能打出在城市地区。 进场触发：将本地区的目标罪犯角色翻面为暗藏者，然后抓一张牌。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 2 问：**公开** ＋ **护卫1** 都是关键词（`KeywordEffects.Public()` / `Guard(1)`）；
    ///  · 第 3 问：「只能打出在城市地区」＝**打出合法性**，走 `PlayAreaSubCategory = "城市"`
    ///    （判据 `IsLegalPlayAreaTarget`，地区子类别来自地区模板）；
    ///  · 第 4 问：目标＝**本地区**的**罪犯**角色 —— `IsLocalZone = true` ＋
    ///    `Restrictions = [CurrentSubCategory]` / `Param = "罪犯"`（**实例当前类别**，与 JC091 同口径：
    ///    被改写成别的类别的角色就不再是罪犯）。卡文没写"另一个"⇒ `CanTargetSelf = true`；
    ///  · 第 7 问：「…，**然后**抓一张牌」⇒ `Draw` 置 `ThenDependent = true`
    ///    （翻面没做成则不再抓牌）。
    ///
    /// 「翻面为暗藏者」用既有动词 `Latent`：它自带四道守卫（在场 / 已是暗藏者 / `IsFlipBlocked` 锁定标记
    /// 不能翻面 / JC122 类静止规则），失败时 `MarkActionIneffective` ⇒ 正好把卡文的"然后"截断。
    /// </summary>
    public static class JZ044_luoshanjixunjing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ044_luoshanjixunjing", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "JZ044_K_Public";
            data.EffectDataList.Add(pub);

            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "JZ044_K_Guard1";
            data.EffectDataList.Add(guard);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ044_1_EnterLatentCriminalThenDraw",
                CardText = "进场触发：将本地区的目标罪犯角色翻面为暗藏者，然后抓一张牌。",
                Timing = EffectTiming.EnterTrigger,
                // 「只能打出在城市地区」：打出合法性判据（不参与结算）。
                PlayAreaSubCategory = "城市",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,
                    NeedsSelection = true,
                    CanTargetSelf = true,       // 卡文未写"另一个"
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CurrentSubCategory },
                    Param = "罪犯",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Latent },
                    // 卡文"**然后**抓一张牌"：翻面未做成 ⇒ 不抓（从属段）
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1", "自己" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "只能打出在城市地区。进场时把本地区一个**当前类别含『罪犯』**的正脸角色翻面为暗藏者；"
                        + "翻面成功才抓一张牌（带锁定标志而翻不了面的角色 ⇒ 整段不进「然后」）。",
            });
        }
    }
}
