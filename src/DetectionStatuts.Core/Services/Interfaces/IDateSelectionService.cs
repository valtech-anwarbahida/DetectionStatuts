using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Sélection de LA date du tampon de la commune : filtre les tampons non identifiés,
/// combine confiance de la date et confiance d'identification du tampon, et refuse
/// de choisir en cas de doute entre plusieurs tampons.
/// </summary>
public interface IDateSelectionService
{
    StampDateSelection Select(IReadOnlyList<StampDateCandidate> candidates);
}
