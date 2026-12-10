using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Sélection de la date du tampon de la commune.
///
/// Règles :
///  1. toute date dont le tampon n'est PAS identifié comme tampon de la commune est éliminée,
///     même si sa confiance OCR est de 99 % ;
///  2. seules les dates complètes (jour + mois + année) sont éligibles ;
///  3. score composite = confiance date × (0,6 + 0,4 × confiance tampon),
///     pénalisé si la date vient d'un repli page (pas du tampon), bonifié par Vision ;
///  4. si les deux meilleurs candidats sont des tampons différents avec des dates
///     différentes et des scores trop proches → aucun choix (jamais d'invention) ;
///  5. score minimal requis, sinon null.
/// </summary>
public sealed class DateSelectionService : IDateSelectionService
{
    /// <summary>Écart minimal entre deux tampons différents pour trancher sans ambiguïté.</summary>
    private const double AmbiguityMargin = 0.05;

    /// <summary>Score composite minimal pour accepter une date.</summary>
    private const double MinScore = 0.20;

    private readonly ILogger<DateSelectionService> _logger;

    public DateSelectionService(ILogger<DateSelectionService> logger) => _logger = logger;

    public StampDateSelection Select(IReadOnlyList<StampDateCandidate> candidates)
    {
        if (candidates.Count == 0) return None("aucune date candidate");

        // 1) Exclusion stricte : tampon non identifié comme tampon de la commune.
        var commune = candidates
            .Select((c, index) => (Candidate: c, Index: index))
            .Where(x => x.Candidate.IsCommuneStamp)
            .ToList();
        if (commune.Count == 0) return None("aucun tampon de la commune identifié");

        // 2) Dates complètes uniquement.
        var full = commune.Where(x => x.Candidate.HasFullDate && x.Candidate.Date is not null).ToList();
        if (full.Count == 0) return None("aucune date complète sur le tampon de la commune");

        // 3) Score composite (la confiance OCR seule ne décide jamais).
        var scored = full
            .Select(x => (x.Candidate, x.Index, Score: CompositeScore(x.Candidate)))
            .OrderByDescending(x => x.Score)
            .ToList();
        var best = scored[0];
        if (best.Score < MinScore)
            return None($"meilleur score {best.Score:F2} < seuil {MinScore:F2}");

        // 4) Ambiguïté entre deux tampons distincts portant des dates différentes.
        if (scored.Count > 1)
        {
            var second = scored[1];
            if (second.Candidate.StampId != best.Candidate.StampId
                && second.Candidate.Date != best.Candidate.Date
                && best.Score - second.Score < AmbiguityMargin)
            {
                _logger.LogInformation(
                    "Dates ambiguës entre tampons {StampA} et {StampB} ({DateA} {ScoreA:F2} vs {DateB} {ScoreB:F2}) : aucun choix.",
                    best.Candidate.StampId, second.Candidate.StampId,
                    best.Candidate.Date, best.Score, second.Candidate.Date, second.Score);
                return new StampDateSelection
                {
                    SelectedIndex = null, SelectedStampId = null, Score = best.Score,
                    IsAmbiguous = true,
                    Reason = "doute entre plusieurs tampons : aucun choix imposé",
                };
            }
        }

        _logger.LogInformation(
            "Date sélectionnée sur le tampon de la commune {StampId} : {Date} (score composite {Score:F2}).",
            best.Candidate.StampId, best.Candidate.Date, best.Score);
        return new StampDateSelection
        {
            SelectedIndex = best.Index,
            SelectedStampId = best.Candidate.StampId,
            Score = best.Score,
            Reason = "meilleure date du tampon de la commune",
        };
    }

    /// <summary>Score global : OCR × identification du tampon, pénalité page, appui Vision.</summary>
    private static double CompositeScore(StampDateCandidate c)
    {
        var score = c.DateConfidence * (0.6 + 0.4 * Math.Clamp(c.StampConfidence, 0, 1));
        if (c.FromPageFallback) score *= 0.6; // date de la page, pas du tampon
        if (c.VisionConfirmsStamp == true) score += 0.05;
        else if (c.VisionConfirmsStamp == false) score -= 0.10;
        score += 0.05 * Math.Clamp(c.VisionDateConfidence ?? 0, 0, 1);
        return Math.Clamp(score, 0, 1);
    }

    private static StampDateSelection None(string reason) => new()
    {
        SelectedIndex = null, SelectedStampId = null, Score = 0, Reason = reason,
    };
}
