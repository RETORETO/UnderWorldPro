using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【B-2 增量快照 · 2026-11-10】服务端只发 `Zones` 的差量、客户端还原成完整快照。
    ///
    /// 背景：整份快照 ~103KB，实测单张 `ZoneCardRef` 序列化 **957 字节**、场内 **116~147 张**
    /// ⇒ `Zones` 就吃掉 95% 上下。把 `Zones` 做成增量后，单次意图的报文能降到个位数 KB。
    ///
    /// 与已被撤回的 B-3（同帧合并推送）的区别，也是本套件守的核心性质：**无损**。
    /// 增量只是"同样的状态用更少字节表达"，客户端还原后才进既有链路，
    /// 不存在"丢掉爆发中的中间态"（那条路让 `ArenaPoseLedger`/`CardTransitionPlanner` 的起点判据失效）。
    ///
    /// 守门清单：
    ///  1. 指纹覆盖 `ZoneCardRef` **全部** public 字段（反射逐个改值，漏一个就报字段名）；
    ///  2. 增量还原结果与全量**逐字相同**（构造 增/改/删 三种变化）；
    ///  3. 连续增量链（含关键帧插入）逐步都能还原成同一时刻的全量；
    ///  4. 报文体积：120 张卡改 1 张 ⇒ 增量显著小于全量；
    ///  5. 缺基准 / 基准失配时**拒绝**该包（宁可停在上一帧，不拼脏状态）；
    ///  6. 座位重绑后第一包必为全量（新客户端没有基准）；
    ///  7. 真实 `MatchHost` 链路：第一包 `SNAP:`、第二包 `SNAPD:`，客户端还原与过滤后快照一致；
    ///  8. **信息隔离**：增量里不得出现对手隐藏手牌的卡面字段；
    ///  9. 源码契约：两条下发路径与客户端分发都必须走统一入口。
    /// </summary>
    public class SnapshotDeltaTests : TestRunner
    {
        // ==================== 1) 指纹必须覆盖全部字段 ====================

        /// <summary>
        /// 🔴 本套件最重要的一条：`ZoneCardRef` 以后每加一个字段，`ZoneCardHash` 必须同步加一行。
        /// 做法：反射取出全部 public 实例字段，逐个在新实例上改成"非默认值"，断言指纹必须变化。
        /// 某字段没进指纹 ⇒ 两卡指纹相同 ⇒ 这里直接报出字段名。
        /// </summary>
        public void Test指纹覆盖ZoneCardRef全部字段()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var fields = new List<MemberInfo>(typeof(ZoneCardRef).GetFields(flags));
            fields.AddRange(typeof(ZoneCardRef).GetProperties(flags));
            Assert.IsTrue(fields.Count >= 40, "前置：ZoneCardRef 应有 40+ 个 public 字段，实际 " + fields.Count);

            var missing = new List<string>();
            foreach (var f in fields)
            {
                var a = new ZoneCardRef();
                var b = new ZoneCardRef();
                Mutate(f, b);
                if (ZoneCardHash.Of(a) == ZoneCardHash.Of(b)) missing.Add(f.Name);
            }

            Assert.AreEqual(0, missing.Count,
                "以下字段没有进入 `ZoneCardHash`（改动它们不会触发重新下发，客户端会一直显示旧值）："
                + string.Join(", ", missing));
        }

        /// <summary>
        /// 【闪烁·2026-11-22】`Flicker`（潜伏→立刻现身）**净朝向不变**，两份快照的 `IsCovert` 完全相同；
        /// 唯一变得是累计翻面次数。`Changed` 不认它 ⇒ `cmds` 为空 ⇒ `ArenaOl` 走零变化捷径、
        /// 整层卡片都不重建 ⇒ 玩家看到"闪烁什么都没发生"（用户报障）。
        /// ★负例：删掉 `SnapshotDiff.Changed` 里 `p.FaceFlipCount != n.FaceFlipCount` 那一行 ⇒ 本用例红。
        /// </summary>
        public void Test闪烁只改翻面计数也必须产出更新指令()
        {
            var prev = Snap(1, Card("a", 1, 1));
            var next = Snap(1, Card("a", 1, 1));
            next.Zones[0].FaceFlipCount = prev.Zones[0].FaceFlipCount + 2;   // 翻两次、净朝向不变
            Assert.IsFalse(next.Zones[0].IsCovert, "前置：仍是正面（只比 IsCovert 判不出来）");

            var cmds = SnapshotDiff.Diff(prev, next);
            Assert.AreEqual(1, cmds.Count,
                $"只该产出 1 条 `UpdateCard`（实得 {cmds.Count} 条）——"
                + "零变化捷径会让闪烁**完全没有动画**");
            Assert.AreEqual(RenderCommand.CmdKind.UpdateCard, cmds[0].Kind, "应为卡面更新");
        }

        /// <summary>反射改值：给每个字段类型一个"一定与默认值不同"的取值。</summary>
        public void Test延迟集合保持空值指纹和本地副本隔离()
        {
            var source = new ZoneCardRef();
            long empty = ZoneCardHash.Of(source);
            Assert.IsTrue(source._counters.IsDeferred && source._staticFlags.IsDeferred);
            var left = source.CopyForLocal();
            _ = source.Counters;
            _ = source.StaticFlags;
            Assert.AreEqual(empty, ZoneCardHash.Of(source));
            var right = source.CopyForLocal();
            left.StaticFlags.Add(1);
            right.Counters["x"] = 2;
            Assert.AreEqual(0, left.Counters.Count);
            Assert.AreEqual(0, right.StaticFlags.Count);
            Assert.AreEqual(empty, ZoneCardHash.Of(source));
            var wire = SnapshotSerializer.Serialize(new GameSnapshot { Zones = new List<ZoneCardRef> { new() } });
            Assert.IsTrue(wire.Contains("\"staticFlags\":[]") && wire.Contains("\"counters\":{}"));
            Assert.AreEqual(empty, ZoneCardHash.Of(SnapshotSerializer.Deserialize(wire).Zones[0]));
            source.Counters = null;
            Assert.IsTrue(empty != ZoneCardHash.Of(source));
            Assert.IsTrue(source.CopyForLocal().Counters == null);
            source.UsedAbilityIds.Add("action");
            source.GrantedAttributes["x"] = 1;
            var other = source.CopyForLocal();
            other.UsedAbilityIds.Clear();
            other.GrantedAttributes["x"] = 2;
            Assert.AreEqual(1, source.UsedAbilityIds.Count);
            Assert.AreEqual(1, source.GrantedAttributes["x"]);
            Assert.IsTrue(other.Counters == null && other._opportunityIds.IsDeferred);
        }

        private static void Mutate(MemberInfo f, ZoneCardRef target)
        {
            var field = f as FieldInfo;
            var property = f as PropertyInfo;
            var t = field?.FieldType ?? property.PropertyType;
            object Get() => field != null ? field.GetValue(target) : property.GetValue(target);
            void Set(object value)
            {
                if (field != null) field.SetValue(target, value);
                else property.SetValue(target, value);
            }
            if (Nullable.GetUnderlyingType(t) is Type underlying) { Set(ProbeValue(underlying)); return; }
            if (t == typeof(string)) { Set("probe"); return; }
            if (t == typeof(int)) { Set(12345); return; }
            if (t == typeof(bool)) { Set(true); return; }
            if (t.IsEnum) { Set(Enum.ToObject(t, 1)); return; }

            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                var elem = t.GetGenericArguments()[0];
                var list = (IList)Get();
                if (list == null)
                {
                    list = (IList)Activator.CreateInstance(t);
                    Set(list);
                }
                list.Add(ProbeValue(elem));
                return;
            }

            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var dict = (IDictionary)Get();
                if (dict == null)
                {
                    dict = (IDictionary)Activator.CreateInstance(t);
                    Set(dict);
                }
                dict["__probe"] = 1;
                return;
            }

            throw new AssertFailedException($"`{f.Name}` 的类型 {t.Name} 未纳入本用例的改值方案 —— 请在此补一条，否则该字段是否进入指纹无法被证明");
        }

        private static object ProbeValue(Type t)
        {
            if (t == typeof(string)) return "probe";
            if (t == typeof(int)) return 7;
            if (t == typeof(bool)) return true;
            if (t.IsEnum) return Enum.ToObject(t, 1);
            throw new AssertFailedException("列表元素类型 " + t.Name + " 未纳入改值方案");
        }

        // ==================== 2) 还原结果 == 全量（增/改/删 全覆盖） ====================

        public void Test增量还原与全量逐字相同()
        {
            var v1 = Snap(1, Card("a", 1, 3), Card("b", 2, 4));
            var stream = new SnapshotStreamState();
            string m1 = stream.BuildWire(v1);
            Assert.IsTrue(m1.StartsWith(SnapshotSerializer.SnapPrefix, StringComparison.Ordinal),
                "第一包必须是全量（客户端没有基准）");

            // 第二份：a 改数值、b 移区、c 新增、a 之外都没删（再补一份把 b 删掉的验删除）
            var v2 = Snap(2, Card("a", 1, 9), Card("c", 3, 5));
            string m2 = stream.BuildWire(v2);
            Assert.IsTrue(m2.StartsWith(SnapshotSerializer.DeltaPrefix, StringComparison.Ordinal),
                "第二包必须是增量");

            var asm = new SnapshotStreamAssembler();
            Assert.IsTrue(asm.TryAccept(m1, out var got1), "全量应被采纳：" + asm.LastError);
            Assert.IsTrue(asm.TryAccept(m2, out var got2), "增量应被采纳：" + asm.LastError);

            Assert.AreEqual(Bundle(v1), Bundle(got1), "第一包还原结果应与全量逐字相同");
            Assert.AreEqual(Bundle(v2), Bundle(got2), "增量还原结果应与全量逐字相同（含新增/变化/删除）");
        }

        public void Test公开历史顺序及暗置牌事件固定脱敏()
        {
            var turn = new TurnManager();
            var stack = new StackManager();
            var zone = new ZoneManager();
            using var template = new PlayerCardData { CardName = "只在展示后公开", UID = "history_private_template" };
            try
            {
                turn.SetStackManager(stack);
                turn.SetZoneManager(zone);
                var card = new CardInstance(template, "history_private_instance");
                var play = new StackEntry
                {
                    IsCard = true, PlayFaceDown = true, ControllerId = 1, OwnerId = 1,
                    Kind = ResolveKind.EventToGraveyard, SourceCard = card, TargetPlayerId = 2,
                };
                Assert.IsTrue(stack.Push(play));
                var beforeReveal = turn.ToSnapshot();
                Assert.AreEqual(PublicHistoryKind.Play, beforeReveal.PublicHistory[0].Kind);
                Assert.IsTrue(beforeReveal.PublicHistory[0].PublicName == null);
                Assert.IsTrue(beforeReveal.PublicHistory[0].TargetText == null);

                turn.RecordPublicReveal(card, 1);
                turn.RecordPublicTermination(play);
                var full = turn.ToSnapshot();
                var one = SnapshotFilter.ForPlayer(full, 1);
                var two = SnapshotFilter.ForPlayer(full, 2);
                var window = one.PublicHistory;
                Assert.AreEqual(3, window.Count);
                Assert.AreEqual(PublicHistoryKind.Reveal, window[1].Kind);
                Assert.AreEqual("只在展示后公开", window[1].PublicName);
                Assert.AreEqual(one.RevealLog[0].Seq, window[1].RevealSeq);
                Assert.AreEqual(PublicHistoryKind.Terminated, window[2].Kind);
                Assert.AreEqual(window[0].Seq, window[2].ActionSeq);
                Assert.IsTrue(window[0].PublicName == null && window[2].PublicName == null);

                var stream = new SnapshotStreamState();
                var assembler = new SnapshotStreamAssembler();
                Assert.IsTrue(assembler.TryAccept(stream.BuildWire(SnapshotFilter.ForPlayer(beforeReveal, 2)), out _));
                Assert.IsTrue(assembler.TryAccept(stream.BuildWire(two), out var received));
                Assert.AreEqual(window[1].PublicName, received.PublicHistory[1].PublicName);
                Assert.AreEqual(window[2].Seq, received.PublicHistory[2].Seq);
                Assert.IsTrue(received.PublicHistory[0].PublicName == null && received.PublicHistory[2].PublicName == null);
                Assert.AreEqual(one.PublicHistoryMatchId, received.PublicHistoryMatchId);
            }
            finally
            {
                turn.Free();
                stack.Free();
                zone.Free();
            }
        }

        public void Test公开发动与结算在客户端保留效果目标和结果()
        {
            var turn = new TurnManager();
            var stack = new StackManager();
            using var template = new PlayerCardData { CardName = "见证者", UID = "history_public_template" };
            using var inspection = new PlayerCardData { CardName = "history_private_inspection" };
            try
            {
                turn.SetStackManager(stack);
                var card = new CardInstance(template, "history_public_instance") { CurrentZone = CardZone.AreaZone };
                var ability = new StackEntry
                {
                    FromActivation = true, ControllerId = 1, OwnerId = 1, Kind = ResolveKind.Trigger,
                    SourceCard = card, TargetPlayerId = 2,
                    EffectDataEffect = new Script.Data.Effects.EffectData { CardText = "目标玩家抓一张牌。" },
                    OnResolve = () =>
                    {
                        turn.RecordHistoryInspection(1, new[]
                        {
                            new CardInstance(inspection, "inspect_card"),
                        });
                        turn.RecordPublicIncompleteEffect();
                    },
                };
                Assert.IsTrue(stack.Push(ability));
                var stream = new SnapshotStreamState();
                var assembler = new SnapshotStreamAssembler();
                Assert.IsTrue(assembler.TryAccept(stream.BuildWire(SnapshotFilter.ForPlayer(turn.ToSnapshot(), 2)), out _));
                typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(turn, null);
                Assert.IsTrue(assembler.TryAccept(stream.BuildWire(SnapshotFilter.ForPlayer(turn.ToSnapshot(), 2)), out var received));
                var declaration = received.PublicHistory[0];
                var result = received.PublicHistory[1];
                Assert.AreEqual(PublicHistoryKind.Activate, declaration.Kind);
                Assert.AreEqual("见证者", declaration.PublicName);
                Assert.AreEqual("目标玩家抓一张牌。", declaration.EffectText);
                Assert.AreEqual("2 号玩家", declaration.TargetText);
                Assert.AreEqual(PublicHistoryKind.Resolved, result.Kind);
                Assert.AreEqual(declaration.Seq, result.ActionSeq);
                Assert.AreEqual(declaration.EffectText, result.EffectText);
                Assert.AreEqual(declaration.TargetText, result.TargetText);
                Assert.AreEqual(PublicHistoryOutcome.Incomplete, result.Outcome);
                Assert.IsFalse(Bundle(received).Contains("history_private_inspection", StringComparison.Ordinal));
                var own = SnapshotFilter.ForPlayer(turn.ToSnapshot(), 1);
                Assert.IsTrue(own.PublicHistory[1].ResultForViewer(1).Contains("history_private_inspection", StringComparison.Ordinal));
            }
            finally
            {
                turn.Free();
                stack.Free();
            }
        }

        public void Test秘密计划与现身按不同动作显示且秘密计划只向控制者发牌名()
        {
            var turn = new TurnManager();
            var stack = new StackManager();
            using var plan = new PlayerCardData { CardName = "history_plan_face", UID = "history_plan_template", SecretPlan = true };
            using var covert = new PlayerCardData { CardName = "现身测试角色", UID = "history_covert_template" };
            try
            {
                turn.SetStackManager(stack);
                var secret = new StackEntry(1, new CardInstance(plan, "history_plan_instance"))
                {
                    Kind = ResolveKind.Attachment, PlayFaceDown = true,
                };
                Assert.IsTrue(stack.Push(secret));
                turn.RecordPublicTermination(secret);
                var actualReveal = new StackEntry(2, new CardInstance(covert, "history_covert_instance"))
                {
                    Kind = ResolveKind.AmbushReveal,
                };
                Assert.IsTrue(stack.Push(actualReveal));

                var full = turn.ToSnapshot();
                var owner = SnapshotFilter.ForPlayer(full, 1);
                var opponent = SnapshotFilter.ForPlayer(full, 2);
                Assert.AreEqual(PublicHistoryKind.PlayPlan, owner.PublicHistory[0].Kind);
                Assert.AreEqual("history_plan_face", owner.PublicHistory[0].NameForViewer(1));
                Assert.AreEqual("history_plan_face", owner.PublicHistory[1].NameForViewer(1));
                Assert.IsNull(owner.PublicHistory[0].PublicName);
                Assert.IsNull(SnapshotFilter.ForPlayer(owner, 2).PublicHistory[0].NameForViewer(2));
                Assert.IsNull(opponent.PublicHistory[0].PublicName);
                Assert.IsNull(opponent.PublicHistory[1].PublicName);
                Assert.IsFalse(Bundle(opponent).Contains("history_plan_face", StringComparison.Ordinal));
                Assert.IsFalse(Bundle(new GameSnapshot { PublicHistory = full.PublicHistory })
                    .Contains("history_plan_face", StringComparison.Ordinal),
                    "未经按座位投影的正式历史字段也不能带私密牌名");
                Assert.AreEqual(PublicHistoryKind.RevealCovert, opponent.PublicHistory[2].Kind);
                Assert.AreEqual("现身测试角色", opponent.PublicHistory[2].PublicName);
            }
            finally
            {
                turn.Free();
                stack.Free();
            }
        }

        public void Test历史关闭时缓存结算并在首次打开时合并()
        {
            var drawer = new Script.UI.MatchHistoryDrawer();
            GameManager.Instance.AddChild(drawer);
            try
            {
                var snapshot = new GameSnapshot { PublicHistoryMatchId = "history-lazy-" + Guid.NewGuid() };
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 1, Turn = 1, Kind = PublicHistoryKind.Activate, Seat = 1, PublicName = "来源",
                });
                drawer.ApplySnapshot(snapshot, 1);
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 2, Turn = 1, Kind = PublicHistoryKind.TargetLost, ActionSeq = 1, SettlementOrder = 1,
                });
                drawer.ApplySnapshot(snapshot, 1);
                var entry = drawer.GetChildren().OfType<Button>().First();
                Assert.AreEqual("操作历史 · 1", entry.Text);
                entry.EmitSignal(BaseButton.SignalName.Pressed);
                var rows = drawer.FindChildren("HistoryAction", "PanelContainer", true, false);
                Assert.AreEqual(1, rows.Count);
                Assert.IsTrue(rows[0].FindChildren("*", "Label", true, false).OfType<Label>()
                    .Any(label => label.Text == "目标失效，跳过结算"));
            }
            finally { drawer.Free(); }
        }

        public void Test历史面板将交错响应的结果与目标放回原框()
        {
            var drawer = new Script.UI.MatchHistoryDrawer();
            GameManager.Instance.AddChild(drawer);
            try
            {
                var snapshot = new GameSnapshot { PublicHistoryMatchId = "history-ui-" + Guid.NewGuid() };
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 1, Turn = 1, Kind = PublicHistoryKind.Activate, Seat = 1,
                    PublicName = "来源", TargetText = "〈地区〉的暗藏者",
                });
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 2, Turn = 1, Kind = PublicHistoryKind.Play, Seat = 2, PublicName = "响应",
                });
                drawer.ApplySnapshot(snapshot, 1);
                Assert.AreEqual(0, drawer.FindChildren("HistoryAction", "PanelContainer", true, false).Count,
                    "关闭历史时不应创建隐藏的记录卡片");
                var entry = drawer.GetChildren().OfType<Button>().First();
                entry.EmitSignal(BaseButton.SignalName.Pressed);
                var frames = drawer.FindChildren("HistoryAction", "PanelContainer", true, false);
                Assert.AreEqual(2, frames.Count);
                var first = frames[0];
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 3, Turn = 1, Kind = PublicHistoryKind.Resolved, ActionSeq = 2, SettlementOrder = 1,
                    Outcome = PublicHistoryOutcome.Succeeded,
                });
                snapshot.PublicHistory.Add(new PublicHistoryEvent
                {
                    Seq = 4, Turn = 1, Kind = PublicHistoryKind.TargetLost, ActionSeq = 1, SettlementOrder = 2,
                });
                drawer.ApplySnapshot(snapshot, 1);
                drawer.ApplySnapshot(snapshot, 1);
                Assert.AreEqual(2, drawer.FindChildren("HistoryAction", "PanelContainer", true, false).Count);
                var text = new List<string>();
                foreach (var node in first.FindChildren("*", "Label", true, false))
                    if (node is Label label) text.Add(label.Text);
                Assert.IsTrue(text.Contains("目标　〈地区〉的暗藏者"));
                Assert.IsTrue(text.Contains("目标失效，跳过结算"));
                Assert.IsTrue(text.Contains("本回合第 2 项结算"));
            }
            finally
            {
                drawer.Free();
            }
        }

        public void Test背面计划推进仍保持历史匿名()
        {
            var game = NewGame(229);
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            turn.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 3);
            using var template = new PlayerCardData
            {
                UID = "history_advance_template", CardName = "history_advance_private",
                CategoryFlag = CardCategory.Attachment, CanAdvance = true, SecretPlan = true, _effectsInjected = true,
            };
            template.SubCategories.Add("计划");
            var plan = game.CardManager.CreateCardInstance(template, 1);
            var council = Script.Manager.CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.ZoneManager.AttachAndRegister(plan, council);
            Script.Manager.SecretPlanRule.SetFaceDown(plan, true);
            Assert.IsTrue(turn.AdvancePlan(1, plan.UID, out string error), error);

            var full = turn.ToSnapshot();
            var owner = SnapshotFilter.ForPlayer(full, 1);
            var opponent = SnapshotFilter.ForPlayer(full, 2);
            Assert.AreEqual("history_advance_private",
                owner.PublicHistory.Find(ev => ev.Kind == PublicHistoryKind.AdvancePlan).NameForViewer(1));
            var hidden = opponent.PublicHistory.Find(ev => ev.Kind == PublicHistoryKind.AdvancePlan);
            Assert.IsNotNull(hidden);
            Assert.AreEqual("已推进", hidden.ResultText);
            Assert.IsNull(hidden.NameForViewer(2));
            Assert.IsFalse(Bundle(opponent).Contains("history_advance_private", StringComparison.Ordinal));
        }

        public void Test公开历史窗口上限与换局隔离()
        {
            var turn = new TurnManager();
            try
            {
                string firstMatch = turn.ToSnapshot().PublicHistoryMatchId;
                for (int i = 0; i < PublicHistoryEvent.Capacity + 7; i++)
                    turn.RecordPublicGameOver(1);
                var log = turn.ToSnapshot().PublicHistory;
                Assert.AreEqual(PublicHistoryEvent.Capacity, log.Count);
                Assert.AreEqual(8L, log[0].Seq);
                Assert.AreEqual(107L, log[^1].Seq);

                turn.Reset();
                turn.RecordPublicGameOver(2);
                var next = turn.ToSnapshot();
                Assert.IsFalse(firstMatch == next.PublicHistoryMatchId);
                Assert.AreEqual(1, next.PublicHistory.Count);
                Assert.AreEqual(1L, next.PublicHistory[0].Seq);
                Assert.AreEqual(2, next.PublicHistory[0].Seat);
            }
            finally { turn.Free(); }
        }

        // ==================== 3) 连续增量链（含关键帧插入） ====================

        public void Test连续增量链每一步都与全量一致()
        {
            var stream = new SnapshotStreamState { KeyframeEvery = 5 };
            var asm = new SnapshotStreamAssembler();
            int keyframes = 0, deltas = 0;

            var cards = new List<ZoneCardRef> { Card("k0", 1, 1), Card("k1", 1, 2) };
            for (int step = 0; step < 40; step++)
            {
                // 每步都动一点：改数值、隔几步加卡、隔几步删卡（覆盖三种差量的交织）
                cards[0].Damage = step;
                if (step % 3 == 0) cards.Add(Card("n" + step, 1 + step % 2, step));
                if (step % 7 == 6 && cards.Count > 3) cards.RemoveAt(1);

                var view = Snap(step, cards.ToArray());
                string wire = stream.BuildWire(view);
                if (stream.LastWasDelta) deltas++; else keyframes++;

                Assert.IsTrue(asm.TryAccept(wire, out var got), "第 " + step + " 步应能还原：" + asm.LastError);
                Assert.AreEqual(Bundle(view), Bundle(got), "第 " + step + " 步还原结果应与该步全量一致");
            }

            Assert.IsTrue(deltas > 20, "绝大多数包应为增量（实际增量 " + deltas + " / 关键帧 " + keyframes + "）");
            Assert.IsTrue(keyframes >= 7, "按 KeyframeEvery=5 应插入多个关键帧（自愈机制），实际 " + keyframes);
        }

        // ==================== 4) 体积 ====================

        public void Test增量报文远小于全量()
        {
            var cards = new List<ZoneCardRef>();
            for (int i = 0; i < 120; i++) cards.Add(Card("big" + i, 1 + i % 2, i));

            var stream = new SnapshotStreamState();
            string full = stream.BuildWire(Snap(10, cards.ToArray()));
            Assert.IsTrue(full.Length > 60000, "前置：120 张卡的全量应有数十 KB，实际 " + full.Length);

            cards[7].Damage = 99;                    // 只改一张卡
            string delta = stream.BuildWire(Snap(11, cards.ToArray()));
            Assert.IsTrue(stream.LastWasDelta, "第二包应为增量");
            Assert.AreEqual(1, stream.LastChangedCount, "只改了一张卡 ⇒ 变化数应为 1");

            Assert.IsTrue(delta.Length * 5 < full.Length,
                "增量应远小于全量：增量 " + delta.Length + " / 全量 " + full.Length
                + "（判据 < 1/5；实际倍数 " + (full.Length / Math.Max(1, delta.Length)) + "）");
        }

        // ==================== 4b) 地区牌堆：未变即复用 ====================

        /// <summary>
        /// 实测：116 张卡的场面，过滤后快照 128.5KB 里 `Zones` 102.7KB、**地区牌堆 25.0KB**，
        /// 其余合计只有 1.7KB。地区牌堆是隐藏占位、只在抽/还地区卡时才变，故未变就不重发。
        /// 这条用例同时锁住"复用后客户端拿到的仍是完整状态"（不能少一个字段）。
        /// </summary>
        public void Test地区牌堆未变时复用且还原仍完整()
        {
            var deck = new List<ZoneCardRef>();
            for (int i = 0; i < 60; i++) deck.Add(HiddenWorldDeckCard(i));

            var stream = new SnapshotStreamState();
            var asm = new SnapshotStreamAssembler();

            var v1 = Snap(1, Card("a", 1, 1));
            v1.WorldDeckCards = deck;
            string m1 = stream.BuildWire(v1);
            Assert.IsTrue(asm.TryAccept(m1, out var got1), "全量：" + asm.LastError);
            Assert.AreEqual(Bundle(v1), Bundle(got1), "全量还原一致");

            // 只改一张场上卡（地区牌堆没动）⇒ 这一包不该再带 25KB 的地区牌堆
            var v2 = Snap(2, Card("a", 1, 7));
            v2.WorldDeckCards = deck;
            string m2 = stream.BuildWire(v2);
            Assert.IsTrue(stream.LastWasDelta, "第二包应为增量");
            Assert.IsTrue(stream.LastWorldDeckReused, "地区牌堆未变 ⇒ 应标记复用（不重发）");
            Assert.IsTrue(m2.Length < m1.Length / 4,
                "复用后增量应远小于全量：增量 " + m2.Length + " / 全量 " + m1.Length);

            Assert.IsTrue(asm.TryAccept(m2, out var got2), "增量：" + asm.LastError);
            Assert.AreEqual(Bundle(v2), Bundle(got2), "复用地区牌堆后，还原结果仍须与全量逐字相同");

            // 地区牌堆真的变了 ⇒ 必须重发
            var deck2 = new List<ZoneCardRef>(deck);
            deck2.RemoveAt(0);
            var v3 = Snap(3, Card("a", 1, 8));
            v3.WorldDeckCards = deck2;
            stream.BuildWire(v3);
            Assert.IsFalse(stream.LastWorldDeckReused, "地区牌堆变了 ⇒ 不得复用");

            var v3again = Snap(3, Card("a", 1, 8));
            v3again.WorldDeckCards = deck2;
            Assert.AreEqual(deck2.Count, v3again.WorldDeckCards.Count, "（自检）牌堆张数");
        }

        // ==================== 4c) 新增"大部门"必须显式决策 ====================

        /// <summary>
        /// 目前只有 `Zones`（增量）与 `WorldDeckCards`（未变复用）做了体积优化，其余字段一律全量。
        /// 这条用例把"决策边界"钉住：`GameSnapshot` 以后加了**非标量**字段，必须在此显式登记 ——
        /// 否则可能出现"某天多了一个几十 KB 的部门，全量重发悄悄回来，而没人发现"。
        /// </summary>
        public void Test快照新增非标量部门必须显式登记()
        {
            // 已登记的部门（＝现有的全部非标量字段）
            var known = new HashSet<string>(StringComparer.Ordinal)
            {
                "Players", "Zones", "Stack", "WorldDeckCards", "AreaMarks", "AreaCards",
                "PendingInput", "Random", "CostMods", "InvestigationCards", "DeckTopPeekPlayers",
                "ExportSeed", // 可空的单个整数随快照头重发，关闭撤销后不能复用上一帧授权的值。
                "DeckTopReveal", "RevealLog", "PublicHistoryMatchId", "PublicHistory", "View",
                // 核心区持有者和休整标志最多两席，随快照头完整发送。
                "CoreAreaPlayers", "CoreRestMarks", "HeadquartersPlayers",
                "TaskAreaWins", // 最多两席的公开赢取计数，随快照头完整发送。
                "SkippedAreaContests", // 每个被跳过的地区一个位掩码，随快照头完整发送。
                // 固定上限的公开移动事件，与 RevealLog 一样随非 Zones 部门传输。
                "PublicZoneMoves",
                "CovertShuffles", // 少量公开动画事实，有限长度事件表随完整快照头发送。
                "DeckRepositions", // 最多 32 条匿名方向事件，随快照头发送。
            };

            var unknown = new List<string>();
            foreach (var f in typeof(GameSnapshot).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var t = f.FieldType;
                bool scalar = t == typeof(int) || t == typeof(bool) || t == typeof(string);
                if (scalar) continue;
                if (!known.Contains(f.Name)) unknown.Add(f.Name + ":" + t.Name);
            }

            Assert.AreEqual(0, unknown.Count,
                "GameSnapshot 新增了未登记的非标量字段：" + string.Join(", ", unknown)
                + " —— 请判断它要不要像 Zones/WorldDeckCards 那样做增量或未变复用，"
                + "登记进本用例的 known 表并写清理由");
        }

        // ==================== 5) 失配必须拒绝（不拼脏状态） ====================
        public void Test缺基准时增量被拒绝()
        {
            var stream = new SnapshotStreamState();
            stream.BuildWire(Snap(1, Card("a", 1, 1)));          // 全量
            string delta = stream.BuildWire(Snap(2, Card("a", 1, 2)));   // 增量

            var asm = new SnapshotStreamAssembler();             // 没有基准
            Assert.IsFalse(asm.TryAccept(delta, out var snap), "没有基准时必须拒绝增量");
            Assert.IsTrue(snap == null, "拒绝时不得产出快照");
            Assert.AreEqual(1, asm.RejectedCount, "拒绝计数应 +1");
            Assert.IsTrue(asm.LastError != null && asm.LastError.Contains("无基准"),
                "错误文本应说明是缺基准，实际：" + asm.LastError);
        }

        public void Test基准失配后拒绝并等关键帧()
        {
            var stream = new SnapshotStreamState { KeyframeEvery = 6 };
            var asm = new SnapshotStreamAssembler();

            string m1 = stream.BuildWire(Snap(1, Card("a", 1, 1)));       // 关键帧
            Assert.IsTrue(asm.TryAccept(m1, out _), "全量应被采纳");

            string m2 = stream.BuildWire(Snap(2, Card("a", 1, 2)));       // 关键帧后第一包：本地还没有序号可比
            Assert.IsTrue(asm.TryAccept(m2, out _), "关键帧后第一包增量应被采纳：" + asm.LastError);

            stream.BuildWire(Snap(3, Card("a", 1, 3)));                    // 这一包"丢了"
            string m4 = stream.BuildWire(Snap(4, Card("a", 1, 4)));       // base=3、本地=2 ⇒ 失配
            Assert.IsFalse(asm.TryAccept(m4, out var bad), "基准对不上时必须拒绝（否则会拼出脏状态）");
            Assert.IsTrue(bad == null, "拒绝时不得产出快照");
            Assert.IsTrue(asm.LastError.Contains("失配"), "错误文本应说明失配，实际：" + asm.LastError);
            Assert.IsTrue(asm.NeedsKeyframe, "失配后应转入「等关键帧」状态");

            // 🔴 失配之后**不能再采纳任何增量**（哪怕它的 base 看上去"刚好接上"）——
            // 否则会拿一份错的基准拼出"看起来正常、其实是脏的"状态。
            string m5 = stream.BuildWire(Snap(5, Card("a", 1, 5)));
            if (stream.LastWasDelta)
            {
                Assert.IsFalse(asm.TryAccept(m5, out _), "等关键帧期间增量必须继续拒收");
                Assert.IsTrue(asm.LastError.Contains("等关键帧"), "错误文本应说明在等关键帧，实际：" + asm.LastError);
            }

            // 一直推到下一个关键帧
            string keyframe = null;
            for (int i = 0; i < 12 && keyframe == null; i++)
            {
                var w = stream.BuildWire(Snap(100 + i, Card("a", 1, 100 + i)));
                if (!stream.LastWasDelta) keyframe = w;
            }
            Assert.IsNotNull(keyframe, "应在有限步内出现关键帧（自愈机制）");
            Assert.IsTrue(asm.TryAccept(keyframe, out var back), "关键帧到来后应恢复：" + asm.LastError);
            Assert.IsFalse(asm.NeedsKeyframe, "恢复后应退出等关键帧状态");
            Assert.IsTrue(back != null && back.Zones.Count == 1, "恢复后应产出完整快照");
        }

        // ==================== 6) 座位重绑 ⇒ 下一包必为全量 ====================

        public void Test座位重绑后第一包必为全量()
        {
            var loop = new LoopbackTransport();
            loop.Start();
            var inbox = new List<string>();
            loop.RegisterSession("s1", m => inbox.Add(m));

            var game = NewGame(77);
            var host = new MatchHost("room_rebind", game, loop);
            host.StartServing();
            host.BindSeat(1, "s1");

            host.PushSnapshot();
            Assert.IsTrue(inbox.Count >= 1 && inbox[0].StartsWith(SnapshotSerializer.SnapPrefix, StringComparison.Ordinal),
                "绑定后第一包必须是全量");

            host.PushSnapshot();
            Assert.IsTrue(inbox.Count >= 2 && inbox[1].StartsWith(SnapshotSerializer.DeltaPrefix, StringComparison.Ordinal),
                "同一座位第二包应是增量（默认开启增量下发）");

            // 重绑（等价于客户端换了/重连）⇒ 基准作废
            inbox.Clear();
            host.BindSeat(1, "s1");
            host.PushSnapshot();
            Assert.IsTrue(inbox.Count >= 1 && inbox[0].StartsWith(SnapshotSerializer.SnapPrefix, StringComparison.Ordinal),
                "重绑后第一包必须回到全量（新客户端没有基准）");

            host.StopServing();
        }

        // ==================== 7) 真实链路：增量还原 == 服务端过滤后快照 ====================

        [Scenario("SCN-DQ004-MIXED-ZONES-SNAPSHOT-PRIVACY")]
        public void TestDQ004_跨区洗混全量和增量保序且仅授权者可见附属身份()
        {
            var game = NewGame(421);
            game.PlayerActionService.SetupInitialAreas(2);
            string area = JzWmFixture.Area(game);
            var ordinary = JzWmFixture.Field(game, JzWmFixture.Load("XQ", "XQ022_zhouyiyuanbeilunxiensi"));
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 1);
            game.ZoneManager.AttachAndRegister(child, null, area);
            bool ShowsAbility(GameSnapshot s) => s.View.ActivationAbilities.Exists(a =>
                a.SourceUid == ordinary.UID && a.EffectId == "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsTrue(ShowsAbility(game.BuildSnapshotFor(2)), "正面时敌方能看到双方都可发动的能力");
            ordinary.SetCovert(true);
            child.SetCovert(true);
            var interrogate = BtFixture.Hand(game, "LC028_xingxun", 2);
            var ritual = BtFixture.Hand(game, "JZ036_xueji", 2);
            var loop = new LoopbackTransport();
            loop.Start();
            var inbox = new List<string>();
            loop.RegisterSession("other", payload => inbox.Add(payload));
            var host = new MatchHost("dq004", game, loop);
            host.StartServing();
            try
            {
                host.BindSeat(2, "other");
                host.PushSnapshot();
                Assert.AreEqual(2, game.ZoneManager.ShuffleCovertInArea(area, 1, new WmFeedbackD5Tests.FixedShuffleRng()));
                host.PushSnapshot();
                Assert.IsTrue(inbox[1].StartsWith(SnapshotSerializer.DeltaPrefix, StringComparison.Ordinal));
                var stream = new SnapshotStreamAssembler();
                Assert.IsTrue(stream.TryAccept(inbox[0], out var before));
                Assert.IsTrue(stream.TryAccept(inbox[1], out var delta));
                var full = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(2)));
                var owner = game.BuildSnapshotFor(1);
                bool ChildFirst(GameSnapshot s) => s.Zones.FindIndex(r => r.Uid == child.UID)
                    < s.Zones.FindIndex(r => r.Uid == ordinary.UID);
                Assert.IsFalse(ChildFirst(before));
                Assert.IsTrue(ChildFirst(delta) && ChildFirst(full) && ChildFirst(owner));
                foreach (var snapshot in new[] { before, delta, full })
                {
                    Assert.IsFalse(ShowsAbility(snapshot), "对手不能从置灰能力识别暗藏者");
                    var concealed = snapshot.Zones.Find(r => r.Uid == child.UID);
                    Assert.IsTrue(concealed.IsHidden && concealed.IsCovert && string.IsNullOrEmpty(concealed.TemplateUid));
                    Assert.IsTrue(string.IsNullOrEmpty(concealed.BaseTemplateUid) && string.IsNullOrEmpty(concealed.AttachedToUid));
                    Assert.IsTrue(concealed.Zone == CardZone.AreaZone && !concealed.IsAttached);
                    var hiddenTargets = snapshot.View.PlayTargets.Find(row => row.SourceUid == interrogate.UID).TargetUids;
                    Assert.IsTrue(hiddenTargets.Contains(child.UID) && hiddenTargets.Contains(ordinary.UID));
                    Assert.AreEqual(ChildFirst(snapshot), hiddenTargets.IndexOf(child.UID) < hiddenTargets.IndexOf(ordinary.UID));
                    var visibleTargets = snapshot.View.PlayTargets.Find(row => row.SourceUid == ritual.UID).TargetUids;
                    Assert.IsFalse(visibleTargets.Contains(child.UID) || visibleTargets.Contains(ordinary.UID));
                }
                var known = owner.Zones.Find(r => r.Uid == child.UID);
                Assert.AreEqual(CardZone.AttachedZone, known.Zone);
                Assert.AreEqual(child.PlayerTemplate.UID, known.TemplateUid);
                var inspector = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC057"), 2);
                Assert.AreEqual(known.TemplateUid, game.BuildSnapshotFor(2).Zones.Find(r => r.Uid == child.UID).TemplateUid);
                inspector.SetTapped(true);
                Assert.IsTrue(game.BuildSnapshotFor(2).Zones.Find(r => r.Uid == child.UID).IsHidden);
                ordinary.SetCovert(false);
                Assert.IsTrue(ShowsAbility(game.BuildSnapshotFor(2)), "翻回正面恢复对手的能力投影");
            }
            finally { host.StopServing(); }
        }

        public void Test真实链路增量还原与服务端过滤后快照一致()
        {
            var loop = new LoopbackTransport();
            loop.Start();
            var inbox = new List<string>();
            loop.RegisterSession("p1", m => inbox.Add(m));

            var game = NewGame(78);
            var host = new MatchHost("room_real", game, loop);
            host.StartServing();
            host.BindSeat(1, "p1");

            host.PushSnapshot();
            game.PlayerActionService.DrawCards(1, 1);
            game.PlayerActionService.DrawCards(2, 1);
            host.PushSnapshot();

            Assert.IsTrue(inbox.Count >= 2, "应至少下发两包");
            Assert.IsTrue(inbox[0].StartsWith(SnapshotSerializer.SnapPrefix, StringComparison.Ordinal), "第一包全量");
            Assert.IsTrue(inbox[1].StartsWith(SnapshotSerializer.DeltaPrefix, StringComparison.Ordinal), "第二包增量");

            var asm = new SnapshotStreamAssembler();
            Assert.IsTrue(asm.TryAccept(inbox[0], out _), "全量：" + asm.LastError);
            Assert.IsTrue(asm.TryAccept(inbox[1], out var got), "增量：" + asm.LastError);

            // 独立算出"服务端此刻应发给座位1的过滤后快照"作对照
            var expect = SnapshotFilter.ForPlayer(game.BuildSnapshot(), 1,
                Script.Manager.LegalityProjection.Build(game.CardManager, game.PlayerManager,
                    game.TurnManager, game.ZoneManager, 1));

            Assert.AreEqual(expect.Zones.Count, got.Zones.Count, "还原后的卡数应与服务端过滤后快照一致");
            Assert.AreEqual(expect.TurnCount, got.TurnCount, "回合数一致");
            Assert.AreEqual(expect.CurrentPhase, got.CurrentPhase, "阶段一致");
            Assert.AreEqual(expect.PriorityPlayerId, got.PriorityPlayerId, "优先权一致");
            for (int i = 0; i < expect.Zones.Count; i++)
            {
                Assert.AreEqual(expect.Zones[i].Uid, got.Zones[i].Uid, "第 " + i + " 条的 uid 与顺序都必须一致");
                Assert.AreEqual(ZoneCardHash.Of(expect.Zones[i]), ZoneCardHash.Of(got.Zones[i]),
                    "第 " + i + " 条卡的指纹必须一致（内容全等）");
            }

            host.StopServing();
        }

        // ==================== 8) 信息隔离：增量不得带对手隐藏手牌的卡面 ====================

        public void Test增量不得泄露对手隐藏手牌的卡面()
        {
            var loop = new LoopbackTransport();
            loop.Start();
            var inbox = new List<string>();
            loop.RegisterSession("p1", m => inbox.Add(m));

            var game = NewGame(79);
            var host = new MatchHost("room_leak", game, loop);
            host.StartServing();
            host.BindSeat(1, "p1");

            host.PushSnapshot();
            game.PlayerActionService.DrawCards(2, 2);   // 对手抽两张 ⇒ Zones 必然变化
            host.PushSnapshot();

            var deltaMsg = inbox.Find(m => m.StartsWith(SnapshotSerializer.DeltaPrefix, StringComparison.Ordinal));
            Assert.IsNotNull(deltaMsg, "第二包应是增量（前置条件）");
            var delta = SnapshotSerializer.DeserializeDelta(
                deltaMsg.Substring(SnapshotSerializer.DeltaPrefix.Length));
            Assert.IsNotNull(delta, "增量应能反序列化");

            int checkedCards = 0;
            foreach (var z in delta.ZoneAdded) AssertNoHiddenLeak(z, ref checkedCards);
            foreach (var z in delta.ZoneChanged) AssertNoHiddenLeak(z, ref checkedCards);

            // 对手手牌必须仍以**占位**形式出现（数量/顺序语义不能因为增量而丢失）
            int hiddenOppHand = 0;
            foreach (var uid in delta.ZoneOrder)
                if (uid.StartsWith(SnapshotFilter.HiddenUidPrefix, StringComparison.Ordinal)) hiddenOppHand++;
            Assert.IsTrue(hiddenOppHand > 0, "增量的 uid 全序里必须仍带对手手牌的占位条目（否则客户端会少算手牌数）");

            host.StopServing();
        }

        /// <summary>增量条目里，凡是座位1看不到的区域（对手手牌 / 任何牌库）都必须是占位（无模板）。</summary>
        private static void AssertNoHiddenLeak(ZoneCardRef z, ref int checkedCards)
        {
            if (z == null) return;
            checkedCards++;
            bool invisibleToSeat1 =
                (z.Zone == CardZone.Hand && z.ZoneOwnerId != 1) || z.Zone == CardZone.Deck;
            if (!invisibleToSeat1) return;

            Assert.IsTrue(z.IsHidden && string.IsNullOrEmpty(z.TemplateUid),
                "增量泄露了隐藏区的卡面：uid=" + z.Uid + " template=" + (z.TemplateUid ?? "null")
                + "（基准必须建立在**过滤后**快照上，不能拿服务端完整真相做差分）");
        }

        // ==================== 9) 源码契约：下发/分发都必须走统一入口 ====================

        public void Test契约_下发与分发都走统一入口()
        {
            string host = StripCommentLines(Read("res://Script/Net/Godot/MatchHost.cs"));
            Assert.IsTrue(host.Contains("SnapshotStreamState"), "MatchHost 必须持有座位快照流");
            Assert.IsFalse(host.Contains("SnapPrefix + SnapshotSerializer.Serialize("),
                "MatchHost 不得再自己拼全量报文（必须走 SnapshotStreamState.BuildWire，否则增量永远发不出去）");

            string view = StripCommentLines(Read("res://Script/Net/Godot/ClientMatchView.cs"));
            Assert.IsTrue(view.Contains("SnapshotStreamAssembler.IsSnapshotMessage("),
                "客户端分发必须用统一判定（含 SNAPD 增量前缀）");
            Assert.IsFalse(view.Contains("SnapshotSerializer.Deserialize(message.Substring(SnapshotSerializer.SnapPrefix.Length))"),
                "客户端不得再把单条报文当全量反序列化（增量包会得到 Zones 为空的空快照）");

            // 【2026-11-10·Web「进对局就完全卡死」的病灶】`ClientSession` 是**另一条**分发路径
            // （联机房间走它、单场热座走 ClientMatchView）。旧写法只认 `SNAP:`，拿到 `SNAPD:` 时
            // 既不进对局通道也不报错 ⇒ 整包被当未知消息静默丢弃 ⇒ 战场停在第 1 帧。
            // 两端只要有一条路径漏了统一判定，表现就是"没报错但不动"，排查代价极高。
            string session = StripCommentLines(Read("res://Script/Net/Godot/ClientSession.cs"));
            Assert.IsTrue(session.Contains("SnapshotStreamAssembler.IsSnapshotMessage("),
                "ClientSession 的快照族判定也必须走统一入口（只认 `SNAP:` 会把 SNAPD 增量静默丢掉）");
            Assert.IsFalse(session.Contains("message.StartsWith(SnapshotSerializer.SnapPrefix"),
                "ClientSession 不得再手写 `StartsWith(SnapPrefix)` —— 它不认 `SNAPD:`");

            string filter = StripCommentLines(Read("res://Script/Net/Godot/MatchHost.cs"));
            Assert.IsTrue(filter.Contains("SnapshotFilter.ForPlayer(snap, seat"),
                "增量基准必须来自**过滤后**的视图（信息隔离红线）");
        }

        // ==================== 工具 ====================

        /// <summary>造一份"够用手工快照"：除 Zones 之外只放几个会被比较的标量。</summary>
        private static GameSnapshot Snap(int turn, params ZoneCardRef[] cards)
        {
            var s = new GameSnapshot
            {
                TurnCount = turn,
                FirstPlayerId = 1,
                PriorityPlayerId = 1 + turn % 2,
                CurrentPhase = 3,
                CombatAreaNo = turn % 2,
            };
            s.Zones = new List<ZoneCardRef>(cards);
            s.Players.Add(new PlayerSnapshot { PlayerId = 1, AvailableMana = 3, StorybookCount = turn });
            s.Players.Add(new PlayerSnapshot { PlayerId = 2, AvailableMana = 2, StorybookCount = 1 });
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area_1", P1 = turn % 3, P2 = 1 });
            return s;
        }

        private static ZoneCardRef Card(string uid, int owner, int power) => new ZoneCardRef        {
            Uid = uid,
            StableId = Math.Abs(uid.GetHashCode() % 1000),
            TemplateUid = "T_" + uid,
            OwnerId = owner,
            ControllerId = owner,
            ZoneOwnerId = owner,
            Zone = CardZone.AreaZone,
            CurrentPower = power,
            CurrentInvestigation = 1,
            CurrentStrength = 1,
            CurrentDefense = 1,
            BaseTemplateUid = "T_" + uid,
        };

        /// <summary>一条地区牌堆占位引用（形状对齐 `SnapshotFilter.MakeHiddenRef`，用于体积/复用判定）。</summary>
        private static ZoneCardRef HiddenWorldDeckCard(int index) => new ZoneCardRef
        {
            Uid = SnapshotFilter.HiddenUidPrefix + "8_-1_" + index,
            StableId = 90000 + index,
            Zone = CardZone.AreaZone,
            ZoneOwnerId = -1,
            OwnerId = -1,
            ControllerId = -1,
            IsHidden = true,
        };

        /// <summary>把快照压成可逐字比对的字符串（统一走生产序列化器，避免自己写比较漏字段）。</summary>
        private static string Bundle(GameSnapshot snap) => SnapshotSerializer.Serialize(snap);

        private static GameInitializer NewGame(int seed)
        {
            var g = new GameInitializer { DebugSeed = seed };
            g.InitializeAll();
            g.StartMatch();
            return g;
        }

        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            if (f == null) return "";
            return f.GetAsText();
        }

        public void TestHiddenStackTargetIsolation()
        {
            var entry = new StackEntrySnap
            {
                ControllerId = 1, OwnerId = 1, PlayFaceDown = true, SourceUid = "secret",
                Targets = { new StackTargetSnap { CardUid = "public" } }
            };
            var full = new GameSnapshot { Stack = { entry } };
            var first = SnapshotFilter.ForLocalPlayer(full, 2).Stack[0];
            var second = SnapshotFilter.ForLocalPlayer(full, 2).Stack[0];
            Assert.IsTrue(first.FaceDown && first.SourceUid != entry.SourceUid);
            first.Targets[0].CardUid = "changed";
            first.Targets.Clear();
            Assert.AreEqual("public", entry.Targets[0].CardUid);
            Assert.AreEqual("public", second.Targets[0].CardUid);
        }

        public void TestDiffLeavesAbsentCollectionsDeferred()
        {
            var a = new ZoneCardRef { Uid = "unchanged", StableId = 7, Zone = CardZone.AreaZone };
            var b = a.CopyForLocal();
            var prev = new GameSnapshot { Zones = { a } };
            var next = new GameSnapshot { Zones = { b } };
            Assert.AreEqual(0, SnapshotDiff.Diff(prev, next).Count);
            Assert.IsTrue(a._magicDomains.IsDeferred && b._magicDomains.IsDeferred &&
                a._counters.IsDeferred && b._counters.IsDeferred);
            b.Counters["shield"] = 1;
            Assert.AreEqual(1, SnapshotDiff.Diff(prev, next).Count);
            b.Counters.Clear();
            Assert.AreEqual(0, SnapshotDiff.Diff(prev, next).Count);
            b.MagicDomains.Add((MagicDomain)0);
            Assert.AreEqual(1, SnapshotDiff.Diff(prev, next).Count);
            Assert.IsTrue(a._magicDomains.IsDeferred && a._counters.IsDeferred);
        }

        public void TestOptionalSnapshotValuesRoundTripAndDetach()
        {
            var card = new ZoneCardRef
            {
                Uid = "rare", StableId = 7, Zone = CardZone.AreaZone,
                RememberedPrintedCost = 0, RememberedMagicDomain = (MagicDomain)0,
                InspectionViewerId = 2, ChosenSubCategory = "角色",
                CurrentFirstStrikeInvestigation = 3, CurrentFirstStrikeStrength = 4,
                CopySourceTemplateUid = "src", CopyRetainedEffectId = "effect",
                IconLossAttrs = new() { "战斗" }, FinalIconCounts = new() { ["调查"] = 2 }
            };
            var copy = card.CopyForLocal();
            copy.FinalIconCounts.Clear();
            copy.IconLossAttrs.Clear();
            copy.InspectionViewerId = 0;
            copy.RememberedPrintedCost = null;
            copy.CopySourceTemplateUid = null;
            Assert.IsTrue(card.FinalIconCounts["调查"] == 2 && card.IconLossAttrs.Count == 1 &&
                card.InspectionViewerId == 2 && card.RememberedPrintedCost == 0 && card.CopySourceTemplateUid == "src");
            var full = new GameSnapshot { Zones = { card, copy } };
            var back = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(full));
            Assert.IsTrue(back.Zones[0].RememberedMagicDomain == (MagicDomain)0 &&
                back.Zones[0].RememberedPrintedCost == 0 && back.Zones[1].RememberedPrintedCost == null);
            Assert.AreEqual(ZoneCardHash.Of(card), ZoneCardHash.Of(back.Zones[0]));
            Assert.AreEqual(ZoneCardHash.Of(copy), ZoneCardHash.Of(back.Zones[1]));
        }

        public void TestMixedHiddenIdentityRetainsBucketIndex()
        {
            var a = new ZoneCardRef { StableId = 42, Zone = CardZone.Deck, ZoneOwnerId = 1 };
            var b = new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1 };
            var other = new ZoneCardRef { StableId = 8, Zone = CardZone.Deck, ZoneOwnerId = 2 };
            var projected = SnapshotFilter.FilterZonesForViewer(new() { a, other, b }, 2);
            Assert.AreEqual(SnapshotFilter.MakeHiddenRef(b, 1).Uid, projected[2].Uid);
            Assert.AreEqual(SnapshotFilter.MakeHiddenRef(a, 0).Uid, projected[0].Uid);
        }

        public void TestFreshPublicationTransfersOnlyIndependentRows()
        {
            var source = new GameSnapshot
            {
                Zones =
                {
                    new ZoneCardRef { Uid = "public", Zone = CardZone.AreaZone, Counters = { ["marker"] = 3 } },
                    new ZoneCardRef { Uid = "hand", Zone = CardZone.Hand, ZoneOwnerId = 1, OwnerId = 1 },
                    new ZoneCardRef { Uid = "deck", Zone = CardZone.Deck, ZoneOwnerId = 2, StableId = 42 }
                },
                Stack = { new StackEntrySnap { Targets = { new StackTargetSnap { CardUid = "public" } } } }
            };
            var view1 = new GameViewSnap { ViewerPlayerId = 1, QuickPlayUids = { "hand" } };
            var view2 = new GameViewSnap { ViewerPlayerId = 2 };
            var expected1 = Bundle(SnapshotFilter.ForLocalPlayer(source, 1, view1));
            var expected2 = Bundle(SnapshotFilter.ForLocalPlayer(source, 2, view2));
            var first = SnapshotFilter.ForFreshLocalSeat(source, 1, view1);
            var last = SnapshotFilter.ForFreshLocalSeat(source, 2, view2);
            Assert.AreEqual(expected1, Bundle(first));
            Assert.AreEqual(expected2, Bundle(last));
            Assert.IsTrue(last.Zones[1].IsHidden && last.Zones[2].IsHidden);
            Assert.IsTrue(ReferenceEquals(source.Stack[0], last.Stack[0]));
            last.Zones[0].Counters.Clear();
            last.Zones[2].Uid = "changed";
            last.Stack[0].Targets[0].CardUid = "changed";
            last.View.QuickPlayUids.Add("other");
            Assert.AreEqual("deck", source.Zones[2].Uid);
            Assert.AreEqual(expected1, Bundle(first));
        }

        public void TestLocalFilteredZonesIsolateVisibleHiddenAndCovertCards()
        {
            var server = new LocalMatchTransport();
            server.Start();
            var client = server.CreateClient();
            client.Start();
            var full = new GameSnapshot
            {
                Zones =
                {
                    new ZoneCardRef { Uid = "own", Zone = CardZone.Hand, ZoneOwnerId = 1, OwnerId = 1 },
                    new ZoneCardRef { Uid = "hidden", Zone = CardZone.Hand, ZoneOwnerId = 2, OwnerId = 2 },
                    new ZoneCardRef { Uid = "covert", Zone = CardZone.AreaZone, OwnerId = 2, ControllerId = 2,
                        IsCovert = true, Counters = { ["marker"] = 1 } }
                },
                WorldDeckCards = { new ZoneCardRef { Uid = "world" } }
            };
            var received = new List<GameSnapshot>();
            client.OnSnapshot = received.Add;
            for (int i = 0; i < 2; i++) Assert.IsTrue(server.TrySendPlayerSnapshot("local1", full, 1, null));
            full.Zones[0].Uid = "changed";
            full.Zones[2].Counters["marker"] = 2;
            Assert.AreEqual(0, received.Count);
            client.Poll();
            Assert.AreEqual(2, received.Count);
            var one = received[0];
            Assert.AreEqual("own", one.Zones[0].Uid);
            Assert.IsTrue(one.Zones[1].IsHidden && one.Zones[1].Uid != "hidden" && one.Zones[2].IsHidden);
            Assert.AreEqual(1, one.Zones[2].Counters["marker"]);
            one.Zones[2].Counters.Clear();
            one.Zones[1].Counters["x"] = 1;
            one.WorldDeckCards[0].Uid = "edited";
            Assert.AreEqual(2, full.Zones[2].Counters["marker"]);
            Assert.AreEqual(1, received[1].Zones[2].Counters["marker"]);
            Assert.AreEqual(0, received[1].Zones[1].Counters.Count);
            Assert.IsTrue(received[1].WorldDeckCards[0].Uid != "edited");
            server.Stop();
        }

        public void TestLocalSnapshotAvoidsCopyingNewCardBacks()
        {
            var full = new GameSnapshot();
            for (int i = 0; i < 100; i++)
                full.Zones.Add(new ZoneCardRef { Uid = $"deck_{i}", Zone = CardZone.Deck,
                    ZoneOwnerId = i % 2 + 1, StableId = i + 1 });
            for (int i = 0; i < 25; i++)
                full.WorldDeckCards.Add(new ZoneCardRef { Uid = $"world_{i}", StableId = i + 101 });
            GameSnapshot Old() => SnapshotFilter.ForPlayer(full, 1).CopyForLocal();
            GameSnapshot Current() => SnapshotFilter.ForLocalPlayer(full, 1);
            Assert.AreEqual(Bundle(Old()), Bundle(Current()), "过滤结果应相同");
            long Bytes(Func<GameSnapshot> project)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 20; i++) GC.KeepAlive(project());
                return (GC.GetAllocatedBytesForCurrentThread() - start) / 20;
            }
            long oldBytes = Bytes(Old), newBytes = Bytes(Current);
            GD.Print($"[LocalSnapshotAlloc] old={oldBytes} new={newBytes}");
            Assert.IsTrue(newBytes < oldBytes, "新建的卡背应直接交给本地客户端");
        }

        public void Test占位编号缓存碰撞不串牌或复用可写数据()
        {
            var card = new ZoneCardRef { StableId = 20, Zone = CardZone.Deck, ZoneOwnerId = 1 };
            var first = SnapshotFilter.MakeHiddenRef(card, 0);
            var repeated = SnapshotFilter.MakeHiddenRef(card, 1);
            Assert.IsTrue(ReferenceEquals(first.Uid, repeated.Uid));
            first.Counters["x"] = 1;
            Assert.AreEqual(0, repeated.Counters.Count);
            card.StableId += 512;
            Assert.AreNotEqual(first.Uid, SnapshotFilter.MakeHiddenRef(card, 0).Uid);
            card.StableId = 20;
            Assert.AreEqual(first.Uid, SnapshotFilter.MakeHiddenRef(card, 9).Uid);
            card.ZoneOwnerId = 2;
            Assert.AreNotEqual(first.Uid, SnapshotFilter.MakeHiddenRef(card, 0).Uid);
        }

        public void TestLocalSnapshotOrderAndIsolation()
        {
            var server = new LocalMatchTransport();
            server.Start();
            var endpoint = server.CreateClient();
            endpoint.Start();
            var events = new List<string>();
            endpoint.OnSessionMessage((_, msg) => events.Add(msg));
            endpoint.OnSnapshot = snapshot =>
            {
                events.Add(snapshot.Zones[0].Uid);
                Assert.AreEqual(null, snapshot.PublicHistory[0].PrivateName);
                snapshot.Zones[0].Counters.Clear();
                snapshot.PendingInput.OptionCardRefs[0].Uid = "edited";
            };
            var card = new ZoneCardRef { Uid = "card", Counters = { ["marker"] = 1 } };
            var view = new GameSnapshot
            {
                Zones = { card },
                PendingInput = new ChoiceRequest { OptionCardRefs = { card } },
                PublicHistory = { new PublicHistoryEvent { PrivateName = "secret" } }
            };
            server.SendToSession("local1", "before");
            Assert.IsTrue(server.TrySendSnapshot("local1", view));
            server.SendToSession("local1", "after");
            card.Uid = "changed";
            endpoint.Poll();
            Assert.AreEqual("before,card,after", string.Join(",", events));
            Assert.AreEqual(1, card.Counters.Count);
            Assert.AreEqual("changed", card.Uid);
            server.Stop();
        }

        public void TestRollingHistoryRecovery()
        {
            var sender = new SnapshotStreamState { EnableHistoryDelta = true };
            var receiver = new SnapshotStreamAssembler();
            var view = new GameSnapshot { PublicHistoryMatchId = "A" };
            void Append(int n)
            {
                view.PublicHistory.Add(new PublicHistoryEvent { Seq = n, ResultText = "event-" + n });
                view.PublicZoneMoves.Add(new PublicZoneMoveSnap { Seq = n, CardUid = "card-" + n });
                view.CovertShuffles.Add(new CovertShuffleSnap { Seq = n, Count = 3 });
                view.DeckRepositions.Add(new DeckRepositionSnap { Seq = n, Seat = 2 });
            }
            void Send()
            {
                string wire = sender.BuildWire(view);
                Assert.IsTrue(receiver.TryAccept(wire, out var result), receiver.LastError);
                Assert.AreEqual(SnapshotSerializer.Serialize(view), SnapshotSerializer.Serialize(result));
            }
            Append(1);
            Append(2);
            Send();
            view.PublicHistory.RemoveAt(0);
            Append(3);
            string delta = sender.BuildWire(view);
            Assert.IsFalse(delta.Contains("event-2") || delta.Contains("card-1"));
            Assert.IsTrue(receiver.TryAccept(delta, out var restored));
            Assert.AreEqual(SnapshotSerializer.Serialize(view), SnapshotSerializer.Serialize(restored));
            view.PublicHistory[0].ResultText = "updated";
            Send();
            view.PublicHistoryMatchId = "B";
            Send();
            receiver.Last.PublicHistory.Clear();
            Assert.IsFalse(receiver.TryAccept(sender.BuildWire(view), out _));
            Assert.IsTrue(receiver.NeedsKeyframe);
            sender.Reset();
            Send();
            Assert.IsFalse(receiver.NeedsKeyframe);
        }

        public void TestHistoryDeltaOptInAndWireSize()
        {
            var legacy = new SnapshotStreamState();
            var current = new SnapshotStreamState { EnableHistoryDelta = true };
            var view = new GameSnapshot { PublicHistoryMatchId = "full-log" };
            for (int n = 1; n <= PublicHistoryEvent.Capacity; n++)
            {
                view.PublicHistory.Add(new PublicHistoryEvent { Seq = n, PublicName = "event-" + n });
                view.PublicZoneMoves.Add(new PublicZoneMoveSnap { Seq = n, CardUid = "card-" + n });
            }
            Assert.AreEqual(legacy.BuildWire(view), current.BuildWire(view));
            var oldWire = legacy.BuildWire(view);
            var newWire = current.BuildWire(view);
            Assert.IsTrue(oldWire.Contains("event-100") && !newWire.Contains("event-100"));
            Assert.IsTrue(newWire.Length < oldWire.Length / 5);
            GD.Print($"[SnapshotHistory] legacy={oldWire.Length} delta={newWire.Length}");
        }

        public void TestSnapshotBatchStopsAtCommandBoundary()
        {
            var game = BtFixture.Game();
            var transport = new LocalMatchTransport();
            var host = new MatchHost("snapshot-batch", game, transport);
            try
            {
                transport.Start();
                var client = transport.CreateClient();
                var delivered = new List<int>();
                client.OnSnapshot = snap => delivered.Add(snap.PriorityPlayerId);
                client.Start();
                host.BindSeat(1, "local1");
                host.BindSeat(2, "local2");
                host.StartAndPublish();
                host.OnIntentJudged += (_, _, success) =>
                {
                    Assert.IsTrue(success);
                    game.TurnManager.NotifyResolutionSettled();
                    game.TurnManager.NotifyResolutionSettled();
                };
                // Both inputs precede the same client poll. Each must still publish once.
                for (int seat = 1; seat <= 2; seat++)
                    host.HandleMessage("local" + seat, NetEnvelope.Types.Intent,
                        IntentSerializer.SerializeIntent(PlayerIntent.Create(seat, PlayerIntent.Kind.Pass)));
                client.Poll();
                Assert.AreEqual(3, delivered.Count);
                Assert.AreEqual(1, delivered[0]);
                Assert.AreEqual(2, delivered[1]);
                game.TurnManager.NotifyResolutionSettled();
                client.Poll();
                Assert.AreEqual(4, delivered.Count);
            }
            finally
            {
                host.StopServing();
                transport.Stop();
                game.Free();
            }
        }

        public void TestRadioLongStack()
        {
            var game = BtFixture.Game();
            try { RunRadioCombo(game); }
            finally { game.Free(); }
        }

        private static void RunRadioCombo(GameInitializer game)
        {
            game.PlayerManager.GrantTemporaryMana(1, 40);
            var radio = BtFixture.Hand(game, "WM095_wuyediantai");
            var council = Script.Manager.CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, radio.UID, targetCardUid: council.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.AttachedZone, radio.CurrentZone);
            BtFixture.Action(game);
            var phase = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
            var shepherd = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
            for (int i = 0; i < 6; i++)
                JzWmFixture.Field(game, JzWmFixture.Probe("radio-target-" + i), i % 2 + 1, i % 2);
            var gateway = new AutoAnswerGateway();
            TestGateway.Install(game, gateway);
            var rumors = new List<CardInstance>();
            // As in the Web probe, reuse the same three Dreams for ten flicker cycles.
            for (int i = 0; i < 3; i++) rumors.Add(BtFixture.Hand(game, "XQ041_qidizhimeng"));
            var senders = new[] { new SnapshotStreamState(), new SnapshotStreamState() };
            var receivers = new[] { new SnapshotStreamAssembler(), new SnapshotStreamAssembler() };
            foreach (var stream in senders) stream.EnableHistoryDelta = true;
            void Check()
            {
                var full = game.BuildSnapshot();
                for (int i = 0; i < 2; i++)
                {
                    var legality = Script.Manager.LegalityProjection.Build(game.CardManager, game.PlayerManager,
                        game.TurnManager, game.ZoneManager, i + 1, game.PlayerActionService);
                    var view = SnapshotFilter.ForPlayer(full, i + 1, legality);
                    var local = SnapshotFilter.ForLocalPlayer(full, i + 1, legality);
                    Assert.IsTrue(receivers[i].TryAccept(senders[i].BuildWire(view), out var remote), receivers[i].LastError);
                    Assert.AreEqual(game.StackManager.Entries.Count, remote.Stack.Count);
                    Assert.AreEqual(SnapshotSerializer.Serialize(local), SnapshotSerializer.Serialize(remote));
                }
            }
            void Activate(string effect)
            {
                var result = game.TurnManager.ActivateAbilityWithChoicesAsync(1, phase.UID, effect, null, -1);
                Assert.IsTrue(result.IsCompletedSuccessfully && result.Result, effect + " stack=" + game.StackManager.Entries.Count);
            }
            for (int round = 1; round <= 10; round++)
            {
                foreach (var rumor in rumors)
                {
                    gateway.PreferUid = rumor.UID;
                    Activate("WM004_3_QuickDiscardReturnSelf");
                    Assert.AreEqual(rumor.UID, game.StackManager.Top.SourceCardUid);
                    Check();
                    gateway.PreferUid = phase.UID;
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.SealedZone, rumor.CurrentZone);
                    var entries = game.StackManager.Entries;
                    var top = entries[^1];
                    var below = entries[^2];
                    if (top.SourceCardUid == shepherd.UID) (top, below) = (below, top);
                    Assert.AreEqual("XQ041_B_OnSealedDrawOne", top.EffectDataEffect?.EffectId);
                    Assert.AreEqual(rumor.UID, top.SourceCardUid);
                    Assert.AreEqual(shepherd.UID, below.SourceCardUid);
                    Check();
                }
                Assert.AreEqual(9 * round, game.StackManager.Entries.Count);
                Activate("WM004_2_QuickFlickerSelf");
                Check();
                JzWmFixture.Invoke(game, "ResolveStackTop");
                foreach (var rumor in rumors) Assert.AreEqual(CardZone.Hand, rumor.CurrentZone);
                Check();
            }
            for (int i = 0; i < 120 && !game.StackManager.IsEmpty; i++)
            {
                JzWmFixture.Invoke(game, "ResolveStackTop");
                if (i % 5 == 0) Check();
            }
            Assert.IsTrue(game.StackManager.IsEmpty);
            Check();
        }

    }
}
