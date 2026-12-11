import * as XLSX from 'xlsx';
import type { BukinistkaPosSale } from '@/lib/api/bukinistka-sales';

function sanitizeFileNamePart(value: string): string {
  return value
    .trim()
    .replace(/[<>:"/\\|?*]/g, '')
    .replace(/\s+/g, '-')
    .slice(0, 80);
}

function formatSoldAt(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return date.toLocaleString('be-BY', {
    timeZone: 'Europe/Warsaw',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

function formatGross(value: number | null): number | string {
  if (value == null || !Number.isFinite(value)) return '';
  return Math.round(value * 100) / 100;
}

export function exportBukinistkaPosSalesToExcel(
  rows: BukinistkaPosSale[],
  options?: { monthLabel?: string }
): { exported: number } {
  const sheetRows: (string | number)[][] = [
    [
      'Тып',
      'Прадукт',
      'Колькасць',
      'Брута',
      'Пастаўшчык',
      'Заказ Odoo',
      'Дата продажу',
      'ISBN',
    ],
    ...rows.map((row) => [
      row.productType?.trim() || '',
      row.productName,
      row.quantity,
      formatGross(row.grossUnitCost),
      row.supplierName?.trim() || '',
      row.odooPosOrderName?.trim() ||
        (row.odooPosOrderId > 0 ? `#${row.odooPosOrderId}` : ''),
      formatSoldAt(row.soldAtUtc),
      row.isbn?.trim() || '',
    ]),
  ];

  const worksheet = XLSX.utils.aoa_to_sheet(sheetRows);
  worksheet['!cols'] = [
    { wch: 14 },
    { wch: 48 },
    { wch: 10 },
    { wch: 12 },
    { wch: 24 },
    { wch: 22 },
    { wch: 18 },
    { wch: 16 },
  ];

  const workbook = XLSX.utils.book_new();
  XLSX.utils.book_append_sheet(workbook, worksheet, 'Продажы');

  const datePart = new Date().toISOString().slice(0, 10);
  const monthPart = options?.monthLabel
    ? sanitizeFileNamePart(options.monthLabel)
    : 'усе';
  const fileName = `bukinistka-prodazhy-${monthPart}-${datePart}.xlsx`;

  XLSX.writeFile(workbook, fileName);

  return { exported: rows.length };
}
