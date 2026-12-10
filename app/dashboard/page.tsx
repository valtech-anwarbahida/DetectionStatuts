"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import ProcessingStatus from "@/components/ProcessingStatus";
import { listDocuments } from "@/lib/api";
import { formatBytes, formatDateTime } from "@/lib/utils";
import type { DocumentResult } from "@/lib/types";

function StatCard({
  title,
  value,
  icon,
  accent,
  href,
}: {
  title: string;
  value: number;
  icon: string;
  accent: string;
  href?: string;
}) {
  const body = (
    <div className="card-body d-flex align-items-center gap-3">
      <span className={`stat-card-icon text-${accent}`} aria-hidden="true">
        <i className={`bi ${icon}`} />
      </span>
      <div>
        <div className="fs-3 fw-bold lh-1">{value}</div>
        <div className="text-muted small">{title}</div>
      </div>
    </div>
  );
  return href ? (
    <Link href={href} className="card text-decoration-none text-reset h-100 shadow-sm">
      {body}
    </Link>
  ) : (
    <div className="card h-100 shadow-sm">{body}</div>
  );
}

export default function DashboardPage() {
  const [documents, setDocuments] = useState<DocumentResult[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    listDocuments()
      .then((docs) => {
        if (!cancelled) setDocuments(docs);
      })
      .catch((err) => {
        if (!cancelled)
          setError(err instanceof Error ? err.message : "Chargement impossible.");
      });
    return () => {
      cancelled = true;
    };
  }, []);

  if (error) {
    return (
      <div>
        <h1 className="h3 mb-3">
          <i className="bi bi-speedometer2 me-2" aria-hidden="true" />
          Tableau de bord
        </h1>
        <div className="alert alert-danger" role="alert">
          <i className="bi bi-exclamation-octagon me-2" aria-hidden="true" />
          {error}
        </div>
      </div>
    );
  }

  if (!documents) {
    return (
      <div className="text-center py-5">
        <span className="spinner-border text-primary" role="status" aria-label="Chargement" />
        <p className="text-muted mt-2">Chargement des documents…</p>
      </div>
    );
  }

  const completed = documents.filter((d) => d.status === "Completed").length;
  const manualReview = documents.filter((d) => d.status === "ManualReviewRequired").length;
  const notFound = documents.filter((d) => d.status === "NoStampFound").length;
  const recent = documents.slice(0, 5);

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center gap-2 mb-4">
        <h1 className="h3 mb-0 me-auto">
          <i className="bi bi-speedometer2 me-2" aria-hidden="true" />
          Tableau de bord
        </h1>
        <Link href="/upload" className="btn btn-primary">
          <i className="bi bi-cloud-arrow-up me-2" aria-hidden="true" />
          Importer un PDF
        </Link>
      </div>

      <div className="row g-3 mb-4">
        <div className="col-12 col-sm-6 col-xl-3">
          <StatCard title="Documents importés" value={documents.length} icon="bi-folder2-open" accent="primary" href="/documents" />
        </div>
        <div className="col-12 col-sm-6 col-xl-3">
          <StatCard title="Dates extraites" value={completed} icon="bi-calendar-check" accent="success" href="/results" />
        </div>
        <div className="col-12 col-sm-6 col-xl-3">
          <StatCard title="Vérifications manuelles" value={manualReview} icon="bi-eye" accent="warning" href="/results" />
        </div>
        <div className="col-12 col-sm-6 col-xl-3">
          <StatCard title="Tampon cible introuvable" value={notFound} icon="bi-search" accent="secondary" href="/documents" />
        </div>
      </div>

      <div className="card shadow-sm">
        <div className="card-header d-flex align-items-center">
          <span className="fw-semibold me-auto">
            <i className="bi bi-clock-history me-2" aria-hidden="true" />
            Imports récents
          </span>
          <Link href="/documents" className="btn btn-sm btn-outline-primary">
            Tout voir
          </Link>
        </div>
        <div className="table-responsive">
          <table className="table table-hover align-middle mb-0">
            <thead>
              <tr>
                <th>Document</th>
                <th>Pages</th>
                <th>Importé le</th>
                <th>Taille</th>
                <th>Statut</th>
                <th className="text-end">Action</th>
              </tr>
            </thead>
            <tbody>
              {recent.length === 0 ? (
                <tr>
                  <td colSpan={6} className="text-center text-muted py-4">
                    Aucun document pour le moment.{" "}
                    <Link href="/upload">Importez votre premier PDF</Link>.
                  </td>
                </tr>
              ) : (
                recent.map((doc) => (
                  <tr key={doc.id}>
                    <td>
                      <i className="bi bi-filetype-pdf text-danger me-2" aria-hidden="true" />
                      {doc.fileName}
                    </td>
                    <td>
                      {doc.totalPages} <span className="text-muted">(page {doc.analyzedPageNumber} analysée)</span>
                    </td>
                    <td>{formatDateTime(doc.uploadDate)}</td>
                    <td>{formatBytes(doc.fileSizeBytes)}</td>
                    <td>
                      <ProcessingStatus status={doc.status} />
                    </td>
                    <td className="text-end">
                      <Link href={`/documents/${doc.id}`} className="btn btn-sm btn-outline-primary">
                        Détails
                      </Link>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
