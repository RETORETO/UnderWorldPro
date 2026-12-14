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

        // 离线选择普通开局的种子。与对局使用相同的洗牌器，绝不改动实际牌库。
        // 两副 50 张牌表先洗二号席再洗一号席。只取前五张作提示，实际入手仍以对局记录为准。
        private static object Opening(int seed)
        {
            var rng = new Script.Game.SeededRandomSource(seed);
            int[] Draw()
            {
                var indices = Enumerable.Range(0, 50).ToArray();
                rng.Shuffle(indices);
                return indices.Take(5).ToArray();
            }
            return new { Seed = seed, SecondSeat = Draw(), FirstSeat = Draw() };
        }

        private static string[] Zones(CardInstance instance, EffectData effect)
        {
            var p = instance.PlayerTemplate;
            if (effect.Timing == EffectTiming.OnSorceryCast)
                return p.PlayableFromGraveyard ? new[] { "Hand", "Graveyard" } : new[] { "Hand" };
            if (effect.Timing == EffectTiming.CoreAbility) return new[] { "CoreZone" };
            if (effect.DeckLevelRegistration) return new[] { "DeckRegistered" };
            if (effect.Timing == EffectTiming.AreaWinTrigger && p.IsTaskArea) return new[] { "ScoreZone" };
            // 普通对抗结束触发只扫描展示牌。保留展示牌的场上能力则另走归还前事件。
            if (effect.Timing == EffectTiming.OnSecretDuelEnded && !effect.KeepOwnDuelShownUntilTrigger)
                return new[] { "DuelShown" };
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

        private static object PassiveProbe(PlayerCardData p, EffectData effect, GameInitializer game)
        {
            if (effect.Timing is not (EffectTiming.Continuous or EffectTiming.Static)) return null;
            // 离线夹具只调用作用区判断。不能把区域门禁通过解释为该牌授予或静止规则已生效。
            var card = new CardInstance(p, "passive-" + p.UID) { CurrentZone = CardZone.Hand };
            var zones = Enum.GetValues<CardZone>().Distinct().ToArray();
            var active = zones.Where(zone =>
            {
                card.CurrentZone = zone;
                return EffectEngine.IsEffectActiveInZone(effect, card);
            }).Select(zone => zone.ToString()).ToArray();
            var spec = effect.PrereqSpec;
            bool[] states = null;
            if (spec?.AnyOf == null && spec?.Kind is PrereqKind.SelfUntapped or PrereqKind.CouncilMark
                or PrereqKind.DomainLoyalty or PrereqKind.GraveyardAtLeast)
            {
                // 让同一条真实声明在受控的无能力载体上变化，避免其他场上光环或沉默干扰谓词测试。
                var carrier = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).First(c => c.Template.UID == "passive-carrier");
                bool Read() => game.EffectEngine.EvaluatePrereq(carrier, effect);
                if (spec.Kind == PrereqKind.SelfUntapped)
                {
                    bool before = Read();
                    carrier.SetTapped(true);
                    bool tapped = Read();
                    carrier.SetTapped(false);
                    states = new[] { before, tapped, Read() };
                }
                else if (spec.Kind is PrereqKind.DomainLoyalty or PrereqKind.GraveyardAtLeast)
                {
                    int required = spec.ScaleByLoyalty ? 1 : spec.Amount;
                    if (required > 0)
                    {
                        var cards = new List<CardInstance>();
                        bool below = false;
                        for (int i = 0; i < required; i++)
                        {
                            if (i == required - 1) below = Read();
                            if (spec.Kind == PrereqKind.DomainLoyalty)
                                cards.Add(JzWmFixture.Asset(game, 1, CardColor.Red, spec.Domain));
                            else
                            {
                                var material = game.CardManager.CreateCardInstance(JzWmFixture.Probe("probe-grave"), 1);
                                game.ZoneManager.MoveToGraveyard(material, 1);
                                cards.Add(material);
                            }
                        }
                        bool enough = Read();
                        foreach (var c in cards) game.ZoneManager.MoveToHand(c, 1);
                        states = new[] { below, enough, Read() };
                    }
                }
                else
                {
                    var mark = string.IsNullOrWhiteSpace(spec.Param) ? CouncilMarks.Secret : spec.Param.Trim();
                    int required = System.Math.Max(1, spec.Amount);
                    var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                    CouncilMarks.Remove(council, game.CardManager, mark);
                    if (required > 1) CouncilMarks.Add(council, game.CardManager, mark, required - 1);
                    bool below = Read();
                    CouncilMarks.Add(council, game.CardManager, mark, 1);
                    bool enough = Read();
                    CouncilMarks.Remove(council, game.CardManager, mark);
                    states = new[] { below, enough, Read() };
                }
            }
            return new { Active = active, Tested = zones.Length, Condition = spec?.Kind.ToString(), States = states };
        }

        private static object Describe(PlayerCardData p, GameInitializer game, string original = null)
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
                Category = p.CategoryFlag.ToString(), p.TaskRequiredPower, p.CannotBePlayedNormally, Hidden = hidden,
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
                        Passive = item.Origin == "printed" ? PassiveProbe(p, e, game) : null,
                        e.EventCardMustBeSelf, e.EventCardExcludeSelf, Predicate = e.Condition?.Predicate,
                        Zones = item.Origin == "host" ? new[] { "AreaZone" } :
                            item.Origin == "form" && e.Scope == ZoneScope.Specified ? new[] { "AttachedZone" } : Zones(instance, e),
                        PlayTiming = e.PlayTiming.ToString(), e.HasModes, e.NeedsAreaTarget,
                        Modes = Enumerable.Range(0, e.HasModes ? e.Modes.Count : 1).Select(m => new
                        {
                            Index = m, Target = e.TargetFor(m)?.Kind.ToString(),
                            Actions = e.ActionsFor(m)?.Select(a => a.Verb.ToString()),
                            Steps = e.ActionsFor(m)?.Select(a => new
                            {
                                Verb = a.Verb.ToString(), a.Optional, a.ThenDependent, a.RequirePredicate,
                                a.RequireSourceVersionUnchanged, a.MassFilter,
                                PerTarget = e.TargetFor(m)?.MassSequential == true && a.MassInArea,
                            }),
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
            var game = JzWmFixture.Game();
            JzWmFixture.Field(game, JzWmFixture.Probe("passive-carrier"));
            foreach (var task in pool.Values.Where(p => p.IsTaskArea))
                Assert.IsTrue(task.TaskRequiredPower > 0, $"{task.UID} 未录入赢取势力，服务端将禁止正常打出");
            var forms = ResourceDirScan.TresRecursive(CardIndexBuilder.PlayerCardsDir)
                .Where(CardSearchIndex.IsAlternateFace).OrderBy(s => s, StringComparer.Ordinal)
                .Select(CardTemplateLookup.LoadPlayerByPath).ToDictionary(Code, StringComparer.Ordinal);
            var faces = forms.Select(pair =>
            {
                string original = pair.Key[2..];
                Assert.IsTrue(pool.ContainsKey(original), $"转变面缺少原牌 {pair.Key}");
                if (pool[original].HasAlternateForm)
                    Assert.AreEqual(pair.Value.UID, CardTemplateLookup.ResolveAlternateForm(pool[original])?.UID, original);
                return Describe(pair.Value, game, original);
            }).ToList();
            var plan = BotAutoDeckBuilder.Build(pool.Values.ToList());
            var assigned = plan.Decks.SelectMany(d => d.Targets).Concat(plan.Missing.Keys).ToArray();
            Assert.IsTrue(assigned.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(pool.Keys.OrderBy(x => x, StringComparer.Ordinal)),
                "构筑目标与无入口清单应逐号覆盖索引且不能重复");
            Assert.IsTrue(plan.Missing.Values.All(s => !string.IsNullOrWhiteSpace(s)));
            var data = new
            {
                Assembly = typeof(BotPoolTests).Assembly.ManifestModule.ModuleVersionId,
                Cards = pool.Values.Select(p => Describe(p, game)), Forms = faces, Plan = plan,
                OpeningHints = OutputPath == null ? null : Enumerable.Range(14150, 512).Select(Opening),
            };
            var json = JsonSerializer.Serialize(data);
            if (OutputPath == null) return;
            var path = BotExperiment.AbsolutePath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }
    }
}
