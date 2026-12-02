import axiosClient from '@/lib/axiosClient'

export type ApprovedPlaceProof = { field: string; decisionId: string; batchId: string; sourceUrl: string;
  attribution: string; licenseUrl: string; validUntil: string; usePolicy: string }

export type CatalogPlace = { locationId: number; catalogId: number; name: string; address: string; city: string; kind: string;
  latitude?: number; longitude?: number; sourceUrl: string; sourceReviewedOn: string | null; verificationScope: string; coordinateStatus: string;
  supplementalProofs?: ApprovedPlaceProof[] | null }
export type CatalogDraft = { name: string; address: string; city: string; kind: string; area: string; aliases: string[];
  attractionType?: string | null;
  sourceUrl: string; sourceReviewedOn: string; verificationScope: string; houseNumber?: string | null; street?: string | null;
  latitude?: number | null; longitude?: number | null; suggestedMinutes?: number | null; seedKey?: string | null;
  accessLatitude?: number | null; accessLongitude?: number | null; accessSourceUrl?: string | null;
  accessReviewedOn?: string | null; accessVehicle?: string | null }
export type CatalogReviewEvidence = { checkedAt: string; entranceAddress?: string | null;
  observations: { field: string; state: string; value: string; sourceUrl: string; locator: string }[] }
export type CatalogEntry = { id: number; locationId: number; status: string; isActive: boolean; revision: string; draft: CatalogDraft;
  reviewEvidence?: CatalogReviewEvidence | null }
export type AddressProposalForm = { catalogId: number; locationId: number; revision: string; runId: string; policy: string; before: CatalogDraft; draft: CatalogDraft;
  source: { url: string; name: string; address: string; fetchedAt: string; locator: string; documentHash: string }; addressPreserved: boolean; reviewNote: string; expiresAt: string; branchConfirmationRequired?: boolean }
export type ImportPreview = { committed: boolean; errors: number; newCount: number; rows: { name: string; status: string; error?: string; existingId?: number }[] }
export const catalogApi = {
  search: (query: string, city?: string) => axiosClient.get<CatalogPlace[]>('/location-catalog/search', { params: { query, city, limit: 10 } }),
  capabilities: () => axiosClient.get<{ isEditor: boolean; userId: number }>('/location-catalog/capabilities'),
  entries: (status?: string) => axiosClient.get<CatalogEntry[]>('/location-catalog/entries', { params: { status } }),
  entry: (id: number) => axiosClient.get<CatalogEntry>(`/location-catalog/entries/${id}`),
  seed: () => axiosClient.get<{ items: CatalogDraft[] }>('/location-catalog/seed'),
  import: (items: CatalogDraft[], commit = false) => axiosClient.post<ImportPreview>('/location-catalog/import', { items, commit }),
  csv: (content: string, commit = false) => axiosClient.post<ImportPreview>('/location-catalog/import-csv', { content, commit }),
  review: (entry: CatalogEntry, action: string, note: string) => axiosClient.post<{ sync?: { succeeded: boolean; message: string; runId?: string | null } }>(`/location-catalog/entries/${entry.id}/review`, { revision: entry.revision, action, note }),
  update: (entry: CatalogEntry, draft: CatalogDraft, addressProposalRunId?: string, sourceConfirmed = false, branchConfirmed = false) => axiosClient.put(`/location-catalog/entries/${entry.id}`, { revision: entry.revision, draft, addressProposalRunId, sourceConfirmed, branchConfirmed }),
  addressProposalForm: (runId: string) => axiosClient.get<AddressProposalForm>(`/knowledge-graph/quality/address-discovery/proposal-form/${encodeURIComponent(runId)}`),
}
