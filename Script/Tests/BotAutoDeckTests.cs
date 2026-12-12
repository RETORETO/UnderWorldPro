using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Manager;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BotAutoDeckTests : TestRunner
    {
        private static string Code(PlayerCardData card) => card.UID.Split('_')[0];

        public void TestIndexedPoolHasOnePrimaryDeckOrAnExplicitExclusion()
        {
            Cards.Effects.AllEffects.RegisterAll();
            Assert.IsTrue(CardSearchIndex.EnsureLoaded());
            var cards = CardSearchIndex.Cards.Select(c => CardTemplateLookup.LoadPlayerByPath(c.ResPath)).ToList();
            Assert.IsTrue(cards.Count > 0 && cards.All(c => c != null));
            var plan = BotAutoDeckBuilder.Build(cards);
            var validator = new GameDeckValidator();
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var deckIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in plan.Decks)
            {
                Assert.IsTrue(deckIds.Add(item.Id), item.Id);
                Assert.IsTrue(validator.Validate(item.DeckJson, null, out var deck, out _, out int size, out var error),
                    $"{item.Id} {error}");
                Assert.AreEqual(GameDeckValidator.MinDeckCardCount, size);
                Assert.AreEqual(1, deck.TotalCouncilCount);
                var main = deck.Cards.SelectMany(entry => Enumerable.Repeat(
                    CardTemplateLookup.LoadPlayerByPath(entry.TemplatePath), entry.Copies)).ToArray();
                Assert.IsFalse(main.Any(c => CoreDeckRule.IsCoreCharacter(c) || TokenLifecycleRule.IsTokenTemplate(c)));
                var core = string.IsNullOrEmpty(deck.CoreCharacterPath) ? null : CardTemplateLookup.LoadPlayerByPath(deck.CoreCharacterPath);
                Assert.AreEqual(item.Core, core == null ? "" : Code(core));
                if (core != null)
                {
                    Assert.IsTrue(CoreDeckRule.IsCoreCharacter(core));
                    Assert.IsTrue(main.Count(c => c.SubCategories.Contains("命令")) >= 12);
                    Assert.IsTrue(main.Any(c => c.IsTaskArea));
                }
                Assert.IsTrue(item.Supports.All(code => main.Any(c => Code(c) == code)));
                Assert.IsTrue(item.AssetCopies >= 8, item.Id);
                foreach (string id in item.Targets)
                {
                    Assert.IsTrue(assigned.Add(id), $"重复分配 {id}");
                    var target = item.Core == id ? core : main.First(c => Code(c) == id);
                    Assert.IsTrue(!target.RequiresCoreLoyalty || core != null, id);
                    var assets = main.ToList();
                    assets.Remove(target);
                    assets.RemoveAll(c => c.HasInherentKeyword(EstablishAssetEligibility.NonAssetKeyword));
                    var colors = assets.SelectMany(c => c.Colors).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
                    var domains = assets.SelectMany(c => c.MagicDomains).GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
                    Assert.IsTrue(target.ValidateLoyalty(colors, domains), $"留出目标牌后缺少忠诚 {id}");
                    if (id == "BQ117")
                        Assert.IsTrue(core == null && colors.GetValueOrDefault(CardColor.Black) >= 1,
                            "中立任务牌 BQ117 需要黑色忠诚，不能按任务偏好放入修格斯组");
                    if (id is "BQ022" or "BQ024" or "JZ071")
                        Assert.IsFalse(item.PreparationGaps.Any(gap => gap.StartsWith(id + " ", StringComparison.Ordinal)),
                            $"未识别可选宿主或自身 {id}");
                    if (id is "BQ040" or "JC036")
                        Assert.IsTrue(main.Any(c => (c.CategoryFlag & CardCategory.Character) != 0 &&
                            c.SubCategories.Contains(id == "BQ040" ? "吸血鬼" : "人类")), $"缺少宿主 {id}");
                }
            }
            foreach (var card in cards)
            {
                string id = Code(card);
                if (TokenLifecycleRule.IsTokenTemplate(card))
                    Assert.IsTrue(!assigned.Contains(id) && !string.IsNullOrWhiteSpace(plan.Missing.GetValueOrDefault(id)), id);
                else Assert.IsTrue(assigned.Contains(id) && !plan.Missing.ContainsKey(id), $"{id} {plan.Missing.GetValueOrDefault(id)}");
            }

            cards.Reverse();
            var reversed = BotAutoDeckBuilder.Build(cards);
            Assert.IsTrue(plan.Decks.Select(d => d.DeckJson).SequenceEqual(reversed.Decks.Select(d => d.DeckJson)));
            Assert.IsTrue(plan.Decks.SelectMany(d => d.Targets).SequenceEqual(reversed.Decks.SelectMany(d => d.Targets)));
        }

        public void TestAlternateFaceTokenAndInsufficientPoolGiveReasons()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var face = ResourceDirScan.TresRecursive("res://Cards/Data/PlayerCards").First(CardSearchIndex.IsAlternateFace);
            var cards = new[] { CardTemplateLookup.LoadPlayerByPath(face), JzWmFixture.Load("JC", "JC028_xianxuenupu"),
                new PlayerCardData { UID = "TK999_marker", CategoryFlag = CardCategory.Token } };
            var plan = BotAutoDeckBuilder.Build(cards);
            Assert.AreEqual(0, plan.Decks.Count);
            Assert.AreEqual(3, plan.Missing.Count);
            Assert.IsTrue(plan.Missing[Code(cards[0])].Contains("转变面"));
            Assert.IsTrue(plan.Missing["TK999"].Contains("指示物"));
            Assert.IsTrue(plan.Missing["JC028"].Contains("张"));
        }
    }
}
