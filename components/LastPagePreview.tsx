"use client";

import PdfViewer from "./PdfViewer";
import { lastPageUrl } from "@/lib/api";
import type { StampDetection } from "@/lib/types";

/** Aperçu de la DERNIÈRE page rendue (300 DPI) avec les zones de tampons détectées. */
interface LastPagePreviewProps {
  documentId: number;
  stamps: StampDetection[];
  selectedStampId?: number | null;
  onSelectStamp?: (stamp: StampDetection) => void;
}

export default function LastPagePreview({
  documentId,
  stamps,
  selectedStampId,
  onSelectStamp,
}: LastPagePreviewProps) {
  return (
    <div>
      <PdfViewer
        imageUrl={lastPageUrl(documentId)}
        imageAlt="Dernière page du document"
        stamps={stamps}
        selectedStampId={selectedStampId}
        onSelectStamp={onSelectStamp}
      />
      <div className="d-flex flex-wrap gap-3 mt-2 small text-muted">
        <span>
          <span className="legend-swatch legend-target" aria-hidden="true" /> Tampon cible (مقاطعة / mention FR)
        </span>
        <span>
          <span className="legend-swatch legend-other" aria-hidden="true" /> Autre candidat
        </span>
        <span>
          <span className="legend-swatch legend-selected" aria-hidden="true" /> Sélectionné
        </span>
        <span className="ms-auto">Cliquez sur une zone pour voir son crop et son texte OCR.</span>
      </div>
    </div>
  );
}
