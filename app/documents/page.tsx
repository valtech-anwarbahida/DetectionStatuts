"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import ProcessingStatus from "@/components/ProcessingStatus";
import { deleteDocument, listDocuments, processDocument } from "@/lib/api";
import { formatBytes, formatDateTime } from "@/lib/utils";
import type { DocumentResult } from "@/lib/types";

export default function DocumentsPage() {
  const [documents, setDocuments] = useState<DocumentResult[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);

  async function reload() {
    try {
      setDocuments(await listDocuments());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Chargement impossible.");
    }
  }

  useEffect(() => {
    void reload();
  }, []);

  async function handleProcess(id: number) {
    setBusyId(id);
    setError(null);
    try {
      await processDocument(id);
      await reload();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Traitement échoué.");
    } finally {
      setBusyId(null);
    }
  }

  async function handleDelete(doc: DocumentResult) {
    if (!window.confirm(`Supprimer « ${doc.fileName} » et ses résultats ?`)) return;
    setBusyId(doc.id);
    setError(null);
    try {
      await deleteDocument(doc.id);
      await reload();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Suppression échouée.");
    } finally {
      setBusyId(null);
    }
  }

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center gap-2 mb-4">
        <h1 className="h3 mb-0 me-auto">
          <i className="bi bi-folder2-open me-2" aria-hidden="true" />
          Documents
        </h1>
        <Link href="/upload" className="btn btn-primary">
          <i className="bi bi-cloud-arrow-up me-2" aria-hidden="true" />
          Importer un PDF
        </Link>
      </div>

      {error && (
        <div className="alert alert-danger" role="alert">
          <i className="bi bi-exclamation-octagon me-2" aria-hidden="true" />
          {error}
        </div>
      )}

      <div className="card shadow-sm">
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead>
              <tr>
                <th>Document</th>
                <th>Pages</th>
                <th>Page analysée</th>
                <th>Importé le</th>
                <th>Taille</th>
                <th>Statut</th>
                <th className="text-end">Actions</th>
              </tr>
            </thead>
            <tbody>
              {documents === null ? (
                <tr>
                  <td colSpan={7} className="text-center py-4">
                    <span className="spinner-border spinner-border-sm text-primary me-2" role="status" aria-hidden="true" />
                    Chargement…
                  </td>
                </tr>
              ) : documents.length === 0 ? (
                <tr>
                  <td colSpan={7} className="text-center text-muted py-4">
                    Aucun document importé. <Link href="/upload">Importez un premier PDF</Link>.
                  </td>
                </tr>
              ) : (
                documents.map((doc) => (
                  <tr key={doc.id}>
                    <td>
                      <i className="bi bi-filetype-pdf text-danger me-2" aria-hidden="true" />
                      {doc.fileName}
                    </td>
                    <td>{doc.totalPages}</td>
                    <td>{doc.analyzedPageNumber}</td>
                    <td>{formatDateTime(doc.uploadDate)}</td>
                    <td>{formatBytes(doc.fileSizeBytes)}</td>
                    <td>
                      <ProcessingStatus status={doc.status} />
                    </td>
                    <td className="text-end">
                      <div className="btn-group btn-group-sm" role="group" aria-label={`Actions pour ${doc.fileName}`}>
                        <Link href={`/documents/${doc.id}`} className="btn btn-outline-primary">
                          <i className="bi bi-eye me-1" aria-hidden="true" />
                          Détails
                        </Link>
                        <button
                          type="button"
                          className="btn btn-outline-success"
                          disabled={busyId === doc.id || doc.status === "Processing"}
                          onClick={() => void handleProcess(doc.id)}
                        >
                          {busyId === doc.id ? (
                            <span className="spinner-border spinner-border-sm" role="status" aria-hidden="true" />
                          ) : (
                            <i className="bi bi-play-fill me-1" aria-hidden="true" />
                          )}
                          Analyser
                        </button>
                        <button
                          type="button"
                          className="btn btn-outline-danger"
                          disabled={busyId === doc.id}
                          onClick={() => void handleDelete(doc)}
                          aria-label={`Supprimer ${doc.fileName}`}
                        >
                          <i className="bi bi-trash" aria-hidden="true" />
                        </button>
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
      <p className="small text-muted mt-3 mb-0">
        <i className="bi bi-info-circle me-1" aria-hidden="true" />
        Règle métier : l&apos;analyse ne porte que sur la <strong>dernière page</strong> de chaque
        PDF, à la recherche du tampon « مقاطعة ». Le traitement peut prendre plusieurs dizaines de
        secondes sur des pages denses.
      </p>
    </div>
  );
}
