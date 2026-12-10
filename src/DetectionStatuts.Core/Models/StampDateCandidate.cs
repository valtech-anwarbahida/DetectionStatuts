namespace DetectionStatuts.Core.Models;

/// <summary>
/// Date candidate rattachée à SON tampon pour la sélection finale.
/// <see cref="StampId"/> est la clé d'association : une date ne peut jamais être attribuée
/// à un autre tampon que celui dont elle a été extraite.
/// </summary>
public sealed class StampDateCandidate
{
    /// <summary>Tampon d'origine (DetectedStamps.Id).</summary>
    public required int StampId { get; init; }

    /// <summary>Le tampon a été identifié comme tampon de la commune (IsTarget).</summary>
    public required bool IsCommuneStamp { get; init; }

    /// <summary>Score d'identification du tampon de la commune (0..1, heuristique).</summary>
    public required double StampConfidence { get; init; }

    /// <summary>Confiance de la lecture de la date (OCR ou Vision), 0..1.</summary>
    public required double DateConfidence { get; init; }

    /// <summary>Vrai si jour + mois + année ont été lus (date complète).</summary>
    public bool HasFullDate { get; init; }

    public DateOnly? Date { get; init; }

    /// <summary>Date lue sur la PAGE faute de date dans le tampon (repli explicite, pénalisé).</summary>
    public bool FromPageFallback { get; init; }

    /// <summary>Vision a confirmé/validé l'appartenance de la date à ce tampon (null = pas d'avis).</summary>
    public bool? VisionConfirmsStamp { get; init; }

    /// <summary>Confiance des dates estimée par Vision (0..1), si disponible.</summary>
    public double? VisionDateConfidence { get; init; }
}

/// <summary>Résultat de la sélection : au plus une date, jamais devinée.</summary>
public sealed class StampDateSelection
{
    /// <summary>Index du candidat sélectionné dans la liste d'entrée ; null si aucun choix fiable.</summary>
    public int? SelectedIndex { get; init; }

    /// <summary>Tampon de la date sélectionnée ; null si aucun choix fiable.</summary>
    public int? SelectedStampId { get; init; }

    /// <summary>Score composite du meilleur candidat.</summary>
    public double Score { get; init; }

    /// <summary>Doute entre plusieurs tampons distincts : aucun résultat imposé.</summary>
    public bool IsAmbiguous { get; init; }

    /// <summary>Explication lisible (journal / audit).</summary>
    public string Reason { get; init; } = string.Empty;
}
