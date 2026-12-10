export function formatPercent(value: number): string {
  return `${Math.round(value * 100)} %`;
}

export function formatDateTime(value: string | null): string {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? value
    : date.toLocaleString("fr-FR", { dateStyle: "short", timeStyle: "short" });
}

/** yyyy-MM -> dd/mm/yyyy (affichage) */
export function formatDisplayDate(value: string | null): string {
  if (!value) return "—";
  const parts = value.split("-");
  return parts.length === 3 ? `${parts[2]}/${parts[1]}/${parts[0]}` : value;
}

const FRENCH_MONTHS = [
  "Janvier", "Février", "Mars", "Avril", "Mai", "Juin",
  "Juillet", "Août", "Septembre", "Octobre", "Novembre", "Décembre",
];

/** yyyy-MM -> « Octobre 2024 » (date partielle). Null/invalide -> « — ». */
export function formatPartialDate(value: string | null): string {
  if (!value) return "—";
  const parsed = parsePartialDate(value);
  return parsed ? `${FRENCH_MONTHS[parsed.month - 1]} ${parsed.year}` : value;
}

/** yyyy-MM -> { year, month } ou null si le format ne convient pas. */
export function parsePartialDate(
  value: string | null
): { year: number; month: number } | null {
  if (!value) return null;
  const parts = value.split("-");
  if (parts.length !== 2) return null;
  const year = Number(parts[0]);
  const month = Number(parts[1]);
  if (!Number.isInteger(year) || !Number.isInteger(month) || month < 1 || month > 12) return null;
  return { year, month };
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} o`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} Ko`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} Mo`;
}
