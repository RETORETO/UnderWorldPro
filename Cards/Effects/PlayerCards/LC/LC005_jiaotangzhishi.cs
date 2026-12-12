using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC005 教堂执事 效果（角色，人类/僧侣，费用 1，防御 1；组织「圣贤」）。
    /// 卡文：公开 声望 进场触发：若你的资产区具有【圣】，则在本地区的另一个目标角色上放置一个+1防御力标志。
    ///
    /// 卡文在印刷时**没有写时机词**（既没有"进场触发"，也没有"持续"/"行动"）。用户 2026-11-07 拍板：
    /// **时机＝进场触发**（"LC005 正确，原语可扩"）。故本实现按 `EnterTrigger` 落。
    ///
    /// 实现：
    ///  · 「若你的资产区具有【圣】」＝ `Condition.Predicate = "DomainLoyaltyAtLeast"` ＋ `Param = "圣,1"`
    ///    （本轮新增的参数化谓词：控制者资产区神圣领域忠诚 ≥ 1；数据源与持续前提
    ///    `PrereqKind.DomainLoyalty` 同为 `PlayerManager.GetDomainLoyalty`）。
    ///    ⚠ 门禁写在 `Condition` 上会**在收集阶段**（`TriggerRegistry` 470 行）就拦下 ⇒ 不满足时
    ///    既不进堆叠、也不弹目标选择窗（不会出现"选了目标却白选"）。
    ///  · 「本地区的**另一个**目标角色」＝ `Character` ＋ `IsLocalZone=true` ＋ `CanTargetSelf=false`；
    ///    **不限敌我**——卡文没写"本方"（判据：目标筛选默认不限制）。
    ///  · 「放置一个+1防御力标志」＝ `PlaceCounter{防御力标志, 1, 目标}`（**真标志/指示物**）。
    ///    **2026-11-09 用户裁定（口径变更）**：「放置一个 +1 防御标志，这个标志提供 +1 防御
    ///    ——**不按直接 +1 防御处理，因为标志本身可以和其他效果互动**」。
    ///    此前用 `Gain{"防御",1}`（7c 账本的永久属性）只是"结果等价"，但**不可互动**：
    ///    ① 移除标志（`RemoveCounter`）、搬运标志（`MoveAllCounters`）类效果拿它没办法；
    ///    ② 卡面标志区看不到个数；③ "每有一个标志就…"类持续效果数不到它。
    ///    现改为 `Counters["防御力标志"]` ＋ `CardInstance.RebuildAttributeFields` 末尾加算
    ///    （每个标志 +1 防御力，属性与标志**分开累计**可叠加）；`CardManager.AddCounter/RemoveCounter`
    ///    在该标志变动后立即重算 ⇒ 卡面/死亡判定/承伤判据同步。
    ///    缺省 0 ⇒ 全库其余卡行为逐字不变（"加"不是"改"）。
    /// </summary>
    public static class LC005_jiaotangzhishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC005_jiaotangzhishi", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "LC005_0_Public";
            data.EffectDataList.Add(pub);
            var keyword = KeywordEffects.RenownKeyword();
            keyword.EffectId = "LC005_0_RenownKeyword";
            data.EffectDataList.Add(keyword);
            var renown = KeywordEffects.Renown();
            renown.EffectId = "LC005_0_Renown";
            data.EffectDataList.Add(renown);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC005_1_GrantDefenseMarkIfDivineLoyalty",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                  // 卡文只写"若…则…"、没有"强制/必须" ⇒ 可放弃（十问 §三-3）
                Condition = new EffectCondition
                {
                    Predicate = "DomainLoyaltyAtLeast",
                    PredicateAtTriggerOnly = true,
                    Param = "圣,1",             // 「资产区具有【圣】」＝神圣领域忠诚 ≥ 1
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,         // "本地区"
                    NeedsSelection = true,
                    CanTargetSelf = false,      // "另一个"
                    // 不限敌我：卡文没写"本方"
                },
                Actions = new Array<EffectAction>
                {
                    // 真标志（指示物）：每个提供 +1 防御力，可被"移除/搬运标志"类效果单独取走
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { CardInstance.DefenseMarkCounter, "1", "目标" },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：若你的资产区具有【圣】，则在本地区的另一个目标角色上放置一个+1防御力标志。",
                FaqNote = "进场触发（用户 2026-11-07 拍板）：资产区神圣领域忠诚 ≥ 1 时，给本地区另一个目标角色放置一个"
                        + "「防御力标志」（每个 +1 防御力，可叠加；能与其他「标志」类效果互动）。不限敌我——卡文没写『本方』。",
            });
        }
    }
}
