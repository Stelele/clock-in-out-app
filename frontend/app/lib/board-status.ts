export type BoardStatusColor = 'success' | 'warning' | 'info' | 'error' | 'neutral'

export interface BoardStatusPill {
  label: string
  color: BoardStatusColor
}

const BOARD_STATUS_PILLS: Record<string, BoardStatusPill> = {
  present: { label: 'IN', color: 'success' },
  in: { label: 'IN', color: 'success' },
  late: { label: 'LATE', color: 'warning' },
  'on errand': { label: 'ERRAND', color: 'info' },
  errand: { label: 'ERRAND', color: 'info' },
  'not in': { label: 'NOT IN', color: 'neutral' },
  absent: { label: 'ABSENT', color: 'error' },
  'clocked out': { label: 'CLOCKED OUT', color: 'neutral' },
}

export const toBoardStatusPill = (status: string): BoardStatusPill => {
  const normalized = status.trim().toLowerCase()
  return BOARD_STATUS_PILLS[normalized] ?? {
    label: normalized === '' ? 'UNKNOWN' : normalized.toUpperCase(),
    color: 'neutral',
  }
}
