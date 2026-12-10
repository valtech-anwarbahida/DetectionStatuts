"use client";

import { useState } from "react";
import { validateResult } from "@/lib/api";
import { formatDateTime, formatDisplayDate, formatPartialDate } from "@/lib/utils";
import type { DateExtraction } from "@/lib/types";

interface DateConfirmationProps {
  dateId: number;
  /** yyyy-MM-dd détectée par OCR, ou null (saisie manuelle requise). */
  extractedDate: string | null;
  dateDetected: boolean;
  isConfirmed: boolean;
  confirmationDate: string | null;
  /** Date partielle « yyyy-MM » détectée par OCR (jour illisible), si applicable. */
  partialDate?: string | null;
  onConfirmed?: (updated: DateExtraction) => void;
}

/**
 * Confirmation explicite de la date (action distincte de la sélection du tampon) :
 * « Modifier la date » pour corriger, « Confirmer la date » pour enregistrer.
 * Aucun texte OCR brut n'est conservé : seules la date, sa confiance et son origine le sont.
 */
export default function DateConfirmation({
  dateId,
  extractedDate,
  dateDetected,
  isConfirmed,
  confirmationDate,
  partialDate,
  onConfirmed,
}: DateConfirmationProps) {
  const [editing, setEditing] = useState(false);
  const [correctedDate, setCorrectedDate] = useState(extractedDate ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const showEditor = editing || !dateDetected;

  async function confirm() {
    const chosen = showEditor ? correctedDate : extractedDate ?? "";
    if (!chosen) {
      setError("Choisissez d'abord une date à confirmer.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const updated = await validateResult(dateId, {
        isValidated: true,
        correctedDate: chosen || undefined,
      });
      setEditing(false);
      onConfirmed?.(updated);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Confirmation impossible.");
    } finally {
      setBusy(false);
    }
  }

  if (isConfirmed && !editing) {
    return (
      <div className="alert alert-success d-flex flex-wrap align-items-center gap-2 mb-0" role="alert">
        <span className="me-auto">
          <i className="bi bi-patch-check me-2" aria-hidden="true" />
          <strong>Date confirmée : {formatDisplayDate(extractedDate)}</strong>
          {confirmationDate && (
            <span className="text-muted"> le {formatDateTime(confirmationDate)}</span>
          )}
        </span>
        <button
          type="button"
          className="btn btn-sm btn-outline-success"
          onClick={() => {
            setCorrectedDate(extractedDate ?? "");
            setEditing(true);
          }}
        >
          <i className="bi bi-pencil me-1" aria-hidden="true" />
          Modifier la date
        </button>
      </div>
    );
  }

  return (
    <div>
      <div className="fw-semibold mb-2">
        <i className="bi bi-calendar2-check me-2" aria-hidden="true" />
        Confirmer la date
      </div>
      {showEditor && (
        <div className="mb-2" style={{ maxWidth: 320 }}>
          <label htmlFor={`date-confirm-${dateId}`} className="form-label small">
            {dateDetected ? "Corriger la date si nécessaire" : "Saisir la date lue sur le tampon ou la page"}
          </label>
          <input
            id={`date-confirm-${dateId}`}
            type="date"
            className="form-control"
            value={correctedDate}
            onChange={(e) => setCorrectedDate(e.target.value)}
            disabled={busy}
          />
          <div className="form-text">
            {partialDate && !dateDetected ? (
              <>
                Mois et année déjà détectés :{" "}
                <strong>{formatPartialDate(partialDate)}</strong> — choisissez le jour lu sur le
                tampon ou la page. Seules la date, sa confiance et son origine sont conservées.
              </>
            ) : (
              "Seules la date, sa confiance et son origine sont conservées (aucun texte OCR brut)."
            )}
          </div>
        </div>
      )}
      <div className="d-flex flex-wrap gap-2 align-items-center">
        {dateDetected && !editing && (
          <button
            type="button"
            className="btn btn-outline-secondary"
            disabled={busy}
            onClick={() => {
              setCorrectedDate(extractedDate ?? "");
              setEditing(true);
            }}
          >
            <i className="bi bi-pencil me-1" aria-hidden="true" />
            Modifier la date
          </button>
        )}
        {editing && dateDetected && (
          <button
            type="button"
            className="btn btn-link text-decoration-none px-1"
            disabled={busy}
            onClick={() => {
              setCorrectedDate(extractedDate ?? "");
              setEditing(false);
              setError(null);
            }}
          >
            Annuler
          </button>
        )}
        <button
          type="button"
          className="btn btn-success"
          disabled={busy || (showEditor ? !correctedDate : !extractedDate)}
          onClick={() => void confirm()}
        >
          {busy ? (
            <>
              <span className="spinner-border spinner-border-sm me-2" role="status" aria-hidden="true" />
              Confirmation…
            </>
          ) : (
            <>
              <i className="bi bi-check2 me-1" aria-hidden="true" />
              Confirmer la date
            </>
          )}
        </button>
      </div>
      {error && (
        <div className="alert alert-danger mt-2 mb-0 py-2" role="alert">
          {error}
        </div>
      )}
    </div>
  );
}
