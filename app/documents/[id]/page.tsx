"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import DateExtractionResult from "@/components/DateExtractionResult";
import LastPagePreview from "@/components/LastPagePreview";
import ProcessingStatus from "@/components/ProcessingStatus";
import StampCandidatesList from "@/components/StampCandidatesList";
import { extractStampDate, getDocument, processDocument, validateStamp } from "@/lib/api";
import { formatBytes, formatDateTime, formatDisplayDate, formatPartialDate, parsePartialDate } from "@/lib/utils";
import type { DateExtraction, DocumentResult, StampDetection, StampValidationResult } from "@/lib/types";

/** Reconstruit le résultat d'extraction persisté (tampon sélectionné manuellement) pour réaffichage après rechargement. */
function persistedResult(doc: DocumentResult): StampValidationResult | null {
  const stamp = doc.stamps.find((s) => s.isSelected);
  if (!stamp) return null;
  const date = doc.dates
    .filter((d) => d.stampId === stamp.id)
    .sort((a, b) => Number(b.isSelected) - Number(a.isSelected))[0];
  if (!date) return null;
  const rank = doc.stamps.findIndex((s) => s.id === stamp.id) + 1;
  const detected = date.extractedDate !== null;
  return {
    success: true,
    selectedStampId: stamp.id,
    candidate: `Candidate ${rank}`,
    rank,
    confidence: stamp.confidence,
    dateDetected: detected,
    dateId: date.id,
    extractedDate: date.extractedDate,
    formattedDate: formatDisplayDate(date.extractedDate),
    ocrConfidence: date.confidence,
    status: date.extractionStatus || (detected ? "DateDetected" : "ManualVerificationRequired"),
    hasDateCrop: date.regionWidth !== null,
    isConfirmed: date.isConfirmed || date.isValidated,
    confirmationDate: date.confirmationDate ?? date.validationDate,
    partialDate: date.partialDate,
    partialMonth: parsePartialDate(date.partialDate)?.month ?? null,
    partialYear: parsePartialDate(date.partialDate)?.year ?? null,
    partialFormatted: date.partialDate ? formatPartialDate(date.partialDate) : null,
    dateSource: date.ocrConfig,
  };
}

export default function DocumentDetailsPage() {
  const params = useParams<{ id: string }>();
  const id = Number(params.id);
  const [document, setDocument] = useState<DocumentResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [processing, setProcessing] = useState(false);
  const [selectedStampId, setSelectedStampId] = useState<number | null>(null);
  const [validatingStampId, setValidatingStampId] = useState<number | null>(null);
  const [extractionResult, setExtractionResult] = useState<StampValidationResult | null>(null);
  const [validateError, setValidateError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getDocument(id)
      .then((doc) => {
        if (cancelled) return;
        setDocument(doc);
        // Aucune sélection automatique par confiance : seul un tampon déjà sélectionné
        // manuellement par l'utilisateur (persisté) est réaffiché comme sélectionné.
        const persisted = persistedResult(doc);
        setExtractionResult(persisted);
        setSelectedStampId(persisted?.selectedStampId ?? null);
      })
      .catch((err) => {
        if (!cancelled)
          setError(err instanceof Error ? err.message : "Chargement impossible.");
      });
    return () => {
      cancelled = true;
    };
  }, [id]);

  async function handleProcess() {
    setProcessing(true);
    setError(null);
    try {
      const result = await processDocument(id);
      setDocument(result);
      // Nouveau traitement = nouveaux tampons : aucune sélection automatique.
      setSelectedStampId(null);
      setExtractionResult(null);
      setValidateError(null);
      setValidatingStampId(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Traitement échoué.");
    } finally {
      setProcessing(false);
    }
  }

  function handleSelectStamp(stamp: StampDetection) {
    setSelectedStampId(stamp.id);
  }

  /** « Afficher la date » : lit la date du tampon (sans le sélectionner ni repli page). */
  async function handleShowStampDate(stamp: StampDetection) {
    if (validatingStampId !== null || processing) return;
    setValidatingStampId(stamp.id);
    setValidateError(null);
    setExtractionResult(null);
    setSelectedStampId(stamp.id);
    try {
      const res = await extractStampDate(id, stamp.id);
      setExtractionResult(res);
      // On ne change pas la sélection persistée : c'est juste un aperçu de la date.
    } catch (err) {
      setValidateError(
        err instanceof Error ? err.message : "La lecture de la date a échoué pour ce tampon."
      );
    } finally {
      setValidatingStampId(null);
    }
  }

  /** « Valider » : l'utilisateur choisit ce tampon ; le backend y extrait SA date uniquement. */
  async function handleValidateStamp(stamp: StampDetection) {
    if (validatingStampId !== null || processing) return;
    setValidatingStampId(stamp.id);
    setValidateError(null);
    setExtractionResult(null);
    setSelectedStampId(stamp.id);
    try {
      const res = await validateStamp(id, stamp.id);
      setExtractionResult(res);
      setSelectedStampId(res.selectedStampId);
      const fresh = await getDocument(id).catch(() => null);
      if (fresh) setDocument(fresh);
    } catch (err) {
      setValidateError(
        err instanceof Error ? err.message : "L'extraction de la date a échoué pour ce tampon."
      );
    } finally {
      setValidatingStampId(null);
    }
  }

  /** Confirmation (éventuellement corrigée) de la date : resynchronisation depuis le backend. */
  async function handleDateConfirmed(updated: DateExtraction) {
    try {
      const fresh = await getDocument(id);
      setDocument(fresh);
      setExtractionResult(persistedResult(fresh));
      const confirmedStamp = fresh.stamps.find((s) => s.isSelected);
      if (confirmedStamp) setSelectedStampId(confirmedStamp.id);
    } catch {
      setDocument((prev) =>
        prev
          ? {
              ...prev,
              status: updated.isValidated && updated.extractedDate ? "Completed" : prev.status,
              dates: prev.dates.map((d) => (d.id === updated.id ? updated : d)),
            }
          : prev
      );
      setExtractionResult((prev) =>
        prev
          ? {
              ...prev,
              extractedDate: updated.extractedDate,
              formattedDate: formatDisplayDate(updated.extractedDate),
              isConfirmed: updated.isConfirmed || updated.isValidated,
              confirmationDate: updated.confirmationDate ?? updated.validationDate,
              partialDate: updated.partialDate ?? prev.partialDate,
              partialMonth: parsePartialDate(updated.partialDate)?.month ?? prev.partialMonth,
              partialYear: parsePartialDate(updated.partialDate)?.year ?? prev.partialYear,
              partialFormatted: updated.partialDate
                ? formatPartialDate(updated.partialDate)
                : prev.partialFormatted,
              status: updated.extractedDate ? "DateDetected" : prev.status,
            }
          : prev
      );
    }
  }

  if (error && !document) {
    return (
      <div>
        <Link href="/documents" className="btn btn-outline-secondary btn-sm mb-3">
          <i className="bi bi-arrow-left me-1" aria-hidden="true" />
          Retour aux documents
        </Link>
        <div className="alert alert-danger" role="alert">
          {error}
        </div>
      </div>
    );
  }

  if (!document) {
    return (
      <div className="text-center py-5">
        <span className="spinner-border text-primary" role="status" aria-label="Chargement" />
      </div>
    );
  }

  const processed = document.status !== "Uploaded";
  const resultStamp = extractionResult
    ? document.stamps.find((s) => s.id === extractionResult.selectedStampId)
    : undefined;
  const validatingRank =
    validatingStampId !== null
      ? document.stamps.findIndex((s) => s.id === validatingStampId) + 1
      : null;

  return (
    <div>
      <Link href="/documents" className="btn btn-outline-secondary btn-sm mb-3">
        <i className="bi bi-arrow-left me-1" aria-hidden="true" />
        Retour aux documents
      </Link>

      <div className="d-flex flex-wrap align-items-center gap-2 mb-1">
        <h1 className="h3 mb-0 me-auto text-break">
          <i className="bi bi-filetype-pdf text-danger me-2" aria-hidden="true" />
          {document.fileName}
        </h1>
        <ProcessingStatus status={document.status} />
      </div>
      <p className="text-muted small mb-4">
        Document #{document.id} · {document.totalPages} page(s), page{" "}
        <strong>{document.analyzedPageNumber} (dernière)</strong> analysée ·{" "}
        {formatBytes(document.fileSizeBytes)} · importé le {formatDateTime(document.uploadDate)}
      </p>

      {error && (
        <div className="alert alert-danger" role="alert">
          {error}
        </div>
      )}
      {document.errorMessage && (
        <div className="alert alert-danger" role="alert">
          <i className="bi bi-exclamation-octagon me-2" aria-hidden="true" />
          {document.errorMessage}
        </div>
      )}

      <div className="row g-4">
        <div className="col-12 col-lg-6">
          <div className="preview-sticky">
      <section aria-label="Aperçu de la dernière page">
        <div className="card shadow-sm mb-4">
          <div className="card-header d-flex flex-wrap align-items-center gap-2">
            <span className="fw-semibold me-auto">
              <i className="bi bi-image me-2" aria-hidden="true" />
              Dernière page (page {document.analyzedPageNumber})
            </span>
            <button
              type="button"
              className="btn btn-sm btn-primary"
              disabled={processing || document.status === "Processing"}
              onClick={() => void handleProcess()}
            >
              {processing ? (
                <>
                  <span className="spinner-border spinner-border-sm me-2" role="status" aria-hidden="true" />
                  Analyse en cours…
                </>
              ) : (
                <>
                  <i className="bi bi-play-fill me-1" aria-hidden="true" />
                  {processed ? "Relancer l'analyse" : "Analyser la dernière page"}
                </>
              )}
            </button>
          </div>
          <div className="card-body">
            {processed ? (
              <LastPagePreview
                documentId={document.id}
                stamps={document.stamps}
                selectedStampId={selectedStampId}
                onSelectStamp={handleSelectStamp}
              />
            ) : (
              <div className="text-center py-5">
                <i className="bi bi-hourglass-split fs-1 text-muted d-block mb-2" aria-hidden="true" />
                <p className="text-muted">
                  Ce document n&apos;a pas encore été analysé. Le traitement rendra uniquement
                  sa dernière page et y cherchera le tampon « مقاطعة ».
                </p>
              </div>
            )}
          </div>
        </div>
      </section>
          </div>
        </div>

        <div className="col-12 col-lg-6">
      {document.stamps.length > 0 && (
        <>
          <StampCandidatesList
            documentId={document.id}
            stamps={document.stamps}
            selectedPreviewId={selectedStampId}
            validatingStampId={validatingStampId}
            onSelectPreview={handleSelectStamp}
            onShowDate={(stamp) => void handleShowStampDate(stamp)}
            onValidate={(stamp) => void handleValidateStamp(stamp)}
          />

          {validatingStampId !== null && (
            <div className="alert alert-info mt-4 d-flex align-items-center gap-2" role="alert">
              <span className="spinner-border spinner-border-sm" role="status" aria-hidden="true" />
              <span>
                Extraction de la date en cours…
                {validatingRank !== null && validatingRank > 0 && (
                  <> (Candidate {validatingRank})</>
                )}
              </span>
            </div>
          )}

          {validateError && validatingStampId === null && (
            <div className="alert alert-danger mt-4" role="alert">
              <i className="bi bi-exclamation-octagon me-2" aria-hidden="true" />
              {validateError} Vous pouvez réessayer en cliquant sur « Valider » d&apos;un candidat.
            </div>
          )}

          {extractionResult && resultStamp && validatingStampId === null && (
            <DateExtractionResult
              key={`${extractionResult.selectedStampId}-${extractionResult.dateId}`}
              documentId={document.id}
              stamp={resultStamp}
              result={extractionResult}
              onConfirmed={(updated) => void handleDateConfirmed(updated)}
            />
          )}
        </>
      )}
        </div>
      </div>
    </div>
  );
}
