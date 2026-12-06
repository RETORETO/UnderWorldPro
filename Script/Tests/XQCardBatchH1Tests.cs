using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 H1】翻面族（2026-11-02）。
    /// 同一组原语＝`ActionVerb.Latent`（翻面为暗藏者，P1 已实现）。
    /// 本批**零新原语**，只把已有原语的两种形态接到真实卡上：
    ///  · **单个**目标（XQ016「另一个目标本方角色」）——"另一个"＝`CanTargetSelf` 缺省 false；
    ///  · **群体**目标（XQ024「所有与它同地区、印刷费用≤3 的角色」）——`MassMode.AllInArea` + `Filter="费用<=3"`。
    ///
    /// 本批最贵的两个坑（都写进用例）：
    ///  ① 群体集合**默认排除来源自身**（`CanTargetSelf=false`）——防暴警察自己也是"角色"，
    ///    不排除就会**进场把自己翻成暗藏者**；
    ///  ② `IsLocalZone` 是"单目标候选"的地区限定，**群体集合不吃它**（集合按来源地区取）；
    ///    给群体卡设 `IsLocalZone` 会产生"看着限了、其实没限"的错觉。
    /// </summary>
    public class XQCardBatchH1Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>按需造探针卡：`cost` 决定"印刷费用"筛选的归属，`covert` 决定初始朝向。</summary>
        private static PlayerCardData Probe(string uid, int cost = 1, string name = null,
            CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                Cost = cost,
                CategoryFlag = cat,
                Defense = cat == CardCategory.Attachment ? -1 : 2,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, string uid, int pid, string area)
            => OnField(game, Load(uid), pid, area);

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① XQ016 法务部律师团（单个"另一个"本方角色翻面） ====================

        /// <summary>结构：公开前缀 + 进场触发 + 目标＝本方角色且**不允许选自己** + 动作＝潜伏。</summary>
        public void TestXQ016_结构_进场翻面另一个本方角色()
        {
            var tmpl = Load("XQ016_fawubulvshituan");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"),
                "卡文前缀『公开』必须由脚本显式装载（`HasInherentKeyword` 只读 `EffectDataList`，没有按卡面文本自动装载）");

            var e1 = Find(tmpl, "XQ016_1_LatentOtherFriendlyOnEnter");
            Assert.IsNotNull(e1, "应有『进场触发：将另一个目标本方角色翻面为暗藏者』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e1.Timing, "进场触发");
            Assert.IsFalse(e1.Forced, "卡文只写『进场触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(TargetKind.Character, e1.Target.Kind, "目标＝角色");
            Assert.IsTrue(e1.Target.NeedsSelection, "『目标本方角色』需要玩家选");
            Assert.IsTrue(e1.Target.Restrictions.Contains(TargetRestriction.Friendly), "『本方』⇒ Friendly");
            Assert.IsFalse(e1.Target.CanTargetSelf, "『**另一个**』⇒ CanTargetSelf 必须为 false（候选与结算复检都排除自身）");
            Assert.AreEqual(1, e1.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.Latent, e1.Actions[0].Verb, "翻面为暗藏者＝Latent");
            Assert.AreEqual("目标", e1.Actions[0].Args[0], "作用于选中的目标");
        }

        /// <summary>行为：指定的本方角色被翻面；敌方角色不受影响；本卡自己不翻。</summary>
        [Scenario("SCN-XQ016-ADMISSION-879B116E5D")]
        public void TestXQ016_只翻面被选中的本方角色()
        {
            var game = NewGame();
            var gw = new AutoAnswerGateway();
            TestGateway.Install(game, gw);
            var a0 = Area(game, 0);

            var mine = OnField(game, Probe("T_xqh1_016_mine", 2, "探针_本方角色"), 1, a0);
            var enemy = OnField(game, Probe("T_xqh1_016_enemy", 2, "探针_敌方角色"), 2, a0);
            gw.PreferUid = mine.UID;   // 候选顺序不确定也不影响：钉死要选谁

            var lawyer = OnField(game, "XQ016_fawubulvshituan", 1, a0);
            ResolveStack(game);

            Assert.IsTrue(mine.IsCovert, "被选中的本方角色应翻面为暗藏者");
            Assert.IsFalse(enemy.IsCovert, "『本方角色』⇒ 敌方角色不能被翻面");
            Assert.IsFalse(lawyer.IsCovert, "『另一个』⇒ 法务部律师团自己不能成为目标");
        }

        /// <summary>行为：场上只有"自己 + 敌方角色"时，没有合法目标 ⇒ 谁都翻不成（不是"退而求其次翻自己"）。</summary>
        [Scenario("SCN-XQ016-ADMISSION-5D602BBD3E")]
        public void TestXQ016_没有其他本方角色时不翻任何人()
        {
            var game = NewGame();
            var gw = new AutoAnswerGateway();
            TestGateway.Install(game, gw);
            var a0 = Area(game, 0);

            var enemy = OnField(game, Probe("T_xqh1_016_e2", 2, "探针_敌方角色"), 2, a0);

            var lawyer = OnField(game, "XQ016_fawubulvshituan", 1, a0);
            ResolveStack(game);

            Assert.IsFalse(lawyer.IsCovert, "**不能把自己翻成暗藏者**（卡文『另一个』）");
            Assert.IsFalse(enemy.IsCovert, "敌方角色不是合法目标");
        }

        // ==================== ② XQ024 防暴警察（本地区费用≤3 的角色群体翻面） ====================

        /// <summary>结构：公开前缀 + 进场触发 + 群体集合 + 印刷费用筛选 + 不选目标 + 不允许自身。</summary>
        public void TestXQ024_结构_本地区费用不超过3的角色群体翻面()
        {
            var tmpl = Load("XQ024_fangbaojingcha");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "卡文前缀『公开』必须由脚本显式装载");

            var e1 = Find(tmpl, "XQ024_1_MassLatentCheapInAreaOnEnter");
            Assert.IsNotNull(e1, "应有『进场触发：将所有与防暴警察位于相同地区且印刷费用≤3 的角色翻面』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e1.Timing, "进场触发");
            Assert.IsFalse(e1.Forced, "卡文只写『进场触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(MassMode.AllInArea, e1.Target.MassMode, "『所有…角色』⇒ 群体集合");
            Assert.IsFalse(e1.Target.NeedsSelection, "群体效果不选目标");
            Assert.AreEqual("费用<=3", e1.Target.Filter, "印刷费用门槛（DeckSearchFilter 的『费用<=N』）");
            Assert.IsFalse(e1.Target.AllAreas, "卡文『相同地区』⇒ 不能跨地区取集合");
            Assert.IsFalse(e1.Target.IsLocalZone,
                "**群体集合不吃 IsLocalZone**（那是单目标候选的地区限定）；设了只会产生『看着限了其实没限』的错觉");
            Assert.IsTrue(e1.Target.CanTargetSelf,
                "卡文写『所有…角色』且**没有『其他』措辞** ⇒ 按判据㉕默认允许取自身；" +
                "防暴警察自己印刷费用 4、本来就不满足『≤3』，**不要**用 CanTargetSelf=false 去防自伤");
            Assert.AreEqual(ActionVerb.Latent, e1.Actions[0].Verb, "翻面为暗藏者＝Latent");
        }

        /// <summary>行为：本地区费用≤3 的角色（敌我双方）全翻；费用 4 的、其他地区的、附属都不动。</summary>
        [Scenario("SCN-XQ024-ADMISSION-39FF306E89")]
        public void TestXQ024_本地区费用不超过3的角色全部翻面()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            var mine2 = OnField(game, Probe("T_xqh1_024_m2", 2, "探针_本方2费"), 1, a0);
            var enemy3 = OnField(game, Probe("T_xqh1_024_e3", 3, "探针_敌方3费"), 2, a0);
            var costly = OnField(game, Probe("T_xqh1_024_c4", 4, "探针_4费"), 1, a0);
            var elsewhere = OnField(game, Probe("T_xqh1_024_o1", 1, "探针_别地区1费"), 1, a1);
            var attach = OnField(game, Probe("T_xqh1_024_at", 1, "探针_附属", CardCategory.Attachment), 1, a0);

            OnField(game, "XQ024_fangbaojingcha", 1, a0);
            ResolveStack(game);

            Assert.IsTrue(mine2.IsCovert, "本方 2 费角色被翻面");
            Assert.IsTrue(enemy3.IsCovert, "**敌方** 3 费角色同样被翻面（卡文没限定敌我）");
            Assert.IsFalse(costly.IsCovert, "印刷费用 4 > 3 ⇒ 不翻");
            Assert.IsFalse(elsewhere.IsCovert, "**其他地区**的角色不受影响（卡文『相同地区』）");
            Assert.IsFalse(attach.IsCovert, "附属不是角色（`Kind=Character`）");
        }

        /// <summary>
        /// 行为（判据㉕ 的实测）：把同一效果挂到一张**印刷费用 2** 的探针卡上 —— 它自己符合
        /// "费用≤3 的角色"，且卡文没有"其他"措辞 ⇒ **它会被自己一起翻掉**。
        /// 这条与"防暴警察自己不被翻"配对，证明"防自伤"靠的是**印刷费用门槛**，不是偷偷排除自身。
        /// </summary>
        [Scenario("SCN-XQ024-ADMISSION-BA20F24BED")]
        public void TestXQ024_同效果的低费来源卡会把自己也翻面()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            // 复制 XQ024 的效果到一张"费用 2"的探针卡上：防暴警察本身费用 4，测不出"是否排除自身"。
            var tpl = Load("XQ024_fangbaojingcha");
            var cheap = Probe("T_xqh1_024_src", 2, "探针_廉价防暴");
            foreach (var e in tpl.EffectDataList) cheap.EffectDataList.Add(e);

            var bystander = OnField(game, Probe("T_xqh1_024_by", 1, "探针_旁观1费"), 1, a0);
            var src = OnField(game, cheap, 1, a0);
            ResolveStack(game);

            Assert.IsTrue(bystander.IsCovert, "前置成立：群体效果确实执行了（旁观者被翻）");
            Assert.IsTrue(src.IsCovert,
                "来源卡自己的印刷费用 2 也满足『≤3』，卡文没写『其他』⇒ 它同样被翻面（判据㉕）");
        }
    }
}
