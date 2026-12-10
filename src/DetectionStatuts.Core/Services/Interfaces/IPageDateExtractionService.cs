namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Extraction de la date du DOCUMENT au niveau de la page rendue (dernière page).
/// Utilisée en repli quand le tampon identifié ne porte pas de date lisible.
/// Priorité à la mention officielle « Fait à …, le … » ; sinon date unique de la page ;
/// sinon mois + année d'un tampon dateur. Ambiguïté = aucun résultat (jamais de date inventée).
/// </summary>
public interface IPageDateExtractionService
{
    Models.PageDateResult Extract(byte[] lastPagePngBytes);
}
