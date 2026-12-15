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
            // id 与 Cases 中的牌号、效果和模式绑定到冻结清单。a 发起，b 监听或承担费用，c 干扰或闭环。
            // Begin 在布置完成后清空局部计数，完整引擎轨迹仍包含布置阶段。
            readonly int id, mode;
            readonly string a, b, c, first, second, third;
            readonly GameInitializer g = BtFixture.Game();
            readonly AutoAnswerGateway gw = new();
            readonly List<string> ops = new(), finished = new(), collected = new();
            string area => Area(g);
            string far => Area(g, 1);
            string Detail => $"{id} 收集={string.Join(",", collected.TakeLast(6))} 结算={string.Join(",", finished.TakeLast(6))} 动作={string.Join(",", ops.TakeLast(7))}";
            internal Trial(int n, string left, string right, string guard, string source, int m, string follow, string interference)
            {
                (id, a, b, c, first, mode, second, third) = (n, left, right, guard, source, m, follow, interference);
                TestGateway.InstallAny(g, gw);
                g.EffectEngine.OnActionDispatched += (d, v) => ops.Add(d.EffectId + "." + v);
                g.TurnManager.OnStackEntryFinished += e => finished.Add((e.StackEffect?.EffectDataRef?.EffectId ??
                    e.EffectDataEffect?.EffectId ?? e.SourceCard?.Template.UID) + "." + e.HistoryOutcome);
            }
            void Check(bool value, string what) { if (!value) Assert.IsTrue(false, what + " " + Detail); }
            static PlayerCardData Card(string code) => ChoiceSpecTextSource.LoadByCardId(code);
            CardInstance New(string code, int p = 1) => g.CardManager.CreateCardInstance(Card(code), p);
            CardInstance Unit(string code, int p = 1, int zone = 0) => Field(g, Card(code), p, zone);
            CardInstance Dummy(int p = 1, int zone = 0, params string[] types) => Field(g, Probe("受测角色", types), p, zone);
            CardInstance Hand(string code, int p = 1) { var u = New(code, p); g.ZoneManager.MoveToHand(u, p); return u; }
            CardInstance Grave(string code, int p = 1) { var u = New(code, p); g.ZoneManager.MoveToGraveyard(u, p); return u; }
            CardInstance Deck(string code, int p = 1) { var u = New(code, p); g.TurnManager.ReturnCardToDeck(u, p, true); return u; }
            CardInstance Council(int p = 1) => CouncilMarks.GetCouncil(g.ZoneManager, p);
            void Mark(string key, int count = 1, int p = 1) => CouncilMarks.Add(g.ZoneManager, g.CardManager, p, key, count);
            CardInstance Attach(string code, CardInstance host = null, int p = 1)
            {
                var source = New(code, p);
                g.ZoneManager.AttachAndRegister(source, host, host == null ? area : null);
                return source;
            }
            CardInstance Source(int p = 1)
            {
                if (a.StartsWith("MS"))
                {
                    Check(g.EffectEngine.ReplaceCouncil(p, ChoiceSpecTextSource.LoadCouncilByCardId(a)), a);
                    return Council(p);
                }
                var template = Card(a);
                if (template.CategoryFlag.HasFlag(CardCategory.Sorcery))
                {
                    var spell = New(a, p);
                    g.ZoneManager.MoveToStack(spell, p);
                    return spell;
                }
                if (template.CategoryFlag.HasFlag(CardCategory.Attachment)) return Attach(a, Council(p), p);
                return Unit(a, p);
            }
            static EffectData Find(CardInstance src, string eid)
            {
                if (src.Template is CouncilCardData t)
                    return t.ActivationOptions.SelectMany(o => o.EffectDataList).Concat(t.TurnStartEffectList ?? new()).Concat(t.StaticEffectList ?? new()).First(e => e.EffectId == eid);
                return src.PlayerTemplate.EffectDataList.SelectMany(e => new[] { e, e.GrantedAbility })
                    .First(e => e?.EffectId == eid);
            }
            void Begin()
            {
                End();
                ops.Clear(); finished.Clear(); collected.Clear();
                BtFixture.Action(g);
            }
            void End()
            {
                g.TurnManager.FlushStagedTriggersIfIdle();
                Settle(g);
                Check(!g.TurnManager.IsAtomicLocked, "残留原子锁");
            }
            bool Fired(string effect) => finished.Contains(effect + ".Succeeded");
            bool Act(string effect, string verb) => ops.Contains(effect + "." + verb);
            // 只隔离测试已登记效果的结算。需要验证宣告、费用、响应时，单独调用生产入口。
            void Resolve(CardInstance src, CardInstance target = null, string zone = null, int player = -1, string eid = null,
                         int ver = -1, CardInstance owner = null, int pick = -1, List<TargetChoice> choices = null, StackEntry declaration = null)
            {
                var data = Find(src, eid ?? first);
                int index = pick >= 0 ? pick : eid == null ? mode : 0;
                if (data.HasEachPlayerItems) { var part = data.EachPlayerItems[index]; data = part.Effect ?? new EffectData { EffectId = data.EffectId, Timing = data.Timing, Target = part.Target, Actions = part.Actions }; }
                else if (data.HasModes && data.ModeAt(index).Effect != null) data = data.ModeAt(index).Effect;
                g.EffectEngine.ResolveEffect(data, owner ?? src, target, zone, -1, ver >= 0 ? ver : target?.VersionId ?? -1,
                    1, choices, data.HasModes ? index : 0, player, (owner ?? src).VersionId, coreAbilityDeclaration: declaration);
                End();
            }
            void Watch(Action body)
            {
                var old = TriggerRegistry.OnTestCollected;
                try
                {
                    TriggerRegistry.OnTestCollected = e => { old?.Invoke(e); collected.Add(e.EffectDataRef.EffectId); };
                    body();
                }
                finally { TriggerRegistry.OnTestCollected = old; }
            }
            internal void Run() => Watch(Execute);
            void Both(Action<Trial, bool> run)
            {
                run(this, false);
                if (c == "-") return;
                var next = new Trial(id, a, b, c, first, mode, second, third);
                // 对照与干扰必须是两份独立开局。
                next.Watch(() => run(next, true));
            }
            CardInstance Hide(string code, int p = 2)
            {
                var u = New(code, p); u.SetCovert(true); g.ZoneManager.MoveToArea(u, area, p);
                Check(u.IsCovert, "暗藏布置"); return u;
            }
            int HandSize(int p = 1) => g.TurnManager.GetHandOf(p).Count;
            int DeckSize(int p = 1) => g.TurnManager.GetDeckOf(p).Count;
            void Disrupt(CardInstance victim)
            {
                var seat = victim.ControllerId;
                var shield = c == "BH014" ? Attach(c, Dummy(seat), seat) : Hand(c, seat);
                if (c == "BH054") Mark(CouncilMarks.Secret, 1, seat);
                Resolve(shield, c == "BH014" ? null : victim, eid: third);
                Check(Act(third, c is "JZ005" or "BH054" ? "Flicker" : "PreventDestructionUntilTurnEnd"), "未干扰");
            }
            void Execute()
            {
                switch (id)
                {
                    case 1 or 32 or 63 or 94 or 125: Discount(); break;
                    case 28 or 59 or 90 or 121: Draw(); break;
                    case 23 or 54 or 85 or 116 or 147: Trauma(); break;
                    case 13 or 44 or 75 or 106 or 137 or 154 or 157 or 158 or 162 or 166 or 170 or 174 or 177 or 178 or 182 or 186 or 190 or 194 or 197 or 198:
                        Both((t, r) => t.Damage(r)); break;
                    case 4 or 35 or 66 or 97 or 128 or 152 or 153 or 156 or 160 or 164 or 168 or 172 or 176 or 180 or 184 or 185 or 188 or 192 or 196 or 200 or 18 or 49 or 80 or 111 or 142: Both((t, r) => t.Death(r)); break;
                    case 11 or 42 or 73 or 104 or 135 or 29 or 60 or 91 or 122 or 31 or 62 or 93 or 124 or 30 or 61 or 92 or 123 or 165 or 181 or 193: Both((t, r) => t.State(r)); break;
                    case 6 or 10 or 16 or 37 or 41 or 47 or 68 or 72 or 78 or 99 or 103 or 109 or 130 or 134 or 140 or 2 or 33 or 64 or 95 or 126 or 3 or 7 or 34 or 38 or 65 or 69 or 96 or 127 or 131: Graves(); break;
                    case 17 or 48 or 79 or 105 or 110 or 141 or 12 or 21 or 43 or 52 or 74 or 83 or 114 or 136 or 145 or 19 or 20 or 50 or 51 or 81 or 82 or 112 or 113 or 143 or 144: Zones(); break;
                    case 8 or 39 or 70 or 101 or 132: Generate(); break;
                    case 14 or 26 or 45 or 57 or 76 or 88 or 107 or 119 or 138 or 150: Invoke(); break;
                    case 9 or 15 or 40 or 46 or 71 or 77 or 102 or 108 or 133 or 139: Seal(); break;
                    case 5 or 36 or 67 or 98 or 129 or 151 or 155 or 159 or 163 or 167 or 171 or 175 or 179 or 183 or 187 or 191 or 195 or 199: Counter(); break;
                    case 22 or 53 or 84 or 115 or 146 or 27 or 58 or 89 or 100 or 120: Board(); break;
                    case 24 or 25 or 55 or 56 or 86 or 87 or 117 or 118 or 148 or 149 or 161 or 169 or 173 or 189: Both((t, r) => t.Move(r)); break;
                    default: throw new InvalidOperationException("未分组" + id);
                }
            }


        }
    }
}
