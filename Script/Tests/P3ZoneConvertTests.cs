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
    /// 【P3·G 区域转换】`ActionVerb.MoveToZone{对象, 目的区, 朝向}`：
    ///  · 对象：`自身`（缺省）/`目标`/`牌库顶`（来源控制者牌库顶一张）；
    ///  · 目的区：`资产区`（缺省）/`争夺区`/`手牌`/`牌库底`；
    ///  · 进入资产区即按**区域**被视作资产（`MapInstanceToTargetKind` 按区域映射；`GetAvailableMana` 亦按资产区未横置卡数计）。
    /// 覆盖卡：**JC126 产业扩张**（牌库顶 → 你的资产区）、**JC120 庄严圣像**（赢取本地区时自身 → 资产区）。
    /// </summary>
    public class P3ZoneConvertTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 163 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ⓪ 2026-10-29：封印/免费打出的版本号锁定 ====================

        /// <summary>
        /// 【用户口径·JC109】效果把**牌库的牌封印到自身身上**：自身版本号变动（离场/翻面/换控制者）⇒ 不结算。
        /// 结构断言：`JC109_1_EndStepSealSpirit` 必须声明 `RequireSourceVersionUnchanged`。
        /// </summary>
        public void TestJC109_封印到自身的来源版本闸()
        {
            // 【用户口径】"把卡封印/移动到自身"类效果：自身版本号变动 ⇒ 不结算。JC109 / JC009 / JC066 同一口径。
            foreach (var (file, effectId, label) in new (string, string, string)[]
            {
                ("JC109_chenlundebadelei", "JC109_1_EndStepSealSpirit", "JC109 回合结束从牌库封印到自身"),
                ("JC009_yuandongliuhaokeyansuo", "JC009_1_SealTargetThenCurb", "JC009 进场把目标卡封印到自身"),
                ("JC066_fengmopingselinna", "JC066_1_SealTarget", "JC066 进场把目标卡封印到自身"),
            })
            {
                var tmpl = Load(file);
                Assert.IsNotNull(tmpl, label + "：模板应可加载");
                var e = FindEffect(tmpl, effectId);
                Assert.IsNotNull(e, label + "：效果应存在（" + effectId + "）");
                Assert.IsTrue(e.RequireSourceVersionUnchanged,
                    label + "：必须校验来源（自身）版本号——自身状态一变，该效果不得结算");
            }
        }
        /// 【用户口径·JC119】免费打出锁定的是"封印卡**回到手牌后**的版本号"：
        /// 执行时版本号已变（被弃/被移动/翻面…）⇒ 效果丢失，不打出、不入堆叠。
        /// </summary>
        public void TestJC119_免费打出锁定回手版本号()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Probe("TS_jc119_hand"), 1);
            game.ZoneManager.MoveToHand(card, 1);
            int v0 = card.VersionId;

            game.TurnManager.EnqueueFreePlay(1, card.UID, v0);
            card.BumpVersion();                          // 回手之后版本号变动

            game.TurnManager.ProcessQueuedFreePlays();

            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "版本号变动 ⇒ 免费打出丢失：牌留在手牌");
            Assert.IsTrue(game.StackManager.IsEmpty, "不得入堆叠");
        }

        // ==================== ① 结构 ====================

        public void TestZoneConvert_结构()
        {
            var ct = Load("JC126_chanyekuozhang");
            Assert.IsNotNull(ct, "JC126 模板应可加载");
            var e126 = FindEffect(ct, "JC126_1_DeckTopToAsset");
            Assert.IsNotNull(e126, "JC126 应有『牌库顶 → 资产区』效果");
            Assert.AreEqual(ActionVerb.MoveToZone, e126.Actions[0].Verb, "动作＝MoveToZone");
            Assert.AreEqual("牌库顶", e126.Actions[0].Args[0], "对象＝牌库顶");
            Assert.AreEqual("资产区", e126.Actions[0].Args[1], "目的区＝资产区");
            Assert.AreEqual("正面", e126.Actions[0].Args[2], "朝向＝正面");

            var statue = Load("JC120_zhuangyanshengxiang");
            Assert.IsNotNull(statue, "JC120 模板应可加载");
            Assert.AreEqual(TargetKind.Area, statue.TargetRules[0].Kind, "打出目标＝地区（结附于目标地区）");
            var e120 = FindEffect(statue, "JC120_A_WinAreaToAsset");
            Assert.IsNotNull(e120, "JC120 应有『赢取本地区 → 资产区』触发效果");
            // 【2026-10-21 用户口径（最终）】本效果是**触发**（`OnAreaWon`：赢取触发进流程 → 弹窗 → 结算触发 →
            // 后续赢取地区流程）；"兜底去处替代(K3)"已删除 ⇒ 落地只靠触发动作 `MoveToZone{自身,资产区}`。
            Assert.AreEqual(EffectTiming.OnAreaWon, e120.Timing, "时机＝赢取地区触发（OnAreaWon）");
            Assert.AreEqual("WinnerIsSelfInSameArea", e120.Condition.Predicate, "条件＝本方赢取本卡所在地区");
            Assert.IsTrue(e120.RequireSourceVersionUnchanged, "结算前校验来源卡版本号");
            Assert.AreEqual(ActionVerb.MoveToZone, e120.Actions[0].Verb, "落地动作＝MoveToZone");
            Assert.AreEqual("自身", e120.Actions[0].Args[0], "落地对象＝自身");
            Assert.AreEqual("资产区", e120.Actions[0].Args[1], "落地目的区＝资产区");
        }

        // ==================== ② JC126：牌库顶 → 资产区（并可作为费用来源） ====================

        [Scenario("SCN-JC126-ASSET")]
        public void TestZoneConvert_JC126牌库顶进资产区()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC126_chanyekuozhang"), 1);

            // 直接结算效果（不经打出，聚焦"区域转换"本身）
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(deckBefore > 0, "前置：牌库非空");
            var topCard = game.TurnManager.GetDeckOf(1)[0];

            var e = FindEffect(card.PlayerTemplate, "JC126_1_DeckTopToAsset");
            EffectEngine.Instance.ResolveEffect(e, card, null, "");

            Assert.AreEqual(deckBefore - 1, game.TurnManager.GetDeckOf(1).Count, "牌库顶那张牌已移出牌库");
            Assert.AreEqual(CardZone.AssetZone, topCard.CurrentZone, "该牌进入资产区");
            Assert.AreEqual(1, topCard.ControllerId, "归来源控制者（玩家1）");
            Assert.IsFalse(topCard.IsCovert, "正面置入（不翻面）");
            // 进入资产区即可作为费用来源 → 可用费用 +1
            Assert.AreEqual(manaBefore + 1, game.PlayerManager.GetAvailableMana(1), "新资产可作为费用来源（可用费用 +1）");
            // 按区域映射为"资产"大类
            Assert.AreEqual(TargetKind.Asset, CardManager.MapInstanceToTargetKind(topCard), "进入资产区后按区域映射为『资产』");
        }

        /// <summary>牌库为空时：无事发生（不崩、不产生幽灵卡）。</summary>
        public void TestZoneConvert_牌库为空则无事发生()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC126_chanyekuozhang"), 1);

            // 抽干玩家1 牌库
            int guard = 0;
            while (game.TurnManager.GetDeckOf(1).Count > 0 && guard++ < 300)
                game.TurnManager.DrawCardsForPlayer(2, 1);   // 用玩家2 抓牌不消耗玩家1 牌库 → 改为直接移出
            foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(1)))
                game.TurnManager.RemoveCardFromDeckOf(1, c);
            Assert.AreEqual(0, game.TurnManager.GetDeckOf(1).Count, "前置：玩家1 牌库已空");

            int assetsBefore = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count;
            var e = FindEffect(card.PlayerTemplate, "JC126_1_DeckTopToAsset");
            EffectEngine.Instance.ResolveEffect(e, card, null, "");

            Assert.AreEqual(assetsBefore, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count, "牌库为空 → 资产区无变化");
        }

        // ==================== ③ JC120：赢取触发**先结算**，之后才走赢取地区流程 ====================
        // 用户口径（2026-10-21）：赢取触发进入流程 → 马上弹窗 → 结算触发 → 后续赢取地区流程。
        // 本用例锁定第1步的时序：赢取条目先入栈（堆叠底部）＋ 该时机广播触发 ⇒ 触发排在条目**之上**先结算
        // （庄严圣像此刻仍结附在该地区），之后赢取流程才走 计分/卡归位（扫不到它 ⇒ 不需要任何"兜底去处替代"）。
        public void TestZoneConvert_JC120赢取触发先于赢取流程()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.MoveToAttachedZone(statue, area, 1);
            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone, "前置：附属在场（附属区）");

            game.AreaManager.AddPowerMark(area, 1, 30);          // 把该地区顶到"可赢取"
            game.AreaManager.TryStartAreaWin(game.StackManager);

            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone, "触发尚未结算：庄严圣像仍结附在该地区");
            int areaWonBottom = -1;
            for (int i = 0; i < game.StackManager.Entries.Count; i++)
                if (game.StackManager.Entries[i] != null && game.StackManager.Entries[i].Kind == ResolveKind.AreaWon)
                    areaWonBottom = i;
            Assert.AreEqual(0, areaWonBottom, "『赢取地区』条目在堆叠底部（触发在其上，先结算）");

            for (int i = 0; i < 24 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone, "触发结算 → 庄严圣像进入赢取者的资产区");
            foreach (var e in game.StackManager.Entries)
                Assert.IsTrue(e == null || e.Kind != ResolveKind.AreaWon, "赢取条目已结算完（无残留）");
        }

        // ==================== ③b JC120：**走生产路径**（真的赢取地区）→ 自身进资产区 ====================
        // 锁定"赢取结算的送库底扫描**不能**把庄严圣像送回牌库"（它与 JC079 同类），且落地结果按资产区计。
        public void TestZoneConvert_JC120赢取生产路径()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.MoveToAttachedZone(statue, area, 1);
            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone, "前置：附属在场（附属区）");

            game.AreaManager.AddPowerMark(area, 1, 30);          // 可赢取
            game.AreaManager.TryStartAreaWin(game.StackManager); // 生产入口：触发先 → 赢取条目后

            // 让触发/赢取条目逐条结算
            for (int i = 0; i < 24 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone,
                "赢取本地区 → 庄严圣像进入**资产区**（而不是被赢取结算的送库底扫描带走）");
            Assert.AreEqual(TargetKind.Asset, CardManager.MapInstanceToTargetKind(statue), "按区域被视作资产");
            Assert.AreEqual(1, statue.OwnerId, "归属＝赢取者（本方 P1）");
            Assert.IsFalse(statue.IsCovert, "正面置入（资产区不留暗藏）");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 0, area).Count,
                "已离开该地区的附属区（不再结附于地区）");
        }

        /// <summary>条件谓词口径：敌方赢取同一地区 → 不满足（不移动）。</summary>
        public void TestZoneConvert_JC120敌方赢取条件不成立()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.MoveToAttachedZone(statue, area, 1);

            var e = FindEffect(statue.PlayerTemplate, "JC120_A_WinAreaToAsset");
            Assert.IsNotNull(e, "JC120 的赢取触发效果应存在（EffectId=JC120_A_WinAreaToAsset）");
            bool met = EffectEngine.Instance.EvaluateCondition("WinnerIsSelfInSameArea", statue, statue, statue,
                triggeringPlayerId: 2 /* 敌方赢取 */, triggeringAreaId: area);
            Assert.IsFalse(met, "敌方赢取 → 条件不成立");

            bool metSelf = EffectEngine.Instance.EvaluateCondition("WinnerIsSelfInSameArea", statue, statue, statue,
                triggeringPlayerId: 1, triggeringAreaId: area);
            Assert.IsTrue(metSelf, "本方赢取本地区 → 条件成立");
        }
    }
}
