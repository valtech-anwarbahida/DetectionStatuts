"use client";

import { useState } from "react";
import { validateResult } from "@/lib/api";
import { formatDateTime, formatDisplayDate } from "@/lib/utils";
import type { DateExtraction } from "@/lib/types";

interface DateValidationProps {
  result: DateExtraction;
  onValidated?: (updated: DateExtraction) => void;
}

export default function DateValidation({ result, onValidated }: DateValidationProps) {
  const [correctedDate, setCorrectedDate] = useState(result.extractedDate ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [current, setCurrent] = useState(result);

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const updated = await validateResult(current.id, {
        isValidated: true,
        correctedDate: correctedDate || undefined,
      });
      setCurrent(updated);
      onValidated?.(updated);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Validation échouée.");
    } finally {
      setBusy(false);
    }
  }

  if (current.isValidated) {
    return (
      <div className="alert alert-success mb-0" role="alert">
        <i className="bi bi-patch-check me-2" aria-hidden="true" />
        Date validée : <strong>{formatDisplayDate(current.extractedDate)}</strong>
        {current.validationDate && (
          <span className="text-muted"> le {formatDateTime(current.validationDate)}</span>
        )}
      </div>
    );
  }

  return (
    <form onSubmit={submit}>
      <label htmlFor={`corrected-${current.id}`} className="form-label fw-semibold">
        <i className="bi bi-calendar2-check me-2" aria-hidden="true" />
        Valider ou corriger la date
      </label>
      <div className="input-group">
        <span className="input-group-text">
          <i className="bi bi-calendar3" aria-hidden="true" />
        </span>
        <input
          id={`corrected-${current.id}`}
          type="date"
          className="form-control"
          value={correctedDate}
          onChange={(e) => setCorrectedDate(e.target.value)}
        />
        <button
          type="submit"
          className="btn btn-success"
          disabled={busy || (!correctedDate && !current.extractedDate)}
        >
          {busy ? (
            <>
              <span className="spinner-border spinner-border-sm me-2" role="status" aria-hidden="true" />
              Validation…
            </>
          ) : (
            <>
              <i className="bi bi-check2 me-1" aria-hidden="true" />
              Valider
            </>
          )}
        </button>
      </div>
      <div className="form-text">
        Laissez la date proposée ou corrigez-la avant de valider.
      </div>
      {error && (
        <div className="alert alert-danger mt-2 mb-0 py-2" role="alert">
          {error}
        </div>
      )}
    </form>
  );
}
