using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【对战自动机 · 路线B】**卡模板 → 打出形态**（`BotPlayProfile`）的判据测试。
    ///
    /// 为什么值得单独测：这几条判据直接决定"Bot 会不会白烧一张牌"，而它们全都是
    /// **读卡模板**得到的结论 —— 模板改一个字段（`CategoryFlag` / `TargetRules` / 效果 `Timing`），
    /// 答案就变。纯逻辑的 `BotBrainTests` 只能证明"拿到这个结论后会怎么决策"，
    /// 证明不了"结论本身对不对"，所以这一层拿**真 `.tres`** 断言。
    ///
    /// 覆盖三条：
    ///  ① 事务卡没有 `OnSorceryCast` 效果 ⇒ `Effectless`（打出去什么都不会发生）；
    ///  ② "选择目标地区"的事务卡 ⇒ `AreaOnly`（地区得填进 `Args[1]`，`TargetRules` 里是查不到的）；
    ///  ③ 角色即使没有已实现效果也 **不是** 废牌（它有身板/图标，能落地区）。
    /// </summary>
    public class BotPlayProfileTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        private static PlayerCardData Load(string path)
        {
            Cards.Effects.AllEffects.RegisterAll();      // 幂等：保证效果构建器查表非空
            var tmpl = global::Godot.ResourceLoader.Load<PlayerCardData>(path);
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>
        /// **没有效果构建器的事务卡 ⇒ Effectless**。
        /// 用合成模板（不存在的 UID ＋ 空效果表）表达，避免依赖"某张真卡还没实现"这种会过期的状态。
        /// </summary>
        public void TestSorceryWithoutCastEffectIsEffectless()
        {
            var tmpl = new PlayerCardData
            {
                UID = "probe_no_effect_sorcery",
                CardName = "探针·空事务",
                Cost = 1,
                CategoryFlag = CardCategory.Sorcery,
            };

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue, "有 UID 的模板必须给出形态");
            Assert.IsTrue(info.Value.Effectless,
                "没有任何打出结算效果 ⇒ 打出去只有\"白烧一张牌\"（用户实测：会打出完全没效果的事务卡）");
        }

        /// <summary>
        /// 同上但给上效果（一条 `OnSorceryCast`）⇒ 不再是废牌。
        /// 与上一条成对，证明判的是"有没有效果"，不是"是不是事务卡"。
        /// </summary>
        public void TestSorceryWithCastEffectIsPlayable()
        {
            var tmpl = new PlayerCardData
            {
                UID = "probe_with_effect_sorcery",
                CardName = "探针·有效事务",
                Cost = 1,
                CategoryFlag = CardCategory.Sorcery,
            };
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "probe_cast",
                Timing = EffectTiming.OnSorceryCast,
            });
            // 探针卡没有注册构建器，`EnsureEffects` 会按注册表**重建**（把这里手填的效果清掉）。
            // 置注入标记即"已注入"，让它原样保留 —— 这正是真实模板走到 Bot 手里时的状态。
            tmpl._effectsInjected = true;

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsFalse(info.Value.Effectless, "有打出结算效果就不是废牌");
        }

        /// <summary>
        /// **角色没有已实现效果也不是废牌**：它有调查/战力图标、能落地区、能挡伤害。
        /// 判据必须按类别收窄在"事务卡"上，否则会把整手角色也当成废牌烧掉。
        /// </summary>
        public void TestCharacterWithoutEffectIsNotEffectless()
        {
            var tmpl = new PlayerCardData
            {
                UID = "probe_vanilla_character",
                CardName = "探针·白板角色",
                Cost = 2,
                CategoryFlag = CardCategory.Character,
                Defense = 2,
            };

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsFalse(info.Value.Effectless, "角色即使没有效果也有身板，永远不是废牌");
        }

        /// <summary>
        /// 真卡：JC078 光能盾 = "为目标角色防止伤害" ⇒ 需要目标（且目标是**卡**，不是地区，也不是废牌）。
        /// </summary>
        public void TestRealCardPreventDamageNeedsCardTarget()
        {
            var tmpl = Load(JcDir + "JC078_guangnengdun.tres");
            Assert.IsTrue(tmpl != null, "光能盾模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsFalse(info.Value.Effectless, "光能盾有 PreventDamage 实现");
            Assert.IsTrue(info.Value.RequiresTarget, "卡文\"为目标角色\" ⇒ 必须带目标");
            Assert.IsFalse(info.Value.AreaOnly, "目标是**角色**（卡），不是地区");
        }

        /// <summary>
        /// 真卡：XQ033 慈悲 = "选择目标地区，把该地区上的…角色洗回牌库"
        /// ⇒ 目标只可能是**地区**，且地区声明写在 `EffectData.Target` 里（`TargetRules` 是空的）。
        ///
        /// 这条正是旧判据的漏洞：只看 `GetAllowedTargets()` 会判成"无需目标"⇒ 裸打（目标丢失），
        /// 或者被"需要目标却无候选"的哨兵整张挡死（永远打不出去）。两种都不对。
        /// </summary>
        public void TestRealCardAreaSorceryIsAreaOnly()
        {
            var tmpl = Load(XqDir + "XQ033_cibei.tres");
            Assert.IsTrue(tmpl != null, "慈悲模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsFalse(info.Value.Effectless, "慈悲有实现");
            Assert.IsTrue(info.Value.RequiresTarget, "必须先选一个地区");
            Assert.IsTrue(info.Value.AreaOnly, "目标只可能是地区 ⇒ Bot 自己把地区填进 Args[1]");
        }

        /// <summary>
        /// 服务端接管的卡（JC133 操控死尸：多目标槽）必须判成 `ServerDriven`，
        /// 不能被后面的"需要目标 ⇒ 不许裸打"误挡 —— 这类卡的裸打才是正确出牌方式。
        /// </summary>
        public void TestRealCardMultiTargetIsServerDriven()
        {
            var tmpl = Load(JcDir + "JC133_caokongsishi.tres");
            Assert.IsTrue(tmpl != null, "操控死尸模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.ServerDriven, "多目标槽 ⇒ 服务端接管选目标，Bot 裸打");
        }

        /// <summary>
        /// 拿不到身份（无模板 / 空 UID）时返回 null ⇒ 调用方"不筛"，交服务端裁决。
        /// 这条兜住"模板没加载好就把 Bot 全部法术判成废牌"的整类事故。
        /// </summary>
        public void TestMissingTemplateYieldsNoVerdict()
        {
            Assert.IsFalse(BotPlayProfile.Describe(null).HasValue, "无模板 ⇒ 不下结论");
            Assert.IsFalse(BotPlayProfile.Describe(new PlayerCardData { UID = "" }).HasValue,
                "空 UID（空骨架卡）⇒ 同样不下结论");
        }

        // ==================== 目标阵营（本方 / 敌方）====================
        //
        // 用户实测（2026-11-06）："事务卡的目标不分敌我" —— 光能盾被套到敌方角色上。
        // 判据＝效果动词的极性（照 UWM `response-effect-semantics.mjs` 的 `removalEffects` 集合），
        // 只有"整条打出效果全是害人 / 全是帮人"才给结论，其余一律 `Any`（维持旧行为）。

        /// <summary>光能盾 "为目标角色防止接下来将受到的所有伤害" ⇒ **帮人** ⇒ 只能打本方。</summary>
        public void TestRealCardPreventDamageIsOwnSide()
        {
            var tmpl = Load(JcDir + "JC078_guangnengdun.tres");
            Assert.IsTrue(tmpl != null, "光能盾模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Own,
                "防止伤害是增益 ⇒ 只能套本方角色（用户实测就是这张被套给了敌方）");
        }

        /// <summary>灵能激发 "+1 防御力和［黑刀］" ⇒ 增益 ⇒ 本方。</summary>
        public void TestRealCardBuffIsOwnSide()
        {
            var tmpl = Load(JcDir + "JC008_lingnengjifa.tres");
            Assert.IsTrue(tmpl != null, "灵能激发模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Own, "授予属性/关键字 ⇒ 本方");
        }

        /// <summary>谋杀 "消灭目标…角色" ⇒ 去除 ⇒ 敌方。</summary>
        public void TestRealCardRemovalIsEnemySide()
        {
            var tmpl = Load(JcDir + "JC091_mousha.tres");
            Assert.IsTrue(tmpl != null, "谋杀模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Enemy,
                "消灭是去除 ⇒ 只能打敌方（套自家角色是纯亏损）");
        }

        /// <summary>
        /// 中性动词（力场束缚 = "横置目标角色"）**不下结论** ⇒ `Any`，保持旧行为。
        /// 横置敌方是干扰、横置自家是代价，两种都成立 ⇒ 不能按猜测改写 Bot 行为。
        /// </summary>
        public void TestRealCardNeutralVerbStaysAnySide()
        {
            var tmpl = Load(XqDir + "XQ003_lichangshufu.tres");
            Assert.IsTrue(tmpl != null, "力场束缚模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Any, "中性动词（横置）不参与表决");
        }

        /// <summary>
        /// 卡面自己写了 `TargetRestriction.Enemy`（操控心智"获得目标敌方角色的控制权"）⇒ 返回 `Any`：
        /// 合法性判定已经只放行敌方候选，Bot 再筛一遍是重复劳动，判反了还会把能打的牌挡死。
        /// 注：`GainControl` 本身属"害人"动词，若不看声明也会得出 Enemy —— 用这条做区分。
        /// </summary>
        public void TestDeclaredSideIsLeftToProjection()
        {
            var tmpl = Load(JcDir + "JC129_caokongxinzhi.tres");
            Assert.IsTrue(tmpl != null, "操控心智模板必须能加载");

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Any,
                "卡面已声明敌方 ⇒ 候选由投影过滤，Bot 不再叠加第二道阵营筛选");
        }

        /// <summary>
        /// 害/益两类动词同时出现 ⇒ `Any`（不猜）。
        /// 用合成模板表达，避免依赖"某张真卡恰好同时有这两类效果"这种会过期的状态。
        /// </summary>
        public void TestMixedPolarityStaysAnySide()
        {
            var tmpl = new PlayerCardData
            {
                UID = "probe_mixed_polarity_sorcery",
                CardName = "探针·又打又补",
                Cost = 1,
                CategoryFlag = CardCategory.Sorcery,
            };
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "probe_destroy",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
            });
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "probe_gain",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain },
                },
            });
            tmpl._effectsInjected = true;   // 合成模板：别让 EnsureEffects 按注册表重建（会清掉手填效果）

            var info = BotPlayProfile.Describe(tmpl);
            Assert.IsTrue(info.HasValue);
            Assert.IsTrue(info.Value.Side == BotBrain.TargetSide.Any,
                "同时有害人/帮人动作 ⇒ 说不清打哪边，维持旧行为");
        }
    }
}
