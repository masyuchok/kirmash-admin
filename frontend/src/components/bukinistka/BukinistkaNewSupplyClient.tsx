'use client';

import LoadingSpinner from '@/components/ui/LoadingSpinner';
import {
  fetchBukinistkaProducts,
  type BukinistkaProduct,
} from '@/lib/api/bukinistka-products';
import { createBukinistkaSupplyFromKirma } from '@/lib/api/bukinistka-supplies';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useEffect, useMemo, useState } from 'react';
import { FiArrowLeft, FiPlus, FiSearch, FiTrash2, FiX } from 'react-icons/fi';

type DraftLine = {
  odooProductId: number;
  productName: string;
  productAuthor: string;
  quantity: string;
  unitCost: string;
};

function todayLocalIsoDate(): string {
  const now = new Date();
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, '0');
  const d = String(now.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

function parsePositiveInt(value: string): number | null {
  const n = Number(value.replace(',', '.').trim());
  if (!Number.isFinite(n) || !Number.isInteger(n) || n <= 0) return null;
  return n;
}

function parseNonNegativeMoney(value: string): number | null {
  const n = Number(value.replace(',', '.').trim());
  if (!Number.isFinite(n) || n < 0) return null;
  return n;
}

export default function BukinistkaNewSupplyClient() {
  const router = useRouter();
  const [date, setDate] = useState(todayLocalIsoDate);
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [pickerOpen, setPickerOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const selectedById = useMemo(() => {
    const map = new Map<number, DraftLine>();
    for (const line of lines) map.set(line.odooProductId, line);
    return map;
  }, [lines]);

  const upsertProduct = (
    product: BukinistkaProduct,
    quantity: string,
    unitCost: string
  ) => {
    setLines((prev) => {
      const existing = prev.find((l) => l.odooProductId === product.id);
      if (existing) {
        return prev.map((l) =>
          l.odooProductId === product.id ? { ...l, quantity, unitCost } : l
        );
      }
      return [
        ...prev,
        {
          odooProductId: product.id,
          productName: product.name,
          productAuthor: product.authorName?.trim() ?? '',
          quantity,
          unitCost,
        },
      ];
    });
  };

  const removeLine = (odooProductId: number) => {
    setLines((prev) => prev.filter((l) => l.odooProductId !== odooProductId));
  };

  const handleSave = async () => {
    setError(null);
    if (!date.trim()) {
      setError('Укажыце дату пастаўкі.');
      return;
    }
    if (lines.length === 0) {
      setError('Дадайце хаця б адзін тавар.');
      return;
    }

    const products: {
      odooProductId: number;
      productName: string;
      productAuthor?: string;
      quantity: number;
      unitCost: number;
    }[] = [];

    for (const line of lines) {
      const quantity = parsePositiveInt(line.quantity);
      if (quantity == null) {
        setError(`Некарэктная колькасць для «${line.productName}».`);
        return;
      }
      const unitCost = parseNonNegativeMoney(line.unitCost || '0');
      if (unitCost == null) {
        setError(`Некарэктны кошт для «${line.productName}».`);
        return;
      }
      products.push({
        odooProductId: line.odooProductId,
        productName: line.productName,
        productAuthor: line.productAuthor || undefined,
        quantity,
        unitCost,
      });
    }

    setSaving(true);
    try {
      await createBukinistkaSupplyFromKirma({ date, products });
      router.push('/bukinistka/supplies');
      router.refresh();
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося стварыць пастаўку.'
      );
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="mx-auto w-full max-w-4xl space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link
            href="/bukinistka/supplies"
            className="mb-2 inline-flex items-center gap-1.5 text-sm text-gray-500 transition hover:text-amber-900"
          >
            <FiArrowLeft className="size-4" aria-hidden />
            Да паставак
          </Link>
          <h1 className="text-xl font-semibold text-gray-900">
            Пастаўка ад Кірмаша
          </h1>
          <p className="mt-1 text-sm text-gray-600">
            Улік у сістэме Кірмаша. Odoo і Shopify не змяняюцца.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void handleSave()}
          disabled={saving}
          className="inline-flex items-center justify-center rounded-lg bg-amber-800 px-4 py-2 text-sm font-medium text-white transition hover:bg-amber-900 disabled:cursor-not-allowed disabled:opacity-60"
        >
          {saving ? 'Захаванне…' : 'Захаваць'}
        </button>
      </div>

      {error ? (
        <div className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
          {error}
        </div>
      ) : null}

      <label className="flex max-w-xs flex-col gap-1.5 text-sm text-gray-700">
        <span className="font-medium text-gray-800">Дата</span>
        <input
          type="date"
          value={date}
          onChange={(e) => setDate(e.target.value)}
          className="rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
        />
      </label>

      <div className="overflow-hidden rounded-xl border border-gray-200 bg-white shadow-sm">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-gray-100 px-4 py-3">
          <h2 className="text-sm font-semibold text-gray-900">Тавары</h2>
          <button
            type="button"
            onClick={() => setPickerOpen(true)}
            className="inline-flex items-center gap-1.5 rounded-lg border border-amber-200 bg-amber-50 px-3 py-1.5 text-sm font-medium text-amber-950 transition hover:bg-amber-100"
          >
            <FiPlus className="size-4" aria-hidden />
            Дадаць з Odoo
          </button>
        </div>

        {lines.length === 0 ? (
          <div className="px-4 py-12 text-center text-sm text-gray-500">
            Пакуль няма тавараў. Дадайце кнігі з каталога Odoo.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="min-w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-gray-100 bg-gray-50/90 text-xs font-semibold uppercase tracking-wide text-gray-500">
                  <th className="px-4 py-3">Тавар</th>
                  <th className="whitespace-nowrap px-4 py-3 text-right">
                    Колькасць
                  </th>
                  <th className="whitespace-nowrap px-4 py-3 text-right">
                    Кошт
                  </th>
                  <th className="px-4 py-3" />
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-100">
                {lines.map((line) => (
                  <tr key={line.odooProductId}>
                    <td className="px-4 py-3">
                      <div className="font-medium text-gray-900">
                        {line.productName}
                      </div>
                      {line.productAuthor ? (
                        <div className="text-xs text-gray-500">
                          {line.productAuthor}
                        </div>
                      ) : null}
                    </td>
                    <td className="px-4 py-3 text-right">
                      <input
                        type="number"
                        min={1}
                        step={1}
                        value={line.quantity}
                        onChange={(e) =>
                          setLines((prev) =>
                            prev.map((row) =>
                              row.odooProductId === line.odooProductId
                                ? { ...row, quantity: e.target.value }
                                : row
                            )
                          )
                        }
                        className="ml-auto w-20 rounded-md border border-gray-200 bg-white px-2 py-1.5 text-right text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
                      />
                    </td>
                    <td className="px-4 py-3 text-right">
                      <input
                        type="text"
                        inputMode="decimal"
                        value={line.unitCost}
                        onChange={(e) =>
                          setLines((prev) =>
                            prev.map((row) =>
                              row.odooProductId === line.odooProductId
                                ? { ...row, unitCost: e.target.value }
                                : row
                            )
                          )
                        }
                        className="ml-auto w-28 rounded-md border border-gray-200 bg-white px-2 py-1.5 text-right text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
                      />
                    </td>
                    <td className="px-4 py-3 text-right">
                      <button
                        type="button"
                        onClick={() => removeLine(line.odooProductId)}
                        className="inline-flex rounded-md p-1.5 text-gray-400 transition hover:bg-red-50 hover:text-red-700"
                        aria-label={`Выдаліць «${line.productName}»`}
                      >
                        <FiTrash2 className="size-4" aria-hidden />
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {pickerOpen ? (
        <OdooProductPickerModal
          selectedById={selectedById}
          onUpsert={upsertProduct}
          onRemove={removeLine}
          onClose={() => setPickerOpen(false)}
        />
      ) : null}
    </div>
  );
}

function defaultUnitCost(product: BukinistkaProduct): string {
  return Number.isFinite(product.standardPrice) && product.standardPrice > 0
    ? String(product.standardPrice)
    : '';
}

function OdooProductPickerModal({
  selectedById,
  onUpsert,
  onRemove,
  onClose,
}: {
  selectedById: Map<number, DraftLine>;
  onUpsert: (
    product: BukinistkaProduct,
    quantity: string,
    unitCost: string
  ) => void;
  onRemove: (odooProductId: number) => void;
  onClose: () => void;
}) {
  const [searchQuery, setSearchQuery] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [products, setProducts] = useState<BukinistkaProduct[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [draftQty, setDraftQty] = useState<Record<number, string>>({});
  const [draftCost, setDraftCost] = useState<Record<number, string>>({});

  useEffect(() => {
    const t = window.setTimeout(() => {
      setDebouncedSearch(searchQuery.trim());
    }, 300);
    return () => window.clearTimeout(t);
  }, [searchQuery]);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setLoadError(null);
    fetchBukinistkaProducts({
      search: debouncedSearch || undefined,
    })
      .then((result) => {
        if (!cancelled) setProducts(result.products);
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setLoadError(
            err instanceof Error
              ? err.message
              : 'Не ўдалося загрузіць каталог Odoo.'
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [debouncedSearch]);

  const quantityFor = (product: BukinistkaProduct): string => {
    if (draftQty[product.id] != null) return draftQty[product.id];
    const selected = selectedById.get(product.id);
    if (selected) return selected.quantity;
    return '1';
  };

  const costFor = (product: BukinistkaProduct): string => {
    if (draftCost[product.id] != null) return draftCost[product.id];
    const selected = selectedById.get(product.id);
    if (selected) return selected.unitCost;
    return defaultUnitCost(product);
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/40 p-0 sm:items-center sm:p-4"
      role="dialog"
      aria-modal="true"
      aria-label="Выбар тавараў з Odoo"
      onClick={onClose}
    >
      <div
        className="flex max-h-[90vh] w-full max-w-3xl flex-col overflow-hidden rounded-t-2xl bg-white shadow-xl sm:rounded-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between gap-3 border-b border-gray-100 px-4 py-3">
          <div>
            <h2 className="text-base font-semibold text-gray-900">
              Каталог Odoo
            </h2>
            <p className="text-xs text-gray-500">
              Укажыце колькасць і кошт, затым дадайце кнігу
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-gray-400 transition hover:bg-gray-100 hover:text-gray-700"
            aria-label="Закрыць"
          >
            <FiX className="size-5" aria-hidden />
          </button>
        </div>

        <div className="border-b border-gray-100 px-4 py-3">
          <div className="relative">
            <FiSearch
              className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-gray-400"
              aria-hidden
            />
            <input
              type="search"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Пошук па назве, аўтары, штрых-кодзе…"
              className="w-full rounded-lg border border-gray-200 bg-white py-2 pl-9 pr-3 text-sm text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
              autoFocus
            />
          </div>
        </div>

        <div className="min-h-0 flex-1 overflow-y-auto">
          {loadError ? (
            <div className="px-4 py-6 text-sm text-red-700">{loadError}</div>
          ) : loading ? (
            <div className="flex justify-center py-16">
              <LoadingSpinner />
            </div>
          ) : products.length === 0 ? (
            <div className="px-4 py-12 text-center text-sm text-gray-500">
              Нічога не знойдзена
            </div>
          ) : (
            <ul className="divide-y divide-gray-100">
              {products.map((product) => {
                const selected = selectedById.has(product.id);
                const qty = quantityFor(product);
                const cost = costFor(product);
                return (
                  <li
                    key={product.id}
                    className="flex flex-col gap-3 px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
                  >
                    <div className="min-w-0 flex-1">
                      <div className="font-medium text-gray-900">
                        {product.name}
                      </div>
                      {product.authorName?.trim() ? (
                        <div className="mt-0.5 text-xs text-gray-500">
                          {product.authorName}
                        </div>
                      ) : null}
                    </div>
                    <div className="flex flex-wrap items-end gap-2 sm:justify-end">
                      <label className="flex flex-col gap-1 text-xs text-gray-500">
                        Колькасць
                        <input
                          type="number"
                          min={1}
                          step={1}
                          value={qty}
                          onChange={(e) =>
                            setDraftQty((prev) => ({
                              ...prev,
                              [product.id]: e.target.value,
                            }))
                          }
                          className="w-20 rounded-md border border-gray-200 px-2 py-1.5 text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
                          aria-label={`Колькасць для «${product.name}»`}
                        />
                      </label>
                      <label className="flex flex-col gap-1 text-xs text-gray-500">
                        Кошт
                        <input
                          type="text"
                          inputMode="decimal"
                          value={cost}
                          onChange={(e) =>
                            setDraftCost((prev) => ({
                              ...prev,
                              [product.id]: e.target.value,
                            }))
                          }
                          className="w-24 rounded-md border border-gray-200 px-2 py-1.5 text-sm tabular-nums text-gray-900 outline-none ring-amber-700/20 focus:border-amber-700 focus:ring-2"
                          aria-label={`Кошт для «${product.name}»`}
                        />
                      </label>
                      {selected ? (
                        <>
                          <button
                            type="button"
                            onClick={() => onUpsert(product, qty, cost)}
                            className="rounded-lg bg-amber-800 px-3 py-1.5 text-sm font-medium text-white transition hover:bg-amber-900"
                          >
                            Абнавіць
                          </button>
                          <button
                            type="button"
                            onClick={() => onRemove(product.id)}
                            className="rounded-lg border border-gray-200 bg-white px-3 py-1.5 text-sm font-medium text-gray-700 transition hover:bg-gray-50"
                          >
                            Прыбраць
                          </button>
                        </>
                      ) : (
                        <button
                          type="button"
                          onClick={() => onUpsert(product, qty, cost)}
                          className="rounded-lg bg-amber-800 px-3 py-1.5 text-sm font-medium text-white transition hover:bg-amber-900"
                        >
                          Дадаць
                        </button>
                      )}
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        </div>

        <div className="border-t border-gray-100 px-4 py-3 text-right">
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg border border-gray-200 bg-white px-4 py-2 text-sm font-medium text-gray-800 transition hover:bg-gray-50"
          >
            Гатова
          </button>
        </div>
      </div>
    </div>
  );
}
