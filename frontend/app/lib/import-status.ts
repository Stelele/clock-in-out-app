export type ImportStatusColor = 'success' | 'warning' | 'error' | 'neutral'

export interface ImportStatusBadge {
  label: string
  color: ImportStatusColor
}

const IMPORT_STATUS_BADGES: Record<string, ImportStatusBadge> = {
  ready: { label: 'ready', color: 'success' },
  duplicate: { label: 'duplicate EC — review', color: 'warning' },
  'missing-columns': { label: 'missing columns', color: 'error' },
  'needs-review': { label: 'needs review', color: 'warning' },
}

export const toImportStatusBadge = (status: string): ImportStatusBadge => {
  const normalized = status.trim().toLowerCase()
  return IMPORT_STATUS_BADGES[normalized] ?? {
    label: normalized === '' ? 'unknown' : normalized,
    color: 'neutral',
  }
}
