"use client";

import { useState } from "react";
import { stampCropUrl } from "@/lib/api";
import { formatPercent } from "@/lib/utils";
import type { StampDetection } from "@/lib/types";

interface StampCandidateCardProps {
  documentId: number;
  stamp: StampDetection;
  /** Rang du candidat (1 = confiance la plus élevée) - affich?, jamais impos? comme sélection. */
  rank: number;
  /** Carte mise en ?vidence sur l'aperçu de la dernière page. */
  previewSelected?: boolean;
  /** Extraction en cours pour CETTE carte. */
  validating?: boolean;
  /** Extraction en cours pour une autre carte : tous les boutons sont désactivés. */
  anyValidating?: boolean;
  onSelectPreview?: (stamp: StampDetection) => void;
  /** Lit la date du tampon (aperçu, sans sélection). */
  onShowDate?: (stamp: StampDetection) => void;
  /** Valide le tampon (sélection + extraction, avec repli page si besoin). */
  onValidate?: (stamp: StampDetection) => void;
}

/**
 * Carte d'un tampon candidat détecté : image, confiance réelle du backend,
 * candidat/N°, page, et bouton « Valider » (sélection manuelle + extraction de sa date).
 * La confiance est informative : l'utilisateur décide quel tampon valider.
 */
export default function StampCandidateCard({
  documentId,
  stamp,
  rank,
  previewSelected,
  validating,
  anyValidating,
  onSelectPreview,
  onShowDate,
  onValidate,
}: StampCandidateCardProps) {
  const [imageError, setImageError] = useState(false);
  const busy = Boolean(validating || anyValidating);

  return (
    <div
      className={`card h-100 ${stamp.isSelected ? "border-success border-2" : stamp.isTarget ? "border-danger" : ""} ${
        previewSelected ? "stamp-card-selected" : ""
      }`}
    >
      <div className="card-header d-flex align-items-center gap-2 py-2">
        <span className="badge text-bg-dark">#{rank}</span>
        <span className="fw-semibold">Candidate {rank}</span>
        <span className="badge text-bg-secondary">N° {rank}</span>
        <span className="ms-auto small text-muted">
          Confiance <strong>{formatPercent(stamp.confidence)}</strong>
        </span>
      </div>
      <div className="card-body d-flex flex-column">
        {stamp.isSelected && (
          <div className="mb-2">
            <span className="badge text-bg-success">
              <i className="bi bi-check-circle me-1" aria-hidden="true" />
              Tampon sélectionné
            </span>
          </div>
        )}
        {stamp.isTarget && !stamp.isSelected && (
          <div className="mb-2">
            <span className="badge text-bg-danger">
              <i className="bi bi-bullseye me-1" aria-hidden="true" />
              Cible détectée par le système
            </span>
          </div>
        )}
        {!imageError ? (
          // eslint-disable-next-line @next/next/no-img-element
          <img
            src={stampCropUrl(documentId, stamp.id)}
            alt={`Tampon candidat ${rank}`}
            className="img-fluid rounded border mb-2 stamp-crop"
            onError={() => setImageError(true)}
          />
        ) : (
          <div className="alert alert-light border small mb-2">
            <i className="bi bi-image me-1" aria-hidden="true" />
            Image non disponible pour ce candidat.
          </div>
        )}
        <div className="small mb-1">
          <strong>Candidat :</strong> Candidate {rank} · <strong>N°</strong> {rank}
        </div>
        <div className="small text-muted mb-3">
          Page du document : {stamp.pageNumber} · Confiance :{" "}
          <strong>{formatPercent(stamp.confidence)}</strong>
        </div>

        <div className="mt-auto d-flex flex-wrap gap-2">
          {onSelectPreview && (
            <button
              type="button"
              className={`btn btn-sm ${previewSelected ? "btn-outline-primary" : "btn-outline-secondary"}`}
              onClick={() => onSelectPreview(stamp)}
              aria-pressed={Boolean(previewSelected)}
            >
              <i className="bi bi-eye me-1" aria-hidden="true" />
              Afficher sur la page
            </button>
          )}
          {onShowDate && (
            <button
              type="button"
              className="btn btn-sm btn-outline-primary"
              disabled={busy}
              onClick={(e) => {
                e.stopPropagation();
                onShowDate(stamp);
              }}
              aria-label={`Afficher la date du candidat ${rank}`}
              title="Lire et afficher la date contenue dans ce tampon"
            >
              {validating ? (
                <>
                  <span className="spinner-border spinner-border-sm me-1" role="status" aria-hidden="true" />
                  Lecture…
                </>
              ) : (
                <>
                  <i className="bi bi-calendar2-date me-1" aria-hidden="true" />
                  Afficher la date
                </>
              )}
            </button>
          )}
          {onValidate && (
            <button
              type="button"
              className="btn btn-sm btn-success"
              disabled={busy}
              onClick={(e) => {
                e.stopPropagation();
                onValidate(stamp);
              }}
              aria-label={`Valider le candidat ${rank} et extraire la date de ce tampon`}
            >
              {validating ? (
                <>
                  <span className="spinner-border spinner-border-sm me-1" role="status" aria-hidden="true" />
                  Extraction…
                </>
              ) : (
                <>
                  <i className={`bi ${stamp.isSelected ? "bi-check2-all" : "bi-check2"} me-1`} aria-hidden="true" />
                  Valider
                </>
              )}
            </button>
          )}
        </div>
        {validating && (
          <div className="small text-primary mt-2">Extraction de la date en cours…</div>
        )}
      </div>
    </div>
  );
}
