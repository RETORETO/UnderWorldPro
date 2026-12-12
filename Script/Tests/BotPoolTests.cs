using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Tools;

namespace Script.Tests
{
    public sealed class BotPoolTests : TestRunner
    {
        internal string OutputPath { get; set; }

        public void TestOnlyExportAnIsolatedPool()
        {
            var flags = new[] { "--only=BotPoolTests", "--bot-pool=pool.json" };
            Assert.IsTrue(TestRunOptions.Parse(flags).Error == null);
            foreach (string invalid in new[] { "--bot-pool=another.json", "--seed=1", "--bot-experiment=match.json", "--list" })
                Assert.IsTrue(TestRunOptions.Parse(flags.Append(invalid).ToArray()).Error != null);
            Assert.IsTrue(TestRunOptions.Parse(new[] { "--bot-pool=data" }).Error != null);
        }

        private static string Code(PlayerCardData p) => p.UID.Split('_')[0];

        private static string[] Zones(CardInstance instance, EffectData effect)
        {
            var p = instance.PlayerTemplate;
            if (effect.Timing == EffectTiming.OnSorceryCast)
                return p.PlayableFromGraveyard ? new[] { "Hand", "Graveyard" } : new[] { "Hand" };
            if (effect.Timing == EffectTiming.CoreAbility) return new[] { "CoreZone" };
            var scope = effect.Scope == ZoneScope.Specified ? EffectEngine.GetDefaultScope(instance) : effect.Scope;
            return scope switch
            {
                ZoneScope.HandZone => new[] { "Hand" },
                ZoneScope.DeckZone => new[] { "Deck" },
                ZoneScope.AttachTarget => new[] { "AttachedZone" },
                ZoneScope.Graveyard => new[] { "Graveyard", "HeadquartersZone" },
                ZoneScope.HandOrArea => new[] { "Hand", "AreaZone" },
                ZoneScope.AreaOrSealedOnCharacter => new[] { "AreaZone", "SealedZone" },
                _ => new[] { scope.ToString() },
            };
        }

        private static IEnumerable<(EffectData Effect, string Origin, string Parent)> Effects(PlayerCardData p)
        {
            foreach (var root in p.EffectDataList)
            {
                yield return (root, "printed", null);
                if (root.GrantedAbility != null) yield return (root.GrantedAbility, "host", root.EffectId);
                if (root.FormChange?.Effects != null)
                    foreach (var effect in root.FormChange.Effects) yield return (effect, "form", root.EffectId);
                foreach (var action in root.Actions)
                    if (action.GrantedDeathTrigger != null) yield return (action.GrantedDeathTrigger, "death", root.EffectId);
            }
        }

        private static object Describe(PlayerCardData p, string original = null)
        {
            bool token = TokenLifecycleRule.IsTokenTemplate(p);
            bool core = CoreDeckRule.IsCoreCharacter(p);
            bool main = !core && !token && original == null;
            var instance = new CardInstance(p, "pool-" + Code(p)) { CurrentZone = core ? CardZone.CoreZone : CardZone.Hand };
            bool hidden = main && p.CategoryFlag.HasFlag(CardCategory.Character) && instance.HasActiveKeyword("隐匿");
            return new
            {
                Code = Code(p), Uid = p.UID, Name = p.CardName, Original = original, p.Cost,
                Kind = original != null ? "form" : token ? "token" : core ? "core" : "main",
                Category = p.CategoryFlag.ToString(), p.CannotBePlayedNormally, Hidden = hidden,
                Normal = (main || core) && !p.CannotBePlayedNormally && p.Cost >= 0 && !hidden && !p.PlayFromGraveyardOnly,
                Asset = main && EstablishAssetEligibility.IsEligible(instance),
                Deploy = main && DeployCovertEligibility.IsEligible(instance),
                p.PlayableFromGraveyard, p.PlayFromGraveyardOnly, p.SecretPlan, p.RequiresCoreLoyalty,
                Colors = p.Colors.Select(c => c.ToString()),
                Domains = p.MagicDomains.Select(d => d.ToString()),
                ColorCosts = p.ColorLoyaltyRequirements.Select(c => new { Key = c.Color.ToString(), c.Amount }),
                DomainCosts = p.DomainLoyaltyRequirements.Select(d => new { Key = d.Domain.ToString(), d.Amount }),
                Effects = Effects(p).Select((item, i) =>
                {
                    var e = item.Effect;
                    return new
                    {
                        item.Origin, item.Parent,
                        Id = e.EffectId, Index = i, Timing = e.Timing.ToString(), Scope = e.Scope.ToString(),
                        Zones = item.Origin == "host" ? new[] { "AreaZone" } :
                            item.Origin == "form" && e.Scope == ZoneScope.Specified ? new[] { "AttachedZone" } : Zones(instance, e),
                        PlayTiming = e.PlayTiming.ToString(), e.HasModes, e.NeedsAreaTarget,
                        Modes = Enumerable.Range(0, e.HasModes ? e.Modes.Count : 1).Select(m => new
                        {
                            Index = m, Target = e.TargetFor(m)?.Kind.ToString(),
                            Actions = e.ActionsFor(m)?.Select(a => a.Verb.ToString()),
                        }),
                    };
                }),
            };
        }

        public void TestRegisteredPoolAndGeneratedDecks()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var index = CardIndexBuilder.Build();
            var pool = index.Cards.Select(entry =>
            {
                var template = CardTemplateLookup.LoadPlayerByPath(entry.ResPath);
                Assert.AreEqual(entry.UID, template?.UID, entry.ResPath);
                return template;
            }).ToDictionary(Code, StringComparer.Ordinal);
            Assert.IsTrue(pool.Count > 0);
            var forms = ResourceDirScan.TresRecursive(CardIndexBuilder.PlayerCardsDir)
                .Where(CardSearchIndex.IsAlternateFace).OrderBy(s => s, StringComparer.Ordinal)
                .Select(CardTemplateLookup.LoadPlayerByPath).ToDictionary(Code, StringComparer.Ordinal);
            var faces = forms.Select(pair =>
            {
                string original = pair.Key[2..];
                Assert.IsTrue(pool.ContainsKey(original), $"转变面缺少原牌 {pair.Key}");
                if (pool[original].HasAlternateForm)
                    Assert.AreEqual(pair.Value.UID, CardTemplateLookup.ResolveAlternateForm(pool[original])?.UID, original);
                return Describe(pair.Value, original);
            }).ToList();
            var plan = BotAutoDeckBuilder.Build(pool.Values.ToList());
            var assigned = plan.Decks.SelectMany(d => d.Targets).Concat(plan.Missing.Keys).ToArray();
            Assert.IsTrue(assigned.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(pool.Keys.OrderBy(x => x, StringComparer.Ordinal)),
                "构筑目标与无入口清单应逐号覆盖索引且不能重复");
            Assert.IsTrue(plan.Missing.Values.All(s => !string.IsNullOrWhiteSpace(s)));
            var data = new
            {
                Assembly = typeof(BotPoolTests).Assembly.ManifestModule.ModuleVersionId,
                Cards = pool.Values.Select(p => Describe(p)), Forms = faces, Plan = plan,
            };
            var json = JsonSerializer.Serialize(data);
            if (OutputPath == null) return;
            var path = BotExperiment.AbsolutePath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }
    }
}
