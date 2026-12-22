export type CsvRow = readonly string[]

const escapeCell = (cell: string): string =>
  /[",\r\n]/.test(cell) ? `"${cell.replaceAll('"', '""')}"` : cell

export const toCsv = (rows: readonly CsvRow[]): string =>
  rows.map((row) => row.map(escapeCell).join(',')).join('\r\n')

/** Header-only, so uploading the template unchanged imports nobody. */
export const staffTemplateRows = (): string[][] => [
  ['EC Number', 'Name', 'Position'],
]

export interface StaffExportRow {
  ecNumber: string
  name: string
  position: string
  active: boolean
}

export const staffExportRows = (staff: readonly StaffExportRow[]): string[][] => [
  ['EC Number', 'Name', 'Position', 'Status'],
  ...staff.map((member) => [
    member.ecNumber,
    member.name,
    member.position,
    member.active ? 'Active' : 'Inactive',
  ]),
]

export const downloadCsv = (fileName: string, rows: readonly CsvRow[]): void => {
  const blob = new Blob([toCsv(rows)], { type: 'text/csv;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  URL.revokeObjectURL(url)
}
