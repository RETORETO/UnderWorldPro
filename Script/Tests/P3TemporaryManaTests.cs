using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·K19】临时费用池（JC115 备用资金「快速行动，横置：你获得1」）。
    /// 口径（用户 2026-09，§7.4b A26）：
    ///  · 本作**没有"有色费用"**——所有费用都是**无色费用**；
    ///  · 临时费用**支付时优先花费**（先花临时、不足再横置资产）；
    ///  · **任意步骤结束时清除**（六个步骤的每一次阶段流转＝上一步骤结束）；
    ///  · 可用费用（`GetAvailableMana`）＝未横置资产数 + 临时费用。
    /// </summary>
    public class P3TemporaryManaTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 115 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Attachment)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>给玩家 n 张资产卡（可用费用来源）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(Probe($"TS_tm_asset_{playerId}_{i}"), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static int UntappedAssets(GameInitializer game, int playerId)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AssetZone, playerId))
                if (!c.IsTapped) n++;
            return n;
        }

        // ==================== ① 结构：JC115 用"横置自身 + 获得临时费用" ====================

        public void TestTempMana_JC115结构()
        {
            var tmpl = Load("JC115_beiyongzijin");
            Assert.IsNotNull(tmpl, "JC115 模板应可加载");
            var e = FindEffect(tmpl, "JC115_A_TapForTemporaryMana");
            Assert.IsNotNull(e, "JC115 应有『横置 → 获得1』效果");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "时机＝附属激活");
            Assert.AreEqual("快速", e.ActivateWindow, "卡文『快速行动』");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "代价＝横置本卡");
            Assert.AreEqual(ActionVerb.GrantTemporaryMana, e.Actions[0].Verb, "动作＝获得临时费用");
            Assert.AreEqual("1", e.Actions[0].Args[0], "数量＝1");
        }

        // ==================== ② 结算效果 → 可用费用 +1 ====================

        public void TestTempMana_获得1点_可用费用增加()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC115_beiyongzijin"), 1);
            var host = game.CardManager.CreateCardInstance(Probe("TS_tm_host"), 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.ZoneManager.MoveToAttachedZone(card, host.ZoneDetailId, 1);

            int before = game.PlayerManager.GetAvailableMana(1);
            var e = FindEffect(card.PlayerTemplate, "JC115_A_TapForTemporaryMana");
            EffectEngine.Instance.ResolveEffect(e, card, null, "");

            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1), "获得 1 点临时费用");
            Assert.AreEqual(before + 1, game.PlayerManager.GetAvailableMana(1), "可用费用 +1");
        }

        // ==================== ③ 支付时优先花临时费用（资产保持未横置） ====================

        public void TestTempMana_支付优先花临时费用()
        {
            var game = NewGame();
            GiveAssets(game, 1, 3);
            int assetsBefore = UntappedAssets(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 2);

            Assert.IsTrue(game.PlayerManager.SpendMana(1, 2), "支付 2（全部由临时费用承担）");

            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1), "临时费用被优先花光");
            Assert.AreEqual(assetsBefore, UntappedAssets(game, 1), "资产卡一张都没被横置");

            // 再用：临时费用已空 → 这回横置资产
            Assert.IsTrue(game.PlayerManager.SpendMana(1, 1), "再支付 1");
            Assert.AreEqual(assetsBefore - 1, UntappedAssets(game, 1), "不足部分横置资产");

            // 混合支付：1 张资产 + 1 点临时 → 只横置 1 张
            game.PlayerManager.GrantTemporaryMana(1, 1);
            Assert.IsTrue(game.PlayerManager.SpendMana(1, 2), "混合支付 2");
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1), "临时费用优先用完");
            Assert.AreEqual(assetsBefore - 2, UntappedAssets(game, 1), "只额外横置 1 张资产");
        }

        // ==================== ④ 步骤结束清除临时费用 ====================

        public void TestTempMana_步骤结束时清除()
        {
            var game = NewGame();
            GiveAssets(game, 1, 2);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            game.PlayerManager.GrantTemporaryMana(2, 1);
            Assert.AreEqual(3, game.PlayerManager.GetTemporaryMana(1), "前置：P1 有 3 点");

            // 任意步骤结束＝一次阶段流转（`TurnManager.EnterPhase`）：双方连续让过 → 推进阶段（与既有测试同一驱动方式）
            var phaseBefore = game.TurnManager.CurrentPhase;
            for (int i = 0; i < 4 && game.TurnManager.CurrentPhase == phaseBefore; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            Assert.IsTrue(game.TurnManager.CurrentPhase != phaseBefore, "前置：已推进到下一阶段（＝上一步骤结束）");

            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1), "步骤结束 → P1 临时费用清除");
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(2), "步骤结束 → P2 临时费用一并清除（双方都清）");
            Assert.AreEqual(UntappedAssets(game, 1), game.PlayerManager.GetAvailableMana(1), "可用费用回到＝未横置资产数");
        }

        // ==================== ⑤ 费用不足时仍拒绝（临时费用不能凭空支付） ====================

        public void TestTempMana_不足仍拒绝()
        {
            var game = NewGame();
            game.PlayerManager.GrantTemporaryMana(1, 2);
            Assert.IsTrue(game.PlayerManager.SpendMana(1, 2), "2 点临时费用可支付 2");
            Assert.IsFalse(game.PlayerManager.SpendMana(1, 1), "临时费用已花光且无资产 → 拒绝支付");
        }

        // ==================== ⑥【2026-10-30】双击横置取费 ====================
        // 用户口径：玩家**有行动权**时双击「资产 HOVER 面板」里的未横置卡 ⇒ 横置该卡、直接获得 1 点临时费用；
        //          横置直接产费，行动权回到本步骤的优先玩家；JC115 同样适用。
        //          其它带横置代价的附属（横置产出别的效果）**不得**走取费。

        /// <summary>资产区卡双击取费：+1 临时费用、卡已横置、优先权归本步骤优先玩家、堆叠仍空。</summary>
        public void TestTempMana_资产双击横置取费()
        {
            var game = NewGame();
            GiveAssets(game, 1, 2);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            var asset = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1)[0];
            int tempBefore = game.PlayerManager.GetTemporaryMana(1);

            Assert.IsTrue(game.TurnManager.TryTapForTemporaryMana(1, asset.UID, out string err), $"横置取费应成功（{err}）");

            Assert.IsTrue(asset.IsTapped, "该资产卡已被横置");
            Assert.AreEqual(tempBefore + 1, game.PlayerManager.GetTemporaryMana(1), "临时费用 +1（每横置一张 1 点）");
            Assert.AreEqual(1, game.TurnManager.PriorityPlayerId, "行动权归本步骤优先玩家");
            Assert.AreEqual(0, game.TurnManager.StackManagerRef?.Entries.Count ?? 0, "**不走堆叠**：堆叠仍为空");
            Assert.AreEqual(1, UntappedAssets(game, 1), "另一张资产保持未横置");
        }

        public void TestTempMana_抓牌步骤横置立即产费并重新等待双方让过()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            GiveAssets(game, 2, 1);
            tm.FirstPlayerId = 1;
            tm.EnterPhase(TurnManager.TurnPhase.StartDraw);
            var asset = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2)[0];
            int pending = game.StackManager.Entries.Count;
            bool resolved = false;
            game.StackManager.Push(new Script.Game.Entities.StackEntry(1, "待结算效果")
            {
                OnResolve = () => resolved = true,
            });

            tm.Pass(1);
            Assert.IsTrue(tm.TryTapForTemporaryMana(2, asset.UID, out var error), error);
            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(2));
            Assert.AreEqual(pending + 1, game.StackManager.Entries.Count, "直接取费没有新增堆叠条目");
            Assert.AreEqual(1, tm.PriorityPlayerId);
            tm.Pass(2);
            Assert.IsFalse(resolved);
            tm.Pass(1);
            Assert.IsFalse(resolved, "还需要另一方在取费后重新让过");
            tm.Pass(2);
            Assert.IsTrue(resolved);
            Assert.AreEqual(1, tm.PriorityPlayerId);
            Assert.AreEqual(TurnManager.TurnPhase.StartDraw, tm.CurrentPhase);
        }

        /// <summary>同一张卡不能重复取费；没有行动权 / 非本方控制 / 非取费卡 一律拒绝。</summary>
        public void TestTempMana_横置取费门禁()
        {
            var game = NewGame();
            GiveAssets(game, 1, 1);
            GiveAssets(game, 2, 1);
            game.TurnManager.PriorityPlayerId = 1;
            var mine = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1)[0];
            var theirs = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2)[0];

            game.TurnManager.BeginAtomicSection();
            try
            {
                Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, mine.UID, out _), "持优先权也不能在结算锁内取费");
                Assert.IsFalse(mine.IsTapped);
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
            }
            finally { game.TurnManager.EndAtomicSection(); }

            // ① 对手的卡：不是本方控制 → 拒绝
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, theirs.UID, out string e1), "不能横置对手的资产");
            Assert.IsTrue(!string.IsNullOrEmpty(e1), "应给出失败原因");

            // ② 已横置 → 拒绝
            Assert.IsTrue(game.TurnManager.TryTapForTemporaryMana(1, mine.UID, out _), "第一次成功");
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, mine.UID, out string e2), "已横置的卡不能再产费");
            Assert.IsTrue(!string.IsNullOrEmpty(e2), "应给出失败原因");
            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1), "只产过 1 点（没有重复入池）");

            // ③ 没有行动权 → 拒绝（行动权给玩家2，玩家1 再横置自己的另一张卡）
            var second = game.CardManager.CreateCardInstance(Probe("TS_tm_asset_1_x"), 1);
            game.ZoneManager.MoveToAsset(second, 1);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, second.UID, out string e3), "没有行动权不能取费");
            Assert.IsTrue(e3.Contains("行动权"), $"失败原因应指出行动权（实际：{e3}）");
            Assert.IsFalse(second.IsTapped, "被拒时不横置（无副作用）");
        }

        /// <summary>JC115 附属沿用资产横置取费流程，立即产费并重开行动权窗口。</summary>
        public void TestTempMana_JC115附属双击取费走同一路径()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC115_beiyongzijin"), 1);
            var host = game.CardManager.CreateCardInstance(Probe("TS_tm_council"), 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.ZoneManager.MoveToAttachedZone(card, host.ZoneDetailId, 1);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            Assert.AreEqual(1, ActivateEligibility.GetTapTemporaryManaAmount(card), "JC115 被判为『横置只产出临时费用』1 点");

            Assert.IsTrue(game.TurnManager.TryTapForTemporaryMana(1, card.UID, out string err), $"JC115 横置取费应成功（{err}）");
            Assert.IsTrue(card.IsTapped, "JC115 自身被横置（代价由快通道直接付出）");
            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1), "获得 1 点临时费用");
            Assert.AreEqual(1, game.TurnManager.PriorityPlayerId, "行动权归本步骤优先玩家");
            Assert.AreEqual(0, game.TurnManager.StackManagerRef?.Entries.Count ?? 0, "不可被响应 ⇒ 没有入堆叠");
        }

        /// <summary>其它附属（横置产出别的效果，如 JC020 隐蔽的飞刀）**不得**走取费通道。</summary>
        public void TestTempMana_其它附属不走取费()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC020_yinbidefeidao"), 1);
            var host = game.CardManager.CreateCardInstance(Probe("TS_tm_host2"), 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.ZoneManager.MoveToAttachedZone(card, host.ZoneDetailId, 1);
            game.TurnManager.PriorityPlayerId = 1;

            Assert.AreEqual(0, ActivateEligibility.GetTapTemporaryManaAmount(card),
                "JC020 横置产出的是『横置目标暗藏者』而不是费用 ⇒ 判为 0");
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, card.UID, out string err), "不得横置取费");
            Assert.IsTrue(!string.IsNullOrEmpty(err), "应给出失败原因");
            Assert.IsFalse(card.IsTapped, "被拒时不横置");
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1), "没有产生临时费用");
        }

        /// <summary>【2026-10-30 用户口径】"已横置"只挡**需要横置自身的那一条**能力，绝不是整卡禁用：
        /// JC020 隐蔽的飞刀已横置仍可发动"牺牲本角色"效果（卡脚本注释里既有一致口径）；
        /// 同时横置态不得让卡"变成取费卡"，也不得把能力表裁掉（否则 UI 会退化成"点了没反应"）。</summary>
        public void TestTempMana_已横置不裁剪能力也不影响发动()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];

            var host = game.CardManager.CreateCardInstance(Probe("TS_tm_host3", CardCategory.Character), 1);
            game.ZoneManager.MoveToArea(host, areaUid, 1);
            var bystander = game.CardManager.CreateCardInstance(Probe("TS_tm_side3", CardCategory.Character), 1);
            game.ZoneManager.MoveToArea(bystander, areaUid, 1);

            var knife = game.CardManager.CreateCardInstance(Load("JC020_yinbidefeidao"), 1);
            game.ZoneManager.MoveToAttachedZone(knife, host.ZoneDetailId, 1);

            Assert.AreEqual(2, ActivateEligibility.GetAllActivateAbilities(knife).Count,
                "JC020 有两条激活能力（横置暗藏者 / 牺牲打 1）");
            Assert.AreEqual(0, ActivateEligibility.GetTapTemporaryManaAmount(knife),
                "JC020 不是『横置只产出临时费用』的卡");

            // 横置后：能力表与取费判据都不该被横置态改变——横置只由**发动门禁**逐条筛（"横置本角色"那条跳过）
            knife.IsTapped = true;
            Assert.AreEqual(2, ActivateEligibility.GetAllActivateAbilities(knife).Count,
                "已横置**不裁剪能力表**（否则『牺牲本角色』那条会一起消失）");
            Assert.AreEqual(0, ActivateEligibility.GetTapTemporaryManaAmount(knife),
                "已横置也不会把非产费卡判成取费卡");
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, knife.UID, out _),
                "已横置 ⇒ 取费通道关闭（但能力照旧可发动）");
            // 正面证据：整卡门禁仍判"可发动"——已横置只让『横置本角色』那条被跳过，
            // 『牺牲本角色』那条不依赖横置态（同地区另有一名正面角色＝合法目标）
            Assert.IsTrue(ActivateEligibility.CanActivate(knife, game.TurnManager, game.PlayerManager,
                    game.CardManager),
                "已横置的 JC020 仍可发动『牺牲本角色』（＝已横置不等于不能发动效果）");
        }

        /// <summary>【2026-10-30 用户口径】已横置的 JC115 双击必须仍然"有东西可看"：
        /// 取费通道关闭，但**能力条目还在** ⇒ UI 走"能力面板 + 该项置灰"，不是静默忽略。</summary>
        public void TestTempMana_已横置的JC115仍保留能力条目()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(Load("JC115_beiyongzijin"), 1);
            var host = game.CardManager.CreateCardInstance(Probe("TS_tm_council2"), 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.ZoneManager.MoveToAttachedZone(card, host.ZoneDetailId, 1);
            game.TurnManager.PriorityPlayerId = 1;

            Assert.IsTrue(game.TurnManager.TryTapForTemporaryMana(1, card.UID, out string err),
                $"首次取费应成功（{err}）");

            Assert.IsTrue(card.IsTapped, "JC115 已横置");
            Assert.AreEqual(1, ActivateEligibility.GetAllActivateAbilities(card).Count,
                "能力条目仍在 ⇒ 双击会展示『已置灰』的那一项，而不是『无可激活能力』");
            Assert.AreEqual(1, ActivateEligibility.GetTapTemporaryManaAmount(card),
                "取费判据只看卡数据、与横置态无关（横置态由门禁判，不在这里判）");
            Assert.IsFalse(game.TurnManager.TryTapForTemporaryMana(1, card.UID, out string e2),
                "已横置 ⇒ 不能再产费（门禁在服务端）");
            Assert.IsTrue(!string.IsNullOrEmpty(e2), "拒绝必须有原因，便于 UI 提示");
        }

        /// <summary>【意图链路】客户端上行 `TapForMana` → 服务端权威横置并入池；失败原因经 `IntentResult.Error` 回传。</summary>
        public void TestTempMana_意图链路端到端()
        {
            var game = NewGame();
            GiveAssets(game, 1, 1);
            game.TurnManager.PriorityPlayerId = 1;
            var asset = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1)[0];

            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager, null);
            var hub = new IntentHub(router);

            var ok = IntentSerializer.DeserializeResult(hub.HandleIntent("s1", 1,
                IntentSerializer.SerializeIntent(PlayerIntent.Create(1, PlayerIntent.Kind.TapForMana, asset.UID))));
            Assert.IsTrue(ok.Success, $"TapForMana 意图应被服务端接受（Error={ok.Error}）");
            Assert.IsTrue(asset.IsTapped, "服务端已横置该资产");
            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1), "服务端已把 1 点费用入池");
            Assert.AreEqual(0, game.TurnManager.StackManagerRef?.Entries.Count ?? 0, "意图路径同样不入堆叠");

            // 重复点同一张（已横置）→ 拒绝，且原因必须回传（否则客户端"点了没反馈"）
            var bad = IntentSerializer.DeserializeResult(hub.HandleIntent("s1", 1,
                IntentSerializer.SerializeIntent(PlayerIntent.Create(1, PlayerIntent.Kind.TapForMana, asset.UID))));
            Assert.IsFalse(bad.Success, "重复横置应被拒绝");
            Assert.IsTrue(!string.IsNullOrEmpty(bad.Error), "失败原因必须经 IntentResult.Error 回传");
        }

        /// <summary>【快照】临时费用单列下发：`AvailableMana` 已含它，`TemporaryMana` 仅供费用池标签分账显示。</summary>
        public void TestTempMana_快照单列下发()
        {
            var game = NewGame();
            GiveAssets(game, 1, 2);
            game.PlayerManager.GrantTemporaryMana(1, 1);

            var snap = game.BuildSnapshot();
            var p1 = snap.Players.Find(p => p.PlayerId == 1);
            Assert.IsNotNull(p1, "快照应含玩家1");
            Assert.AreEqual(3, p1.AvailableMana, "可用费用＝2 张未横置资产 + 1 点临时");
            Assert.AreEqual(1, p1.TemporaryMana, "临时费用单列＝1（标签用它算『费用：(3-1)/2　临时+1』）");

            // 客户端投影：临时费用随快照落到投影 PlayerManager（否则费用池标签永远显示旧值）
            var json = SnapshotSerializer.Serialize(snap);
            var back = SnapshotSerializer.Deserialize(json);
            Assert.AreEqual(1, back.Players.Find(p => p.PlayerId == 1).TemporaryMana, "序列化往返后临时费用不丢");
        }
    }
}
