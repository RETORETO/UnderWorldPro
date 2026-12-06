using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【转生·2026-11-09 用户口径】"强制触发：拥有【转生】的卡以**任意形式**进入墓地/封印区时，
    /// 将其**洗入牌库**"（用户进一步明确：直接用「洗入牌库」原语，不要"先放牌库底再洗"）。
    ///
    /// 实现要点：触点选在 `ZoneManager.MoveToGraveyard` ——**进墓地的唯一出口**。
    /// 消灭 / 牺牲 / 弃置 / 效果搬运 / 从牌库磨牌 全部经此，所以"任意形式"不需要逐个动作打补丁。
    /// 反例：若接到"弃牌"或"死亡"某一处，另一条路径就会**静默不触发**（卡留在墓地，没人发现漏了）。
    ///
    /// 另一条必须守的：洗完不得**再次触发**。洗回牌库经 `MoveToDeckBottom`，
    /// 若触发点写在通用的 `OnMove` 上，回牌库这一下会再进一次墓地触发链 ⇒ 死循环。
    /// </summary>
    public class TransmigrationTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            // 触发全部入栈（转生是强制触发，不需要玩家选"是否发动"），再手动让过结算
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        /// <summary>一条「转生」效果：进入墓地 → 洗入牌库（`ShuffleIntoDeck` 的 `自身`）。</summary>
        private static EffectData RebirthEffect()
            => new EffectData
            {
                EffectId = "TR_rebirth_graveyard",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
            };

        /// <summary>带转生效果的探针角色卡。</summary>
        private static PlayerCardData RebirthProbe(string uid, bool withRebirth = true)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "转生探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            if (withRebirth) tmpl.EffectDataList.Add(RebirthEffect());
            tmpl._effectsInjected = true;      // 阻止 EnsureEffects 清空手填的效果
            return tmpl;
        }

        /// <summary>双方连续让过一次 → 结算堆叠顶。</summary>
        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        // ==================== ① 从场上进墓地 ====================

        /// <summary>场上角色被消灭（走 `MoveToGraveyard`）⇒ 转生触发 ⇒ 回牌库，**不在墓地**。</summary>
        public void TestTransmigration_从场上进墓地时洗回牌库()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = game.CardManager.CreateCardInstance(RebirthProbe("TR_ONFIELD"), 1);
            game.ZoneManager.MoveToArea(card, area, 1);

            game.ZoneManager.MoveToGraveyard(card, 1);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Deck, card.CurrentZone,
                "转生后必须回到**牌库**；仍在墓地说明触发没收集到（或效果没结算）");
        }

        // ==================== ② 「任意形式」：从牌库进墓地 ====================

        /// <summary>
        /// 牌库里的卡被磨进墓地（`MoveToGraveyard` 同一出口）也必须触发。
        /// 这一条守的是"触发点接在死亡/弃牌上"的写法——那样牌库磨牌这条路径就静默漏掉了。
        /// </summary>
        public void TestTransmigration_从牌库进墓地也触发()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(RebirthProbe("TR_FROMDECK"), 1);
            // `CreateCardInstance` 默认进牌库
            Assert.AreEqual(CardZone.Deck, card.CurrentZone, "用例前提：卡在牌库");

            game.ZoneManager.MoveToGraveyard(card, 1);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Deck, card.CurrentZone,
                "从牌库磨进墓地同样要触发转生（『任意形式』）");
        }

        // ==================== ③ 负例：没有转生的卡不许被洗走 ====================

        /// <summary>
        /// 没有转生的卡进墓地后必须**留在墓地**。
        /// 若触发条件写成"只要是卡进墓地就洗"，整个墓地机制会被清空——而且不报错。
        /// </summary>
        public void TestTransmigration_负例_无转生的卡留在墓地()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(RebirthProbe("TR_NONE", withRebirth: false), 1);

            game.ZoneManager.MoveToGraveyard(card, 1);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "没有转生的卡必须留在墓地");
        }
    }
}
