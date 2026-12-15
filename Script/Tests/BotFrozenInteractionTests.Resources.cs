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
            CardInstance Core(string code = "BH022")
            {
                var core = New(code);
                g.ZoneManager.PlaceOpeningCoreCharacter(core, 1);
                Check(g.ZoneManager.GetCoreCharacter(1) == core, "核心区");
                return core;
            }
            int Marks(string key) => CouncilMarks.CountFor(g.ZoneManager, 1, key);
            void Invoke()
            {
                var x = a is "BQ115" or "BQ116" or "BQ113" ? New(a) : Source();
                if (id == 138) g.ZoneManager.MoveToScore(x, 1);
                var listener = b == "BQ107" ? Unit(b, 1, 1) : null;
                var core = Core(listener == null ? b : "BH022");
                var one = Dummy(); var two = Dummy();
                Begin();
                g.CardManager.AddCounter(Council(), EffectEngine.RenownMarker, 5);
                Order(one, two);
                var ability = EffectEngine.GetPrintedCoreAbility(core);
                var snapshot = new StackEntry { CoreAbilityAtDeclaration = ability, CoreAbilitySourceAtDeclaration = core };
                if (a == "BQ063") Check(g.ZoneManager.ReplaceCoreCharacter(1, core, core.VersionId, Card("BQ044")), "响应期换核");
                if (b == "BQ045")
                {
                    var target = Script.Data.Effects.Contracts.LockedCardRef.Lock(one, Script.Data.Effects.Contracts.LockPurpose.Target, second);
                    snapshot.CoreTargetDeclaration = new(core, ability, new[] { target });
                }
                int draws = HandSize(), rep = g.EffectEngine.GetRenown(1), secret = Marks(CouncilMarks.Secret);
                if (a is "BQ115" or "BQ116") { Check(g.ZoneManager.PlaceTaskArea(x, 1), "放置任务"); End(); }
                else Resolve(x, declaration: snapshot);
                int times = a == "BQ063" ? 2 : 1;
                if (listener != null)
                    Check(Fired(second) && HandSize() == draws + times && g.EffectEngine.GetRenown(1) == rep - times, "名誉支付 " + HandSize() + "/" + g.EffectEngine.GetRenown(1));
                if (b == "BQ045")
                    Check(one.Counters.ContainsKey(GameMarkers.Lock), "宣告锁定");
                else
                {
                    Check(one.CurrentZone == CardZone.Graveyard && (times == 1 || two.CurrentZone == CardZone.Graveyard), "核心牺牲");
                    Check(b == "BQ044" ? HandSize() == draws + 1 : Marks(CouncilMarks.Secret) == secret + times, "核心效果");
                }
            }
            bool Activate(CardInstance src, string effect, CardInstance target = null, int p = 1)
            {
                g.TurnManager.PriorityPlayerId = p;
                return g.TurnManager.ActivateAbilityWithChoicesAsync(p, src.UID, effect, target?.UID, target?.VersionId ?? -1).GetAwaiter().GetResult();
            }
            void Generate()
            {
                var x = id == 39 ? New(a) : Source();
                var actor = b == "CQ027" ? Grave(b) : b == "TK008" ? null : Unit(b);
                var p = b == "XG013" ? null : Unit("TK008");
                var q = p == null ? null : Unit("TK008");
                Begin();
                string token = id switch { 8 => "TK010", 101 => "TK006", 132 => "TK009", _ => "TK008" };
                var prior = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).ToList();
                var costSource = actor ?? p;
                Check(!Activate(costSource, second), "缺一份仍可启动");
                Check(g.StackManager.IsEmpty && prior.All(card => card.CurrentZone == CardZone.AreaZone), "缺少祭品仍部分扣除");
                BtFixture.Action(g);
                if (id == 39) { g.ZoneManager.MoveToArea(x, area, 1); End(); Check(Fired(first), "煽动者进场"); }
                else Resolve(x, null, area);
                var created = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Except(prior).SingleOrDefault(u => u.Template.UID.StartsWith(token + "_"));
                Check(created != null, "缺少指示物 " + token);
                actor ??= created;
                Order(created, p, q);
                BtFixture.Action(g);
                Check(Activate(actor, second), "支付启动");
                End();
                Check(created.CurrentZone != CardZone.AreaZone && Fired(second), "支付未消耗指示物");
                if (b == "CQ027") Check(actor.CurrentZone == CardZone.AreaZone, "骨根回场");
                if (b == "TK008") Check(Act(second, "DestroyArea") && g.AreaManager.IsAreaDestroyed(area), "毁灭地区");
            }
            void Seal()
            {
                var watcher = b switch
                {
                    "BQ009" or "JC110" or "JC100" or "WM066" => null,
                    "BQ093" => Attach(b),
                    _ => Unit(b)
                };
                var x = a == "BQ076" ? Attach(a) : a == "BQ097" ? Grave(a) : Source();
                Begin(); ClearHand(1);
                var item = id switch
                {
                    9 => Grave("JZ064"),
                    133 => Grave("JC125"),
                    40 => Deck("JC125"),
                    71 => Hand("BQ009"),
                    102 => Hand(b),
                    108 => Deck(b),
                    139 => x,
                    _ => Hand(b)
                };
                if (b == "BQ005") watcher.SetTapped(true);
                if (b == "WM066") Mark(CouncilMarks.Secret);
                Order(item);
                int h = HandSize();
                if (a == "BQ076") { Attach("BH056", Council()); End(); Check(Fired(first), "圣甲虫附属进场"); }
                else Resolve(x, a == "BH050" ? Council() : null);
                if (id == 102 && !item.HasMagicDomain(MagicDomain.Star))
                {
                    Check(item.CurrentZone == CardZone.Hand && !Fired(second), "无星空不得封印");
                    return;
                }
                Check(item.SealedBy == (a == "BQ076" ? x : Council()), "宿主 " + item.CurrentZone);
                if (id is 9 or 15 or 40 or 102)
                {
                    Check(Fired(second), "封印后续");
                    if (id == 40) Check(!watcher.IsTapped, "重置");
                    if (id == 9) Check(HandSize() == h + 1, "底牌入手");
                }
                else
                {
                    Check(!collected.Contains(second), "非适用宿主");
                    var host = id switch { 71 or 139 => watcher, 133 => Council(), _ => Dummy() };
                    var correct = Hand(id is 71 or 133 or 139 ? "JC125" : b);
                    g.TurnManager.SealCard(correct, host); End();
                    Check(Fired(second), "相同监听换为合规宿主");
                }
            }
        }
    }
}
