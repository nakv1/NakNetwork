import { bridge } from '../bridge';

function escapeCsvCell(value: string | number | null | undefined): string {
  const text = value == null ? '' : String(value);
  if (text.includes('"') || text.includes(',') || text.includes(';') || text.includes('\n') || text.includes('\r')) {
    return `"${text.replace(/"/g, '""')}"`;
  }
  return text;
}

export function buildCsvContent(
  headers: string[],
  rows: Array<Array<string | number | null | undefined>>,
): string {
  const lines: string[] = [headers.map(escapeCsvCell).join(',')];
  for (const row of rows) {
    lines.push(row.map(escapeCsvCell).join(','));
  }
  return lines.join('\r\n') + '\r\n';
}

export async function exportCsvFile(
  fileName: string,
  headers: string[],
  rows: Array<Array<string | number | null | undefined>>,
): Promise<{ saved: boolean; canceled?: boolean; path?: string }> {
  const content = buildCsvContent(headers, rows);
  return bridge.invoke<{ saved: boolean; canceled?: boolean; path?: string }>('report.exportCsv', {
    fileName,
    content,
  });
}
