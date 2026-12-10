"use client";

const STATUS_META: Record<
  string,
  { label: string; badgeClass: string; icon: string }
> = {
  Uploaded: { label: "Importé", badgeClass: "text-bg-secondary", icon: "bi-upload" },
  Processing: { label: "Analyse en cours", badgeClass: "text-bg-primary", icon: "bi-arrow-repeat" },
  Completed: { label: "Terminé", badgeClass: "text-bg-success", icon: "bi-check-circle" },
  NoStampFound: {
    label: "Tampon cible introuvable",
    badgeClass: "text-bg-warning text-dark",
    icon: "bi-search",
  },
  ManualReviewRequired: {
    label: "Vérification manuelle",
    badgeClass: "text-bg-warning text-dark",
    icon: "bi-eye",
  },
  Failed: { label: "Échec", badgeClass: "text-bg-danger", icon: "bi-x-octagon" },
};

export function statusMeta(status: string) {
  return (
    STATUS_META[status] ?? {
      label: status,
      badgeClass: "text-bg-light text-dark border",
      icon: "bi-info-circle",
    }
  );
}

export default function ProcessingStatus({ status }: { status: string }) {
  const meta = statusMeta(status);
  return (
    <span className={`badge rounded-pill ${meta.badgeClass}`}>
      {status === "Processing" ? (
        <span
          className="spinner-border spinner-border-sm me-1"
          role="status"
          aria-hidden="true"
        />
      ) : (
        <i className={`bi ${meta.icon} me-1`} aria-hidden="true" />
      )}
      {meta.label}
    </span>
  );
}
