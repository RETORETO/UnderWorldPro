using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP48 ＋ NP51·2026-11-17】两条原语，都在 CQ027 骨根灵主上：
    ///
    ///  · **NP48**「墓地行动，**牺牲三个角色**：将骨根灵主从墓地放置进场」
    ///    —— 既有代价族里「牺牲一个」（`SacrificeCost`）服务不了"牺牲 **N** 个"：
    ///    那个字段的既定语义就是恰好一个，往上加数字会让既有卡静默降级。
    ///    新增 `SacrificeManyCost`（`Count` ＋ 复用 `Detail` 细则）⇒ 候选口径与单牺牲**同源**。
    ///  · **NP51**「将你墓地中的一张**角色牌**置于你的**牌库底**」
    ///    —— `MoveToZone` 的目的区早就支持 `牌库底`，缺的是"对象＝墓地里由你挑一张"这一种写法；
    ///    给 `Args[0]` 加集合短语 `"我方墓地[:筛选]"`，挑选复用 `UnsealToArea` 的同一套通道。
    ///
    /// 反向验证（逐条实测转红后恢复，见工单回执）：
    ///  ① `SacrificeManyCost.Count` 判成 `>=1` ⇒ 只有两个角色的反例红；
    ///  ② 候选只按"场上角色"收、不按控制者筛 ⇒ 敌方角色被牺牲；
    ///  ③ `Count` 不校验"恰好"（放任少选）⇒ 反例红；
    ///  ④ `MoveToZone` 的 `牌库底` 写成 `牌库顶` ⇒ 落点断言红；
    ///  ⑤ 后半段去掉 `ThenDependent` ⇒ "墓地里没有角色牌也生成行尸"红。
    /// </summary>
    public class Np48Np51Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, int cost = 2, int defense = 5,
            string[] subs = null, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static CardInstance InGrave(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToGraveyard(c, playerId);
            return c;
        }

        /// <summary>把该玩家墓地的牌全部挪回牌库顶，让"墓地候选"完全可控。</summary>
        private static void ClearGrave(GameInitializer game, int playerId)
        {
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Graveyard, playerId)))
                game.ZoneManager.MoveToDeckTop(c, playerId, toTop: true);
        }

        /// <summary>场上本方角色数（只数争夺区、控制者＝该玩家、非暗藏）。</summary>
        private static int FieldCharacters(GameInitializer game, int playerId)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, playerId))
                if (c != null && c.ControllerId == playerId && !c.IsCovert
                    && (c.PlayerTemplate?.CategoryFlag & CardCategory.Character) != 0) n++;
            return n;
        }

        // ==================== NP48：牺牲 N 个作为发动代价 ====================

        /// <summary>
        /// 形态锁：CQ027⑤ 必须是「墓地行动」＋「牺牲三个」＋「落点由发动者选地区」。
        /// 三处任一写错这套就红：时机写成普通行动 ⇒ 来源在墓地时不生效；
        /// 代价写成 `SacrificeCost` ⇒ 只牺牲一个；不声明 `NeedsAreaTarget` ⇒ 结算时"推不出落点"静默不进场。
        /// </summary>
        public void TestNp48_Cq027墓地行动形态()
        {
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_5_GraveyardActionSacrificeThree");
            Assert.IsNotNull(e, "CQ027⑤ 必须已落地（NP48）");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "时机＝角色激活");
            Assert.AreEqual(ZoneScope.Graveyard, e.Scope, "生效区＝墓地（「墓地行动」）");
            Assert.AreEqual("行动", e.ActivateWindow, "窗口＝行动（不是快速行动）");
            Assert.IsNotNull(e.SacrificeManyCost, "代价＝牺牲 N 个角色的专用字段");
            Assert.AreEqual(3, e.SacrificeManyCost.Count, "★要牺牲**三个**");
            Assert.IsNull(e.SacrificeCost, "不许拿「牺牲一个」的字段冒充（那会只牺牲 1 个）");
            Assert.IsTrue(e.NeedsAreaTarget, "「放置进场」未指定地区 ⇒ 由发动者选一个争夺区");
        }

        /// <summary>
        /// 正例：三个本方角色 ⇒ 可发动，且**恰好**牺牲三个、骨根灵主真的进场、敌方角色毫发无损。
        /// </summary>
        public void TestNp48_三个角色可发动且恰好牺牲三个()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_5_GraveyardActionSacrificeThree");
            var area = Areas(game)[0];

            ClearGrave(game, 1);
            var source = InGrave(game, tmpl, 1);           // 骨根灵主在墓地
            var a = OnField(game, Probe("T_np48_a"), 1, area);
            var b = OnField(game, Probe("T_np48_b"), 1, area);
            var c = OnField(game, Probe("T_np48_c"), 1, area);
            var enemy = OnField(game, Probe("T_np48_enemy"), 2, area);

            bool ok = game.EffectEngine.ActivateAbility(source, e, null, -1, null, area);
            Assert.IsTrue(ok, "★三个可牺牲角色 ⇒ 应当发动成功");

            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone, "第 1 个被牺牲");
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "第 2 个被牺牲");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "第 3 个被牺牲");
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, "★敌方角色**不能**被当代价（候选按控制者筛）");

            // 代价是**入堆叠之前**付的，效果要等堆叠结算；这里直接结算同一条效果，
            // 验证"从墓地放置进场"这一半（`MoveToZone{自身, 争夺区}` 的落点走这次的目标地区）。
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "前置：结算前骨根灵主还在墓地");
            game.EffectEngine.ResolveEffect(e, source, null, area);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "★骨根灵主已从墓地进场");
            Assert.AreEqual(area, source.ZoneDetailId, "落在本次选定的地区");
        }

        /// <summary>
        /// 反例：只有两个本方角色 ⇒ **不可发动**，而且**什么都没被牺牲**。
        /// 反向验证：把 `Count` 判成 `>=1` ⇒ 这里会发动成功、两张被牺牲 ⇒ 红。
        /// </summary>
        public void TestNp48_两个角色不可发动且无副作用()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_5_GraveyardActionSacrificeThree");
            var area = Areas(game)[0];

            ClearGrave(game, 1);
            var source = InGrave(game, tmpl, 1);
            var a = OnField(game, Probe("T_np48_only_a"), 1, area);
            var b = OnField(game, Probe("T_np48_only_b"), 1, area);

            // ① 门禁（UI 高亮/按钮置灰）也说不可发动，且原因点名"不足"
            bool can = ActivateEligibility.CheckActivateEffect(source, e, game.TurnManager,
                game.PlayerManager, game.CardManager, out string reason, 1);
            Assert.IsFalse(can, "★只有两个角色 ⇒ 门禁必须拒");
            Assert.IsTrue(reason != null && reason.Contains("不足"), $"原因应说「不足」（实际：{reason}）");

            // ② 权威路径同样拒，且桌面零变化
            bool ok = game.EffectEngine.ActivateAbility(source, e, null, -1, null, area);
            Assert.IsFalse(ok, "权威路径也必须拒");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "★一个都不许被牺牲");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "★一个都不许被牺牲");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "骨根灵主还在墓地（没白付代价）");
        }

        /// <summary>
        /// 回包的合法性复检：重复指定同一张、或指定敌方角色 ⇒ 整次发动被拒且不牺牲任何东西。
        /// 反向验证：去掉"重复"判 ⇒ 第一条红（同一张被算成两个名额）。
        /// </summary>
        public void TestNp48_指定候选非法则拒绝()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_5_GraveyardActionSacrificeThree");
            var area = Areas(game)[0];

            ClearGrave(game, 1);
            var source = InGrave(game, tmpl, 1);
            var a = OnField(game, Probe("T_np48_pick_a"), 1, area);
            var b = OnField(game, Probe("T_np48_pick_b"), 1, area);
            var c = OnField(game, Probe("T_np48_pick_c"), 1, area);
            var enemy = OnField(game, Probe("T_np48_pick_enemy"), 2, area);

            // 重复：a、a、b —— 只牺牲得到 2 个死亡，是静默少付
            var dup = new List<string> { a.UID, a.UID, b.UID };
            Assert.IsFalse(game.EffectEngine.ActivateAbility(source, e, null, -1, null, area, null, null, null, null, -1, dup),
                "★重复指定同一张 ⇒ 拒绝发动");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "拒绝时零副作用");

            // 敌方角色不在候选里
            var withEnemy = new List<string> { a.UID, b.UID, enemy.UID };
            Assert.IsFalse(game.EffectEngine.ActivateAbility(source, e, null, -1, null, area, null, null, null, null, -1, withEnemy),
                "★敌方角色不能当代价 ⇒ 拒绝发动");
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, "敌方角色毫发无损");

            // 合法三张 ⇒ 成功（证明前两条不是"恒拒"造成的假绿）
            var good = new List<string> { a.UID, b.UID, c.UID };
            Assert.IsTrue(game.EffectEngine.ActivateAbility(source, e, null, -1, null, area, null, null, null, null, -1, good),
                "三张合法候选 ⇒ 应当成功（否则上面的「拒绝」没有约束力）");
        }

        // ==================== NP51：我方墓地 → 牌库底 ====================

        /// <summary>
        /// 正例：墓地有一张角色牌 ⇒ 它进**牌库底**（索引 = Count-1，不是顶），本地区多一个行尸。
        /// 同时验"落到的是你的牌库"（控制者），不是牌的拥有者。
        /// </summary>
        public void TestNp51_墓地角色牌进牌库底并生成行尸()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_4_PrepareStepGraveCardToDeckBottom");
            var area = Areas(game)[0];
            var source = OnField(game, tmpl, 1, area);

            ClearGrave(game, 1);
            var inGrave = InGrave(game, Probe("T_np51_char", subs: new[] { "行尸" }), 1);
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            int tokensBefore = FieldCharacters(game, 1);

            game.EffectEngine.ResolveEffect(e, source, null, "");

            var deck = game.TurnManager.GetDeckOf(1);
            Assert.AreEqual(deckBefore + 1, deck.Count, "牌进了牌库");
            Assert.AreEqual(inGrave.UID, deck[deck.Count - 1].UID,
                "★落在**牌库底**（末位），不是牌库顶");
            Assert.AreEqual(CardZone.Deck, inGrave.CurrentZone, "卡的所在区＝牌库");
            Assert.AreEqual(tokensBefore + 1, FieldCharacters(game, 1), "★本地区多了一个行尸指示物角色");
        }

        /// <summary>
        /// 反例：墓地里只有**非角色**牌 ⇒ 前半段无候选 ⇒ 后半段**也不生成**（卡文"然后"）。
        /// 反向验证：后半段去掉 `ThenDependent` ⇒ 这里会多一个行尸 ⇒ 红。
        /// </summary>
        public void TestNp51_墓地无角色牌则不生成行尸()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ027_gugenlingzhu");
            var e = Find(tmpl, "CQ027_4_PrepareStepGraveCardToDeckBottom");
            var area = Areas(game)[0];
            var source = OnField(game, tmpl, 1, area);

            ClearGrave(game, 1);
            var sorcery = InGrave(game, Probe("T_np51_sorcery", cat: CardCategory.Sorcery), 1);
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            int tokensBefore = FieldCharacters(game, 1);

            game.EffectEngine.ResolveEffect(e, source, null, "");

            Assert.AreEqual(CardZone.Graveyard, sorcery.CurrentZone, "★非角色牌不被搬走");
            Assert.AreEqual(deckBefore, game.TurnManager.GetDeckOf(1).Count, "牌库张数不变");
            Assert.AreEqual(tokensBefore, FieldCharacters(game, 1),
                "★前半段没生效 ⇒ 后半段也不生成（不凭空多一个行尸）");
        }
    }
}
