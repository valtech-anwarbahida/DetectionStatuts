"use client";

import StampCandidateCard from "@/components/StampCandidateCard";
import type { StampDetection } from "@/lib/types";

interface StampCandidatesListProps {
  documentId: number;
  stamps: StampDetection[];
  /** Tampon mis en ?vidence sur l'aperçu de la dernière page (aperçu uniquement, pas une validation). */
  selectedPreviewId: number | null;
  /** Tampon dont l'extraction de date est en cours, si applicable. */
  validatingStampId: number | null;
  onSelectPreview: (stamp: StampDetection) => void;
  onShowDate: (stamp: StampDetection) => void;
  onValidate: (stamp: StampDetection) => void;
}

/**
 * Grille des tampons candidats détectés sur la dernière page.
 * Aucune sélection automatique : c'est l'utilisateur qui clique « Valider »
 * sur le tampon qu'il estime être celui de la commune.
 */
export default function StampCandidatesList({
  documentId,
  stamps,
  selectedPreviewId,
  validatingStampId,
  onSelectPreview,
  onShowDate,
  onValidate,
}: StampCandidatesListProps) {
  return (
    <section className="mt-4" aria-label="Tampons détectés">
      <h2 className="h5 mb-1">
        <i className="bi bi-stamp me-2" aria-hidden="true" />
        Tampons détectés sur la dernière page ({stamps.length})
      </h2>
      <p className="text-muted small mb-3">
        Examinez chaque image. Cliquez sur <strong>« Afficher la date »</strong> pour lire la date
        contenue dans un tampon, ou sur <strong>« Valider »</strong> pour le choisir comme tampon de
        la commune. La confiance affichée est indicative — le choix vous appartient.
      </p>
      <div className="row g-3">
        {stamps.map((stamp, index) => (
          <div key={stamp.id} className="col-12 col-md-6">
            <StampCandidateCard
              documentId={documentId}
              stamp={stamp}
              rank={index + 1}
              previewSelected={selectedPreviewId === stamp.id}
              validating={validatingStampId === stamp.id}
              anyValidating={validatingStampId !== null}
              onSelectPreview={onSelectPreview}
              onShowDate={onShowDate}
              onValidate={onValidate}
            />
          </div>
        ))}
      </div>
    </section>
  );
}
