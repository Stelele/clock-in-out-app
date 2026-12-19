import { describe, expect, it } from 'vitest'
import { toBoardStatusPill } from '@/lib/board-status'

describe('toBoardStatusPill', () => {
  it.each([
    ['Present', 'IN', 'success'],
    ['Late', 'LATE', 'warning'],
    ['On errand', 'ERRAND', 'info'],
    ['Not in', 'NOT IN', 'neutral'],
    ['Clocked out', 'CLOCKED OUT', 'neutral'],
    ['Absent', 'ABSENT', 'error'],
  ])('maps %s to the %s pill', (status, label, color) => {
    expect(toBoardStatusPill(status)).toEqual({ label, color })
  })

  it('matches backend status values case-insensitively', () => {
    expect(toBoardStatusPill('  present ')).toEqual({ label: 'IN', color: 'success' })
    expect(toBoardStatusPill('on errand')).toEqual({ label: 'ERRAND', color: 'info' })
  })

  it('falls back to a neutral upper-case pill for unknown statuses', () => {
    expect(toBoardStatusPill('mystery')).toEqual({ label: 'MYSTERY', color: 'neutral' })
    expect(toBoardStatusPill('')).toEqual({ label: 'UNKNOWN', color: 'neutral' })
  })
})
