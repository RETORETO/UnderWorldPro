using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class JcRulingCTests : TestRunner
    {
        private static CardInstance Field(GameInitializer g, string uid, int player = 1, int area = 0)
            => JzWmFixture.Field(g, JzWmFixture.Load(uid.Substring(0, 2), uid), player, area);

        private static CardInstance Attach(GameInitializer g, string uid, int player, CardInstance host = null, int area = 0)
        {
            var card = BtFixture.Hand(g, uid, player);
            if (host == null) g.ZoneManager.AttachAndRegister(card, null, JzWmFixture.Area(g, area));
            else g.ZoneManager.AttachAndRegister(card, host);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, uid);
            return card;
        }

        [Scenario("SCN-JC-DEC12-C03")]
        public void TestJC099_异区附属角色封印与来源状态改变时重判领域()
        {
            var g = BtFixture.Game();
            var ghost = Field(g, "JC099_paihuaideguihun");
            var enemy = Attach(g, "JZ072_daoheshenshetongzi", 2, area: 1);
            var ally = Attach(g, "JZ072_daoheshenshetongzi", 1);
            var plain = Attach(g, "JC120_zhuangyanshengxiang", 2, area: 1);
            Assert.AreEqual(1, enemy.MagicDomains.Count, "未封印不压制");
            var seal = BtFixture.Hand(g, "JC125_wuzhiluren");
            Assert.IsTrue(g.TurnManager.SealCard(seal, enemy), "在敌方地区附属角色上封牌");
            Assert.IsTrue(g.TurnManager.SealCard(BtFixture.Hand(g, "JC125_wuzhiluren"), ally), "本方对照");
            Assert.IsTrue(g.TurnManager.SealCard(BtFixture.Hand(g, "JC125_wuzhiluren"), plain), "非角色对照");
            Assert.AreEqual(0, enemy.MagicDomains.Count, "压制异区敌方正面角色");
            Assert.AreEqual(1, ally.MagicDomains.Count, "本方角色有封牌仍保留领域");
            Assert.AreEqual(1, plain.MagicDomains.Count, "纯附属有封牌仍保留领域");
            ghost.SetTapped(true);
            Assert.AreEqual(1, enemy.MagicDomains.Count, "来源横置后恢复");
            ghost.SetTapped(false);
            Assert.AreEqual(0, enemy.MagicDomains.Count, "来源竖置后再压制");
            g.ZoneManager.MoveToHand(seal, seal.OwnerId);
            Assert.AreEqual(1, enemy.MagicDomains.Count, "解除最后一张封印立即恢复");
        }

        [Scenario("SCN-JC-DEC12-C04")]
        public void TestJC101_空白禁用印刷灵体与禁移动但不抹去能力栏或外部授予()
        {
            var g = BtFixture.Game();
            var guard = Field(g, "JC121_kongmingyushou");
            Assert.AreEqual(CardZone.AreaZone, guard.CurrentZone, "无可结附的其他本方角色");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(guard, g.ZoneManager), "灵体且本方领域更多");
            Assert.IsFalse(g.CardManager.MoveCardToArea(guard, JzWmFixture.Area(g, 1)), "未结附的御守不能移动");
            var spirit = Field(g, "JC110_xianrendelvdi");
            Attach(g, "JC120_zhuangyanshengxiang", 1);
            var abyss = Attach(g, "JC101_zhishishenyuan", 2, guard);
            Assert.IsTrue(guard.TextBlanked, "空白生效");
            Assert.AreEqual(0, guard.MagicDomains.Count, "同时失去领域");
            Assert.AreEqual(2, IconCountRule.CountOnCard(guard, "白刀"), "保留能力栏");
            Assert.IsFalse(DamageRules.IsSpirit(guard), "印刷灵体不得绕过文本空白");
            Assert.IsFalse(DamageRules.IsSpiritPrevention(guard, g.ZoneManager), "不再提供灵体防伤");
            Assert.IsTrue(g.CardManager.MoveCardToArea(guard, JzWmFixture.Area(g, 1)), "空白期间禁移动失效");
            g.ZoneManager.MoveToHand(abyss, 2);
            Assert.IsTrue(DamageRules.IsSpiritPrevention(guard, g.ZoneManager), "解附恢复印刷灵体防伤");
            Assert.IsFalse(g.CardManager.MoveCardToArea(guard, JzWmFixture.Area(g)), "解附恢复禁移动");

            BtFixture.Action(g);
            var wine = BtFixture.Hand(g, "JC106_jiushenmiyi");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, wine.UID, null, spirit.UID), "先用外部效果授予同名灵体");
            JzWmFixture.Settle(g);
            var curse = Attach(g, "JC101_zhishishenyuan", 2, spirit);
            g.EffectEngine.ReapplySuppressions();
            Assert.IsTrue(spirit.TextBlanked, "印刷文本仍空白");
            Assert.IsTrue(DamageRules.IsSpirit(spirit), "同名外部授予应保留");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsFalse(DamageRules.IsSpirit(spirit), "外部灵体到期后不能回读空白的印刷文本");
            spirit.SnapshotKeywordFactsAtDeath();
            g.ZoneManager.MoveToHand(curse, 2);
            Assert.IsTrue(DamageRules.IsSpirit(spirit), "恢复原本的灵体");
            Assert.IsFalse(spirit.HadActiveKeywordAtDeath("灵体"), "恢复不改变空白期间的死亡快照");
        }

        [Scenario("SCN-JC-DEC12-C06")]
        public void TestJC105_结附灵体获得一次白星并跟随资格变化()
        {
            var g = BtFixture.Game();
            var host = Field(g, "JC125_wuzhiluren");
            var guard = Attach(g, "JC121_kongmingyushou", 1, host);
            var enemy = Attach(g, "JC121_kongmingyushou", 2, Field(g, "JC125_wuzhiluren", 2));
            var lord = Field(g, "JC105_emenglingzhu", area: 1);
            Assert.AreEqual(1, IconCountRule.CountOnCard(guard, "白星"), "另一地区的己方结附灵体也获得白星");
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "白星"), "非灵体宿主不获得");
            Assert.AreEqual(0, IconCountRule.CountOnCard(enemy, "白星"), "敌方灵体不获得");
            Assert.AreEqual(0, IconCountRule.CountOnCard(lord, "白星"), "来源自身不获得");
            g.EffectEngine.ReevaluateAuras(1);
            Assert.AreEqual(1, IconCountRule.CountOnCard(guard, "白星"), "重判不累加");
            var curse = Attach(g, "JC101_zhishishenyuan", 2, guard);
            Assert.AreEqual(0, IconCountRule.CountOnCard(guard, "白星"), "空白失去灵体后撤销");
            g.ZoneManager.MoveToHand(curse, 2);
            Assert.AreEqual(1, IconCountRule.CountOnCard(guard, "白星"), "恢复灵体后重新获得一次");
            BtFixture.Action(g);
            var wine = BtFixture.Hand(g, "JC106_jiushenmiyi");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, wine.UID, null, host.UID), "外部授予宿主临时灵体");
            JzWmFixture.Settle(g);
            Assert.IsTrue(DamageRules.IsSpirit(host), "临时灵体已生效");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "白星"), "临时灵体和图标转换到期后不能残留白星");
            g.ZoneManager.MoveToHand(lord, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(guard, "白星"), "来源离场后撤销");
        }

        [Scenario("SCN-JC-DEC12-C14")]
        public void TestJC123_锁定附属角色与暗藏者失星且与失刀并存()
        {
            var g = BtFixture.Game();
            var guard = Attach(g, "JC121_kongmingyushou", 1, Field(g, "JC125_wuzhiluren"));
            Field(g, "JC105_emenglingzhu");
            Attach(g, "XQ030_awalongdaodemiwu", 1, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            var judy = Field(g, "JC123_yinhunzhezhudi");
            var enemy = Attach(g, "JZ072_daoheshenshetongzi", 2, area: 1);
            var plain = Attach(g, "JC120_zhuangyanshengxiang", 2, area: 1);
            Assert.AreEqual(1, IconCountRule.CountOnCard(guard, "白星"), "前置有白星");
            Assert.AreEqual(1, IconCountRule.CountOnCard(enemy, "黑星"), "前置有黑星");
            g.CardManager.AddCounter(guard, "锁定标记");
            g.CardManager.AddCounter(enemy, "锁定标记");
            g.CardManager.AddCounter(plain, "锁定标记");
            Assert.AreEqual(0, IconCountRule.CountOnCard(guard, "白星"), "本方附身角色失去白星");
            Assert.AreEqual(0, IconCountRule.CountOnCard(guard, "白刀"), "失刀与失星同时生效");
            Assert.AreEqual(0, IconCountRule.CountOnCard(enemy, "黑星"), "敌方地区附属角色失去黑星");
            Assert.AreEqual(1, IconCountRule.CountOnCard(plain, "白星"), "纯附属不失星");
            g.CardManager.RemoveCounter(guard, "锁定标记");
            Assert.AreEqual(1, IconCountRule.CountOnCard(guard, "白星"), "解除锁定恢复白星");
            Assert.AreEqual(0, IconCountRule.CountOnCard(guard, "白刀"), "解除锁定不恢复白刀");
            g.CardManager.RemoveCounter(enemy, "锁定标记");
            enemy.SetCovert(true);
            Assert.AreEqual(CardZone.AttachedZone, enemy.CurrentZone, "潜伏后仍在附属区");
            Assert.AreEqual(1, AreaStatsCalculator.ValueOf(enemy, CombatManager.CombatType.Power, g.PlayerManager), "暗藏者基础势力");
            g.CardManager.AddCounter(enemy, "锁定标志");
            Assert.AreEqual(0, AreaStatsCalculator.ValueOf(enemy, CombatManager.CombatType.Power, g.PlayerManager), "被锁定时不提供规则势力");
            g.ZoneManager.MoveToHand(judy, 1);
            Assert.AreEqual(1, AreaStatsCalculator.ValueOf(enemy, CombatManager.CombatType.Power, g.PlayerManager), "来源离场恢复");
        }
    }
}
