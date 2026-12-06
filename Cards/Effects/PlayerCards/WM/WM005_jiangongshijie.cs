using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM005 剑宫使节（角色）。
    ///
    /// 卡文：
    ///   隐秘：在本次隐秘对抗后，若你的资产区具有【黄血】，抓一张牌。
    ///   【暴露】护卫2
    ///   触发：当你赢得一次隐秘对抗时，抓一张牌。
    ///
    /// 本文件承载**关键词段**、**隐秘后续句**与**赢得隐秘对抗触发**：
    ///  · 「隐秘：在本次隐秘对抗后…」是**隐秘能力值的后续句**（卡面没有「+N」⇒ `SecretValue` 为 0），
    ///    落地为一条 `OnSecretDuelEnded` 效果：该时机的参与者门禁**引擎内建**
    ///    （收集侧只扫本次展示牌 `TriggerContext.SecretDuelShown`，并豁免生效区判定），卡侧不写"是否参与"。
    ///  · 「资产区具有【黄血】」＝【黄】**颜色**忠诚 ≥1 **且**【血】**领域**忠诚 ≥1——
    ///    `AssetLoyaltyRule` 的 `;` 段本就是 AND（`颜色:黄,1;领域:血,1`），不另造组合条件。
    ///    ⚠ 不是 `DomainLoyaltyAtLeast`（那只认 5 个魔法领域，颜色要读资产区颜色忠诚）。
    ///
    /// 落地十问要点：
    ///  · 第 6 问（前提）：【暴露】护卫2 ⇒ `PrereqSpec = CouncilMark(暴露)`；标志由
    ///    `CardManager` 增减时触发 `ReevaluatePrereqs`，卡侧不自己刷新。
    ///  · 第 9 问（数值）：护卫走**属性账本**（`Attribute:护卫`），与 `KeywordEffects.Guard()` 同构
    ///    ——横置仍生效，只约束伤害不约束创伤。
    ///  · 「当你赢得一次隐秘对抗时」⇒ `OnSecretDuelWon` ＋ 条件谓词 `WinnerIsSelf`
    ///    （不是"任一隐秘对抗结束"，`OnSecretDuelEnded` 含平局）。
    /// </summary>
    public static class WM005_jiangongshijie_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM005_jiangongshijie", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：在本次隐秘对抗后，若你的资产区具有【黄血】，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM005_1_DrawAfterDuelIfYellowBlood",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄血】，抓一张牌。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    // 【黄血】＝【黄】颜色忠诚 ≥1 **且** 【血】领域忠诚 ≥1：`;` 段即 AND
                    // （与 JZ026 / WM004 同一判据 `AssetLoyaltyRule.Meets`，不另造组合条件）
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:黄,1;领域:血,1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才会触发（`OnSecretDuelEnded` 含平手）；"
                        + "资产区**同时**有【黄】颜色图标与【血】领域图标才抓，缺一不触发。",
            });

            // ② 【暴露】护卫2 —— 本方秘社有【暴露】标志时才成立
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM005_2_GuardIfExposed",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】护卫2",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "护卫", Amount = 2 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【暴露】护卫2",
                FaqNote = "本方秘社有【暴露】标志时获得护卫2；对手分配战斗伤害时须先给本角色分满 2 点。",
            });

            // ② 触发：当你赢得一次隐秘对抗时，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM005_3_DrawOnWinSecretDuel",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AreaZone,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                CardText = "触发：当你赢得一次隐秘对抗时，抓一张牌。",
                FaqNote = "只有『你赢』才抓（`WinnerIsSelf`）；平局不抓。",
            });
        }
    }
}
