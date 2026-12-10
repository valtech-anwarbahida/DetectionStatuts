"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import DocumentUpload from "@/components/DocumentUpload";
import type { DocumentResult } from "@/lib/types";

export default function UploadPage() {
  const router = useRouter();
  const [lastDocument, setLastDocument] = useState<DocumentResult | null>(null);

  return (
    <div className="row justify-content-center">
      <div className="col-12 col-lg-8">
        <h1 className="h3 mb-4">
          <i className="bi bi-cloud-arrow-up me-2" aria-hidden="true" />
          Importer un document PDF
        </h1>
        <div className="card shadow-sm mb-3">
          <div className="card-body">
            <DocumentUpload
              onUploaded={(doc) => setLastDocument(doc)}
              onProcessed={(doc) => {
                // Analyse terminée : redirection directe vers le détail du document.
                router.push(`/documents/${doc.id}`);
              }}
            />
          </div>
        </div>
        {lastDocument && (
          <div className="d-flex gap-2">
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => router.push(`/documents/${lastDocument.id}`)}
            >
              <i className="bi bi-eye me-2" aria-hidden="true" />
              Voir le détail du document #{lastDocument.id}
            </button>
            <button
              type="button"
              className="btn btn-outline-secondary"
              onClick={() => router.push("/documents")}
            >
              Aller à la liste
            </button>
          </div>
        )}
        <div className="alert alert-light border mt-3 small mb-0">
          <i className="bi bi-shield-check me-2 text-success" aria-hidden="true" />
          Formats acceptés : PDF (max 20 Mo), non chiffré. Le fichier est stocké localement, ses
          métadonnées en base — aucun chemin interne n&apos;est exposé.
        </div>
      </div>
    </div>
  );
}
