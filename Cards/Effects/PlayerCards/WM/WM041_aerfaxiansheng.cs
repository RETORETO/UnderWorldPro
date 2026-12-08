using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM041 阿尔法先生（角色）。
    ///
    /// 卡文：
    ///   领袖
    ///   【暴露】声望
    ///   持续：所有本方公开角色获得声望。所有敌方角色失去声望。
    ///   强制触发：当你打出一张公开角色牌时，在本方秘社上放置一个【暴露】标志，然后抓一张牌。
    ///
    /// 四条全部落地（2026-11-28·D07 把第三条从 ⛔ 转正）：
    ///  · ① 领袖＝`KeywordEffects.Leader()`（含规则级唯一性约束）。
    ///  · ② 【暴露】声望＝`PrereqSpec{CouncilMark,暴露}` ＋ `ContinuousGrants{Keyword 声望}`
    ///    —— 卡文前缀只修饰紧邻的「声望」，不修饰别的段落。
    ///  · ③ 「所有本方**公开**角色获得声望」＝**光环**（`IsAura` ＋ `AuraFilterKeyword="公开"`）。
    ///    「所有**敌方**角色**失去**声望」＝既有通道 `DeniedKeyword="声望"` ＋ `KeywordDenialScope="敌方"`
    ///    （`EffectEngine.IsKeywordDenied` 的 `"敌方"` 分支早已实现，本卡是它的**首个消费者**）。
    ///    ⚠ "失去"不是 `Revoke`（那只能撤销运行期授予，印刷/光环给的声望照旧）；
    ///      压制层同时被 `HasActiveKeyword`（计数、光环筛选）与 `CountRenownCharacters`（声望比较）读取，
    ///      所以敌方既**数不进**声望角色数、也**不会**在势力对抗后放势力标志。
    ///  · ④ 强制触发：打出公开角色牌 ⇒ 秘社放【暴露】＋抓一张（`EventCardMustBePublic` 门禁）。
    ///
    /// ⚠ 源卡自己**不是**公开角色（SubCategories 人类/特工/互联网，无关键词）⇒ 光环不需要
    ///   `AuraIncludesSelf`（缺省 false 即正确口径，与卡文"所有本方**公开**角色"一致）。
    /// </summary>
    public static class WM041_aerfaxiansheng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM041_aerfaxiansheng", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 领袖
            var e1 = KeywordEffects.Leader();
            e1.EffectId = "WM041_1_Leader";
            e1.CardText = "领袖";
            data.EffectDataList.Add(e1);

            // ② 【暴露】声望（前缀只修饰紧邻的「声望」，不修饰别的段落）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM041_2_RenownIfExposed",
                CardText = "【暴露】声望",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 声望是**触发型**关键词：卡侧只声明关键词，触发形态由
                    // `KeywordEffects._triggerTemplates` 的 `{ "声望", Renown() }` 合成
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【暴露】标志时才具有声望；标志消失即失去（不会残留触发）。",
            });

            // ③ 光环：所有本方公开角色获得声望
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM041_3_RenownToOwnPublic",
                CardText = "持续：所有本方公开角色获得声望。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有本方公开角色获得声望",
                IsAura = true,
                AuraKeyByEffect = true,       // 与 ② 的自身授予分开登记，避免同一 UID 的登记表互相覆盖
                AuraRelation = "本方",
                AuraFilterKeyword = "公开",    // 「公开」是**关键词**（不是子类别），判据走 HasActiveKeyword
                AuraIncludesSelf = false,     // 源卡不是公开角色；卡文也没写"包括自己"
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只给**当前具有【公开】关键字**的本方角色（含运行期授予的公开；被「失去公开」压制的不算）；"
                        + "敌方公开角色不给。源卡自己不是公开角色，故不在此列。",
            });

            // ③ 敌方角色失去声望（且不能获得 —— 这是压制层，不是撤销授予）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM041_3b_DenyRenownToEnemies",
                CardText = "持续：所有敌方角色失去声望。",
                Timing = EffectTiming.Continuous,
                DeniedKeyword = "声望",
                KeywordDenialScope = "敌方",   // 「所有**敌方**角色」——按目标与来源的控制者是否相同判
                FaqNote = "压制层：敌方角色即使印刷/被授予了声望也不生效（`CountRenownCharacters` 与光环筛选都读这一层），"
                        + "因此他们既不会在势力对抗后放势力标志，也不算「声望角色」；暗藏者不是角色，不受此条影响。"
                        + "阿尔法先生离场即恢复。",
            });

            // ④ 强制触发：当你打出一张公开角色牌时，在本方秘社上放置一个【暴露】标志，然后抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM041_4_ExposedOnPublicCharacterPlay",
                CardText = "强制触发：当你打出一张公开角色牌时，在本方秘社上放置一个【暴露】标志，然后抓一张牌。",
                Timing = EffectTiming.OnCardPlayed,
                Forced = true,
                // 事件卡门禁（收集期判定，`DeckSearchFilter` 语法：`;`＝AND）
                EventCardRelation = "本方",                       // "**你**打出"
                EventCardFilter = "类别:角色",
                EventCardMustBePublic = true,
                ListenForEffectRevealAsPlay = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        // 对象＝"己方秘社"：走 `IsCouncilSetSubject` 的秘社集合分支，
                        // 落点唯一收口 `CouncilMarks.Add`（含【隐秘】↔【暴露】等量抵消）。
                        // ⚠ 不要写成"自身"——本卡的来源是角色自己，标志要放在秘社上。
                        Args = new Array<string> { "暴露", "1", "己方秘社" },
                    },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "只旁听本方的公开角色牌。普通打出、付费现身和由效果驱动的现身均计算；效果直接置入场独立处理。",
            });
        }
    }
}
