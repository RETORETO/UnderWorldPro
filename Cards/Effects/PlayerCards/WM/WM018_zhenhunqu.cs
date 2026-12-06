using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM018 镇魂曲（附属 / 结界 / 费用 1 / 【隐秘】+4）。
    ///
    /// 卡文：**隐秘：+4
    ///        结附于本方秘社
    ///        持续：所有墓地中的牌不能成为卡牌或能力的目标，不能在墓地中发动行动和触发能力。
    ///        角色或附属不能从墓地进场。**
    ///
    /// 本批落地：①「隐秘：+4」（数据字段 `SecretValue`，无需脚本）、②「结附于本方秘社」、
    /// ③「墓地全局封锁」。
    ///
    /// 落地要点：
    ///  · 「隐秘：+4」写在 `.tres` 的 `SecretValue = 4`（无条件隐秘值），不重复声明——
    ///    隐秘值走 `SecretDuelRule.Score` 的印刷字段，不是效果声明。
    ///  · 「结附于本方秘社」写进 `TargetRules`（`.tres` 不带目标规则），
    ///    空表 ⇒ 整张卡打不出（JC034 踩过）。
    ///  · ③ 是**全局规则锁**，不是"结附目标附近"的局部规则：墓地没有地区维度，
    ///    所以不能用 `AbilityLockInArea`（那个按地区匹配角色）。声明为
    ///    `Timing = Continuous` ＋ `StaticKind.GraveyardCardsLocked` ＋ `Scope = AttachTarget`，
    ///    四道门禁（目标资格／墓地行动／墓地触发／从墓地进场）共用
    ///    `EffectEngine.IsGraveyardLocked()` 这一个判据。
    ///    ⚠ 必须是 `Continuous`：写 `Static` 不会进 `ActiveDeclarations`，规则静默失效。
    ///  · 「墓地中的牌不能发动触发能力」按**用户 2026-11-30 裁定**只封「牌本来就在墓地」的触发，
    ///    死亡瞬间产生的触发（`OnCardDied`）照常结算——理由见 `StaticKind.GraveyardCardsLocked` 注释。
    /// </summary>
    public static class WM018_zhenhunqu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM018_zhenhunqu", Build);

        private static void Build(PlayerCardData data)
        {
            // ② 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ③ 墓地的三禁：不能成为目标 / 不能在墓地发动行动与触发 / 角色或附属不能从墓地进场
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM018_3_GraveyardLock",
                CardText = "持续：所有墓地中的牌不能成为卡牌或能力的目标，不能在墓地中发动行动和触发能力。"
                         + "角色或附属不能从墓地进场。",
                Timing = EffectTiming.Continuous,          // 登记表类规则：写 Static 会静默失效
                Scope = ZoneScope.AttachTarget,            // 本卡是结附卡：结附在场时才生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "墓地封锁：墓地中的牌不能被指定为目标，不能在墓地发动行动/触发，角色或附属不能从墓地进场",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.GraveyardCardsLocked },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "封锁是**全局**的（不分敌我、不限地区）：双方都不能指定墓地里的牌为目标，"
                        + "双方的墓地行动与墓地触发都被封。死亡瞬间产生的触发不受影响（死亡时点早于「在墓地中」）；"
                        + "但「进入墓地时触发」（转生）属于在墓地中发动 ⇒ 被封。"
                        + "本卡离场或被移除后立即解除（判据实时扫描生效中的持续效果，无残留）。",
            });
        }
    }
}
