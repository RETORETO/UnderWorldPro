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
            void Discount()
            {
                var x = Source(); var y = Hand(b);
                int Read() => g.EffectEngine.GetCostModification(1, y, y.PlayerTemplate.CardName, y.PlayerTemplate.Organization, "打出");
                Begin();
                Check(Read() == 0, "原价");
                Resolve(x);
                Check(Read() == (id == 32 ? 2 : 1), "折扣" + Read());
                g.EffectEngine.ConsumeCostModification(1, y, y.PlayerTemplate.Organization);
                Check(Read() == 0, "下张恢复");
            }
            void Draw()
            {
                var x = Source();
                var y = Unit(b, id == 90 ? 2 : 1);
                var card = a == "XQ049" ? Grave("JC125") : null;
                Begin();
                int count = g.TurnManager.GetHandOf(1).Count;
                int enemy = g.TurnManager.GetHandOf(2).Count;
                Resolve(x, card);
                Check(g.TurnManager.GetHandOf(1).Count == count + 1 && Fired(second), "抓1触发");
                if (id == 90) Check(g.TurnManager.GetHandOf(2).Count == enemy + 1, "跟抓1");
                if (b == "CQ021") Check(y.IconMarkCount("黑刀") == 1, "黑刀+1");
            }
            void Trauma()
            {
                var target = Unit(b, 2);
                var x = id == 23 ? Attach(a, target) : id == 85 ? Attach(a, Dummy()) : Source();
                if (id == 54) g.CardManager.AddCounter(Council(), "失控标志", 1);
                Begin();
                int old = g.TurnManager.GetHandOf(2).Count;
                Resolve(x, id is 23 or 54 or 116 ? null : target, area, 2);
                if (id == 54) { Check(x.Trauma == 1 && target.Trauma == 0 && !collected.Contains(second), "只对自身"); return; }
                Check(Fired(second) && g.TurnManager.GetHandOf(2).Count == old + 2, "创伤抓2 " + target.Trauma);
            }
            void Damage(bool guard)
            {
                var host = b == "LC007" ? Unit(b, 2) : Dummy(2);
                if (b == "JZ041") Attach(b, host, 2);
                var other = Dummy(2);
                if (b == "LC007") { host.Grant("Attribute", "防御", 5); Unit("BH039"); Unit("JC076"); }
                var owner = a == "JC019" ? Dummy() : null;
                var x = id == 157 ? Hand(a) : owner != null ? Attach(a, owner) : a == "JC048" ? Attach(a) : Source();
                if (a == "BQ013") host.SetTapped(true);
                if (a == "WM024") Mark(CouncilMarks.Exposed, 1, 2);
                if (c == "BH054") Mark(CouncilMarks.Secret, 1, 2);
                Begin();
                int version = host.VersionId;
                if (id == 157)
                {
                    var picks = new List<StackModePick> { new() { ModeIndex = 0, Choices = new() { TargetChoice.Card(host.UID) }, SelectedCardVersions = new() { version } } };
                    Check(g.TurnManager.PlayCard(1, x.UID, modePicks: picks), g.TurnManager.LastPlayDenyReason);
                    if (guard) BtFixture.Response(g, Card(c).UID, host);
                    End();
                    Check(guard ? host.VersionId != version && !collected.Contains(second) : Fired(second) && other.Trauma == 1, "逐项锁定");
                    return;
                }
                bool flash = c is "JZ005" or "BH054";
                if (guard)
                {
                    var d = Hand(c, 2);
                    Resolve(d, host, eid: third);
                    Check(Act(third, flash ? "Flicker" : "PreventDamage"), "干扰未执行");
                    if (flash) Check(host.VersionId != version, "闪烁未换版");
                }
                gw.PreferUid = other.UID;
                Resolve(x, host, area, ver: version, owner: owner, choices: a == "BQ050" ? new() { new(false, host.UID) } : null);
                int expected = guard && (flash || a != "JC019") ? 0 : a == "BQ013" ? 4 : 1;
                Check(host.Damage == expected, "伤害 " + host.Damage + " 预期 " + expected);
                if (expected == 0) Check(!collected.Contains(second), "零伤害不触发");
                else if (host.CurrentZone == CardZone.AreaZone)
                    Check(Fired(second) && (b == "JZ041" ? host.Trauma == 1 : other.Trauma == expected), "后续创伤 " + host.Trauma + "/" + other.Trauma);
                else Check(!Fired(second), "致死后不能追加");
            }
        }
    }
}
