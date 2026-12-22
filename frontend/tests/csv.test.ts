import { describe, expect, it } from 'vitest'
import { staffExportRows, staffTemplateRows, toCsv } from '@/lib/csv'

describe('toCsv', () => {
  it('joins rows with CRLF', () => {
    expect(toCsv([['a', 'b'], ['c', 'd']])).toBe('a,b\r\nc,d')
  })

  it('leaves plain cells alone', () => {
    expect(toCsv([['00312', 'P. Moyo', 'Teacher']])).toBe('00312,P. Moyo,Teacher')
  })

  it('quotes cells with commas, quotes or newlines', () => {
    expect(toCsv([['a,b', 'say "hi"', 'line1\nline2', 'carriage\rreturn']]))
      .toBe('"a,b","say ""hi""","line1\nline2","carriage\rreturn"')
  })
})

describe('staffTemplateRows', () => {
  it('is the header the import parser understands, with no example person', () => {
    expect(staffTemplateRows()).toEqual([['EC Number', 'Name', 'Position']])
  })
})

describe('staffExportRows', () => {
  it('exports every staff member with an Active/Inactive status', () => {
    const rows = staffExportRows([
      { ecNumber: '00312', name: 'P. Moyo', position: 'Teacher', active: true },
      { ecNumber: '00418', name: 'T. Ncube', position: 'HOD', active: false },
    ])

    expect(rows).toEqual([
      ['EC Number', 'Name', 'Position', 'Status'],
      ['00312', 'P. Moyo', 'Teacher', 'Active'],
      ['00418', 'T. Ncube', 'HOD', 'Inactive'],
    ])
  })
})
