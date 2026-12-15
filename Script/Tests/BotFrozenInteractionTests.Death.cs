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
            void Death(bool guard)
            {
                if (id == 180)
                {
                    var core = New("BH022", 2);
                    g.ZoneManager.PlaceOpeningCoreCharacter(core, 2);
                    g.ZoneManager.MoveToArea(core, area, 2);
                    Check(g.ZoneManager.ReturnCoreCharacter(core, 2) && g.ZoneManager.GetCoreRestMarks(2) == 1, "休整前置");
                    var cult = New(b, 2);
                    gw.CardNameAnswer = cult.PlayerTemplate.CardName;
                    var warrant = Attach(a, Council()); Begin();
                    Check(warrant.NamedCardName == gw.CardNameAnswer, "通缉命名");
                    g.ZoneManager.MoveToArea(cult, area, 2);
                    g.TurnManager.FlushStagedTriggersIfIdle();
                    BtFixture.AssertStacked(g, warrant);
                    if (guard) { Attach("BH013", cult, 2); Disrupt(cult); } else End();
                    Check(warrant.CurrentZone == CardZone.Graveyard && cult.CurrentZone == (guard ? CardZone.AreaZone : CardZone.Graveyard), "通缉令消灭");
                    Check(Fired(second) != guard && g.ZoneManager.GetCoreRestMarks(2) == (guard ? 1 : 0), "移除休整标志");
                    return;
                }
                var owner = a == "CQ015" ? Dummy() : null;
                if (id == 18) { Check(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")), "夏"); Check(g.CardManager.TransformCard(Council()), "冬"); }
                var x = id == 18 ? Council() : owner != null ? Attach(a, owner) : Source();
                if (a == "BH033") foreach (var asset in g.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).ToArray()) g.ZoneManager.MoveToExiled(asset);
                if (a == "CQ004") x.AddCounter(GameMarkers.Advance, 5);
                if (a == "JC127") g.CardManager.AddCounter(g.AreaManager.GetAreaInstance(area), GameMarkers.Time, 3);
                if (a == "CQ004")
                {
                    // 第三项的消灭对象只能是附属。分别选择角色与附属验证两项互不串槽。
                    var target = Unit(id == 168 ? "JC076" : id == 80 ? "XQ017" : "JZ031", 2);
                    var attachment = Attach(id == 168 ? b : "BQ040", target, 2);
                    var spare = Attach("BH014", Dummy(), 1);
                    if (id == 80) Check(g.EffectEngine.ReplaceCouncil(2, ChoiceSpecTextSource.LoadCouncilByCardId(b)), b);
                    Begin();
                    if (guard) { if (c == "BQ019") Attach("BH013", target, 2); Disrupt(target); }
                    Resolve(x, choices: new() { TargetChoice.Card(target.UID), TargetChoice.Card(spare.UID) });
                    Check(target.CurrentZone == CardZone.Hand && spare.CurrentZone == CardZone.Graveyard, "移回与消灭分槽 " + target.CurrentZone + "/" + spare.CurrentZone);
                    if (id == 80) Check(attachment.CurrentZone == CardZone.SealedZone && Fired(second), "鲜血去向");
                    else Check(!collected.Contains(second), "回手不触发死亡");
                    return;
                }
                if (a == "BH033")
                {
                    if (id == 35)
                    {
                        g.ZoneManager.MoveToHand(x, 1);
                        var existing = Unit("JC076", 2);
                        g.ZoneManager.AttachAndRegister(x, Council());
                        Begin(); Attach(b, existing, 2); End();
                        Check(!collected.Contains(first) && existing.CurrentZone == CardZone.AreaZone && x.CurrentZone == CardZone.AttachedZone,
                            "只进附属不应重新判定宿主进场");
                    }
                    var body = New(id == 185 ? b : "JC076", 2);
                    var corpse = id == 185 ? Grave("XQ046", 2) : null;
                    // 先入栈再改变附属关系，测试事件卡与触发后续的真实版本。
                    Begin();
                    int size = DeckSize(2);
                    g.ZoneManager.MoveToArea(body, area, 2);
                    g.TurnManager.FlushStagedTriggersIfIdle();
                    BtFixture.AssertStacked(g, x);
                    if (b == "BQ111") Attach(b, body, 2);
                    if (guard) Disrupt(body); else End();
                    Check(x.CurrentZone == CardZone.Graveyard && body.CurrentZone == CardZone.Graveyard, "强制触发 " + body.CurrentZone + " " + x.CurrentZone);
                    Check(collected.Count(s => s == first) == (guard ? 2 : 1), "角色进场次数");
                    if (id == 185) Check(corpse.CurrentZone == CardZone.Hand && Fired(second), "找回无名尸");
                    else Check(guard ? !Fired(second) : Fired(second) && DeckSize(2) == size - 2, "死亡磨牌");
                    return;
                }
                var victim = b switch
                {
                    "BQ085" => Unit("JC076", 2),
                    "BQ111" or "BQ022" or "BQ110" or "CQ038" => Unit("JC076", id == 111 ? 1 : 2),
                    "JZ034" => Unit("JC076", 2),
                    _ => Unit(b, 2)
                };
                CardInstance watcher = victim, ghoul = null;
                if (b == "BQ085") { watcher = Unit(b, 2, 1); ghoul = Grave("BQ079", 2); }
                if (b is "BQ022" or "BQ110" or "CQ038" or "BQ111") watcher = Attach(b, victim, victim.ControllerId);
                if (b == "JZ034") { watcher = Unit(b, 2, 1); g.AreaManager.AddDestroyMark(far); }
                if (b == "BQ078") Grave("XQ046", 2);
                if (a == "BQ051") Unit("TK010", 1);
                if (a == "BQ045") g.CardManager.AddCounter(victim, GameMarkers.Lock);
                if (a == "WM047" && !victim.HasAnyMagicDomainIcon) Unit("JC060", 2, 1);
                if (b == "JZ030") g.CardManager.AddCounter(victim, GameMarkers.Time);
                if (c == "BQ019") Attach("BH013", victim, 2);
                if (id == 18) g.CardManager.AddCounter(Council(2), "失控标志");
                if (id == 128) { Hand("JC125"); Hand("JC125", 2); }
                if (id == 184) Dummy(2);
                if (id is 111 or 128) { End(); Check(Act(first, "SacrificeChoice") && Fired(second), "进场引发后续"); }
                else Begin();
                gw.PreferUid = victim.UID;
                var before = victim.VersionId;
                if (id is 111 or 128)
                {
                    Check(victim.CurrentZone == CardZone.Graveyard && watcher.CurrentZone == (b == "BQ022" ? CardZone.Hand : CardZone.Graveyard), "首次进场结算");
                    return;
                }
                if (id == 176)
                {
                    if (guard) Disrupt(victim);
                    var spell = Hand(a);
                    Check(!g.CardManager.IsLegalPlayTarget(spell, victim, 1) && !g.PlayerActionService.PlayCard(1, spell.UID, null, victim.UID)
                          && victim.CurrentZone == CardZone.AreaZone, "非人类限制");
                    return;
                }
                if (guard) Disrupt(victim);
                if (a == "WM047")
                {
                    g.CardManager.AddCounter(x, GameMarkers.Advance, 5); End();
                    Check(Act(first, "Destroy") && (guard ? victim.CurrentZone == CardZone.AreaZone && !collected.Contains(second) : Fired(first) && collected.Contains(second)), "推进5 " + victim.HasAnyMagicDomainIcon);
                    return;
                }
                int deck = DeckSize(2);
                Resolve(x, victim, area, ver: before, owner: owner);
                bool left = victim.CurrentZone != CardZone.AreaZone || victim.VersionId != before;
                if (guard)
                {
                    Check(victim.CurrentZone == CardZone.AreaZone && !collected.Contains(second), "保护/换版/人类限制 " + victim.CurrentZone);
                    return;
                }
                Check(left, "未离场 " + victim.CurrentZone);
                Check(collected.Contains(second) || Fired(second), "未引发离场后续");
                if (b == "BQ111") Check(DeckSize(2) == deck - 2, "磨二");
                if (b == "WM026") Check(victim.Template.UID.StartsWith("ZHWM026"), "死亡后转变");
                if (b == "BQ085") Check(ghoul.CurrentZone == CardZone.AreaZone && ghoul.ZoneDetailId == far && ghoul.IsTapped, "复活 " + ghoul.CurrentZone);
                if (b is "CQ038" or "BQ022" or "BQ110") Check(watcher.CurrentZone == CardZone.Hand, "回收");
                if (b == "XQ017") Check(DeckSize(2) == deck - 1, "死亡抓牌");
            }
            void State(bool guard)
            {
                if (id == 193)
                {
                    var ally = Unit("JZ001", 2); Unit("WM004", 2);
                    var soul = Unit("JC076"); Attach(a, soul);
                    Begin();
                    if (guard) Disrupt(soul);
                    else { g.CardManager.DestroyInstance(soul); End(); }
                    Check(guard ? !Fired(first) && !Fired(second) : Fired(first) && soul.CurrentZone == CardZone.AreaZone && soul.IsTapped && Fired(second), "宿主复活");
                    return;
                }
                var x = a == "JZ046" ? Attach(a) : Source();
                if (id is 29 or 60 or 91)
                {
                    var hidden = Hand(b, 2); Mark(CouncilMarks.Secret);
                    Begin(); Resolve(x, player: 2);
                    Check(Act(first, "Inspect") && !collected.Contains(second), "检视手牌不检视场上");
                    return;
                }
                if (id is 11 or 42 or 73 or 104 or 135 or 122)
                {
                    var v = b == "WM092" ? Attach(b, Council(2), 2) : Hide(b);
                    if (b == "WM092") v.IsPlanFaceDown = true;
                    var target = Dummy();
                    Begin();
                    if (b == "WM092")
                    {
                        var spell = Hand(a);
                        bool offered = id == 135 ? g.CardManager.IsLegalPlayTarget(spell, v, 1) :
                            MultiTargetSlots.CollectSlot(Find(spell, first).ModeAt(0).Effect, 1, 1, new List<TargetChoice> { TargetChoice.Area(area) },
                                g.ZoneManager, g.CardManager, g.PlayerManager, null, g.AreaManager).Cards.Contains(v);
                        Check(!offered && !CardManager.AcceptsTargetKind(v, TargetKind.Covert), "秘密计划不能充当暗藏者");
                        return;
                    }
                    Resolve(x, v, area, choices: a == "XG019" ? new() { TargetChoice.Area(area), TargetChoice.Card(v.UID), TargetChoice.Empty } : null);
                    Check(id == 122 ? v.CurrentZone == CardZone.AreaZone : v.CurrentZone == CardZone.Graveyard, "检视/消灭 " + v.CurrentZone);
                    Check(Fired(second), "暗藏监听");
                    return;
                }
                if (b == "JC054")
                {
                    var worm = Unit(b);
                    if (id is 31 or 93)
                    {
                        bool Offered() => g.TurnManager.GetTargetUidsForSpec(Find(x, first).Target, x).Contains(worm.UID);
                        Check(!Offered(), "蠕虫原本不符合罪犯限制");
                        if (id == 93)
                        {
                            var human = Unit("JC076");
                            Check(!g.CardManager.IsLegalPlayTarget(x, human, 1), "普通僧人不能作为罪犯");
                            Attach("WM064", human); End();
                            var runner = Hand(a);
                            Check(human.HasSubCategory("罪犯") && g.CardManager.IsLegalPlayTarget(runner, human, 1), "纹身授予罪犯后仍被拒绝");
                            BtFixture.Action(g);
                            Check(g.PlayerActionService.PlayCard(1, runner.UID, null, human.UID), g.TurnManager.LastPlayDenyReason);
                            End(); Check(human.IsCovert, "合法获授类别的角色应潜伏");
                        }
                        // 仅隔离测试获得类别后的潜伏，不计作这两张牌自然组成的连招。
                        worm.Grant("SubCategory", "罪犯");
                        Check(Offered(), "获得罪犯后仍不可选");
                    }
                    var other = Dummy();
                    Begin(); if (id == 62) { g.CardManager.AddCounter(x, GameMarkers.Advance, 3); End(); } else Resolve(x, worm, area);
                    Check(worm.IsCovert && Fired(second) && (id == 62 ? other.IsCovert : other.Damage == 1), "潜伏 " + worm.IsCovert);
                    return;
                }
                var fairy = Unit("JZ001", 2);
                var mage = Unit("WM004", 2);
                var hero = id == 61 ? Hide("JC125", 1) : Unit("LC005");

                if (id == 123) Mark(CouncilMarks.Secret);
                Begin(); int version = hero.VersionId;
                gw.PreferUid = mage.UID;
                if (guard) Disrupt(hero);
                Resolve(x, hero, area, ver: version);
                Check((guard || id == 61) ? !collected.Contains(second) : Fired(second), "横置后闪烁 " + hero.IsTapped);
                if (!guard)
                {
                    Check(hero.IsTapped, "没有横置");
                    int times = collected.Count(e => e == second);
                    hero.SetTapped(true); End();
                    Check(collected.Count(e => e == second) == times, "重复横置");
                }
            }
        }
    }
}
