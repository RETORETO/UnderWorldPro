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
            void Board()
            {
                if (id == 100)
                {
                    Unit("TK001", 2); // 卡名候选由本局已有角色实例构成。
                    gw.CardNameAnswer = "行尸";
                    var order = Attach(b, Council());
                    var lab = Attach("BQ076");
                    Begin(); Check(order.NamedCardName == "行尸", "未登记名字"); Order(lab);
                    Check(g.ZoneManager.PlaceTaskArea(New(a), 1), "研究任务"); End();
                    Check(lab.IsTapped && Act(first, "GenerateToken") && Fired(second) && Tokens("TK001") == 0 && order.CurrentZone == CardZone.Graveyard, "通缉令 " + Tokens("TK001"));
                    return;
                }
                if (id == 58)
                {
                    Unit(b); var other = Dummy(2);
                    Begin();
                    Attach(a, other);
                    End();
                    Check(other.Counters.ContainsKey(GameMarkers.Lock) && Fired(second) && g.EffectEngine.GetRenown(1) == 1 && g.AreaManager.GetPowerMark(area, 1) == 1, "锁定奖励");
                    return;
                }
                var x = Source();
                if (id is 27 or 120)
                {
                    var demon = Unit(b, 2); var self = Dummy(); var otherSide = Dummy(2);
                    Begin();
                    Order(self, otherSide);
                    Resolve(x, demon);
                    Check(Fired(second) && self.Trauma == 1 && otherSide.Trauma == 1, "首次创伤 " + demon.Trauma);
                    g.CardManager.AddCounter(demon, GameMarkers.Time); End();
                    Check(finished.Count(k => k == second + ".Succeeded") == 1, "首次限制");
                    return;
                }
                if (id == 89)
                {
                    var human = Unit("JC076");
                    Attach(b, human); Begin();
                    Resolve(x);
                    Check(Council().Counters.GetValueOrDefault("卜卦标志") == 1 && !collected.Contains(second), "秘社标志不能复制");
                    g.CardManager.AddCounter(human, GameMarkers.Time); End();
                    Check(human.Counters.GetValueOrDefault(GameMarkers.Time) == 2 && Fired(second), "宿主对照");
                    return;
                }
                if (b == "BQ041")
                {
                    var blood = Grave("BQ040"); Attach(b);
                    Mark(CouncilMarks.Secret);
                    Begin(); Resolve(x);
                    Check(blood.AttachedTo == x && Act(second, "PayToPreventFollowup"), "饮血后付费");
                    return;
                }
                var listener = Unit(b);
                var equip = id == 84 ? Attach("BH013", Unit("JC076", 2), 2) : Grave("CQ023");
                Mark(CouncilMarks.Secret, 2);
                Hand("JC125", 2);
                Begin(); int hand = HandSize(), enemy = HandSize(2);
                Order(listener);
                Resolve(x, equip);
                Check(equip.AttachedTo == (id == 84 ? listener : x), "结附 " + equip.CurrentZone);
                Check(id == 115 ? !collected.Contains(second) : Fired(second), "结附后续");
                if (id == 53) Check(HandSize() == hand + 1, "抓牌");
                if (id == 84) Check(HandSize(2) == enemy - 1 && equip.EffectiveControllerId == 1, "控制权与弃牌");
            }
            void Move(bool guard)
            {
                if (id is 25 or 56 or 87 or 118)
                {
                    bool task = id is 56 or 87;
                    var mover = id == 118 ? Unit(a) : Core();
                    if (id != 118) g.ZoneManager.MoveToArea(mover, area, 1);
                    var enemy = b == "BQ066" ? Attach(b, Council()) : Unit(b, 2);
                    var x1 = task ? New(a) : id == 118 ? mover : Source();
                    var marked = id == 118 ? Dummy(2, 1) : null;
                    if (id == 118)
                    {
                        var destination = New("BQ112"); Check(g.ZoneManager.PlaceTaskArea(destination, 1), "任务地区");
                        g.ZoneManager.MoveToArea(marked, destination.UID, 2);
                    }
                    if (marked != null) g.CardManager.AddCounter(marked, GameMarkers.Lock);
                    Begin();
                    if (task) { Check(g.ZoneManager.PlaceTaskArea(x1, 1), "任务进场"); End(); }
                    else Resolve(x1, marked, far);
                    Check(mover.ZoneDetailId == (task ? x1.UID : marked?.ZoneDetailId ?? far), "移动核心 " + mover.ZoneDetailId);
                    if (id == 118) Check(!collected.Contains(second) && enemy.CurrentZone == CardZone.AttachedZone, "非核心");
                    else if (b == "BQ066") Check(Fired(second) && enemy.CurrentZone == CardZone.Graveyard && g.AreaManager.GetPowerMark(x1.UID, 1) == 1, "任务标志");
                    else Check(Fired(second) && mover.Counters.ContainsKey(GameMarkers.Lock), "追踪锁定");
                    return;
                }
                var x = Source();
                gw.DeclineTriggerOrder = b == "JC087";
                var v = id is 24 or 149 ? Hide(id == 24 ? b : "JC125", 1) : Unit(b, id == 55 ? 2 : 1);
                if (id == 149) Unit(b, 2);
                var ally = id == 86 ? Unit("BQ030", 1, 1) : Dummy(1, 1);
                if (b == "XQ011") ally.Grant("Attribute", "防御", 6);
                if (id == 117)
                {
                    g.CardManager.AddCounter(ally, GameMarkers.Lock);
                    var hidden = New("JC125", 2); hidden.SetCovert(true); g.ZoneManager.MoveToArea(hidden, far, 2);
                    Begin();
                    Resolve(x, choices: new() { TargetChoice.Card(v.UID), TargetChoice.Card(ally.UID) });
                    Check(Fired(second) && v.ZoneDetailId == far && hidden.CurrentZone == CardZone.Graveyard, "移动消灭");
                    return;
                }
                Begin();
                gw.DeclineTriggerOrder = false;
                int before = v.VersionId;
                if (guard) Disrupt(v);
                if (id == 169)
                {
                    g.CardManager.AddCounter(g.AreaManager.GetAreaInstance(area), GameMarkers.Time, 3);
                    g.AreaManager.AddPowerMark(area, 1, 1);
                    Resolve(x, null, area);
                    Check(Fired(second) && v.Template.UID.StartsWith("ZHWM026"), "区域消灭仍命中");
                    return;
                }
                Order(ally);
                Resolve(x, v, far, ver: before, choices: id == 55 ? new() { TargetChoice.Area(far), TargetChoice.Card(v.UID) } : null);
                if (guard) { Check(v.ZoneDetailId == area && v.VersionId != before, "旧目标跟随换版"); return; }
                if (id == 86) { Check(v.AttachedTo == ally && Fired(second), "到达后结附"); return; }
                Check(v.ZoneDetailId == far, "目标未移动 " + v.CurrentZone + " " + v.ZoneDetailId);
                if (id is 24 or 189) Check(v.IsCovert && !Fired(second), "暗藏不触发");
                if (id == 149) Check(v.Counters.ContainsKey(GameMarkers.Lock) && Fired(second), "暗藏被追踪");
                if (id == 161) Check(Fired(second) && ally.IsCovert, "移动潜伏");
                if (b == "XQ011") Check(Fired(second) && v.IsTapped && ally.CurrentZone == CardZone.Graveyard, "移动横置消灭");
            }
        }
    }
}
