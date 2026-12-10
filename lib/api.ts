import type { DateExtraction, DocumentResult, StampValidationResult, ValidatePayload } from "./types";

/** Base de l'Api ASP.NET Core (locale, sans comptes). Surchargeable via NEXT_PUBLIC_API_URL. */
export const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5199";

async function parseError(response: Response): Promise<string> {
  const text = await response.text().catch(() => "");
  if (!text) return `Erreur HTTP ${response.status}`;
  try {
    const json = JSON.parse(text) as { title?: string; detail?: string; message?: string };
    return json.detail ?? json.title ?? json.message ?? text;
  } catch {
    return text;
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, init);
  } catch {
    throw new Error(
      `Api injoignable sur ${API_BASE_URL}. Démarrez le backend : dotnet run --project Backend/src/DetectionStatuts.Api --urls http://localhost:5199`
    );
  }
  if (!response.ok) throw new Error(await parseError(response));
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

/** Upload avec progression (XMLHttpRequest : fetch ne rapporte pas la progression d'upload). */
export function uploadDocument(
  file: File,
  onProgress?: (percent: number) => void
): Promise<DocumentResult> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    const form = new FormData();
    form.append("file", file);
    xhr.open("POST", `${API_BASE_URL}/api/documents/upload`);
    xhr.upload.onprogress = (event) => {
      if (event.lengthComputable) onProgress?.(Math.round((event.loaded / event.total) * 100));
    };
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        try {
          resolve(JSON.parse(xhr.responseText) as DocumentResult);
        } catch {
          reject(new Error("Réponse d'upload illisible."));
        }
      } else {
        reject(new Error(xhr.responseText || `Erreur HTTP ${xhr.status}`));
      }
    };
    xhr.onerror = () =>
      reject(
        new Error(
          `Api injoignable sur ${API_BASE_URL}. Démarrez le backend : dotnet run --project Backend/src/DetectionStatuts.Api --urls http://localhost:5199`
        )
      );
    xhr.send(form);
  });
}

export function listDocuments(): Promise<DocumentResult[]> {
  return request<DocumentResult[]>("/api/documents");
}

export function getDocument(id: number): Promise<DocumentResult> {
  return request<DocumentResult>(`/api/documents/${id}`);
}

/** Lance l'analyse de la dernière page (peut prendre plusieurs dizaines de secondes). */
export function processDocument(id: number): Promise<DocumentResult> {
  return request<DocumentResult>(`/api/documents/${id}/process`, { method: "POST" });
}

export function deleteDocument(id: number): Promise<void> {
  return request<void>(`/api/documents/${id}`, { method: "DELETE" });
}

export function validateResult(id: number, payload: ValidatePayload): Promise<DateExtraction> {
  return request<DateExtraction>(`/api/results/${id}/validate`, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload),
  });
}

/**
 * Sélection manuelle d'un tampon candidat : le backend enregistre la sélection puis
 * lance immédiatement l'extraction OCR de la date de CE tampon uniquement.
 */
export function validateStamp(documentId: number, stampId: number): Promise<StampValidationResult> {
  return request<StampValidationResult>(`/api/documents/${documentId}/stamps/${stampId}/validate`, {
    method: "POST",
  });
}

/**
 * Lit la date visible dans le tampon (sans enregistrer de sélection, sans repli page).
 */
export function extractStampDate(documentId: number, stampId: number): Promise<StampValidationResult> {
  return request<StampValidationResult>(`/api/documents/${documentId}/stamps/${stampId}/extract-date`, {
    method: "POST",
  });
}

export function lastPageUrl(documentId: number): string {
  return `${API_BASE_URL}/api/documents/${documentId}/last-page`;
}

export function stampCropUrl(documentId: number, stampId: number): string {
  return `${API_BASE_URL}/api/documents/${documentId}/stamps/${stampId}/crop`;
}

export function dateCropUrl(documentId: number, dateId: number): string {
  return `${API_BASE_URL}/api/documents/${documentId}/dates/${dateId}/crop`;
}
