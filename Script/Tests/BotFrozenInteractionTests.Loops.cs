using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using static Script.Tests.JzWmFixture;
using Kind = Script.Net.ChoiceRequest.Kind;

namespace Script.Tests
{
    public sealed partial class BotFrozenInteractionTests : TestRunner
    {
        private sealed partial class Trial
        {
            int Count(string eid, string verb) => ops.Count(s => s == eid + "." + verb);
            internal void Loop() => Watch(LoopCase);
            void LoopCase()
            {
                switch (id)
                {
                    case 201 or 202 or 206: Reenter(); break;
                    case 203 or 205:
                        Reenter();
                        var stop = new Trial(id, a, b, c, first, mode, second, third);
                        stop.Watch(() => stop.Reenter(true));
                        break;
                    case 210: MutualDraw(); break;
                    case 207 or 213 or 216 or 217: Materials(); break;
                    case 204 or 208 or 209 or 211 or 212 or 215 or 220: Sacrifices(); break;
                    case 214 or 218 or 219: Reactions(); break;
                    default: throw new InvalidOperationException("循环编号");
                }
            }
            void MutualDraw()
            {
                Unit(a); Unit(a, 2); Begin();
                var driver = Order();
                driver.decline = () => Count(first, "Draw") >= 6;
                int mine = HandSize(), enemy = HandSize(2);
                g.PlayerActionService.DrawCards(1, 1); End();
                Check(Count(first, "Draw") == 6 && HandSize() == mine + 4 && HandSize(2) == enemy + 3, "双方轮流各抓三次后放弃");
                Mark(CouncilMarks.Exposed, 1, 2);
                driver.decline = null;
                g.PlayerActionService.DrawCards(1, 1); End();
                Check(Count(first, "Draw") == 6 && HandSize() == mine + 5 && HandSize(2) == enemy + 3, "暴露应中断");
            }
            CardInstance Stash(string code)
            {
                var card = Hand(code);
                g.TurnManager.SealCard(card, Council());
                return card;
            }
            void Reenter(bool interrupt = false)
            {
                Begin();
                if (id is 203 or 205)
                {
                    ClearHand(1); ClearHand(2);
                    if (interrupt)
                    {
                        foreach (var asset in g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Skip(2).ToArray()) g.ZoneManager.MoveToExiled(asset);
                    }
                    var expert = New(a);
                    var bodies = Enumerable.Range(0, 4).Select(i => Grave(i == 0 && id == 205 ? b : "JC125")).ToArray();
                    for (int i = 0; i < 7; i++) Deck("JC125", 2);
                    for (int i = 0; i < 4; i++) Deck("BH039");
                    for (int i = 0; i < 3; i++) Deck("WM004");
                    if (id == 205) Deck("BH039");
                    Order(new[] { expert }.Concat(bodies).ToArray());
                    g.ZoneManager.MoveToArea(expert, area, 1); End();
                    int repeats = Count("WM004_1_FlickerAfterDuelIfYellow3", "Flicker");
                    Check(Count(first, "SecretDuel") == repeats + 1 && repeats == (interrupt ? 0 : 3), "展示后闪烁 " + repeats);
                    Check(bodies.Count(t => t.CurrentZone == CardZone.AreaZone) == (interrupt ? 1 : 4), "墓地目标");
                    if (id == 205) Check(Count(second, "SecretDuel") == 1, "猫入场对抗");
                    return;
                }
                var anchor = Stash("BQ009");
                var target = Grave(id == 201 ? a : b);
                var other = id == 206 ? Stash(a) : Grave(id == 202 ? a : "JC125");
                var host = id == 206 ? Unit("JC076") : null;
                if (id == 206) Attach(c, host);
                if (id == 202) Win();
                Order(host, target, other, anchor);
                var original = New(a);
                g.ZoneManager.MoveToArea(original, area, 1); End();
                Check(anchor.CurrentZone == CardZone.Deck && target.CurrentZone == CardZone.AreaZone, "锚点消耗 " + anchor.CurrentZone);
                if (id == 201) Check(other.CurrentZone == CardZone.Graveyard && collected.Count(t => t == first) == 2, "无第二锚点");
                if (id == 202)
                {
                    Check(Count(first, "SecretDuel") == 2 && Act(second, "PutToArea") && other.VersionId >= 2, "回到毒药专家");
                    Check(new[] { original, other }.Count(u => u.CurrentZone == CardZone.Graveyard) == 1 &&
                        new[] { original, other }.Count(u => u.CurrentZone == CardZone.AreaZone) == 1,
                        "独有牺牲后墓地只剩学者，不能再复活");
                }
                if (id == 206) Check(host.CurrentZone == CardZone.Graveyard && other.CurrentZone == CardZone.AreaZone && Act(second, "SacrificeChoice"), "解除封印");
            }
            void Materials()
            {
                if (id == 216)
                {
                    var mage = Unit(c); var host = Unit("JC076"); var charm = Attach(a, host);
                    var ally = Stash(b);
                    Begin();
                    g.CardManager.DestroyInstance(host); End();
                    var cult = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).SingleOrDefault(u => u.Template.UID.StartsWith("TK008_"));
                    Check(cult != null && ally.CurrentZone == CardZone.AreaZone && Fired(first) && Fired(second), "解封产生邪教徒");
                    BtFixture.Action(g); Order(cult);
                    Check(Activate(mage, "XG013_2_CostReduceForBellOrBlood"), "邪教徒支付"); End();
                    Check(Tokens("TK008") == 0 && charm.CurrentZone == CardZone.Graveyard && collected.Count(t => t == first) == 1, "费用无法再次解封");
                    return;
                }
                if (id == 213) { Unit(b); Begin(); }
                var root = Grave("CQ027");
                if (id == 217) { Mark(CouncilMarks.Secret); Unit(b); }
                var input = Unit(id == 213 ? a : id == 217 ? c : b);
                var p = Dummy(); var q = Dummy(); var stay = Dummy();
                Begin();
                var body = id == 213 ? Grave("XQ046") : null;
                Order(input, p, q, body, stay);
                Check(Activate(root, "CQ027_5_GraveyardActionSacrificeThree"), "骨根支付"); End();
                Check(root.CurrentZone == CardZone.AreaZone && p.CurrentZone == CardZone.Graveyard && q.CurrentZone == CardZone.Graveyard, "骨根回场");
                if (id == 213) Check(Fired(first) && body.CurrentZone == CardZone.Hand && Tokens("TK001") == 2, "离墓两次 " + Tokens("TK001"));
                else Check(Fired(second) && Tokens("TK005") == 1, "只生成一个梦魇 " + Tokens("TK005"));
                if (id == 217) Check(input.SealedBy != null, "死亡封印");
                BtFixture.Action(g);
                Check(!Activate(root, "CQ027_5_GraveyardActionSacrificeThree"), "已在场不得重用墓地行动");
            }
            void Sacrifices()
            {
                if (id == 204)
                {
                    var unit = New(a); Hand("JC125"); Hand("JC125"); Begin();
                    g.ZoneManager.MoveToArea(unit, area, 1); Attach(b, unit);
                    Order(unit); End();
                    Check(Count(first, "Discard") == 2 && Count(second, "MoveToZone") == 1 && unit.CurrentZone == CardZone.Graveyard, "复活后不再附着");
                    return;
                }
                if (id == 212)
                {
                    DeckLevelTriggerRule.RegisterFromDeck(1, new List<CardInstance> { Deck(b) });
                    try
                    {
                        var god = Unit(c); Begin();
                        var leaver = Unit(a);
                        g.CardManager.AddCounter(god, "哲人石标志");
                        g.CardManager.DestroyInstance(leaver); End();
                        Check(Count(first, "Destroy") == 1 && Fired(second) && god.CurrentZone == CardZone.AreaZone && leaver.CurrentZone == CardZone.Graveyard, "哲人石回场");
                        Check(!god.Counters.ContainsKey("哲人石标志"), "旧标志不回场");
                    }
                    finally { DeckLevelTriggerRule.Reset(1); }
                    return;
                }
                if (id == 211)
                {
                    Unit(a); var killer = Unit(c, 2); Begin();
                    Attach(b, killer, 2);
                    var bait = Unit("BH039"); var start = Dummy();
                    Order(killer, bait); g.CardManager.DestroyInstance(start); End();
                    Check(Count(first, "SacrificeChoice") == 2 && Fired(second) && killer.CurrentZone == CardZone.Graveyard && bait.CurrentZone == CardZone.Graveyard, "屠夫回场反击");
                    return;
                }
                var engine = Unit(a);
                var rival = id is 208 or 220 ? Unit(b, 2, 1) : null;
                var enemy = id == 208 ? Dummy(2, 1) : Unit(id == 220 ? c : b, 2, 1);
                var start1 = Dummy(); var spare = Dummy();
                var witness = id == 209 ? Dummy(1, 1) : null;
                var secondSpare = id == 220 ? Dummy() : null;
                if (id == 215) Grave(c, 2);
                Begin(); Order(enemy, spare, secondSpare, rival); g.CardManager.ResolveSacrificeCost(start1); End();
                Check(enemy.CurrentZone == CardZone.Graveyard && Act(first, "SacrificeChoice"), "对手牺牲");
                if (id == 215) Check(TokensFor("TK005", 2) == 1 && Fired(second), "对手只获得一个梦魇");
                if (id is 209 or 220)
                    Check(Count("CQ013_3_DestroyOtherCharactersLocal", "Destroy") == 1 && engine.CurrentZone == CardZone.AreaZone,
                        "只有薇儿丹迪自身离场才清本区");
                if (id == 209) Check(witness.CurrentZone == CardZone.Graveyard && Count(first, "SacrificeChoice") == 1, "消灭不算牺牲");
                if (id == 220) Check(secondSpare.CurrentZone == CardZone.Graveyard && rival.CurrentZone == CardZone.Graveyard, "双方牺牲目标耗尽");
                if (id is 208 or 220) Check(Act(second, "SacrificeChoice") && spare.CurrentZone == CardZone.Graveyard && Count(first, "SacrificeChoice") >= 2, "回传牺牲");
            }
            int TokensFor(string code, int p) => g.ZoneManager.GetZoneCards(CardZone.AreaZone, p).Count(u => u.Template.UID.StartsWith(code + "_"));
            void Reactions()
            {
                if (id == 218)
                {
                    Unit(a); Unit(c, 2); var item = Hand(b); Begin();
                    Order(item); Unit("WM066"); End();
                    Check(item.SealedBy == Council() && Fired(first) && !collected.Contains(second), "秘社不满足角色宿主");
                    return;
                }
                var mage = Unit(a, 1, 1);
                var enemy = Dummy(2);
                if (id == 214)
                {
                    var god = Unit(b);
                    Begin();
                    var host = Unit("JC076"); Attach(c, host);
                    Order(god, host); enemy.SetTapped(true); End();
                    Check(Fired(first) && Act(second, "SacrificeChoice") && host.CurrentZone == CardZone.AreaZone && host.IsTapped, "复活横置");
                    Check(Count(first, "Flicker") == 1, "本方横置不响应");
                    return;
                }
                var master = Unit(b); Unit(c);
                Begin(); Order(mage);
                enemy.SetTapped(true); End();
                Check(Fired(first) && !collected.Contains(second), "法师不等于式神");
                int sealedBefore = g.CardManager.GetAllInstances().Count(t => t.SealedBy == master);
                Attach("JZ072"); End();
                Check(Fired(second) && g.CardManager.GetAllInstances().Count(t => t.SealedBy == master) == sealedBefore + 1 && !collected.Contains("XG030_1_TapEnemySealHost"), "己方宿主");
            }
        }
    }
}
