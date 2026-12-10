export interface StampDetection {
  id: number;
  documentId: number;
  pageNumber: number;
  x: number;
  y: number;
  width: number;
  height: number;
  imageWidth: number;
  imageHeight: number;
  confidence: number;
  isTarget: boolean;
  /** Sélectionné manuellement par l'utilisateur (« Valider »), si applicable. */
  isSelected: boolean;
  selectionDate: string | null;
}

export interface DateExtraction {
  id: number;
  documentId: number;
  stampId: number;
  /** yyyy-MM-dd ou null (revue manuelle sans date fiable) */
  extractedDate: string | null;
  confidence: number;
  isValidated: boolean;
  /** Sélectionnée par défaut = confiance d'extraction la plus élevée (modifiable par validation manuelle). */
  isSelected: boolean;
  rotationAngle: number | null;
  ocrConfig: string | null;
  regionX: number | null;
  regionY: number | null;
  regionWidth: number | null;
  regionHeight: number | null;
  validationDate: string | null;
  /** DateDetected | ManualVerificationRequired */
  extractionStatus: string;
  /** Date confirmée explicitement par l'utilisateur (distinct de la sélection du tampon). */
  isConfirmed: boolean;
  confirmationDate: string | null;
  /** Date partielle « yyyy-MM » (mois+année OCR, jour illisible), ou null. */
  partialDate: string | null;
}

export type DocumentStatus =
  | "Uploaded"
  | "Processing"
  | "Completed"
  | "NoStampFound"
  | "ManualReviewRequired"
  | "Failed"
  | string;

export interface DocumentResult {
  id: number;
  fileName: string;
  totalPages: number;
  analyzedPageNumber: number;
  uploadDate: string;
  status: DocumentStatus;
  fileSizeBytes: number;
  errorMessage: string | null;
  startedAt: string | null;
  completedAt: string | null;
  stamps: StampDetection[];
  dates: DateExtraction[];
}

export interface ValidatePayload {
  isValidated: boolean;
  correctedDate?: string;
}

/**
 * Réponse de POST /api/documents/{id}/stamps/{stampId}/validate :
 * tampon sélectionné manuellement + extraction de SA date uniquement.
 * extractedDate est null quand aucune date fiable n'a été détectée.
 */
export interface StampValidationResult {
  success: boolean;
  selectedStampId: number;
  candidate: string;
  rank: number;
  /** Confiance du tampon candidat (0..1), telle que retournée par le backend. */
  confidence: number;
  dateDetected: boolean;
  dateId: number;
  /** yyyy-MM-dd ou null */
  extractedDate: string | null;
  /** dd/MM/yyyy ou null */
  formattedDate: string | null;
  /** Confiance OCR de la date (0..1) */
  ocrConfidence: number;
  /** DateDetected | ManualVerificationRequired */
  status: string;
  hasDateCrop: boolean;
  isConfirmed: boolean;
  confirmationDate: string | null;
  /** Date partielle « yyyy-MM » si le jour est illisible mais mois+année lus ; sinon null. */
  partialDate: string | null;
  partialMonth: number | null;
  partialYear: number | null;
  /** Ex. « Octobre 2024 » ; null si aucun partiel. */
  partialFormatted: string | null;
  /**
   * Origine de la date : variante OCR du tampon (ex. « fra PSM11 gris »), mention
   * « Fait à … le … (date du document) » ou « date unique de la page ».
   */
  dateSource: string | null;
  /** Aperçu en lecture seule (? Afficher la date ?) : rien n'a ?t? enregistr?. */
  isPreview?: boolean;
}
