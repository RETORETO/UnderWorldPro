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
            void Counter()
            {
                Contest(false);
                if ((c == "-" ? b : c) == "BH002")
                {
                    var low = new Trial(id, a, b, c, first, mode, second, third);
                    low.Watch(() => low.Contest(false, true));
                }
                var blocked = new Trial(id, a, b, c, first, mode, second, third);
                blocked.Watch(() => blocked.Contest(true));
            }
            void Contest(bool guard, bool shortCost = false)
            {
                string counter = c == "-" ? b : c, interrupt = c == "-" ? second : third;
                var mage = counter == "BH002" ? Unit(counter, 2) : null;
                var target = a switch
                {
                    "CQ028" => Grave(id == 155 ? b : id == 163 ? "BQ017" : "JC125"),
                    "BQ061" => Grave("BQ048"),
                    "WM084" => Grave("JC125"),
                    "XQ009" => Hide(id == 191 ? b : "BQ031", 1),
                    "XG019" => Hide(b),
                    "BH024" => Dummy(),
                    "BQ049" => Unit(b),
                    "BQ063" => Dummy(),
                    "BQ014" => Hand("JZ064"),
                    "BH037" => Hand(b),
                    _ => null
                };
                if (id == 187) Core();
                if (id == 167) Attach(b);
                if (id is 151 or 163 or 195 or 199) Unit(b);
                if (id == 191) Grave("JZ049");
                if (id == 179) Attach("BQ091");
                if (id == 183) Unit("JZ064");
                if (id == 175) Dummy();
                var control = id == 155 ? Attach("BH013", Unit("JC076", 2), 2) : null;
                if (id == 155) Mark(CouncilMarks.Secret, 2);
                var root = id == 171 ? Grave(b) : null;
                if (id == 171) { Dummy(); Dummy(); }
                if (id == 195) Hand("JC125");
                var spare = a == "WM084" ? Dummy() : null;
                if (a == "WM084") g.AreaManager.AddPowerMark(area, 1, 2);
                Begin();
                if (id == 167) { Win(); Grave("JC125"); }
                var spell = Hand(a);
                var top = a == "BQ088" ? Deck("JC125") : null;
                ClearHand(2);
                var pay = mage == null ? null : Hand(shortCost ? "JC125" : "LC014", 2);
                Order(pay, target, spare);
                var tm = g.TurnManager;
                var ok = a switch
                {
                    "CQ028" => tm.PlayCard(1, spell.UID, modePicks: new List<StackModePick>{
                        new(){ModeIndex=1,Choices=new(){TargetChoice.Area(area),TargetChoice.Card(target.UID)}},
                        new(){ModeIndex=3,Choices=new()}}),
                    "BQ088" => tm.PlayCard(1, spell.UID, multiChoices: new[] { TargetChoice.Area(area), TargetChoice.Empty }),
                    "XG019" => tm.PlayModeCardAsync(1, spell.UID).GetAwaiter().GetResult(),
                    "BH024" => tm.PlayCard(1, spell.UID, area, target.UID),
                    "XQ009" or "BQ061" => tm.PlayCard(1, spell.UID, null, target.UID),
                    "BQ063" or "BQ049" => tm.PlayCard(1, spell.UID, modeIndex: mode),
                    _ => tm.PlayCard(1, spell.UID)
                };
                Check(ok, "宣告 " + tm.LastPlayDenyReason);
                BtFixture.AssertStacked(g, spell);
                if (guard || shortCost)
                {
                    if (mage != null) Check(Activate(mage, interrupt, spell, 2), "弃牌终止");
                    else BtFixture.Response(g, Card(counter).UID, spell);
                }
                End();
                Check(spell.CurrentZone == CardZone.Graveyard, "法术去向");
                if (shortCost) Check(pay.CurrentZone == CardZone.Graveyard && !Act(interrupt, "TerminateStackPlay"), "费用不足仍终止");
                if (guard)
                {
                    Check(Act(interrupt, "TerminateStackPlay") && !ops.Any(o => o.StartsWith(first + ".")) && !collected.Contains(second), "终止后仍有后续");
                    if (mage != null) Check(pay.CurrentZone == CardZone.Graveyard, "未支付弃牌");
                }
                bool tookEffect = a switch
                {
                    "CQ028" => target.CurrentZone == CardZone.AreaZone,
                    "BQ061" or "WM084" => target.CurrentZone == CardZone.Hand,
                    "XQ009" => !target.IsCovert,
                    "XG019" or "BQ049" or "BH037" or "BQ063" => target.CurrentZone == CardZone.Graveyard,
                    "BH024" => target.Counters.GetValueOrDefault(GameMarkers.Time) == 2,
                    "BQ088" => top.CurrentZone == CardZone.Graveyard && Tokens("TK001") == 1,
                    "BQ014" => target.SealedBy == Council(),
                    _ => false
                };
                Check(tookEffect != guard, (guard ? "终止失效 " : "无响应基线 ") + target?.CurrentZone);
                if (id == 155) Check(control.EffectiveControllerId == (guard ? 2 : 1), "卡门夺取附属");
                if (id == 171)
                {
                    BtFixture.Action(g);
                    Check(Activate(root, second) != guard, "骨根支付门槛"); End();
                    Check(root.CurrentZone == (guard ? CardZone.Graveyard : CardZone.AreaZone), "三份支付");
                }
                if (id == 187) Check(Marks(CouncilMarks.Secret) == (guard ? 0 : 1), "调用一次后第二次无祭品");
                if (c != "-" && !guard && id is not (171 or 187))
                    Check(collected.Contains(second), "基线后续未触发");
            }
        }
    }
}
