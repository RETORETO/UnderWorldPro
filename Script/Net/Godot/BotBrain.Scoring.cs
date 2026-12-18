using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    public static partial class BotBrain
    {
        // 每条记录对应一个实际进入评分的动作和支付方案。此处的 Score 是多步规划之前的分数。
        internal sealed record ScoreTrace(int Seat, string Key, string Kind, string[] Args, string SourceUid,
            string TemplateUid, string[] SacrificeUids, int SacrificePrice, int? CoreRenown, int? VariableMana,
            IReadOnlyDictionary<ActivationCostSlot, ActivationPaymentSnap[]> ActivationMaterials,
            string ActivationArea, string ActivationPayload, double BaseScore, BotParameters Features,
            BotParameters Contributions, double Score, int DecisionIndex = -1);

        private sealed class CandidateScoring
        {
            private readonly ActionContext _context;
            private readonly BotTactics _tactics;
            private readonly BotParameters _parameters;

            internal CandidateScoring(ActionContext context, BotTactics tactics, BotParameters parameters)
            {
                _context = context;
                _tactics = tactics;
                _parameters = parameters;
            }

            internal double Apply(PlannedAction move, double baseline, double reserved)
            {
                if (!double.IsFinite(baseline)) return baseline;
                var f = _tactics.ScoringFeatures(move, _context, reserved, out var templateUid);
                double asset = f.AssetBias * _parameters.AssetBias;
                double draw = f.DrawBias * _parameters.DrawBias;
                double eye = f.InvestigationBias * _parameters.InvestigationBias;
                double blade = f.StrengthBias * _parameters.StrengthBias;
                double star = f.PowerBias * _parameters.PowerBias;
                double response = f.ResponseBias * _parameters.ResponseBias;
                double score = baseline + (asset + draw + eye + blade + star + response);
                _context.ObserveScore?.Invoke(new ScoreTrace(_tactics.Seat, move.Key, move.Kind.ToString(), move.Args,
                    move.Args.FirstOrDefault(), templateUid, move.SacrificeUids, move.SacrificePrice,
                    move.CoreRenown, move.VariableMana, move.ActivationMaterials, move.ActivationArea,
                    move.ActivationPayload, baseline, f, new BotParameters(asset, draw, eye, blade, star, response), score));
                return score;
            }
        }
    }

    internal sealed partial class BotTactics
    {
        internal BotParameters ScoringFeatures(BotBrain.PlannedAction move, BotBrain.ActionContext context,
            double reserved, out string templateUid)
        {
            string uid = move.Args.FirstOrDefault();
            var source = Find(uid) ?? _snapshot.AreaCards?.Find(card => card?.Uid == uid);
            templateUid = source?.IsHidden == false ? source.TemplateUid : null;
            if (uid == null || source?.IsHidden == true) return BotParameters.Default;
            bool play = move.Kind == Kind.PlayCard, reveal = move.Kind == Kind.RevealCovert;
            bool deploy = move.Kind == Kind.DeployCovert;
            var template = play || reveal ? context.TemplateOf?.Invoke(uid) : null;
            templateUid ??= template?.UID;
            var ability = move.Kind == Kind.ActivateAbility ? context.AbilityOf?.Invoke(uid, move.Args[1]) : null;
            double draw = RefillFeature(source, template, ability, reveal);
            bool character = (play || reveal) && template != null && (template.CategoryFlag & CardCategory.Character) != 0;
            bool districtAttachment = context.PlanCurve && play && !character && template != null &&
                (template.CategoryFlag & CardCategory.Attachment) != 0;
            string area = reveal ? source?.ZoneDetailId : character || deploy ? move.Args.ElementAtOrDefault(1) :
                districtAttachment ? move.Args.Skip(1).FirstOrDefault(id => id != null &&
                    _snapshot.AreaCards?.Any(a => a.Uid == id) == true) : null;
            bool entersTapped = (character || districtAttachment) &&
                (template.HasUnconditionalInherentKeyword("迟缓") || reveal && source?.IsTapped == true);
            double Swing(CombatType type)
            {
                if (area == null || !Pending(area, type) || _stack.Any(entry => entry.WonAreaUid == area) ||
                    type == CombatType.Investigation && (DrawBlocked(_seat) || LibraryBudget() == 0)) return 0;
                int gain = deploy ? (type == CombatType.Power ? 1 : 0)
                    : (!character && !districtAttachment) || entersTapped ? 0 : PrintedStat(template, type, _seat == _snapshot.FirstPlayerId);
                if (reveal && source?.IsTapped == false) gain -= Stat(source, type);
                if (move.SacrificeUids != null)
                    foreach (var card in _field[area])
                        if (!card.IsTapped && card.ControllerId == _seat && move.SacrificeUids.Contains(card.Uid))
                            gain -= Stat(card, type);
                if (gain == 0) return 0;
                // 平局变胜局计 1，落后直接反超计 2。仍在追赶时按缩小差距的比例计分。
                int before = Total(area, _seat, type) - Total(area, 3 - _seat, type);
                int after = before + gain;
                int swing = Math.Sign(after) - Math.Sign(before);
                return swing != 0 ? swing : before < 0 ? Math.Clamp((double)gain / -before, -1, 1) * 0.5 : 0;
            }
            // 采用已有的响应窗口损失。正权重使占用预留费用、名望或材料的动作进一步降分。
            return new BotParameters(move.Kind == Kind.EstablishAsset ? 1 : 0, draw,
                Swing(CombatType.Investigation), Swing(CombatType.Strength), Swing(CombatType.Power),
                -Math.Clamp(reserved / 24.0, 0, 3));
        }

        private double RefillFeature(ZoneCardRef source, PlayerCardData template, EffectData ability, bool reveal)
        {
            if (template == null && ability == null || DrawBlocked(_seat)) return 0;
            int hand = 0;
            foreach (var card in _cards)
                if (card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat && (ability != null || card.Uid != source?.Uid))
                    hand++;
            int draws = ability == null ? 0 : DrawCount(ability, hand);
            if (ability == null && template.EffectDataList != null)
                foreach (var effect in template.EffectDataList)
                    if (effect?.Timing is EffectTiming.OnSorceryCast or EffectTiming.OnAttached ||
                        effect?.Timing == (reveal ? EffectTiming.UncoverTrigger : EffectTiming.EnterTrigger))
                        draws += DrawCount(effect, hand);
            if (draws <= 0 || draws > LibraryBudget()) return 0;
            return Math.Clamp(Math.Min(draws, (_player?.HandLimit ?? 7) - hand), 0, 3);
        }
    }
}
