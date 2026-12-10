namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>
/// Reconnaissance spécialisée de date dans un crop de tampon (haute résolution de préférence) :
/// angles candidats × variantes (encre isolée / gris) × configurations OCR (PSM 11, puis 7/8 sur
/// zones resserrées), parsing FR des mois, score par hypothèse avec accord entre variantes.
/// Ne retourne jamais une date inventée : échec = Found=false (saisie manuelle côté appelant).
/// </summary>
public interface IDateRecognitionService
{
    Models.DateRecognitionResult RecognizeDate(byte[] stampCropBytes);
}
