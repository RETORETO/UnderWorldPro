using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 剩余条目·2026-12-05】只补"台账单测列只有声明级/为空"的那几格。
    ///
    /// 纪律同 `WmAbilityEvidenceTests`：**真实卡 + 真实入口**，不重复造已有的行为用例；
    /// 每条都写清"哪一句卡文此前只有 `EffectData` 字段断言、没有行为证据"。
    ///
    /// 本批三组：
    ///  ① 条件授予（`【暴露】公开` ×2、`【隐秘】声望`）：声明级只断言 `PrereqSpec` 存在，
    ///    最隐蔽的错法是写成**无条件**——没标志时也生效。这里验"加标志才有、移除即失去、两类标志互不串"。
    ///  ② 结附目标（`结附于本方秘社` ×2）：声明级只断言 `TargetRules`，真正"打出时能不能选敌方秘社"没人验。
    ///  ③ `结附于目标地区`：同上，验任意地区（不限本地区）与落点。
    /// </summary>
    public class WmResidualEvidenceTests : TestRunner
    {
        /// <summary>补齐忠诚：按模板的颜色/领域需求各放一张资产（否则"打不出"会是忠诚不足造成的假绿）。</summary>
        private static void PayLoyalty(GameInitializer game, int pid, PlayerCardData tmpl)
        {
            foreach (var req in tmpl.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, pid, req.Color);
            foreach (var req in tmpl.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, pid, (CardColor)0, req.Domain);
        }

        // ==================== ① 条件授予随秘社标志实时开关 ====================

        /// <summary>
        /// `WM040-1`／`WM060-1`「[前缀] 【暴露】公开」与 `WM048-1`「[前缀] 【隐秘】声望」。
        ///
        /// ⚠ **判据位置不同，不能都放场上**：
        ///  · 「公开」由 `KeywordEffects.Public()` 提供，它是 `Scope=HandZone` 的**手牌期**关键字
        ///    （语义是"这张牌不能作为暗藏者派出"）⇒ 必须在**手牌**里查；放在场上查恒为 false，
        ///    那不是缺陷，是查错了区域（首版就这么红过一次）。
        ///  · 「声望」是 `Scope=AreaZone` 的场上持续授予 ⇒ 放场上查。
        ///
        /// 判别力：把任一 `PrereqSpec` 去掉（改成无条件授予），第一段三个 `IsFalse` 立刻红；
        /// 把两段写成"任一秘社标志即生效"，加【暴露】那步的 WM048 断言会红；
        /// 只授不撤，最后一段会红。
        /// </summary>
        [Scenario("SCN-WM-CONDITIONAL-GRANT-MARK-SWITCH")]
        public void TestWM040_060_048_条件授予随秘社标志实时开关()
        {
            var game = JzWmFixture.Game();
            // 「公开」＝手牌期关键字
            var wm040 = BtFixture.Hand(game, "WM040_xinlishenchaweiyuan");
            var wm060 = BtFixture.Hand(game, "WM060_duoqingdaliya");
            // 「声望」＝场上持续授予
            var wm048 = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM048_lindongzhifengyingdila"), 1, 0);
            game.EffectEngine.ReevaluatePrereqs(1);

            // 前置：没有任何秘社标志 ⇒ 三张都不该获得
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), "前置：无【暴露】");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：无【隐秘】");
            Assert.IsFalse(wm040.HasActiveKeyword("公开"), "WM040-1：无【暴露】⇒ 不得有公开（写成无条件就红在这里）");
            Assert.IsFalse(wm060.HasActiveKeyword("公开"), "WM060-1：无【暴露】⇒ 不得有公开");
            Assert.IsFalse(wm048.HasActiveKeyword("声望"), "WM048-1：无【隐秘】⇒ 不得有声望");

            // 加【暴露】⇒ 两张「公开」生效，WM048 不受影响（标志种类不能串）
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(wm040.HasActiveKeyword("公开"), "WM040-1：有【暴露】⇒ 获得公开");
            Assert.IsTrue(wm060.HasActiveKeyword("公开"), "WM060-1：有【暴露】⇒ 获得公开");
            Assert.IsFalse(wm048.HasActiveKeyword("声望"), "【隐秘】仍未在场 ⇒ WM048 依旧没有声望");

            // 移除【暴露】⇒ 两张立刻失去公开
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(wm040.HasActiveKeyword("公开"), "WM040-1：移除【暴露】⇒ 立即失去公开（实时求值）");
            Assert.IsFalse(wm060.HasActiveKeyword("公开"), "WM060-1：移除【暴露】⇒ 立即失去公开");

            // 加【隐秘】⇒ 声望生效
            // ⚠ 必须在**移除【暴露】之后**再加：【隐秘】与【暴露】按规则**等量抵消**
            //    （`CouncilMarks.Add` 里 `offset = Min(amount, CountOn(opposite))`），
            //    先加暴露再加隐秘会净增 0，看起来像"授予不生效"，其实是标志根本没上去。
            Assert.AreEqual(1, CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1),
                "前置：【隐秘】净 +1（此时秘社上没有【暴露】可抵消）");
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(wm048.HasActiveKeyword("声望"), "WM048-1：有【隐秘】⇒ 获得声望");
            Assert.IsFalse(wm040.HasActiveKeyword("公开"), "WM040/060 只认【暴露】⇒ 有【隐秘】也不给公开");

            // 移除【隐秘】⇒ 声望失去
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(wm048.HasActiveKeyword("声望"), "WM048-1：移除【隐秘】⇒ 立即失去声望");
        }

        // ==================== ② 结附于本方秘社：真实打出只接受本方 ====================

        /// <summary>
        /// `WM055-1`「结附于本方秘社」与 `WM095-1`「传闻 结附于本方秘社」。
        ///
        /// 判别力：把 `TargetRules` 的 `Friendly` 去掉 ⇒ 敌方秘社那一步会变成"能打出"；
        /// 把目标规则整条删掉（空表）⇒ 第一段"能结附本方秘社"立刻红（JC034 踩过这个坑）。
        /// </summary>
        [Scenario("SCN-WM-ATTACH-OWN-COUNCIL-REAL-PLAY")]
        public void TestWM055_095_真实打出只结附本方秘社()
        {
            foreach (string uid in new[] { "WM055_walundingdechucunka", "WM095_wuyediantai" })
            {
                var game = BtFixture.Game();
                var own = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemy = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                Assert.IsNotNull(own, "前置：本方秘社存在");
                Assert.IsNotNull(enemy, "前置：敌方秘社存在");

                // ① 本方秘社：能打出并结附上去
                var card = BtFixture.Hand(game, uid);
                PayLoyalty(game, 1, card.PlayerTemplate);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: own.UID),
                    uid + "：应能结附到**本方**秘社");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, uid + "：结附落地");
                Assert.IsTrue(ReferenceEquals(card.AttachedTo, own), uid + "：宿主就是本方秘社");

                // ② 敌方秘社：非法目标，被拒后仍留手、不入栈
                var rejected = BtFixture.Hand(game, uid);
                PayLoyalty(game, 1, rejected.PlayerTemplate);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                Assert.IsFalse(game.TurnManager.PlayCard(1, rejected.UID, targetCardUid: enemy.UID),
                    uid + "：敌方秘社不是合法目标（卡文写「本方」）");
                Assert.AreEqual(CardZone.Hand, rejected.CurrentZone, uid + "：被拒后仍在手牌");
            }
        }

        // ==================== ③ 结附于目标地区：任意地区，落点＝所选地区 ====================

        /// <summary>
        /// `WM098-1`「[前缀] 结附于目标地区」—— 卡文**没写「本地区」**，所以任意地区都合法。
        ///
        /// 判别力：把 `TargetRules` 写成带 `LocalZone` ⇒ 异地区那一步会被拒，用例红。
        /// </summary>
        [Scenario("SCN-WM098-ATTACH-AREA-REAL-PLAY")]
        public void TestWM098_真实打出结附任意地区()
        {
            var game = BtFixture.Game();
            string far = JzWmFixture.Area(game, 1);
            var card = BtFixture.Hand(game, "WM098_kujing");
            PayLoyalty(game, 1, card.PlayerTemplate);
            game.PlayerManager.GrantTemporaryMana(1, 8);
            BtFixture.Action(game);

            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, far),
                "「结附于目标地区」不限本地区 ⇒ 可结附到另一个地区");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附落地");
            Assert.AreEqual(far, card.ZoneDetailId, "落点＝所选地区");
        }
        // ==================== ④ 非资产：手牌期就不能拿来建立资产 ====================

        /// <summary>
        /// `WM051-1`「[前缀] 非资产」—— 关键字在**手牌期**生效，消费点是 `TurnManager.EstablishAsset`。
        ///
        /// 判别力：把 `Scope` 从 `HandZone` 改成 `AreaZone` ⇒ 手牌里查不到该关键字 ⇒ 建立资产那步会**放行**，用例红。
        /// 对照组用一张普通牌，证明"拒绝"确实来自本卡的【非资产】而不是别的原因。
        /// </summary>
        [Scenario("SCN-WM051-NONASSET-BLOCKS-ESTABLISH")]
        public void TestWM051_非资产手牌期就禁止建立资产()
        {
            var game = BtFixture.Game();
            var card = BtFixture.Hand(game, "WM051_menghuanpaoying");
            BtFixture.Action(game);
            Assert.IsTrue(card.HasActiveKeyword("非资产"), "手牌里就应带【非资产】关键字（Scope=HandZone）");

            Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID),
                "★【非资产】⇒ 不能用于建立资产（第 4.1 步拒绝）");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "被拒后仍留手");

            var normal = BtFixture.Hand(game, "WM085_maoshidezhaohuan");
            Assert.IsFalse(normal.HasActiveKeyword("非资产"), "对照：这张不是【非资产】");
            Assert.IsTrue(game.TurnManager.EstablishAsset(1, normal.UID),
                "对照：普通牌可以建立资产（证明上面的拒绝来自本卡关键字）");
            Assert.AreEqual(CardZone.AssetZone, normal.CurrentZone, "对照：已进资产区");
        }
    }
}
