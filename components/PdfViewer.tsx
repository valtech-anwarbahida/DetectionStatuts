"use client";

import type { StampDetection } from "@/lib/types";

/**
 * Visualiseur d'image de page avec superposition des boîtes de tampons.
 * Les coordonnées Api (pixels de l'image rendue 300 DPI) sont converties en %
 * via ImageWidth/ImageHeight : affichage responsive correct.
 */
interface PdfViewerProps {
  imageUrl: string;
  imageAlt: string;
  stamps: StampDetection[];
  selectedStampId?: number | null;
  onSelectStamp?: (stamp: StampDetection) => void;
}

export default function PdfViewer({
  imageUrl,
  imageAlt,
  stamps,
  selectedStampId,
  onSelectStamp,
}: PdfViewerProps) {
  return (
    <div className="pdf-viewer position-relative border rounded overflow-hidden bg-white">
      {/* eslint-disable-next-line @next/next/no-img-element */}
      <img src={imageUrl} alt={imageAlt} className="img-fluid w-100 d-block" />
      {stamps.map((stamp) => {
        if (!stamp.imageWidth || !stamp.imageHeight) return null;
        const left = (stamp.x / stamp.imageWidth) * 100;
        const top = (stamp.y / stamp.imageHeight) * 100;
        const width = (stamp.width / stamp.imageWidth) * 100;
        const height = (stamp.height / stamp.imageHeight) * 100;
        const selected = selectedStampId === stamp.id;
        return (
          <button
            key={stamp.id}
            type="button"
            className={`stamp-overlay ${stamp.isTarget ? "is-target" : ""} ${
              selected ? "is-selected" : ""
            }`}
            style={{ left: `${left}%`, top: `${top}%`, width: `${width}%`, height: `${height}%` }}
            title={`Tampon #${stamp.id} — confiance ${Math.round(stamp.confidence * 100)} %${
              stamp.isTarget ? " — tampon cible" : ""
            }`}
            aria-label={`Sélectionner le tampon ${stamp.id}`}
            onClick={() => onSelectStamp?.(stamp)}
          >
            <span className="stamp-overlay-label">
              #{stamp.id} {Math.round(stamp.confidence * 100)}%
            </span>
          </button>
        );
      })}
    </div>
  );
}
