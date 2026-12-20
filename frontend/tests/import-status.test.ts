import { describe, expect, it } from 'vitest'
import { toImportStatusBadge } from '@/lib/import-status'

describe('toImportStatusBadge', () => {
  it.each([
    ['ready', 'ready', 'success'],
    ['duplicate', 'duplicate EC — review', 'warning'],
    ['missing-columns', 'missing columns', 'error'],
    ['needs-review', 'needs review', 'warning'],
  ])('maps %s to the %s badge', (status, label, color) => {
    expect(toImportStatusBadge(status)).toEqual({ label, color })
  })

  it('matches backend status values case-insensitively', () => {
    expect(toImportStatusBadge('  Ready ')).toEqual({ label: 'ready', color: 'success' })
    expect(toImportStatusBadge('NEEDS-REVIEW')).toEqual({ label: 'needs review', color: 'warning' })
  })

  it('falls back to a neutral badge for unknown statuses', () => {
    expect(toImportStatusBadge('mystery')).toEqual({ label: 'mystery', color: 'neutral' })
    expect(toImportStatusBadge('')).toEqual({ label: 'unknown', color: 'neutral' })
  })
})
