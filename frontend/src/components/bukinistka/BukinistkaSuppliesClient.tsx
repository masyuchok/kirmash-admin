'use client';

import LoadingSpinner from '@/components/ui/LoadingSpinner';
import {
  deleteBukinistkaSupplyLine,
  fetchBukinistkaSupplies,
  updateBukinistkaSupplyDate,
  updateBukinistkaSupplyLineQuantity,
  type BukinistkaSupplyDirection,
  type BukinistkaSupplyRow,
} from '@/lib/api/bukinistka-supplies';
import Link from 'next/link';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { FiPlus, FiSearch, FiTrash2 } from 'react-icons/fi';

const directionTabs: {
  id: BukinistkaSupplyDirection;
  label: string;
}[] = [
  { id: 'FromKirma', label: 'Ад Кірмаша' },
  { id: 'ToKirma', label: 'Кірмашу' },
];

const MONTHS_BE = [
  'Студзень',
  'Люты',
  'Сакавік',
  'Красавік',
  'Май',
  'Чэрвень',
  'Ліпень',
  'Жнівень',
  'Верасень',
  'Кастрычнік',
  'Лістапад',
  'Снежань',
] as const;

function formatPrice(value: number | null): string {
  if (value == null || !Number.isFinite(value)) return '—';
  return value.toLocaleString('be-BY', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
}

function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return date.toLocaleDateString('be-BY', {
    timeZone: 'Europe/Warsaw',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

/** yyyy-MM-dd for <input type="date">, Europe/Warsaw calendar day. */
function toDateInputValue(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Warsaw',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(date);
}

function dateInputToOccurredAtUtc(dateInput: string): string {
  return `${dateInput}T00:00:00.000Z`;
}

/** Calendar month key in Europe/Warsaw (yyyy-MM), matching the Дата column. */
function occurredMonthKeyWarsaw(value: string): string | null {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Warsaw',
    year: 'numeric',
    month: '2-digit',
  }).format(date);
}

function formatMonthKeyBe(monthKey: string): string {
  const match = /^(\d{4})-(\d{2})$/.exec(monthKey);
  if (!match) return monthKey;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const name =
    month >= 1 && month <= 12 ? MONTHS_BE[month - 1] : `Месяц ${month}`;
  return `${name} ${year}`;
}

function directionLabel(direction: BukinistkaSupplyDirection): string {
  return direction === 'ToKirma' ? 'Кірмашу' : 'Ад Кірмаша';
}

function sourceLabel(row: BukinistkaSupplyRow): string {
  if (row.note?.trim()) return row.note.trim();
  return 'Пастаўка ў Кірмаш';
}

function getRowHighlightClass(row: BukinistkaSupplyRow): string {
  if (row.direction === 'FromKirma' && row.quantityToPay > 0) {
    return 'bg-amber-50/80 hover:bg-amber-50';
  }
  return 'hover:bg-gray-50/80';
}

export default function BukinistkaSuppliesClient() {
  const [rows, setRows] = useState<BukinistkaSupplyRow[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [directionFilter, setDirectionFilter] =
    useState<BukinistkaSupplyDirection>('FromKirma');
  /** Empty = all months. Value is yyyy-MM in Europe/Warsaw. */
  const [monthFilter, setMonthFilter] = useState('');
  const [busyKey, setBusyKey] = useState<string | null>(null);

  const reload = useCallback(async (opts?: { silent?: boolean }) => {
    if (!opts?.silent) {
      setLoading(true);
    }
    setError(null);
    try {
      setRows(await fetchBukinistkaSupplies());
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося загрузіць пастаўкі.'
      );
    } finally {
      if (!opts?.silent) {
        setLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    void reload();
  }, [reload]);

  const handleDateChange = async (
    row: BukinistkaSupplyRow,
    nextDate: string
  ) => {
    if (!nextDate || !row.supplyId) return;
    const prev = toDateInputValue(row.occurredAtUtc);
    if (nextDate === prev) return;

    const key = `date-${row.supplyId}`;
    setBusyKey(key);
    setError(null);
    const nextOccurred = dateInputToOccurredAtUtc(nextDate);
    setRows((list) =>
      list.map((item) =>
        item.supplyId === row.supplyId
          ? { ...item, occurredAtUtc: nextOccurred }
          : item
      )
    );
    try {
      await updateBukinistkaSupplyDate(row.supplyId, nextDate);
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося абнавіць дату.'
      );
      await reload();
    } finally {
      setBusyKey(null);
    }
  };

  const handleQuantityChange = async (
    row: BukinistkaSupplyRow,
    raw: string
  ) => {
    if (!row.supplyLineId) return;
    const parsed = Number(raw.replace(',', '.').trim());
    if (!Number.isFinite(parsed) || !Number.isInteger(parsed) || parsed <= 0) {
      setError('Колькасць павінна быць цэлым лікам большым за 0.');
      return;
    }
    if (parsed === row.quantity) return;

    const key = `qty-${row.supplyLineId}`;
    setBusyKey(key);
    setError(null);
    setRows((list) =>
      list.map((item) =>
        item.id === row.id ? { ...item, quantity: parsed } : item
      )
    );
    try {
      await updateBukinistkaSupplyLineQuantity(row.supplyLineId, parsed);
      // Sold/unpaid caps depend on quantity — refresh allocations.
      await reload({ silent: true });
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося абнавіць колькасць.'
      );
      await reload({ silent: true });
    } finally {
      setBusyKey(null);
    }
  };

  const handleDelete = async (row: BukinistkaSupplyRow) => {
    if (!row.supplyLineId) return;
    const ok = window.confirm(
      `Выдаліць «${row.productName}» з пастаўкі #${row.supplyId}?`
    );
    if (!ok) return;

    const key = `del-${row.supplyLineId}`;
    setBusyKey(key);
    setError(null);
    try {
      await deleteBukinistkaSupplyLine(row.supplyLineId);
      setRows((list) => list.filter((item) => item.id !== row.id));
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося выдаліць запіс.'
      );
    } finally {
      setBusyKey(null);
    }
  };

  const monthOptions = useMemo(() => {
    const keys = new Set<string>();
    for (const row of rows) {
      if (row.direction !== directionFilter) continue;
      const key = occurredMonthKeyWarsaw(row.occurredAtUtc);
      if (key) keys.add(key);
    }
    return Array.from(keys).sort((a, b) => b.localeCompare(a));
  }, [rows, directionFilter]);

  useEffect(() => {
    if (monthFilter && !monthOptions.includes(monthFilter)) {
      setMonthFilter('');
    }
  }, [monthFilter, monthOptions]);

  const visibleRows = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return rows.filter((row) => {
      if (row.direction !== directionFilter) return false;
      if (monthFilter) {
        const key = occurredMonthKeyWarsaw(row.occurredAtUtc);
        if (key !== monthFilter) return false;
      }
      if (!q) return true;
      const hay = `${row.productName} ${row.productAuthor} ${row.note ?? ''}`
        .toLowerCase()
        .trim();
      return hay.includes(q);
    });
  }, [rows, searchQuery, directionFilter, monthFilter]);

  return (
    <div className="mx-auto w-full max-w-6xl space-y-4">
      <div>
        <h1 className="text-xl font-semibold text-gray-900">Пастаўкі</h1>
        <p className="mt-1 text-sm text-gray-600">
          Пастаўкі і вяртанні, аформленыя ў Кірмашы для пастаўшчыка Букіністка.
        </p>
      </div>

      <div
        className="flex flex-wrap gap-1 border-b border-gray-200"
        role="tablist"
        aria-label="Кірунак пастаўкі"
      >
        {directionTabs.map((tab) => {
          const active = directionFilter === tab.id;
          return (
            <button
              key={tab.id}
              type="button"
              role="tab"
              aria-selected={active}
              onClick={() => setDirectionFilter(tab.id)}
              className={`-mb-px inline-flex items-center border-b-2 px-4 py-2.5 text-sm font-medium transition ${
                active
                  ? 'border-amber-700 text-amber-950'
                  : 'border-transparent text-gray-500 hover:border-gray-300 hover:text-gray-800'
              }`}
            >
              {tab.label}
            </button>
          );
        })}
      </div>

      <div className="flex flex-wrap items-center gap-3">
        <div className="relative min-w-[12rem] max-w-md flex-1">
          <FiSearch
            className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-gray-400"
            aria-hidden
          />
          <input
            type="search"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            placeholder="Пошук па назве…"
            className="w-full rounded-lg border border-gray-200 bg-white py-2 pl-9 pr-3 text-sm text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
          />
        </div>
        <label className="flex items-center gap-2 text-sm text-gray-700">
          <span className="whitespace-nowrap text-gray-500">Месяц</span>
          <select
            value={monthFilter}
            onChange={(e) => setMonthFilter(e.target.value)}
            className="rounded-lg border border-gray-200 bg-white px-2.5 py-2 text-sm text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
          >
            <option value="">Усе месяцы</option>
            {monthOptions.map((key) => (
              <option key={key} value={key}>
                {formatMonthKeyBe(key)}
              </option>
            ))}
          </select>
        </label>
        {directionFilter === 'FromKirma' ? (
          <Link
            href="/bukinistka/supplies/new"
            className="inline-flex items-center gap-1.5 rounded-lg bg-amber-800 px-3 py-2 text-sm font-medium text-white transition hover:bg-amber-900"
          >
            <FiPlus className="size-4" aria-hidden />
            Дадаць пастаўку
          </Link>
        ) : null}
      </div>

      {error ? (
        <div className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
          {error}
        </div>
      ) : null}

      {loading ? (
        <div className="flex justify-center py-16">
          <LoadingSpinner />
        </div>
      ) : visibleRows.length === 0 ? (
        <div className="rounded-xl border border-dashed border-gray-200 bg-white px-6 py-16 text-center">
          <p className="text-sm font-medium text-gray-900">
            {rows.length === 0 ? 'Паставак пакуль няма' : 'Нічога не знойдзена'}
          </p>
          <p className="mt-1 text-sm text-gray-500">
            {rows.length === 0
              ? 'Тут з’явяцца пастаўкі і вяртанні з модуля Кірмаша.'
              : 'Змяніце пошук, месяц або ўкладку кірунку.'}
          </p>
        </div>
      ) : (
        <div className="overflow-hidden rounded-xl border border-gray-200 bg-white shadow-sm">
          <div className="overflow-x-auto">
            <table className="min-w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-gray-200 bg-gray-50/90 text-xs font-semibold uppercase tracking-wide text-gray-500">
                  <th className="whitespace-nowrap px-4 py-3">Дата</th>
                  <th className="whitespace-nowrap px-4 py-3">Кірунак</th>
                  <th className="px-4 py-3">Тавар</th>
                  <th className="whitespace-nowrap px-4 py-3 text-right">
                    Колькасць
                  </th>
                  <th className="whitespace-nowrap px-4 py-3 text-right">
                    Кошт
                  </th>
                  {directionFilter === 'FromKirma' ? (
                    <>
                      <th className="whitespace-nowrap px-4 py-3 text-right">
                        Прадана
                      </th>
                      <th className="whitespace-nowrap px-4 py-3 text-right">
                        Не аплочана
                      </th>
                    </>
                  ) : null}
                  <th className="px-4 py-3">Крыніца</th>
                  <th className="whitespace-nowrap px-4 py-3 text-right">
                    Дзеянні
                  </th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-100">
                {visibleRows.map((row) => {
                  const unpaidQty = Math.max(0, row.quantityToPay);
                  const dateBusy = busyKey === `date-${row.supplyId}`;
                  const deleteBusy = busyKey === `del-${row.supplyLineId}`;
                  return (
                    <tr
                      key={row.id}
                      className={`transition ${getRowHighlightClass(row)}`}
                    >
                      <td className="whitespace-nowrap px-4 py-3 tabular-nums text-gray-700">
                        <input
                          type="date"
                          value={toDateInputValue(row.occurredAtUtc)}
                          disabled={dateBusy || busyKey != null}
                          onChange={(e) => {
                            void handleDateChange(row, e.target.value);
                          }}
                          className="rounded-md border border-gray-200 bg-white px-2 py-1 text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2 disabled:opacity-60"
                          aria-label={`Дата пастаўкі #${row.supplyId}`}
                          title={formatDate(row.occurredAtUtc)}
                        />
                      </td>
                      <td className="whitespace-nowrap px-4 py-3">
                        <span
                          className={`inline-flex rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ring-inset ${
                            row.direction === 'ToKirma'
                              ? 'bg-emerald-50 text-emerald-800 ring-emerald-600/20'
                              : 'bg-sky-50 text-sky-800 ring-sky-600/20'
                          }`}
                        >
                          {directionLabel(row.direction)}
                        </span>
                      </td>
                      <td className="px-4 py-3">
                        <div className="flex items-start gap-3">
                          {row.mainImageUrl ? (
                            // eslint-disable-next-line @next/next/no-img-element
                            <img
                              src={row.mainImageUrl}
                              alt=""
                              className="size-8 rounded-md border border-gray-200 object-cover"
                              loading="lazy"
                            />
                          ) : (
                            <div className="size-8 rounded-md border border-gray-200 bg-gray-100" />
                          )}
                          <div className="min-w-0 space-y-1">
                            <div className="font-medium text-gray-900">
                              {row.productName}
                            </div>
                            {row.productAuthor.trim() ? (
                              <div className="text-xs text-gray-500">
                                {row.productAuthor}
                              </div>
                            ) : null}
                            {unpaidQty > 0 ? (
                              <span className="inline-flex w-fit rounded-full bg-amber-100 px-1.5 py-0.5 text-[10px] font-medium text-amber-800 ring-1 ring-inset ring-amber-500/25">
                                не аплочана {unpaidQty}
                              </span>
                            ) : null}
                          </div>
                        </div>
                      </td>
                      <td className="whitespace-nowrap px-4 py-3 text-right">
                        <input
                          type="number"
                          min={1}
                          step={1}
                          defaultValue={row.quantity}
                          key={`${row.id}-qty-${row.quantity}`}
                          disabled={busyKey != null}
                          onBlur={(e) => {
                            void handleQuantityChange(row, e.target.value);
                          }}
                          onKeyDown={(e) => {
                            if (e.key === 'Enter') {
                              (e.target as HTMLInputElement).blur();
                            }
                          }}
                          className="ml-auto w-20 rounded-md border border-gray-200 bg-white px-2 py-1 text-right text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2 disabled:opacity-60"
                          aria-label={`Колькасць для «${row.productName}»`}
                        />
                      </td>
                      <td className="whitespace-nowrap px-4 py-3 text-right tabular-nums text-gray-800">
                        {formatPrice(row.unitCost)}
                      </td>
                      {directionFilter === 'FromKirma' ? (
                        <>
                          <td className="whitespace-nowrap px-4 py-3 text-right tabular-nums text-gray-800">
                            {row.soldQty}
                          </td>
                          <td
                            className={`whitespace-nowrap px-4 py-3 text-right tabular-nums font-medium ${
                              unpaidQty > 0 ? 'text-amber-800' : 'text-gray-700'
                            }`}
                          >
                            <div>{unpaidQty}</div>
                            {unpaidQty > 0 && row.unpaidAmount > 0 ? (
                              <div className="text-xs font-normal text-amber-700/90">
                                {formatPrice(row.unpaidAmount)}
                              </div>
                            ) : null}
                          </td>
                        </>
                      ) : null}
                      <td className="px-4 py-3 text-xs text-gray-600">
                        {sourceLabel(row)}
                      </td>
                      <td className="whitespace-nowrap px-4 py-3 text-right">
                        <button
                          type="button"
                          disabled={deleteBusy || busyKey != null}
                          onClick={() => void handleDelete(row)}
                          className="inline-flex rounded-md p-1.5 text-gray-400 transition hover:bg-red-50 hover:text-red-700 disabled:opacity-50"
                          aria-label={`Выдаліць «${row.productName}»`}
                          title="Выдаліць"
                        >
                          <FiTrash2 className="size-4" aria-hidden />
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}
