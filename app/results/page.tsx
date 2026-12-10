"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import DateValidation from "@/components/DateValidation";
import ExtractionResult from "@/components/ExtractionResult";
import ProcessingStatus from "@/components/ProcessingStatus";
import { dateCropUrl, getDocument, listDocuments } from "@/lib/api";
import type { DateExtraction, DocumentResult } from "@/lib/types";

interface DateRow {
  document: DocumentResult;
  date: DateExtraction;
}

export default function ResultsPage() {
  const [rows, setRows] = useState<DateRow[] | null>(null);
  const [reviewDocuments, setReviewDocuments] = useState<DocumentResult[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const summaries = await listDocuments();
        const candidates = summaries.filter(
          (d) => d.status === "Completed" || d.status === "ManualReviewRequired"
        );
        const details = await Promise.all(candidates.map((d) => getDocument(d.id)));
        if (cancelled) return;
        const flat: DateRow[] = details.flatMap((doc) =>
          doc.dates.map((date) => ({ document: doc, date }))
        );
        setRows(flat);
        setReviewDocuments(details.filter((d) => d.dates.length === 0));
      } catch (err) {
        if (!cancelled)
          setError(err instanceof Error ? err.message : "Chargement impossible.");
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  function handleValidated(updated: DateExtraction) {
    setRows((prev) =>
      prev
        ? prev.map((row) =>
            row.date.id === updated.id
              ? { ...row, date: updated }
              : updated.isValidated &&
                  row.document.id === updated.documentId
                ? { ...row, date: { ...row.date, isSelected: false } }
                : row
          )
        : prev
    );
  }

  return (
    <div>
      <h1 className="h3 mb-4">
        <i className="bi bi-calendar-check me-2" aria-hidden="true" />
        Résultats — dates extraites
      </h1>

      {error && (
        <div className="alert alert-danger" role="alert">
          {error}
        </div>
      )}

      {rows === null && !error ? (
        <div className="text-center py-5">
          <span className="spinner-border text-primary" role="status" aria-label="Chargement" />
        </div>
      ) : (
        <>
          <div className="row g-4">
            {(rows ?? []).map(({ document, date }) => (
              <div key={date.id} className="col-12 col-lg-6">
                <div className="card shadow-sm h-100">
                  <div className="card-header d-flex flex-wrap align-items-center gap-2 py-2">
                    <Link
                      href={`/documents/${document.id}`}
                      className="fw-semibold text-decoration-none me-auto text-break"
                    >
                      <i className="bi bi-filetype-pdf text-danger me-1" aria-hidden="true" />
                      {document.fileName}
                    </Link>
                    <ProcessingStatus status={document.status} />
                  </div>
                  <div className="card-body">
                    <ExtractionResult
                      date={date}
                      documentStatus={document.status}
                      cropUrl={dateCropUrl(document.id, date.id)}
                    />
                    <hr />
                    <DateValidation result={date} onValidated={handleValidated} />
                  </div>
                </div>
              </div>
            ))}
          </div>

          {(rows ?? []).length === 0 && (
            <div className="alert alert-light border text-center py-4" role="alert">
              <i className="bi bi-calendar-x fs-3 d-block mb-2 text-muted" aria-hidden="true" />
              Aucune date extraite pour le moment.{" "}
              <Link href="/upload">Importez un PDF</Link> puis lancez son analyse.
            </div>
          )}

          {reviewDocuments.length > 0 && (
            <section className="mt-4" aria-label="Documents en vérification manuelle">
              <h2 className="h5 mb-3">
                <i className="bi bi-eye me-2" aria-hidden="true" />
                En vérification manuelle (sans date fiable)
              </h2>
              <div className="list-group">
                {reviewDocuments.map((doc) => (
                  <Link
                    key={doc.id}
                    href={`/documents/${doc.id}`}
                    className="list-group-item list-group-item-action d-flex flex-wrap align-items-center gap-2"
                  >
                    <i className="bi bi-filetype-pdf text-danger" aria-hidden="true" />
                    <span className="me-auto">{doc.fileName}</span>
                    <ProcessingStatus status={doc.status} />
                    <span className="small text-muted">Ouvrir pour contrôler les candidats</span>
                  </Link>
                ))}
              </div>
            </section>
          )}
        </>
      )}
    </div>
  );
}
