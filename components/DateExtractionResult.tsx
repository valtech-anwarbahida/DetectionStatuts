"use client";

import { useState } from "react";
import DateConfirmation from "@/components/DateConfirmation";
import { dateCropUrl, stampCropUrl } from "@/lib/api";
import { formatPartialDate, formatPercent } from "@/lib/utils";
import type { DateExtraction, StampDetection, StampValidationResult } from "@/lib/types";

interface DateExtractionResultProps {
  documentId: number;
  stamp: StampDetection;
  result: StampValidationResult;
  onConfirmed?: (updated: DateExtraction) => void;
}

export default function DateExtractionResult({
  documentId,
  stamp,
  result,
  onConfirmed,
}: DateExtractionResultProps) {
  const [stampImageError, setStampImageError] = useState(false);
  const [dateCropError, setDateCropError] = useState(false);
  // Date provenant de la page (repli), et non du crop du tampon sélectionné.
  const pageLevelSource =
    result.dateSource?.includes("date du document") ||
    result.dateSource?.startsWith("date unique de la page") ||
    false;

  return (
    <section className="mt-4" aria-label="Résultat de l'extraction">
      <div className="card shadow-sm border-success">
        <div className="card-header d-flex flex-wrap align-items-center gap-2">
          <span className="fw-semibold me-auto">
            <i className="bi bi-calendar-check me-2" aria-hidden="true" />
            Résultat de l&apos;extraction
          </span>
          {result.isPreview && <span className="badge text-bg-secondary">Aperçu (lecture seule)</span>}
          {result.dateDetected ? (
            <span className="badge text-bg-success">Date détectée</span>
          ) : (
            <span className="badge text-bg-warning text-dark">Vérification manuelle requise</span>
          )}
          {result.isConfirmed && <span className="badge text-bg-primary">Date confirmée</span>}
        </div>
        <div className="card-body">
          <div className="row g-4">
            <div className="col-12 col-md-5">
              {!stampImageError ? (
                <>
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img
                    src={stampCropUrl(documentId, stamp.id)}
                    alt={`Tampon sélectionné : ${result.candidate}`}
                    className="img-fluid rounded border mb-2 stamp-crop w-100"
                    onError={() => setStampImageError(true)}
                  />
                  <div className="small text-muted mb-3">Tampon sélectionné (agrandi)</div>
                </>
              ) : (
                <div className="alert alert-light border small">
                  <i className="bi bi-image me-1" aria-hidden="true" />
                  Image du tampon sélectionné non disponible.
                </div>
              )}
              {result.hasDateCrop && !dateCropError && (
                <>
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img
                    src={dateCropUrl(documentId, result.dateId)}
                    alt="Zone de la date dans le tampon sélectionné (redressée)"
                    className="img-fluid rounded border mb-2"
                    onError={() => setDateCropError(true)}
                  />
                  <div className="small text-muted">Zone de la date (redressée)</div>
                </>
              )}
            </div>

            <div className="col-12 col-md-7">
              <dl className="row mb-3">
                <dt className="col-sm-5">{result.isPreview ? "Tampon analysé" : "Tampon sélectionné"}</dt>
                <dd className="col-sm-7">
                  {result.candidate} (N° {result.rank})
                </dd>
                <dt className="col-sm-5">Page du document</dt>
                <dd className="col-sm-7">{stamp.pageNumber}</dd>
                <dt className="col-sm-5">Confiance du tampon</dt>
                <dd className="col-sm-7">{formatPercent(result.confidence)}</dd>
                <dt className="col-sm-5">Date détectée</dt>
                <dd className="col-sm-7 fw-semibold">
                  {result.formattedDate ?? "—"}
                </dd>
                {result.dateDetected && result.dateSource && (
                  <>
                    <dt className="col-sm-5">Origine de la date</dt>
                    <dd className="col-sm-7 text-break">{result.dateSource}</dd>
                  </>
                )}
                {!result.dateDetected && result.partialDate && (
                  <>
                    <dt className="col-sm-5">Date partielle détectée</dt>
                    <dd className="col-sm-7">
                      {result.partialFormatted ?? formatPartialDate(result.partialDate)}{" "}
                      <span className="text-muted">(jour illisible)</span>
                    </dd>
                  </>
                )}
                <dt className="col-sm-5">Confiance OCR</dt>
                <dd className="col-sm-7">
                  {result.dateDetected ? formatPercent(result.ocrConfidence) : "—"}
                </dd>
                <dt className="col-sm-5">Statut</dt>
                <dd className="col-sm-7">
                  {result.dateDetected ? "Date détectée" : "Vérification manuelle requise"}
                </dd>
              </dl>

              {result.dateDetected && pageLevelSource && (
                <div className="alert alert-info" role="alert">
                  <i className="bi bi-file-earmark-text me-2" aria-hidden="true" />
                  Le tampon sélectionné ne porte pas de date lisible : la date affichée provient
                  de la page du document (mention « Fait à … le … »). Vérifiez-la avant de la
                  confirmer.
                </div>
              )}

              {!result.dateDetected &&
                (result.partialDate ? (
                  <div className="alert alert-info" role="alert">
                    <i className="bi bi-calendar2-week me-2" aria-hidden="true" />
                    Date partielle détectée :{" "}
                    <strong>{result.partialFormatted ?? formatPartialDate(result.partialDate)}</strong>.
                    Le jour n&apos;a pas pu être lu de façon fiable (tampon et page) : vérifiez
                    l&apos;image, complétez le jour ci-dessous puis confirmez la date.
                  </div>
                ) : (
                  <div className="alert alert-warning" role="alert">
                    Aucune date fiable n&apos;a pu être détectée, ni dans le tampon sélectionné
                    ni sur la page du document. Vous pouvez vérifier l&apos;image et saisir la
                    date manuellement.
                  </div>
                ))}

              {result.isPreview ? (
                <div className="alert alert-secondary mb-0" role="alert">
                  <i className="bi bi-info-circle me-2" aria-hidden="true" />
                  Lecture seule : date lue dans ce tampon. Cliquez sur « Valider » sur sa carte
                  pour l&apos;enregistrer (ou la corriger).
                </div>
              ) : (
                <DateConfirmation
                  dateId={result.dateId}
                  extractedDate={result.extractedDate}
                  dateDetected={result.dateDetected}
                  isConfirmed={result.isConfirmed}
                  confirmationDate={result.confirmationDate}
                  partialDate={result.partialDate}
                  onConfirmed={onConfirmed}
                />
              )}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
