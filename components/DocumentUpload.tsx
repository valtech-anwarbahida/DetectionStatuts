"use client";

import { useRef, useState } from "react";
import { processDocument, uploadDocument } from "@/lib/api";
import { statusMeta } from "@/components/ProcessingStatus";
import type { DocumentResult } from "@/lib/types";

interface DocumentUploadProps {
  onUploaded?: (document: DocumentResult) => void;
  onProcessed?: (document: DocumentResult) => void;
}

const MAX_SIZE_MB = 20;

export default function DocumentUpload({ onUploaded, onProcessed }: DocumentUploadProps) {
  const fileRef = useRef<HTMLInputElement>(null);
  const busyRef = useRef(false);
  const [file, setFile] = useState<File | null>(null);
  const [progress, setProgress] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [created, setCreated] = useState<DocumentResult | null>(null);
  const [processed, setProcessed] = useState<DocumentResult | null>(null);

  async function startImport(selected: File) {
    if (busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    setError(null);
    setProgress(0);
    try {
      const uploaded = await uploadDocument(selected, setProgress);
      setCreated(uploaded);
      onUploaded?.(uploaded);
      const result = await processDocument(uploaded.id);
      setProcessed(result);
      onProcessed?.(result);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Upload échoué.");
    } finally {
      busyRef.current = false;
      setBusy(false);
      setProgress(null);
    }
  }

  function selectFile(selected: File | null) {
    setError(null);
    setCreated(null);
    setProcessed(null);
    if (!selected) {
      setFile(null);
      return;
    }
    if (!selected.name.toLowerCase().endsWith(".pdf")) {
      setError("Seul un fichier PDF est accepté.");
      setFile(null);
      return;
    }
    if (selected.size > MAX_SIZE_MB * 1024 * 1024) {
      setError(`Fichier trop volumineux (max ${MAX_SIZE_MB} Mo).`);
      setFile(null);
      return;
    }
    setFile(selected);
    // Import + analyse déclenchés immédiatement, sans bouton intermédiaire.
    void startImport(selected);
  }

  async function handleProcessNow() {
    if (!created || busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    setError(null);
    try {
      const result = await processDocument(created.id);
      setProcessed(result);
      onProcessed?.(result);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Traitement échoué.");
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  }

  return (
    <div>
      <form onSubmit={(e) => e.preventDefault()}>
        <div
          className="upload-zone text-center p-4 mb-3"
          onDragOver={(e) => e.preventDefault()}
          onDrop={(e) => {
            e.preventDefault();
            selectFile(e.dataTransfer.files?.[0] ?? null);
          }}
        >
          <i className="bi bi-cloud-arrow-up fs-1 text-primary d-block mb-2" aria-hidden="true" />
          <p className="mb-2">
            Glissez un PDF ici, ou cliquez pour le choisir — l&apos;analyse démarre
            automatiquement dès la sélection.
            <br />
            <span className="text-muted small">
              Seule la <strong>dernière page</strong> sera analysée à la recherche du tampon de la
              commune (« مقاطعة »).
            </span>
          </p>
          <input
            ref={fileRef}
            type="file"
            accept="application/pdf,.pdf"
            className="d-none"
            aria-label="Choisir un PDF"
            onChange={(e) => {
              const selected = e.target.files?.[0] ?? null;
              // Permettre de re-sélectionner le même fichier en cas d'erreur.
              e.target.value = "";
              selectFile(selected);
            }}
          />
          <button
            type="button"
            className="btn btn-outline-primary"
            disabled={busy}
            onClick={() => fileRef.current?.click()}
          >
            <i className="bi bi-folder2-open me-2" aria-hidden="true" />
            Choisir un fichier PDF
          </button>
          {file && (
            <div className="mt-3">
              <span className="badge text-bg-light border text-dark">
                <i className="bi bi-filetype-pdf text-danger me-1" aria-hidden="true" />
                {file.name} — {(file.size / 1024 / 1024).toFixed(2)} Mo
              </span>
            </div>
          )}
        </div>

        {busy && (
          <div className="alert alert-info d-flex align-items-center gap-2 mb-3" role="alert">
            <span className="spinner-border spinner-border-sm" role="status" aria-hidden="true" />
            Import et analyse en cours… vous serez redirigé vers le détail dès la fin.
          </div>
        )}

        {progress !== null && (
          <div
            className="progress mb-3"
            role="progressbar"
            aria-valuenow={progress}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-label="Progression de l'upload"
          >
            <div className="progress-bar progress-bar-striped progress-bar-animated" style={{ width: `${progress}%` }}>
              {progress} %
            </div>
          </div>
        )}
      </form>

      {error && (
        <div className="alert alert-danger mt-3" role="alert">
          <i className="bi bi-exclamation-octagon me-2" aria-hidden="true" />
          {error}
        </div>
      )}

      {created && !processed && !busy && (
        <div className="alert alert-success mt-3" role="alert">
          <i className="bi bi-check-circle me-2" aria-hidden="true" />
          Document <strong>{created.fileName}</strong> importé (id {created.id},{" "}
          {created.totalPages} page(s), analyse de la page {created.analyzedPageNumber}).
          L&apos;analyse n&apos;a pas abouti :{" "}
          <button type="button" className="btn btn-sm btn-success ms-2" onClick={handleProcessNow} disabled={busy}>
            Relancer l&apos;analyse
          </button>
        </div>
      )}

      {processed && (
        <div className="alert alert-info mt-3" role="alert">
          <i className="bi bi-info-circle me-2" aria-hidden="true" />
          Analyse terminée — <strong>{statusMeta(processed.status).label}</strong> (
          {processed.stamps.length} candidat(s) examiné(s) sur la dernière page).
          {processed.status === "Completed" &&
            " Le détail du document s'affiche."}
          {processed.status === "ManualReviewRequired" &&
            " Le tampon cible a été détecté sur la dernière page : le détail du document s'affiche."}
          {processed.status === "NoStampFound" &&
            " Aucun tampon cible n'a dépassé les seuils de reconnaissance sur la dernière page : ouvrez le détail pour voir les zones détectées et leurs scores, ou réessayez avec un scan plus net."}
          {processed.status === "Failed" &&
            ` L'analyse a échoué${processed.errorMessage ? ` : ${processed.errorMessage}` : "."}`}
        </div>
      )}
    </div>
  );
}
