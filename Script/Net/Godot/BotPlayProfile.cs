using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【对战自动机 · 路线B】**卡模板 → 打出形态**的纯函数转换（不依赖会话/网络，可单测）。
    ///
    /// 职责边界：只回答"这张牌**本来**长什么样"，一个字都不判规则——
    ///   · 需不需要目标、目标是卡还是地区 → 全部来自卡模板的声明（`TargetRules` / `EffectData.Target`）；
    ///   · 该不该由服务端接管选目标 → 与人类客户端同一个分流口径（多目标槽 / 选择一项 / 玩家目标）；
    ///   · **打出去会不会什么都不发生** → 看效果注册表里有没有"打出结算"（`OnSorceryCast`）条目。
    /// 能不能打、目标合不合法，仍由服务端 `PlayCard` 裁决（投影 + `IntentResult`）。
    ///
    /// 为什么单独成类：这段判定原先塞在 `SmartBotClient.PlayTargetOf` 里，只能靠真会话才跑得到
    /// ⇒ 加一条判据就得靠猜。抽出来后可以拿真 `.tres` 直接断言（见 `BotPlayProfileTests`）。
    /// </summary>
    public static class BotPlayProfile
    {
        /// <summary>
        /// 描述一张手牌"打出时"的形态。`null` ＝拿不到模板/模板无身份，调用方按"不筛"处理（交服务端裁决）。
        ///
        /// 判据来源（与人类客户端 <c>ArenaOl.BeginOnlinePlayCardTargetSelection</c> 的三路分流同源）：
        ///   · 多目标槽 / 选择一项 / 只要玩家目标 ⇒ **服务端接管**，裸打是对的；
        ///   · 事务卡（`CardCategory.Sorcery`）在效果注册表里没有 `OnSorceryCast` ⇒ **打出去什么都不会发生**；
        ///   · 否则按 `TargetRules ∪ OnSorceryCast.Target` 聚合出"要不要目标 / 能不能只填地区"。
        /// </summary>
        public static BotBrain.PlayTargetInfo? Describe(PlayerCardData tmpl)
        {
            if (tmpl == null || string.IsNullOrEmpty(tmpl.UID)) return null;

            // 效果是**懒注入**的：模板刚被 ResourceLoader 读出来时 `EffectDataList` 还是空的，
            // 此时读"有没有 OnSorceryCast"会把所有牌都判成没效果（静默把 Bot 的全部法术废掉）。
            // `EnsureEffects` 是幂等的（`_effectsInjected` 标记），这里直接保证注入再判。
            CardEffectFactory.EnsureEffects(tmpl);

            // ① 服务端会接管"打出前选择"的三种卡：多目标槽（JC133 等）/ 选择一项（事务卡 `Modes`、
            //    JC082 `PlayChoice`）｜与 `PlayerActionService.TryBegin*Online` 的条件逐条对齐。
            if (MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast) != null
                || MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) != null
                || MultiTargetSlots.PlayChoiceEffect(tmpl) != null)
                return new BotBrain.PlayTargetInfo { ServerDriven = true };

            bool isSorcery = (tmpl.CategoryFlag & CardCategory.Sorcery) != 0;
            if (isSorcery && tmpl.CastTargetsAreaOnlyForMass())
                return new BotBrain.PlayTargetInfo { RequiresTarget = true, AreaOnly = true, AllowsArea = true,
                    Side = InferTargetSide(tmpl, isSorcery) };

            // ② 事务卡没有"打出结算"效果 ⇒ 打出＝把一张牌丢进墓地。
            //    典型来源＝卡包尚未实现（只有 `.tres` 卡面文本、没有 `Cards/Effects/...` 构造函数）。
            if (isSorcery && !HasCastEffect(tmpl))
                return new BotBrain.PlayTargetInfo { Effectless = true };

            // ③ 聚合"目标大类"：TargetRules（角色/附属/单卡声明） ∪ 事务卡打出效果的 Target 声明。
            //    事务卡的目标**只写在效果里**（`EffectData.Target`，`TargetRules` 通常为空），
            //    只看 `GetAllowedTargets()` 会把"选择目标地区"的事务卡（XQ033 慈悲 等）判成"无需目标"
            //    ⇒ 要么裸打（目标丢失），要么被"需要目标却无候选"的哨兵整张挡死，两种都不对。
            var kinds = new HashSet<TargetKind>();
            if (tmpl.TargetRules != null)
                foreach (var r in tmpl.TargetRules)
                    if (r != null && r.Kind != TargetKind.None) kinds.Add(r.Kind);
            if (tmpl.GetAllowedTargets() is { } allowed)
                foreach (var k in allowed)
                    if (k != TargetKind.None) kinds.Add(k);
            if (tmpl.EffectDataList != null)
                foreach (var e in tmpl.EffectDataList)
                {
                    if (e == null || e.Timing != EffectTiming.OnSorceryCast || e.Target == null) continue;
                    AddKind(kinds, e.Target.Kind);
                    AddKind(kinds, e.Target.KindAlt);
                    if (e.Target.SpecAlt != null) AddKind(kinds, e.Target.SpecAlt.Kind);
                }

            bool allowsArea = kinds.Contains(TargetKind.Area);
            bool allowsPlayer = kinds.Contains(TargetKind.Player);
            bool hasCardKind = false;
            foreach (var k in kinds)
                if (k != TargetKind.None && k != TargetKind.Area && k != TargetKind.Player) { hasCardKind = true; break; }

            // ④ "只要目标玩家"（JC128 替罪羊）：玩家不是场上节点、`PlayCard` 也没这个参数
            //    ⇒ 服务端按 `PlayerTargetPool` 在打出时锁定 ⇒ 裸打是**唯一**可行方式。
            if (allowsPlayer && !allowsArea && !hasCardKind)
                return new BotBrain.PlayTargetInfo { ServerDriven = true };

            return new BotBrain.PlayTargetInfo
            {
                RequiresTarget = tmpl.GetRequiresTarget(),
                // 目标只可能是地区（角色落点 / "选择目标地区"的事务卡）：Bot 自己把地区填进 Args[1]。
                // 混有卡类目标时不给（让 ① 先按卡目标准，② 再按地区兜底）。
                AreaOnly = allowsArea && !hasCardKind,
                AllowsArea = allowsArea,
                // JZ019 同时需要角色与地区。旧模板也可声明必选角色，不能仅凭结构化筛选开关判断。
                RequiresAreaAndCard = isSorcery && tmpl.EffectDataList.Any(e => e?.Timing == EffectTiming.OnSorceryCast &&
                    e.NeedsAreaTarget && (e.Target?.StructuredFilter == true ||
                        e.Target is { NeedsSelection: true, Kind: TargetKind.Character or TargetKind.Attachment })),
                // 打哪一边：增益 → 本方、去除 → 敌方（见 `InferTargetSide`）。
                Side = InferTargetSide(tmpl, isSorcery),
            };
        }

        /// <summary>
        /// 这张牌的目标该落在**哪一边**（`Own` / `Enemy` / `Any`）。只答阵营，不答"能不能打"。
        ///
        /// 为什么需要（用户 2026-11-06 实测："事务卡的目标不分敌我"）：服务端投影 `PlayTargets` 的
        /// 候选池是**双方**的卡（`LegalityProjection.Build` 的 candidates 不按控制者过滤），
        /// Bot 取第一个候选 ⇒ 光能盾（"为目标角色防止接下来将受到的所有伤害"）被套到**敌方**角色上，
        /// 打出去等于白送一张牌。
        ///
        /// 判据形状照 UWM `engine/response-effect-semantics.mjs`：它用两张**动词集合**表达极性
        /// （`removalEffects`＝对目标有害、`['tap','untap','prevent-damage','grant-…','heal']`＝对目标有益），
        /// 打分时再乘 `sign = enemy ? 1 : -1`（`bot-effect-forecast.mjs:102`）。
        /// 这里只取"集合"这一步：**整条打出效果全是害人的 ⇒ 打敌方；全是帮人的 ⇒ 打本方**。
        ///
        /// 三条纪律：
        ///  ① **卡面自己声明了 `TargetRestriction.Friendly/Enemy` ⇒ 返回 `Any`**。那种卡的合法性判定
        ///     已经只放行该阵营的候选（`IsLegalPlayTarget`），Bot 再筛一遍等于重复劳动，
        ///     且万一动词表判反了会把能打的牌挡死（双保险变成双故障）。
        ///  ② **只认"明确"的动词**。`Tap`/`MoveToZone`/`PlaceCounter`/`CopyCounter`/`Latent` 这类
        ///     对谁有利取决于上下文（横置敌方是干扰、横置自己多半是代价），一律当**中性**、不参与表决；
        ///     害/益两类同时出现也返回 `Any`。宁可维持旧行为（取第一个候选），也不按猜测改写。
        ///  ③ 只有**事务卡**（`OnSorceryCast`）参与。角色/附属的落点是地区，走另一条路；
        ///     多目标槽 / 选择一项的卡在 `Describe` 里已被判成 `ServerDriven`（服务端回环收目标），不到这里。
        /// </summary>
        public static BotBrain.TargetSide InferTargetSide(PlayerCardData tmpl, bool isSorcery)
        {
            if (!isSorcery || tmpl?.EffectDataList == null) return BotBrain.TargetSide.Any;
            if (DeclaresTargetSide(tmpl)) return BotBrain.TargetSide.Any;   // 见纪律 ①

            bool harmful = false, helpful = false;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || e.Timing != EffectTiming.OnSorceryCast) continue;
                CollectVerbPolarity(e.Actions, ref harmful, ref helpful);
            }

            // 只有害人动作 ⇒ 打敌方；只有帮人动作 ⇒ 打本方；都有 / 都没有 ⇒ 不下结论（纪律 ②）。
            if (harmful && !helpful) return BotBrain.TargetSide.Enemy;
            if (helpful && !harmful) return BotBrain.TargetSide.Own;
            return BotBrain.TargetSide.Any;
        }

        internal static BotBrain.TargetSide TargetSideForActions(global::Godot.Collections.Array<EffectAction> actions)
        {
            bool harmful = false, helpful = false;
            CollectVerbPolarity(actions, ref harmful, ref helpful);
            if (harmful && !helpful) return BotBrain.TargetSide.Enemy;
            if (helpful && !harmful) return BotBrain.TargetSide.Own;
            return BotBrain.TargetSide.Any;
        }

        /// <summary>
        /// 【对目标有害】照 UWM `response-effect-semantics.mjs` 的 `removalEffects` 取子集，
        /// 只留本工程已有实现、且"作用于目标即等于削弱它"的动词：
        /// 消灭（`Destroy` / 打掉目标身上的卡 / 按标志数消灭）、伤害、回手、封印、遏制、失去属性、夺取控制权、洗回牌库。
        /// 刻意**不含** `Sacrifice`（本工程里它多是"牺牲自己换效果"的代价）与 `Discard`（弃的是手牌，不是目标卡）。
        /// </summary>
        private static readonly HashSet<ActionVerb> HarmfulVerbs = new HashSet<ActionVerb>
        {
            ActionVerb.Destroy,
            ActionVerb.DestroyOnTarget,
            ActionVerb.DestroyWithMinCounters,
            ActionVerb.DealDamage,
            ActionVerb.Bounce,
            ActionVerb.Seal,
            ActionVerb.Curb,
            ActionVerb.Lose,
            ActionVerb.GainControl,
            ActionVerb.ShuffleIntoDeck,
        };

        /// <summary>
        /// 【对目标有益】＝授予属性/图标/关键字、重置、防止伤害。与 <see cref="HarmfulVerbs"/> 互补，
        /// 同样只取"作用在目标身上一定是好事"的动词（`Untap` 对敌方是负担，但它出现在本工程的
        /// 事务卡里都是重置自家角色，故按有益计）。
        /// </summary>
        private static readonly HashSet<ActionVerb> HelpfulVerbs = new HashSet<ActionVerb>
        {
            ActionVerb.Gain,
            ActionVerb.Untap,
            ActionVerb.PreventDamage,
        };

        private static void CollectVerbPolarity(global::Godot.Collections.Array<EffectAction> actions, ref bool harmful, ref bool helpful)
        {
            if (actions == null) return;
            foreach (var a in actions)
            {
                if (a == null) continue;
                if (HarmfulVerbs.Contains(a.Verb)) { harmful = true; continue; }
                if (HelpfulVerbs.Contains(a.Verb)) helpful = true;
            }
        }

        /// <summary>
        /// 卡面（或其打出效果的目标声明）是否已经写了"本方/敌方"。
        /// 写了的卡由 `IsLegalPlayTarget` 保证候选只剩该阵营 ⇒ Bot 不必再筛（见 `InferTargetSide` 纪律 ①）。
        /// </summary>
        private static bool DeclaresTargetSide(PlayerCardData tmpl)
        {
            if (tmpl.TargetRules != null)
                foreach (var r in tmpl.TargetRules)
                    if (HasSideRestriction(r?.Restrictions)) return true;

            if (tmpl.EffectDataList != null)
                foreach (var e in tmpl.EffectDataList)
                {
                    if (e?.Target == null) continue;
                    if (HasSideRestriction(e.Target.Restrictions)) return true;
                    if (e.Target.SpecAlt != null && HasSideRestriction(e.Target.SpecAlt.Restrictions)) return true;
                }
            return false;
        }

        private static bool HasSideRestriction(global::Godot.Collections.Array<TargetRestriction> restrictions)
        {
            if (restrictions == null) return false;
            foreach (var r in restrictions)
                if (r == TargetRestriction.Friendly || r == TargetRestriction.Enemy) return true;
            return false;
        }

        /// <summary>该模板有没有"打出即结算"的效果（`EffectTiming.OnSorceryCast`）。未实现卡返回 false。</summary>
        private static bool HasCastEffect(PlayerCardData tmpl)
        {
            if (tmpl.EffectDataList == null) return false;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.Timing == EffectTiming.OnSorceryCast) return true;
            return false;
        }

        private static void AddKind(HashSet<TargetKind> set, TargetKind k)
        {
            if (k != TargetKind.None) set.Add(k);
        }
    }
}
