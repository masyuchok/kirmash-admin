'use client';

import { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useTopbar } from '@/components/topbar/TopbarContext';
import LoadingSpinner from '@/components/ui/LoadingSpinner';
import {
  createConsignmentInvoice,
  fetchConsignmentTransfer,
  type ConsignmentTransferDetails,
  type ConsignmentTransferLine,
} from '@/lib/api/consignment';

const inputClass =
  'w-full rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm text-gray-900 shadow-sm focus-visible:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/25';

function formatDate(value: string): string {
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return value;
  return d.toLocaleDateString('be-BY', { timeZone: 'Europe/Warsaw' });
}

function formatMoney(value: number): string {
  return value.toLocaleString('be-BY', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
}

function todayLocalIsoDate(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

type InvoiceDraftLine = {
  transferLineId: number;
  selected: boolean;
  quantity: string;
  unitPrice: string;
};

export default function ConsignmentDetailClient({
  transferId,
}: {
  transferId: number;
}) {
  const router = useRouter();
  const { setTopbarButtons, setTopbarPage } = useTopbar();
  const [data, setData] = useState<ConsignmentTransferDetails | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [invoiceOpen, setInvoiceOpen] = useState(false);
  const [invoiceNumber, setInvoiceNumber] = useState('');
  const [invoiceDate, setInvoiceDate] = useState(todayLocalIsoDate());
  const [vatRate, setVatRate] = useState('5');
  const [draftLines, setDraftLines] = useState<InvoiceDraftLine[]>([]);
  const [invoiceSubmitting, setInvoiceSubmitting] = useState(false);
  const [invoiceError, setInvoiceError] = useState<string | null>(null);

  const remainingTotal = useMemo(
    () => data?.lines.reduce((sum, l) => sum + l.remainingQuantity, 0) ?? 0,
    [data]
  );

  const isPoland = data?.seller.countryCode.toUpperCase() === 'PL';

  const refresh = async () => {
    const details = await fetchConsignmentTransfer(transferId);
    setData(details);
  };

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    fetchConsignmentTransfer(transferId)
      .then((details) => {
        if (!cancelled) setData(details);
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : 'Памылка загрузкі');
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [transferId]);

  useEffect(() => {
    setTopbarPage({
      title: data ? `Перадача #${data.id}` : 'Перадача',
      subtitle: data
        ? `${data.seller.companyName} · ${formatDate(data.transferredAtUtc)}`
        : 'Загрузка…',
    });
    setTopbarButtons(
      remainingTotal > 0
        ? [
            {
              label: 'Выставіць фактуру',
              onClick: () => openInvoice(data?.lines ?? []),
              variant: 'primary',
            },
          ]
        : []
    );
    return () => {
      setTopbarButtons([]);
      setTopbarPage(null);
    };
  }, [data, remainingTotal, setTopbarButtons, setTopbarPage]);

  const openInvoice = (lines: ConsignmentTransferLine[]) => {
    setInvoiceError(null);
    setInvoiceNumber('');
    setInvoiceDate(todayLocalIsoDate());
    setVatRate('5');
    setDraftLines(
      lines
        .filter((l) => l.remainingQuantity > 0)
        .map((l) => ({
          transferLineId: l.id,
          selected: true,
          quantity: String(l.remainingQuantity),
          unitPrice: String(l.unitPrice),
        }))
    );
    setInvoiceOpen(true);
  };

  const submitInvoice = async () => {
    if (!data) return;
    setInvoiceSubmitting(true);
    setInvoiceError(null);
    try {
      const lines = draftLines
        .filter((l) => l.selected)
        .map((l) => ({
          transferLineId: l.transferLineId,
          quantity: Number.parseInt(l.quantity, 10),
          unitPrice: Number.parseFloat(l.unitPrice.replace(',', '.')),
        }))
        .filter(
          (l) =>
            Number.isFinite(l.quantity) &&
            l.quantity > 0 &&
            Number.isFinite(l.unitPrice) &&
            l.unitPrice >= 0
        );
      if (lines.length === 0) {
        throw new Error('Абярыце хаця б адзін радок.');
      }

      const result = await createConsignmentInvoice(data.id, {
        invoiceNumber,
        invoiceDateUtc: new Date(`${invoiceDate}T12:00:00Z`).toISOString(),
        vatRatePercent: isPoland ? Number(vatRate) : null,
        lines,
      });
      setInvoiceOpen(false);
      await refresh();
      router.push(`/documents/reports/${result.vatReportId}`);
    } catch (err: unknown) {
      setInvoiceError(err instanceof Error ? err.message : 'Памылка фактуры');
    } finally {
      setInvoiceSubmitting(false);
    }
  };

  if (loading) return <LoadingSpinner label="Загрузка перадачы..." />;
  if (error || !data) {
    return (
      <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800">
        {error ?? 'Не знойдзена'}
      </p>
    );
  }

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <section className="rounded-xl border border-gray-200 bg-white p-5">
        <div className="grid gap-3 text-sm sm:grid-cols-2">
          <div>
            <div className="text-xs uppercase tracking-wide text-gray-500">
              Прадавец
            </div>
            <div className="mt-1 font-medium text-gray-900">
              {data.seller.companyName}
            </div>
            <div className="text-gray-600">
              {data.seller.address}, {data.seller.postalCode} {data.seller.city}
              , {data.seller.countryCode}
            </div>
            {data.seller.nip ? (
              <div className="text-gray-600">NIP/VAT: {data.seller.nip}</div>
            ) : null}
          </div>
          <div>
            <div className="text-xs uppercase tracking-wide text-gray-500">
              Перадача
            </div>
            <div className="mt-1 text-gray-900">
              {formatDate(data.transferredAtUtc)}
            </div>
            <div className="text-gray-600">
              {data.decreaseStock
                ? 'Спісана са склада Shopify/Odoo'
                : 'Без спісання са склада'}
            </div>
            {data.note ? (
              <div className="mt-1 text-gray-600">{data.note}</div>
            ) : null}
          </div>
        </div>
      </section>

      <section className="overflow-hidden rounded-xl border border-gray-200 bg-white">
        <div className="border-b border-gray-100 px-4 py-3 text-sm font-semibold text-gray-900">
          Тавары
        </div>
        <table className="min-w-full divide-y divide-gray-100 text-sm">
          <thead className="bg-gray-50 text-left text-xs font-semibold uppercase tracking-wide text-gray-500">
            <tr>
              <th className="px-4 py-2">Тавар</th>
              <th className="px-4 py-2 text-right">Кольк.</th>
              <th className="px-4 py-2 text-right">Засталося</th>
              <th className="px-4 py-2 text-right">Цана</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-gray-100">
            {data.lines.map((line) => (
              <tr key={line.id}>
                <td className="px-4 py-2 text-gray-900">{line.productName}</td>
                <td className="px-4 py-2 text-right tabular-nums">
                  {line.quantity}
                </td>
                <td className="px-4 py-2 text-right tabular-nums">
                  {line.remainingQuantity}
                </td>
                <td className="px-4 py-2 text-right tabular-nums">
                  {formatMoney(line.unitPrice)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>

      <section className="overflow-hidden rounded-xl border border-gray-200 bg-white">
        <div className="border-b border-gray-100 px-4 py-3 text-sm font-semibold text-gray-900">
          Фактуры
        </div>
        {data.invoices.length === 0 ? (
          <p className="px-4 py-6 text-sm text-gray-500">Фактур пакуль няма.</p>
        ) : (
          <ul className="divide-y divide-gray-100">
            {data.invoices.map((inv) => (
              <li
                key={inv.id}
                className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm"
              >
                <div>
                  <div className="font-medium text-gray-900">
                    {inv.invoiceNumber}
                  </div>
                  <div className="text-xs text-gray-500">
                    {formatDate(inv.invoiceDateUtc)} · {inv.totalQuantity} шт. ·{' '}
                    {formatMoney(inv.grossAmount)}
                  </div>
                </div>
                <Link
                  href={`/documents/reports/${inv.vatReportId}`}
                  className="text-primary hover:underline"
                >
                  Справаздача
                </Link>
              </li>
            ))}
          </ul>
        )}
      </section>

      {invoiceOpen ? (
        <div className="fixed inset-0 z-[90] flex items-end justify-center bg-black/40 p-3 sm:items-center">
          <div className="max-h-[90vh] w-full max-w-2xl overflow-y-auto rounded-xl border border-gray-200 bg-white shadow-xl">
            <div className="border-b border-gray-100 px-5 py-4">
              <h2 className="text-lg font-semibold text-gray-900">
                Выставіць фактуру
              </h2>
              <p className="mt-1 text-sm text-gray-600">
                Колькасць на рэалізацыі зменшыцца. Shopify/Odoo не зменяцца.
                Фактура трапіць у {isPoland ? 'польскую' : 'замежную'}{' '}
                справаздачу за месяц даты.
              </p>
            </div>
            <div className="space-y-4 px-5 py-4">
              {invoiceError ? (
                <p className="rounded-lg bg-red-50 px-3 py-2 text-sm text-red-700">
                  {invoiceError}
                </p>
              ) : null}
              <div className="grid gap-3 sm:grid-cols-2">
                <label className="block text-sm">
                  <span className="mb-1 block text-gray-700">
                    Нумар фактуры
                  </span>
                  <input
                    className={inputClass}
                    value={invoiceNumber}
                    onChange={(e) => setInvoiceNumber(e.target.value)}
                  />
                </label>
                <label className="block text-sm">
                  <span className="mb-1 block text-gray-700">Дата</span>
                  <input
                    type="date"
                    className={inputClass}
                    value={invoiceDate}
                    onChange={(e) => setInvoiceDate(e.target.value)}
                  />
                </label>
              </div>
              {isPoland ? (
                <label className="block text-sm">
                  <span className="mb-1 block text-gray-700">Стаўка VAT</span>
                  <select
                    className={inputClass}
                    value={vatRate}
                    onChange={(e) => setVatRate(e.target.value)}
                  >
                    <option value="5">5%</option>
                    <option value="23">23%</option>
                  </select>
                </label>
              ) : null}

              <div className="space-y-2">
                {draftLines.map((line) => {
                  const source = data.lines.find(
                    (l) => l.id === line.transferLineId
                  );
                  if (!source) return null;
                  return (
                    <div
                      key={line.transferLineId}
                      className="grid gap-2 rounded-lg border border-gray-100 p-3 sm:grid-cols-[auto_1fr_90px_110px]"
                    >
                      <input
                        type="checkbox"
                        checked={line.selected}
                        onChange={(e) =>
                          setDraftLines((prev) =>
                            prev.map((x) =>
                              x.transferLineId === line.transferLineId
                                ? { ...x, selected: e.target.checked }
                                : x
                            )
                          )
                        }
                      />
                      <div className="text-sm text-gray-900">
                        {source.productName}
                        <div className="text-xs text-gray-500">
                          засталося {source.remainingQuantity}
                        </div>
                      </div>
                      <input
                        type="number"
                        min={1}
                        max={source.remainingQuantity}
                        className={inputClass}
                        value={line.quantity}
                        disabled={!line.selected}
                        onChange={(e) =>
                          setDraftLines((prev) =>
                            prev.map((x) =>
                              x.transferLineId === line.transferLineId
                                ? { ...x, quantity: e.target.value }
                                : x
                            )
                          )
                        }
                      />
                      <input
                        type="number"
                        min={0}
                        step="0.01"
                        className={inputClass}
                        value={line.unitPrice}
                        disabled={!line.selected}
                        onChange={(e) =>
                          setDraftLines((prev) =>
                            prev.map((x) =>
                              x.transferLineId === line.transferLineId
                                ? { ...x, unitPrice: e.target.value }
                                : x
                            )
                          )
                        }
                      />
                    </div>
                  );
                })}
              </div>
            </div>
            <div className="flex justify-end gap-2 border-t border-gray-100 px-5 py-4">
              <button
                type="button"
                className="rounded-lg border border-gray-200 px-3 py-2 text-sm"
                disabled={invoiceSubmitting}
                onClick={() => setInvoiceOpen(false)}
              >
                Скасаваць
              </button>
              <button
                type="button"
                className="rounded-lg bg-primary px-3 py-2 text-sm font-medium text-white disabled:opacity-50"
                disabled={invoiceSubmitting}
                onClick={submitInvoice}
              >
                {invoiceSubmitting ? 'Захаванне…' : 'Выставіць'}
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
