"use client";

import { formatDisplayDate, formatPercent } from "@/lib/utils";
import type { DateExtraction } from "@/lib/types";

interface ExtractionResultProps {
  date: DateExtraction | null | undefined;
  /** Statut du document, pour expliquer l'absence de date. */
  documentStatus?: string;
  /** Date à la plus grande confiance (sélection par défaut), même si l'ancien enregistrement n'est pas marqué. */
  isDefaultSelection?: boolean;
  /** URL du crop de la zone de date détectée (redressée), si disponible. */
  cropUrl?: string | null;
}

export default function ExtractionResult({ date, documentStatus, isDefaultSelection, cropUrl }: ExtractionResultProps) {
  if (!date) {
    return (
      <div className="alert alert-warning mb-0" role="alert">
        <i className="bi bi-exclamation-triangle me-2" aria-hidden="true" />
        {documentStatus === "NoStampFound"
          ? "Aucun tampon « مقاطعة » détecté au-dessus des seuils sur la dernière page. Aucune date n'a été produite (revue manuelle recommandée)."
          : documentStatus === "Uploaded"
            ? "Lancez le traitement pour analyser la dernière page et extraire la date du tampon cible."
            : "Aucune date extraite pour le moment."}
      </div>
    );
  }

  const confidencePercent = Math.round(date.confidence * 100);
  return (
    <div>
      <div className="d-flex flex-wrap align-items-center gap-2 mb-2">
        {date.extractedDate ? (
          <span className="fs-4 fw-bold text-success">
            <i className="bi bi-calendar-check me-2" aria-hidden="true" />
            {formatDisplayDate(date.extractedDate)}
          </span>
        ) : (
          <span className="fs-6 fw-bold text-warning">
            <i className="bi bi-question-circle me-2" aria-hidden="true" />
            Date non reconnue — vérification manuelle
          </span>
        )}
        {date.isValidated ? (
          <span className="badge text-bg-success">
            <i className="bi bi-patch-check me-1" aria-hidden="true" />
            Validée
          </span>
        ) : date.extractedDate ? (
          <span className="badge text-bg-secondary">À valider</span>
        ) : (
          <span className="badge text-bg-warning text-dark">
            <i className="bi bi-pencil-square me-1" aria-hidden="true" />
            À saisir manuellement
          </span>
        )}
        {(date.isSelected || isDefaultSelection) && (
          <span className="badge text-bg-warning text-dark" title="Confiance d'extraction la plus élevée parmi les tampons cibles">
            <i className="bi bi-star-fill me-1" aria-hidden="true" />
            Sélectionnée par défaut
          </span>
        )}
      </div>

      {date.extractedDate ? (
        <>
          <div className="mb-1 small">
            Confiance : <strong>{formatPercent(date.confidence)}</strong>
          </div>
          <div
            className="progress mb-3"
            role="progressbar"
            aria-valuenow={confidencePercent}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-label="Confiance de la date extraite"
          >
            <div
              className={`progress-bar ${confidencePercent >= 65 ? "bg-success" : "bg-warning"}`}
              style={{ width: `${confidencePercent}%` }}
            />
          </div>
        </>
      ) : (
        <p className="small text-muted mb-3">
          <i className="bi bi-eye me-1" aria-hidden="true" />
          Aucune date complète n&apos;a été lue par l&apos;OCR dans ce tampon (sélectionné par
          défaut : meilleure confiance). Vérifiez visuellement le crop, puis saisissez la date
          dans le champ « Valider ou corriger la date » ci-dessous.
        </p>
      )}

      {cropUrl && (
        <div className="mt-3">
          <div className="small text-muted mb-1">
            <i className="bi bi-crosshair me-1" aria-hidden="true" />
            Zone de date détectée (image redressée) :
          </div>
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img
            src={cropUrl}
            alt="Zone de date détectée dans le tampon"
            className="img-fluid rounded border date-zone-img"
            onError={(e) => {
              e.currentTarget.style.display = "none";
            }}
          />
          {(date.rotationAngle != null || date.ocrConfig) && (
            <div className="small text-muted mt-1">
              {date.rotationAngle != null && <>Rotation appliquée : {date.rotationAngle.toFixed(0)}° · </>}
              {date.ocrConfig && <>OCR : {date.ocrConfig}</>}
            </div>
          )}
        </div>
      )}
    </div>
  );
}
