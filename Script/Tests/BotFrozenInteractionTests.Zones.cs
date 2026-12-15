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
            // 多选必须填写 SelectedUids。避免用自动选到的第一张牌冒充指定实例。
            sealed class Driver : IInputGateway
            {
                internal AutoAnswerGateway normal;
                internal List<string> order = new();
                internal int n, limit = 80;
                internal Func<bool> decline;
                public Task<ChoiceResult> RequestChoice(int p, ChoiceRequest q)
                {
                    var opts = q.OptionUids ?? new();
                    var items = order.Where(opts.Contains).Concat(opts).Distinct().ToList();
                    if (++n > limit) throw new InvalidOperationException("选择次数超过固定局面上限");
                    if (q.RequestKind == Kind.SelectTriggerOrder && decline?.Invoke() == true)
                        return Task.FromResult(new ChoiceResult { RequestId = q.RequestId, Cancelled = true });
                    if (q.RequestKind == Kind.SelectHandCards || q.RequestKind == Kind.SelectActivationCost && q.ActivationCost == ActivationCostSlot.SacrificeMany)
                    {
                        int count = q.RequestKind == Kind.SelectHandCards ? Math.Max(q.NumberMin, 1) : q.ActivationSacrificeCount;
                        var result = new ChoiceResult { RequestId = q.RequestId, Confirmed = true, SelectedUid = items.FirstOrDefault() };
                        result.SelectedUids.AddRange(items.Take(count));
                        return Task.FromResult(result);
                    }
                    normal.PreferUid = items.FirstOrDefault();
                    return normal.RequestChoice(p, q);
                }
            }
            Driver Order(params CardInstance[] cards)
            {
                var driver = TestGateway.InstallAny(g, new Driver { normal = gw });
                driver.order.AddRange(cards.Where(t => t != null).Select(t => t.UID));
                return driver;
            }
            void ClearHand(int seat)
            {
                foreach (var t in g.TurnManager.GetHandOf(seat).ToList()) g.ZoneManager.MoveToExiled(t);
            }
            CardInstance Win(string reveal = "BH039")
            {
                ClearHand(1); ClearHand(2); Deck("JC125", 2);
                return Deck(reveal);
            }
            int Tokens(string code) => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count(x => x.Template.UID.StartsWith(code + "_"));
            void Graves()
            {
                if (id == 65)
                {
                    var role = Unit(b);
                    var charm = Attach(a, role);
                    Begin(); var corpse = Grave("JC125");
                    g.CardManager.DestroyInstance(role);
                    End();
                    Check(Fired(first) && Fired(second) && corpse.CurrentZone == CardZone.Hand && role.CurrentZone == CardZone.AreaZone, "回场捡牌");
                    return;
                }
                if (id == 2)
                {
                    // 对抗后只追踪原墓地版本。移出再入墓会先触发一次尸舞。
                    Unit(b); Begin();
                    for (int step = 0; step < 2; step++)
                    {
                        var corpse = Grave("JC125");
                        var expert = New(a);
                        int prior = Tokens("TK001");
                        Win(); Order(corpse);
                        g.ZoneManager.MoveToArea(expert, area, 1);
                        g.TurnManager.FlushStagedTriggersIfIdle();
                        BtFixture.AssertStacked(g, expert);
                        if (step == 1)
                        {
                            g.ZoneManager.MoveToHand(corpse, 1);
                            g.ZoneManager.MoveToGraveyard(corpse, 1);
                        }
                        End();
                        Check(Act(first, "SecretDuel") && Fired(second) && Tokens("TK001") == prior + 1, "每次实际离墓产一个行尸");
                        Check(corpse.CurrentZone == (step == 0 ? CardZone.AreaZone : CardZone.Graveyard), "重新入墓不得复用旧版本");
                        g.ZoneManager.MoveToExiled(expert);
                        Begin();
                    }
                    return;
                }
                var x = a switch
                {
                    "BQ082" => New(a),
                    "WM037" or "BH036" or "BH054" => Hand(a),
                    "BH045" => Attach(a),
                    _ => Source()
                };
                if (id is 33 or 64 or 95 or 126)
                {
                    Unit(b); Begin();
                    var corpse = Grave("JC125"); Win();
                    g.AreaManager.AddPowerMark(area, 1, 2);
                    int start = Tokens("TK001");
                    Resolve(x, corpse, area);
                    Check(corpse.CurrentZone == (id is 33 or 64 ? CardZone.Hand : CardZone.Deck) && Fired(second) && Tokens("TK001") == start + 1, "实际离墓 " + corpse.CurrentZone);
                    return;
                }
                if (id is 3 or 7 or 34 or 38 or 69 or 96 or 127 or 131)
                {
                    if (a == "CQ009") { Win(); g.EffectEngine.PmStartSecretDuelAsync(1).GetAwaiter().GetResult(); End(); Check(g.EffectEngine.HasWonSecretDuelThisTurn(1), "对抗前置"); }
                    Mark(CouncilMarks.Secret);
                    if (a == "BQ084" || b == "BQ018") g.TurnManager.SealCard(Hand("BQ009"), Council());
                    bool passive = b is "CQ029" or "WM060" or "JZ071";
                    var helper = passive || id == 96 ? Unit(b) : Dummy();
                    Begin();
                    var victim = id == 96 ? helper : Grave(id switch { 7 => "WM026", 38 => "JC087", 69 => "BQ079", 131 => "WM003", _ => b });
                    var grave = Grave("JC125");
                    Order(grave);
                    Resolve(x, victim, area);
                    Check(victim.CurrentZone == CardZone.AreaZone, "未进场 " + victim.CurrentZone);
                    Check(id == 69 ? !collected.Contains(second) : id == 3 ? Act(second, "PayToPreventFollowup") : Fired(second), "进场监听");
                    return;
                }
                CardInstance watcher = b switch
                {
                    "BH045" => Attach(b),
                    "BQ010" or "BQ027" or "BQ034" or "BQ081" => null,
                    _ => Unit(b)
                };
                Begin();
                var target = id switch
                {
                    10 or 78 => Grave("JC125"),
                    72 or 103 => Unit("JC032"),
                    99 => Hide("JC125"),
                    _ => Dummy(2)
                };
                var prey = Grave(id is 72 or 103 ? "BQ040" : "JC125");
                if (id == 72) g.CardManager.AddCounter(Council(), GameMarkers.Time, 4);
                g.AreaManager.AddPowerMark(area, 2, 2);
                Begin();
                var shown = Win(watcher == null ? b : "BH039");
                if (id == 72) Hand("JC125");
                if (id == 47) g.CardManager.AddCounter(Council(), "卜卦标志");
                var pay = id == 68 ? Hand("WM041") : null;
                Order(shown, target, prey, pay);
                if (id == 68)
                {
                    Check(g.EffectEngine.ActivateAbility(x, Find(x, first), null), "秘社启动");
                    End();
                }
                else if (a == "BQ082")
                {
                    g.ZoneManager.MoveToArea(x, area, 1); End();
                    Check(target.CurrentZone == CardZone.AreaZone && target.IsTapped, "毒药专家胜后横置回场");
                }
                else Resolve(x, id is 6 or 37 or 140 ? target : null, area, 2);
                Check(Act(first, "SecretDuel") && Fired(second), "对抗链 " + shown.CurrentZone);
                if (b == "XG030")
                {
                    Check(shown.CurrentZone == CardZone.SealedZone, "首次对抗封印");
                    var again = Win();
                    g.EffectEngine.PmStartSecretDuelAsync(1).GetAwaiter().GetResult(); End();
                    Check(again.CurrentZone == CardZone.Deck && finished.Count(z => z == second + ".Succeeded") == 1, "同回合第二次不得封印");
                }
                if (b == "BH045") Check(prey.CurrentZone == CardZone.Hand, "胜后回手");
                if (b == "CQ036") Check(watcher.IconMarkCount("黑刀") > 0, "胜后黑刀");
                if (b is "BQ010" or "BQ007") Check(shown.SealedBy == Council(), "展示牌封印");
                if (b is "BQ027" or "BQ034") Check(prey.AttachedTo == target, "饮血目标");
            }
            void Zones()
            {
                var x = id is 82 or 113 or 144 ? Hide(a, 1) : id == 110 ? Attach(a, Unit("JC076")) : Source();
                Begin();
                if (id is 17 or 48 or 79 or 105 or 110 or 141)
                {
                    var y = id == 105 ? Deck(b) : Unit(b);
                    if (id == 105) g.AreaManager.GetAreaInstance(area).Grant("SubCategory", "水域");
                    var top = id == 105 ? y : Deck("JC125");
                    var payment = Hand("JC076");
                    Begin(); Order(payment);
                    if (id == 110) { g.CardManager.DestroyInstance(x.AttachedTo); End(); }
                    else Resolve(x, null, area, 1, choices: id == 17 ? new() { TargetChoice.Area(area), TargetChoice.Empty } : null);
                    Check(Fired(second), "磨牌后续 " + top.CurrentZone);
                    if (id == 105) Check(top.CurrentZone == CardZone.AreaZone, "鱼回场");
                    else Check(top.CurrentZone == CardZone.Graveyard && payment.CurrentZone == CardZone.Graveyard && finished.Count(s => s == second + ".Succeeded") == 1, "同批只触发一次 " + payment.CurrentZone);
                    return;
                }
                if (id is 12 or 21 or 43 or 52 or 74 or 83 or 114 or 136 or 145)
                {
                    int p = id is 74 or 83 or 136 or 145 ? 2 : 1;
                    var other = Unit("JC076");
                    if (id == 12) Attach("BQ091");
                    if (id == 43) Unit(b);
                    if (id == 74) g.AreaManager.GetAreaInstance(area).Grant("SubCategory", "水域");
                    ClearHand(p);
                    var item = Hand(id == 43 ? "XQ046" : b, p);
                    Begin(); Order(item, other);
                    Resolve(x, null, area, p);
                    Check(Fired(second), "弃牌后续 " + item.CurrentZone);
                    if (id == 21) Check(item.AttachedTo == other, "弃牌后结附");
                    if (id is 83 or 145) Check(item.CurrentZone == (id == 83 ? CardZone.AttachedZone : CardZone.AreaZone), "被迫弃牌回场");
                    if (id == 136) Check(item.CurrentZone == CardZone.Deck, "转生");
                    return;
                }
                var listener = b == "JZ023" ? Unit(b) : b == "JZ029" ? Attach(b, Council()) : null;
                if (id == 19) Grave("BQ079");
                if (id == 82) g.AreaManager.GetAreaInstance(area).Grant("SubCategory", "水域");
                var victim = a is "JC041" or "LC002" ? x : Hide(b == "JZ023" ? "WM024" : b, 1);
                Mark(CouncilMarks.Exposed, 1, 2);
                var local = Unit("JC125", 2);
                Hand("JC076", 2);
                Begin();
                gw.PreferUid = local.UID;
                Resolve(x, victim, area);
                Check(!victim.IsCovert && (id is 82 or 113 or 144 ? !collected.Contains(second) : Fired(second)), "现身链 " + victim.CurrentZone);
            }
        }
    }
}
