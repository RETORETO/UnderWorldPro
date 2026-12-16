using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-27·规则书批次】五条规则落地的回归：
    ///  ① 13.2.1 防御力 **0 进场即死**（`CardManager.CheckLethalOnEntry`）；
    ///  ② 13.5 / 16.3.12 灵体与光能盾（JC078）**只防普通伤害、不防创伤**；
    ///  ③ 15.6 双方达标且同分 ⇒ **继续游戏**（不再先手胜），任一方再得分立刻判胜；
    ///  ④ 15.6 **需要抓牌而牌库为空**才判负（含"要抓 3 张只有 2 张"的部分失败）；
    ///     双方同时抓牌失败 ⇒ 分数高者胜、同分**平局**（`OnGameOver(0)`）；
    ///     牌库空但没人抓牌**不**判负；
    ///  ⑤ 2.6 / 17.5 独有身份（`UniqueField`）复数裁决：角色 + 附属全部校验、
    ///     同一控制者至多 1 张、超限由该控制者选择并牺牲至剩一个（横置占名额；暗藏不占，翻正后重新计入）。
    /// </summary>
    public class P5VictoryAndUniqueTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        // ==================== 装配辅助 ====================

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 20261027 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());
            return game;
        }

        private static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }

        /// <summary>通用探针：类别/防御/分数/独有身份全部可指定。</summary>
        private static PlayerCardData Probe(string uid, int defense = 1, int score = 0,
            CardCategory cat = CardCategory.Character, string unique = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = cat, Defense = defense, Score = score, UniqueField = unique,
            };
            t._effectsInjected = true;
            return t;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int controllerId, string areaUid)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, controllerId);
            game.ZoneManager.MoveToArea(card, areaUid, controllerId);
            return card;
        }

        [Scenario("SCN-HISTORICAL-UNIQUE-FIELD")]
        public void Test历史独有角色和附属按真实身份每方保留一张()
        {
            var identities = new (string CardId, string Identity)[]
            {
                ("CQ007", "菲碧·π"), ("CQ018", "任秋雨"), ("CQ020", "湖中夫人"),
                ("CQ021", "恭太郎"), ("CQ038", "天之丛云"), ("JC039", "王座会徽记"),
                ("XQ005", "捷列娃"), ("XQ006", "费南迪尔"), ("XQ011", "伊丽莎白"),
                ("XQ013", "焚血之道"), ("XQ015", "爱弗罗德庄园"), ("XQ022", "贝伦·希恩斯"),
                ("XQ030", "阿瓦隆岛的迷雾"), ("XQ031", "莫兰大主教"), ("XQ038", "金特"),
                ("XQ039", "方碑徽记"), ("XQ043", "具现化"), ("XQ051", "凯特琳"),
                ("WM019", "火力压制"), ("JC121", "空鸣御守"),
                ("JZ009", "谢尔盖"), ("JZ010", "伯劳"), ("JZ027", "哈达莎"),
                ("JZ070", "弗朗西斯科"), ("JZ071", "土御门真知子"),
                ("BH002", "玛格丽特"), ("BH019", "阿黛尔"), ("BH022", "提嘉"),
                ("BH023", "雨果·劳伦斯"), ("BH026", "雨果的溯时装置"), ("BH036", "赛伊拉"),
                ("BH042", "威廉夫妇"), ("BH043", "蒂亚戈"), ("BH052", "灰霜"),
                ("BQ007", "塞西莉亚"), ("BQ008", "费南迪尔"), ("BQ017", "星野葵"),
                ("BQ031", "雾羽千军"), ("BQ034", "雾羽弥生"), ("BQ036", "菲尼克斯"),
                ("BQ037", "弗拉德三世"), ("BQ043", "伊森哈德"), ("BQ044", "厄贝尼亚"),
                ("BQ045", "赫卡忒"), ("BQ046", "莫佳娜"), ("BQ052", "伊波·纳契的疯狂词典"),
                ("BQ055", "戴维斯"), ("BQ057", "皮特·冈萨雷斯"), ("BQ072", "卢锡安博士"),
                ("BQ082", "塞巴斯蒂安"), ("BQ085", "三号骸堆"), ("BQ086", "萨迪金"),
                ("BQ087", "赫雀瑟"), ("BQ095", "圣甲虫药业集团总部"), ("BQ096", "妃卓拉"),
                ("BQ098", "达｀克哈"), ("BQ105", "爱娃"), ("BQ106", "若拉·雅罗文"),
                ("BQ107", "佩德罗"), ("CQ001", "裴恩熙"), ("CQ002", "富兰克林"),
                ("CQ005", "马克西姆"), ("CQ006", "麦布女王"), ("CQ009", "依莲娜"),
                ("CQ010", "朱苏德拉"), ("CQ012", "盖罗涅"), ("CQ013", "薇儿丹迪"),
                ("CQ015", "元屠、阿鼻双剑"), ("CQ017", "绍朗中尉"), ("CQ019", "达摩克里斯之剑"),
                ("CQ022", "费卢蒙德抄本"), ("CQ023", "断钢剑"), ("CQ024", "卡门"),
                ("CQ026", "莉芮尔"), ("CQ027", "骨根灵主"), ("CQ029", "拉斯普京"),
                ("CQ030", "刹奇拉"), ("CQ031", "嗜杀怪客"), ("CQ032", "里戈莱托"),
                ("CQ033", "血肉之屋"), ("CQ034", "基森"), ("CQ036", "八"),
                ("CQ037", "尼古拉斯·勒梅"), ("JZ001", "芙瑞雅·迪"), ("JZ002", "西姆斯"),
                ("JZ015", "奥伯龙"), ("JZ016", "泰坦尼亚"), ("JZ018", "冬将军"),
                ("JZ028", "霍瓦特"), ("JZ034", "伊兹帕帕洛特"), ("JZ052", "迈哈穆德"),
                ("JZ053", "舒拉密兹"), ("JZ065", "葛丽特和汉塞尔"), ("JZ066", "海拉忒密沃森"),
                ("TK002", "黄昏界域"), ("WM003", "庙离"), ("WM006", "阿兰斯托曼"),
                ("WM013", "鹫堡"), ("WM015", "雷蒙德·哈米特"), ("WM023", "珍珠"),
                ("WM025", "安哥拉"), ("WM026", "古妮薇尔"), ("WM027", "阴影之道"),
                ("WM028", "曼纽的阴影厅堂"), ("WM034", "乌尔德"), ("WM035", "安东尼·布洛克"),
                ("WM041", "阿尔法"), ("WM048", "英迪拉"), ("WM050", "高文"),
                ("WM055", "瓦伦丁的储存卡"), ("WM058", "钱斯"), ("WM059", "雨夜屠夫"),
                ("WM060", "达莉娅"), ("WM066", "贝拉斯克斯"), ("WM068", "幽明生"),
                ("WM070", "丝琪"), ("WM071", "贝兰丹娜"), ("WM079", "张角"),
                ("WM080", "米娅·格雷"), ("WM093", "帷幕之后"), ("WM094", "临时指挥部"),
                ("XG002", "索菲娅"), ("XG007", "余弦切"), ("XG013", "玛丽·林德博格"),
                ("XG016", "戴森·帕佐"), ("XG018", "欧米伽"), ("XG022", "马图塔"),
                ("XG027", "悍狼"), ("XG030", "乔治·帕佐"), ("XG031", "谜之崔米拉奎亚"),
                ("XG037", "玫之米歇尔"), ("XG038", "高兴"), ("XG046", "星光俱乐部"),
            };
            foreach (var (id, identity) in identities)
            {
                var game = NewGame();
                var template = ChoiceSpecTextSource.LoadByCardId(id);
                Assert.IsNotNull(template, id);
                Assert.AreEqual(identity, template.UniqueField, id);
                if (id == "JZ018")
                {
                    var winter = ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02");
                    Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, winter));
                    Assert.IsTrue(game.EffectEngine.ReplaceCouncil(2, winter));
                    foreach (int player in new[] { 1, 2 })
                    {
                        Assert.IsTrue(game.CardManager.TransformCard(CouncilMarks.GetCouncil(game.ZoneManager, player)));
                        OnField(game, JzWmFixture.Probe($"winter-fairy-{player}", "仙灵"), player, FirstArea(game));
                    }
                }

                CardInstance Place(int controller)
                {
                    if ((template.CategoryFlag & CardCategory.Attachment) == 0)
                        return OnField(game, template, controller, FirstArea(game));
                    var attachment = game.CardManager.CreateCardInstance(template, controller);
                    if (template.TargetRules.Any(r => r.Kind == TargetKind.Area))
                        game.ZoneManager.AttachAndRegister(attachment, null, FirstArea(game));
                    else
                    {
                        var host = id == "JC121" || template.TargetRules.Any(r => r.Kind == TargetKind.Character)
                            ? OnField(game, JzWmFixture.Probe($"unique-host-{controller}", "人类"), controller, FirstArea(game))
                            : CouncilMarks.GetCouncil(game.ZoneManager, controller);
                        // 隔离道途数量上限，确保第二张阴影之道由独有规则处理。
                        if (id == "WM027")
                            attachment.ExternalSubCategoryOverride = (_, sub) => sub == "道途"
                                ? SubCategoryOverride.Removed : SubCategoryOverride.None;
                        game.ZoneManager.AttachAndRegister(attachment, host);
                    }
                    return attachment;
                }

                var first = Place(1);
                var opposing = Place(2);
                if (id == "JC121")
                {
                    Assert.AreEqual(CardZone.AttachedZone, first.CurrentZone);
                    Assert.AreEqual(CardZone.AttachedZone, opposing.CurrentZone);
                    Assert.AreEqual(CardZone.AreaZone, first.AttachedTo.CurrentZone);
                    Assert.AreEqual(CardZone.AreaZone, opposing.AttachedTo.CurrentZone);
                }
                Assert.AreEqual(identity, UniqueRule.UniqueIdentity(first), id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(game.CardManager, 1, identity).SequenceEqual(new[] { first }), id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(game.CardManager, 2, identity).SequenceEqual(new[] { opposing }), id);
                // 这些角色同时具有领袖。压制第一张的领袖，单独验证独有名额。
                if (first.HasActiveKeyword("领袖")) first.SuppressKeyword("领袖", true);
                first.SetTapped(true);
                var duplicate = Place(1);
                // 【2026-11-24·Token 生命周期】指示物（`TK` 段，如 TK002「黄昏界域」）在实际离开其在场区位时
                // **直接消失**（移出游戏，不进墓地、不发"进墓地"类触发），普通角色/附属照常进墓地。
                // 判据唯一实现在 `TokenLifecycleRule`（守门：`JZFeedback20261124Tests.TokenLifecycleTests`）。
                if (TokenLifecycleRule.IsTokenTemplate(template))
                {
                    Assert.AreEqual(CardZone.Exiled, duplicate.CurrentZone, id + "：指示物离场应消失");
                    Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Any(c => c.UID == duplicate.UID),
                        id + "：指示物不应进入墓地");
                }
                else
                {
                    Assert.AreEqual(CardZone.Graveyard, duplicate.CurrentZone, id);
                }
                Assert.IsTrue(UniqueRule.SameIdentityOnField(game.CardManager, 1, identity).SequenceEqual(new[] { first }), id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(game.CardManager, 2, identity).SequenceEqual(new[] { opposing }), id);
            }
        }

        [Scenario("SCN-HISTORICAL-AREA-UNIQUE-FIELD")]
        public void Test历史任务地区的独有字段不计入角色和附属名额()
        {
            var game = NewGame();
            var identities = new (string CardId, string Identity)[]
            {
                ("BH058", "荒郊加油站"), ("BH059", "佩德罗的藏身处"), ("BQ112", "冰封古陵寝"),
                ("BQ114", "冻原哨所"), ("BQ115", "水没镇区"), ("BQ116", "流浪者聚居地"),
            };
            foreach (var (id, identity) in identities)
            {
                var template = ChoiceSpecTextSource.LoadByCardId(id);
                Assert.AreEqual(identity, template.UniqueField, id);
                var instance = game.CardManager.CreateCardInstance(template, 1);
                Assert.IsTrue((instance.EffectiveCategoryFlag & CardCategory.Quest) != 0, id);
                Assert.IsNull(UniqueRule.UniqueIdentity(instance), id);
                Assert.AreEqual(0, UniqueRule.SameIdentityOnField(game.CardManager, 1, identity).Count, id);
            }
        }

        /// <summary>清空某玩家牌库（让下一次抓牌必然失败）。</summary>
        private static void EmptyDeck(GameInitializer game, int playerId)
        {
            if (playerId == 1) game.DeckManager.TakeTopPlayer1(9999);
            else game.DeckManager.TakeTopPlayer2(9999);
        }

        private static int DeckCount(GameInitializer game, int playerId)
            => playerId == 1 ? game.DeckManager.GetPlayer1DeckCount() : game.DeckManager.GetPlayer2DeckCount();

        private static int HandCount(GameInitializer game, int playerId)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, playerId).Count;

        /// <summary>把一张"分数卡"放进某玩家分数区。</summary>
        private static CardInstance PutScore(GameInitializer game, int playerId, int score, string uid)
        {
            var card = game.CardManager.CreateCardInstance(Probe(uid, score: score), playerId);
            game.ZoneManager.MoveToScore(card, playerId);
            return card;
        }

        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        // ==================== ① 防御 0 进场即死（13.2.1）====================

        public void TestRule_防御0进场即死()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var zero = OnField(game, Probe("T_def0", defense: 0), 1, area);
            Assert.AreEqual(CardZone.Graveyard, zero.CurrentZone,
                "防御力 0 不是「不死」：进场即为致命状态 ⇒ 立刻进墓地（13.2.1）");
            Assert.IsTrue(zero.IsDying || zero.CurrentZone == CardZone.Graveyard, "死亡流程已走完");
        }

        public void TestRule_防御1与无防御不受影响()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var one = OnField(game, Probe("T_def1", defense: 1), 1, area);
            var none = OnField(game, Probe("T_defnone", defense: -1), 1, area);

            Assert.AreEqual(CardZone.AreaZone, one.CurrentZone, "防御 1 正常在场");
            Assert.AreEqual(CardZone.AreaZone, none.CurrentZone, "防御 −1（无防御哨兵）不参与死亡判定，正常在场");
        }

        /// <summary>暗藏者翻正时才补判：背面 0 防御不判死，翻正后立刻进墓地。</summary>
        public void TestRule_防御0暗藏者翻正即死()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var card = game.CardManager.CreateCardInstance(Probe("T_def0_covert", defense: 0), 1);
            card.SetCovert(true);
            game.ZoneManager.MoveToArea(card, area, 1);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "暗藏者（背面）不参与死亡判定，仍在争夺区");

            game.CardManager.RevealCard(card);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "翻正后补判 ⇒ 防御 0 立即进墓地");
        }

        // ==================== ② 灵体 / 光能盾不防创伤 ====================

        public void TestRule_灵体防止普通伤害但不防创伤()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var spirit = OnField(game, Load("JC022_yinluxianzi"), 1, area);
            OnField(game, Load("JC016_zhixingbujingrui"), 2, area);   // 对手无领域图标

            Assert.IsTrue(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager), "前置：灵体条件成立");
            // 【2026-11-16 创伤模型改造】不能再用 `spirit.CurrentDefense = 20` 抬高防御：
            // 创伤现在是「创伤标志」，落地会触发 `RebuildAttributeFields` 重算上限（派生值），
            // 直接赋值会被重算冲掉。改走**输入层**（印刷防御覆盖值）——它才是重算的输入。
            spirit.SetPrintedDefenseOverride(20);   // 提高防御，避免判死干扰数值读取

            game.CardManager.DealDamageToInstance(spirit, 3);          // 普通伤害
            Assert.AreEqual(0, spirit.Damage, "普通伤害被灵体完全防止（不落地）");

            game.CardManager.DealDamageToInstance(spirit, 2, isTrauma: true);   // 创伤
            Assert.AreEqual(2, spirit.Trauma, "创伤不是伤害 ⇒ 灵体**不得**防止（13.5 / 16.3.12）");
            Assert.AreEqual(0, spirit.Damage, "创伤只进创伤计数，不进伤害计数");
        }

        [Scenario("SCN-JC-ADMIT-078-PREVENT")]
        public void TestRule_光能盾防止普通伤害但不防创伤()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var warded = OnField(game, Probe("T_shield", defense: 9), 1, area);

            game.EffectEngine.RegisterDamageShield(warded);
            Assert.IsTrue(game.EffectEngine.HasDamageShield(warded), "前置：护盾已登记");

            game.CardManager.DealDamageToInstance(warded, 3);
            Assert.AreEqual(0, warded.Damage, "JC078 光能盾：普通伤害照常被防止");

            game.CardManager.DealDamageToInstance(warded, 2, isTrauma: true);
            Assert.AreEqual(2, warded.Trauma, "「受到的**所有伤害**被防止」不含创伤 ⇒ 创伤照常落地");
            // 【创伤模型改造·2026-11-16】创伤落地＝放置标志 ⇒ 上限随之下降；护盾只管"伤害不落地"，
            // 管不了"上限被削"（创伤把上限压到 0 一样会死，见 `TraumaMarkerTests` ⑥）。
            Assert.AreEqual(7, warded.CurrentDefense, "★2 个创伤标志 ⇒ 上限 9−2＝7（护盾不拦标志）");
        }

        /// <summary>`isTrauma` 交给钩子后，普通伤害的防止行为必须一字不变（回归）。</summary>
        public void TestRule_灵体普通伤害回归()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var spirit = OnField(game, Load("JC022_yinluxianzi"), 1, area);
            OnField(game, Probe("T_sp_foe", defense: 3), 2, area);   // 对手无领域图标

            game.CardManager.DealDamageToInstance(spirit, 1);
            Assert.AreEqual(0, spirit.Damage, "灵体在普通伤害上的防止行为不变");
        }

        // ==================== ③ 双方达标同分 ⇒ 继续游戏 ====================

        public void TestRule_双方达标同分继续游戏()
        {
            var game = NewGame();
            // TurnCount 归 0 ⇒ 分数区移动不再自动触发胜负检查，便于构造"双方同时达标同分"
            game.TurnManager.Reset();

            PutScore(game, 1, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_sc_p1");
            PutScore(game, 2, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_sc_p2");

            int winner = game.PlayerManager.CheckGameOver();
            Assert.AreEqual(0, winner, "双方同时达标且同分 ⇒ 不判胜（15.6：继续游戏）");
            Assert.IsFalse(game.PlayerManager.IsGameOver, "对局继续，不能以「先手胜」收场");
        }

        public void TestRule_同分后一方再得分立刻判胜()
        {
            var game = NewGame();
            game.TurnManager.Reset();

            PutScore(game, 1, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_sc2_p1");
            PutScore(game, 2, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_sc2_p2");
            Assert.AreEqual(0, game.PlayerManager.CheckGameOver(), "前置：同分继续");

            PutScore(game, 1, 1, "T_sc2_p1_extra");   // 玩家1 再得 1 分
            Assert.AreEqual(1, game.PlayerManager.CheckGameOver(), "任一方再得分 ⇒ 立刻判分数高者胜");
            Assert.IsTrue(game.PlayerManager.IsGameOver, "对局立即结束");
        }

        /// <summary>分数区变动（真实自动路径，TurnCount≥1）也会判胜，不依赖手动调用。</summary>
        public void TestRule_分数区变动自动判胜()
        {
            var game = NewGame();
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;

            PutScore(game, 2, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_sc3_p2");
            Assert.AreEqual(2, winner, "卡进分数区 ⇒ 自动检查并判胜（15.5）");
            Assert.IsTrue(game.PlayerManager.IsGameOver, "对局结束");
        }

        // ==================== ④ 抓牌失败判负 ====================

        /// <summary>牌库空但没人抓牌 ⇒ **不**判负（规则是"需要抓牌而无法抓"，不是"牌库空即负"）。</summary>
        public void TestRule_牌库空但无人抓牌不判负()
        {
            var game = NewGame();
            EmptyDeck(game, 1);
            Assert.AreEqual(0, DeckCount(game, 1), "前置：玩家1 牌库已空");

            PutScore(game, 2, 1, "T_draw_noop");   // 一次无关移动（会走 OnPostMove 胜利检查入口）
            Assert.IsFalse(game.PlayerManager.IsGameOver, "牌库空本身不判负，只有抓牌失败才判负");
        }

        public void TestRule_抓牌失败判负()
        {
            var game = NewGame();
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);

            game.TurnManager.DrawCardsForPlayer(1, 1);

            Assert.IsTrue(game.PlayerManager.IsGameOver, "需要抓牌而牌库已空 ⇒ 该玩家立即失败");
            Assert.AreEqual(2, winner, "失败者＝抓牌者本人（玩家1）");
        }

        /// <summary>部分抓牌失败也判负：牌库只剩 2 张却要抓 3 张。</summary>
        public void TestRule_部分抓牌失败判负()
        {
            var game = NewGame();
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);
            // 牌库留 2 张（用真实卡填充，保证 DrawPlayer1 能取到）
            var deck = game.DeckManager.GetDeckPlayer1();
            deck.Add(game.CardManager.CreateCardInstance(Probe("T_partial_a"), 1));
            deck.Add(game.CardManager.CreateCardInstance(Probe("T_partial_b"), 1));
            Assert.AreEqual(2, DeckCount(game, 1), "前置：玩家1 牌库只剩 2 张");

            int handBefore = HandCount(game, 1);
            game.TurnManager.DrawCardsForPlayer(1, 3);

            Assert.IsTrue(game.PlayerManager.IsGameOver, "要抓 3 张只抓到 2 张 ⇒ 第三张抓不到 ⇒ 判负");
            Assert.AreEqual(2, winner, "失败者＝抓牌者（玩家1）");
            Assert.AreEqual(handBefore + 2, HandCount(game, 1), "已抓到的 2 张照常入手，不回收");
        }

        /// <summary>双方同时抓牌且都失败、分数相同 ⇒ 平局（winner = 0）。</summary>
        public void TestRule_双方同时抓牌失败同分平局()
        {
            var game = NewGame();
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);
            EmptyDeck(game, 2);

            game.PlayerManager.BeginDrawBatch();
            game.TurnManager.DrawCardsForPlayer(1, 1);
            game.TurnManager.DrawCardsForPlayer(2, 1);
            game.PlayerManager.EndDrawBatch();

            Assert.IsTrue(game.PlayerManager.IsGameOver, "双方都抓不到牌 ⇒ 对局结束");
            Assert.AreEqual(0, winner, "双方同时失败且同分 ⇒ 平局（winner=0）");
        }

        /// <summary>双方同时抓牌都失败、但一方分数更高 ⇒ 分数高者胜。</summary>
        public void TestRule_双方同时抓牌失败比分胜()
        {
            var game = NewGame();
            game.TurnManager.Reset();                 // 避免放分卡时自动判胜
            PutScore(game, 2, 3, "T_sim_p2");
            game.TurnManager.StartGame();             // 回到已开局（TurnCount=1），抓牌失败才会判负
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);
            EmptyDeck(game, 2);

            game.PlayerManager.BeginDrawBatch();
            game.TurnManager.DrawCardsForPlayer(1, 1);
            game.TurnManager.DrawCardsForPlayer(2, 1);
            game.PlayerManager.EndDrawBatch();

            Assert.AreEqual(2, winner, "双方同时抓牌失败 ⇒ 分数高者（玩家2）获胜");
            Assert.IsTrue(game.PlayerManager.IsGameOver, "对局结束");
        }

        /// <summary>15.6「两者同时触发 ⇒ **分数优先**」：已达标且领先者抓不到牌，仍按分数判该玩家胜。</summary>
        public void TestRule_分数优先于抓牌失败()
        {
            var game = NewGame();
            game.TurnManager.Reset();
            PutScore(game, 1, PlayerManager.VICTORY_SCORE_THRESHOLD, "T_prio_p1");   // 玩家1 达标且领先（8:0）
            game.TurnManager.StartGame();

            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);
            game.TurnManager.DrawCardsForPlayer(1, 1);

            Assert.AreEqual(1, winner, "分数优先：抓牌失败不覆盖已经成立的『达标且高于对手』");
            Assert.IsTrue(game.PlayerManager.IsGameOver, "对局结束");
        }

        /// <summary>批次只影响"是否立刻判定"：单方失败时批次结束照样判负。</summary>
        public void TestRule_批次内单方失败照样判负()
        {
            var game = NewGame();
            int winner = -1;
            game.PlayerManager.OnGameOver += w => winner = w;
            EmptyDeck(game, 1);

            game.PlayerManager.BeginDrawBatch();
            game.TurnManager.DrawCardsForPlayer(1, 1);
            Assert.IsFalse(game.PlayerManager.IsGameOver, "批次内先不判（等另一方也抓完）");
            game.PlayerManager.EndDrawBatch();

            Assert.AreEqual(2, winner, "批次结束 ⇒ 首轮抓牌失败者判负");
        }

        // ==================== ⑤ 独有身份复数裁决 ====================

        public void TestRule_独有_同身份第二张立刻牺牲()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var first = OnField(game, Probe("T_uniq_a", unique: "德莫斯提尼"), 1, area);
            Assert.AreEqual(CardZone.AreaZone, first.CurrentZone, "第一张独有正常在场");

            var second = OnField(game, Probe("T_uniq_b", unique: "德莫斯提尼"), 1, area);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone,
                "同控制者场上同独有身份超限 ⇒ 立刻牺牲（无 UI 兜底牺牲刚进场的那张）");
            Assert.AreEqual(CardZone.AreaZone, first.CurrentZone, "先在场的那张保留");
            Assert.AreEqual(1, UniqueRule.SameIdentityOnField(game.CardManager, 1, "德莫斯提尼").Count,
                "同控制者场上同独有身份至多 1 张");
        }

        public void TestRule_独有_不同身份互不影响()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var a = OnField(game, Probe("T_uniq_c", unique: "德莫斯提尼"), 1, area);
            var b = OnField(game, Probe("T_uniq_d", unique: "克里斯蒂娜"), 1, area);

            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "不同独有身份可以共存（A）");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "不同独有身份可以共存（B）");
        }

        /// <summary>名额**按控制者**分别算：双方各 1 张同身份互不影响（用户 2026-10-27 口径）。</summary>
        public void TestRule_独有_双方各算一张()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var mine = OnField(game, Probe("T_uniq_p1", unique: "德莫斯提尼"), 1, area);
            var theirs = OnField(game, Probe("T_uniq_p2", unique: "德莫斯提尼"), 2, area);

            Assert.AreEqual(CardZone.AreaZone, mine.CurrentZone, "玩家1 的独有在场");
            Assert.AreEqual(CardZone.AreaZone, theirs.CurrentZone, "玩家2 的独有也在场（各控制者各算一张）");
        }

        /// <summary>
        /// 横置 / 暗藏的名额口径（2026-11-01 用户口径，与【领袖】一致）：
        ///  · **横置不让出名额**——身份不会因状态消失；
        ///  · **暗藏（背面朝上）不占名额**——可与人前的同身份独有卡共存，也不出现在牺牲候选；
        ///  · 暗藏者**翻正**后才重新计入 ⇒ `RevealCard` 的落点钩子再次收敛（本用例直接验证）。
        /// </summary>
        public void TestRule_独有_横置占名额而暗藏不占()
        {
            var game = NewGame();
            string area = FirstArea(game);

            // ---- 横置：仍占名额 ----
            var tapped = OnField(game, Probe("T_uniq_tap", unique: "范·弥尔顿"), 1, area);
            tapped.SetTapped(true);

            var second = OnField(game, Probe("T_uniq_tap2", unique: "范·弥尔顿"), 1, area);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "横置不提供词条，但**身份不会消失** ⇒ 仍占名额");

            // ---- 暗藏：不占名额 ----
            var covert = game.CardManager.CreateCardInstance(Probe("T_uniq_cov", unique: "诺恩纳格斯塔"), 1);
            covert.SetCovert(true);
            game.ZoneManager.MoveToArea(covert, area, 1);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "前置：暗藏独有已在场");
            Assert.AreEqual(0, UniqueRule.SameIdentityOnField(game.CardManager, 1, "诺恩纳格斯塔").Count,
                "暗藏者不参与独有名额统计（与 LeaderRule 同口径）");

            var faceUp = OnField(game, Probe("T_uniq_face", unique: "诺恩纳格斯塔"), 1, area);
            Assert.AreEqual(CardZone.AreaZone, faceUp.CurrentZone, "正面同身份独有可以进场（暗藏不挤占名额）");

            var secondFaceUp = OnField(game, Probe("T_uniq_face2", unique: "诺恩纳格斯塔"), 1, area);
            Assert.AreEqual(CardZone.Graveyard, secondFaceUp.CurrentZone,
                "第二张**正面**同身份仍触发牺牲（暗藏的那张没被算进候选）");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏的那张不得被当成牺牲候选");
            Assert.AreEqual(1, UniqueRule.SameIdentityOnField(game.CardManager, 1, "诺恩纳格斯塔").Count,
                "正面独有仍收敛到 1 张");

            // ---- 翻正：重新计入，超限立刻牺牲 ----
            game.CardManager.RevealCard(covert);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone,
                "暗藏者翻正后重新占用名额 ⇒ 与在场同身份独有超限，立刻收敛");
            Assert.AreEqual(CardZone.AreaZone, faceUp.CurrentZone, "先在场的正面独有保留（兜底牺牲刚翻正的那张）");
        }

        /// <summary>附属类独有卡也参与校验（用户 2026-10-27：角色 + 附属全部校验）。</summary>
        public void TestRule_独有_附属同样校验()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var att1 = game.CardManager.CreateCardInstance(
                Probe("T_uniq_att1", defense: -1, cat: CardCategory.Attachment, unique: "索亚之书"), 1);
            game.ZoneManager.MoveToAttachedZone(att1, area, 1);
            Assert.AreEqual(CardZone.AttachedZone, att1.CurrentZone, "第一张附属独有正常结附");

            var att2 = game.CardManager.CreateCardInstance(
                Probe("T_uniq_att2", defense: -1, cat: CardCategory.Attachment, unique: "索亚之书"), 1);
            game.ZoneManager.MoveToAttachedZone(att2, area, 1);

            Assert.AreEqual(CardZone.Graveyard, att2.CurrentZone, "同身份附属独有超限 ⇒ 牺牲剩一个");
            Assert.AreEqual(CardZone.AttachedZone, att1.CurrentZone, "先结附的那张保留");
        }

        /// <summary>非独有卡（`UniqueField` 为空）不受任何影响。</summary>
        public void TestRule_独有_非独有卡不受影响()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var a = OnField(game, Probe("T_plain_u1"), 1, area);
            var b = OnField(game, Probe("T_plain_u2"), 1, area);

            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "非独有角色可复数在场（A）");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "非独有角色可复数在场（B）");
        }
    }
}
