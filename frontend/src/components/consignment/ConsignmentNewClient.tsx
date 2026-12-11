'use client';

import { useEffect, useMemo, useState } from 'react';
import { useRouter } from 'next/navigation';
import { FiPlus, FiTrash2 } from 'react-icons/fi';
import { useTopbar } from '@/components/topbar/TopbarContext';
import LoadingSpinner from '@/components/ui/LoadingSpinner';
import ProductSearchSelect from '@/components/ui/ProductSearchSelect';
import {
  createConsignmentSeller,
  createConsignmentTransfer,
  fetchConsignmentSellers,
  type ConsignmentSeller,
} from '@/lib/api/consignment';
import { fetchProductsWithSuppliers } from '@/lib/api/products';
import type { ProductWithSuppliers } from '@/types/product';

type DraftLine = {
  key: string;
  shopifyProductId: string;
  shopifyVariantId: string;
  productName: string;
  quantity: string;
  unitPrice: string;
};

const inputClass =
  'w-full rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm text-gray-900 shadow-sm placeholder:text-gray-400 focus-visible:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/25';

function todayLocalIsoDate(): string {
  const d = new Date();
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

function emptySellerForm() {
  return {
    companyName: '',
    nip: '',
    countryCode: 'PL',
    address: '',
    city: '',
    postalCode: '',
    email: '',
    phone: '',
  };
}

export default function ConsignmentNewClient() {
  const router = useRouter();
  const { setTopbarButtons, setTopbarPage } = useTopbar();
  const [sellers, setSellers] = useState<ConsignmentSeller[]>([]);
  const [products, setProducts] = useState<ProductWithSuppliers[]>([]);
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [sellerMode, setSellerMode] = useState<'existing' | 'new'>('existing');
  const [sellerId, setSellerId] = useState('');
  const [sellerForm, setSellerForm] = useState(emptySellerForm);

  const [date, setDate] = useState(todayLocalIsoDate());
  const [decreaseStock, setDecreaseStock] = useState(true);
  const [note, setNote] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([
    {
      key: '1',
      shopifyProductId: '',
      shopifyVariantId: '',
      productName: '',
      quantity: '1',
      unitPrice: '0',
    },
  ]);

  useEffect(() => {
    setTopbarPage({
      title: 'Новая перадача',
      subtitle: 'На рэалізацыю прадаўцу',
    });
    setTopbarButtons([]);
    return () => {
      setTopbarButtons([]);
      setTopbarPage(null);
    };
  }, [setTopbarButtons, setTopbarPage]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([fetchConsignmentSellers(), fetchProductsWithSuppliers()])
      .then(([sellerRows, productRows]) => {
        if (cancelled) return;
        setSellers(sellerRows);
        setProducts(productRows);
        if (sellerRows.length === 0) setSellerMode('new');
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
  }, []);

  const productOptions = useMemo(
    () =>
      products.map((p) => ({
        shopifyProductId: p.shopifyProductId,
        productName: p.productName,
      })),
    [products]
  );

  const resolveDefaultVariant = (productId: string): string => {
    const product = products.find((p) => p.shopifyProductId === productId);
    return product?.variants.find((v) => v.variantId.trim())?.variantId ?? '';
  };

  const updateLine = (key: string, patch: Partial<DraftLine>) => {
    setLines((prev) =>
      prev.map((line) => (line.key === key ? { ...line, ...patch } : line))
    );
  };

  const addLine = () => {
    setLines((prev) => [
      ...prev,
      {
        key: `${Date.now()}`,
        shopifyProductId: '',
        shopifyVariantId: '',
        productName: '',
        quantity: '1',
        unitPrice: '0',
      },
    ]);
  };

  const removeLine = (key: string) => {
    setLines((prev) =>
      prev.length <= 1 ? prev : prev.filter((l) => l.key !== key)
    );
  };

  const onSubmit = async () => {
    setSubmitting(true);
    setError(null);
    try {
      let resolvedSellerId = Number(sellerId);
      if (sellerMode === 'new') {
        const companyName = sellerForm.companyName.trim();
        const countryCode = sellerForm.countryCode.trim();
        const address = sellerForm.address.trim();
        const city = sellerForm.city.trim();
        if (!companyName) throw new Error('Назва кампаніі абавязковая.');
        if (countryCode.length < 2 || countryCode.length > 3) {
          throw new Error('Код краіны павінен быць ISO (напр. PL, DE, LT).');
        }
        if (!address) throw new Error('Адрас абавязковы.');
        if (!city) throw new Error('Горад абавязковы.');

        const created = await createConsignmentSeller({
          companyName,
          nip: sellerForm.nip.trim(),
          countryCode,
          address,
          city,
          postalCode: sellerForm.postalCode.trim(),
          email: sellerForm.email.trim() || null,
          phone: sellerForm.phone.trim() || null,
        });
        resolvedSellerId = created.id;
      } else if (!Number.isFinite(resolvedSellerId) || resolvedSellerId <= 0) {
        throw new Error('Выберыце прадаўца.');
      }

      const payloadLines = lines
        .map((line) => ({
          shopifyProductId: line.shopifyProductId,
          shopifyVariantId: line.shopifyVariantId || undefined,
          productName: line.productName,
          quantity: Number.parseInt(line.quantity, 10),
          unitPrice: Number.parseFloat(line.unitPrice.replace(',', '.')),
        }))
        .filter(
          (l) =>
            l.shopifyProductId &&
            Number.isFinite(l.quantity) &&
            l.quantity > 0 &&
            Number.isFinite(l.unitPrice) &&
            l.unitPrice >= 0
        );

      if (payloadLines.length === 0) {
        throw new Error('Дадайце хаця б адзін тавар з колькасцю.');
      }

      const created = await createConsignmentTransfer({
        sellerId: resolvedSellerId,
        transferredAtUtc: new Date(`${date}T12:00:00Z`).toISOString(),
        decreaseStock,
        note: note.trim() || null,
        lines: payloadLines,
      });
      router.push(`/consignment/${created.id}`);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Памылка захавання');
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) return <LoadingSpinner label="Загрузка формы..." />;

  return (
    <div className="mx-auto max-w-3xl space-y-6">
      {error ? (
        <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800">
          {error}
        </p>
      ) : null}

      <section className="space-y-3 rounded-xl border border-gray-200 bg-white p-5">
        <h2 className="text-sm font-semibold text-gray-900">Прадавец</h2>
        <div className="flex gap-4 text-sm">
          <label className="inline-flex items-center gap-2">
            <input
              type="radio"
              checked={sellerMode === 'existing'}
              disabled={sellers.length === 0}
              onChange={() => setSellerMode('existing')}
            />
            З спісу
          </label>
          <label className="inline-flex items-center gap-2">
            <input
              type="radio"
              checked={sellerMode === 'new'}
              onChange={() => setSellerMode('new')}
            />
            Новы
          </label>
        </div>

        {sellerMode === 'existing' ? (
          <select
            className={inputClass}
            value={sellerId}
            onChange={(e) => setSellerId(e.target.value)}
          >
            <option value="">Выберыце прадаўца…</option>
            {sellers.map((s) => (
              <option key={s.id} value={s.id}>
                {s.companyName} ({s.countryCode})
              </option>
            ))}
          </select>
        ) : (
          <div className="grid gap-3 sm:grid-cols-2">
            {(
              [
                ['companyName', 'Назва кампаніі', true],
                ['nip', 'NIP / VAT', false],
                ['countryCode', 'Код краіны (PL, DE…)', true],
                ['address', 'Адрас', true],
                ['city', 'Горад', true],
                ['postalCode', 'Індэкс', false],
                ['email', 'Email', false],
                ['phone', 'Тэлефон', false],
              ] as const
            ).map(([key, label]) => (
              <label key={key} className="block text-sm sm:col-span-1">
                <span className="mb-1 block text-gray-700">{label}</span>
                <input
                  className={inputClass}
                  value={sellerForm[key]}
                  onChange={(e) =>
                    setSellerForm((prev) => ({
                      ...prev,
                      [key]: e.target.value,
                    }))
                  }
                />
              </label>
            ))}
          </div>
        )}
      </section>

      <section className="space-y-3 rounded-xl border border-gray-200 bg-white p-5">
        <h2 className="text-sm font-semibold text-gray-900">Перадача</h2>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="block text-sm">
            <span className="mb-1 block text-gray-700">Дата</span>
            <input
              type="date"
              className={inputClass}
              value={date}
              onChange={(e) => setDate(e.target.value)}
            />
          </label>
          <label className="flex items-start gap-3 rounded-lg border border-gray-200 bg-gray-50 px-3 py-3 text-sm">
            <input
              type="checkbox"
              className="mt-0.5"
              checked={decreaseStock}
              onChange={(e) => setDecreaseStock(e.target.checked)}
            />
            <span>
              <span className="block font-medium text-gray-900">
                Спісаць са склада Shopify / Odoo
              </span>
              <span className="mt-0.5 block text-xs text-gray-500">
                Калі ўключана — зменшыць колькасць у Shopify. Калі тавар прыняты
                ад Букіністкі з SyncOnSale — у Odoo спішацца як наша продаж
                (Wydanie). У прададзеныя пастаўшчыку не трапляе.
              </span>
            </span>
          </label>
        </div>
        <label className="block text-sm">
          <span className="mb-1 block text-gray-700">Нататка</span>
          <input
            className={inputClass}
            value={note}
            onChange={(e) => setNote(e.target.value)}
            placeholder="Неабавязкова"
          />
        </label>
      </section>

      <section className="space-y-3 rounded-xl border border-gray-200 bg-white p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-sm font-semibold text-gray-900">Тавары</h2>
          <button
            type="button"
            onClick={addLine}
            className="inline-flex items-center gap-1 rounded-lg border border-gray-200 px-3 py-1.5 text-sm text-gray-700 hover:bg-gray-50"
          >
            <FiPlus /> Дадаць
          </button>
        </div>

        <div className="space-y-4">
          {lines.map((line) => (
            <div
              key={line.key}
              className="grid gap-3 rounded-lg border border-gray-100 p-3 sm:grid-cols-[1fr_100px_120px_auto]"
            >
              <div>
                <ProductSearchSelect
                  products={productOptions}
                  value={line.shopifyProductId}
                  onChange={(product) => {
                    if (!product) {
                      updateLine(line.key, {
                        shopifyProductId: '',
                        shopifyVariantId: '',
                        productName: '',
                      });
                      return;
                    }
                    updateLine(line.key, {
                      shopifyProductId: product.shopifyProductId,
                      shopifyVariantId: resolveDefaultVariant(
                        product.shopifyProductId
                      ),
                      productName: product.productName,
                    });
                  }}
                />
              </div>
              <label className="block text-sm">
                <span className="mb-1 block text-xs text-gray-500">Кольк.</span>
                <input
                  type="number"
                  min={1}
                  className={inputClass}
                  value={line.quantity}
                  onChange={(e) =>
                    updateLine(line.key, { quantity: e.target.value })
                  }
                />
              </label>
              <label className="block text-sm">
                <span className="mb-1 block text-xs text-gray-500">
                  Цана брута
                </span>
                <input
                  type="number"
                  min={0}
                  step="0.01"
                  className={inputClass}
                  value={line.unitPrice}
                  onChange={(e) =>
                    updateLine(line.key, { unitPrice: e.target.value })
                  }
                />
              </label>
              <button
                type="button"
                onClick={() => removeLine(line.key)}
                className="mt-5 inline-flex size-9 items-center justify-center rounded-lg text-gray-500 hover:bg-gray-100"
                aria-label="Выдаліць радок"
              >
                <FiTrash2 />
              </button>
            </div>
          ))}
        </div>
      </section>

      <div className="flex justify-end gap-2">
        <button
          type="button"
          onClick={() => router.push('/consignment')}
          className="rounded-lg border border-gray-200 bg-white px-4 py-2 text-sm font-medium text-gray-700 hover:bg-gray-50"
          disabled={submitting}
        >
          Скасаваць
        </button>
        <button
          type="button"
          onClick={onSubmit}
          disabled={submitting}
          className="rounded-lg bg-primary px-4 py-2 text-sm font-medium text-white hover:bg-primary/90 disabled:opacity-50"
        >
          {submitting ? 'Захаванне…' : 'Стварыць перадачу'}
        </button>
      </div>
    </div>
  );
}
