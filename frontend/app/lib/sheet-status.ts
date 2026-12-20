export type SheetStatusColor = 'success' | 'warning' | 'info' | 'error' | 'neutral'

export interface SheetStatusPill {
  label: string
  color: SheetStatusColor
}

const SHEET_STATUS_PILLS: Record<string, SheetStatusPill> = {
  present: { label: 'Present', color: 'success' },
  late: { label: 'Late', color: 'warning' },
  'on errand': { label: 'On errand', color: 'info' },
  errand: { label: 'On errand', color: 'info' },
  'not in': { label: 'Absent', color: 'error' },
  absent: { label: 'Absent', color: 'error' },
  'clocked out': { label: 'Clocked out', color: 'neutral' },
}

export const toSheetStatusPill = (status: string): SheetStatusPill => {
  const normalized = status.trim().toLowerCase()
  return SHEET_STATUS_PILLS[normalized] ?? {
    label: normalized === '' ? 'Unknown' : status.trim(),
    color: 'neutral',
  }
}
