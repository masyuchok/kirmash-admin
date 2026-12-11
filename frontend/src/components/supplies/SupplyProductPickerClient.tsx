'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useRouter } from 'next/navigation';
import { FiExternalLink, FiRefreshCw, FiSearch, FiX } from 'react-icons/fi';
import { useTopbar } from '@/components/topbar/TopbarContext';
import LoadingSpinner from '@/components/ui/LoadingSpinner';
import BookAiLookupModal from '@/components/supplies/BookAiLookupModal';
import { fetchProductsCatalogPage } from '@/lib/api/products';
import { fetchSupplierProductBalances } from '@/lib/api/supplies';
import {
  formatProductNameWithAuthor,
  readFieldValue,
} from '@/lib/supply-draft';
import {
  findPriceOverrideForProduct,
  readPendingSupplyProducts,
  upsertPendingSupplyProduct,
  type SupplyPickerPriceOverride,
} from '@/lib/supply-picker-pending';
import { makeSupplyLineKey, parseSupplyLineKey } from '@/lib/supply-line-key';
import type { ProductWithSuppliers, ProductVariant } from '@/types/product';

function visibleVariants(product: ProductWithSuppliers): ProductVariant[] {
  return (product.variants ?? []).filter(
    (v) =>
      (v.variantId?.trim() || v.variantName?.trim()) &&
      v.variantName !== 'Default Title'
  );
}

function pickerLineKeyForProduct(
  productId: string,
  variants: ProductVariant[]
): string {
  const visible = variants.filter(
    (v) =>
      (v.variantId?.trim() || v.variantName?.trim()) &&
      v.variantName !== 'Default Title'
  );
  if (visible.length > 1) {
    return makeSupplyLineKey(productId, visible[0]?.variantId);
  }
  const only = visible[0];
  return makeSupplyLineKey(productId, only?.variantId);
}

function buildCreatedProductStub(created: {
  shopifyProductId: string;
  shopifyVariantId: string;
  title: string;
  productAuthor?: string;
  productAdminUrl?: string;
  mainImageUrl?: string | null;
  salePrice: number;
}): ProductWithSuppliers {
  const variantId = created.shopifyVariantId.trim();
  return {
    shopifyProductId: created.shopifyProductId,
    productName: created.title,
    productAuthor: created.productAuthor ?? '',
    productType: 'Кніга',
    productAdminUrl: created.productAdminUrl ?? '',
    mainImageUrl: created.mainImageUrl ?? null,
    quantityInStock: 0,
    shopifyQuantityInStock: 0,
    shopifySalePrice: created.salePrice > 0 ? created.salePrice : 0,
    hasSupplyQuantityOverride: false,
    lastSyncedSupplierName: '',
    suppliers: [],
    unsyncedSuppliers: [],
    variants: variantId
      ? [
          {
            variantId,
            // Match catalog: Default Title is filtered → bare productId line key.
            variantName: 'Default Title',
            quantityInStock: 0,
          },
        ]
      : [],
    supplierPrices: [],
    overpaidLines: [],
    vatRatePercent: 5,
  };
}

type PickerLine = {
  product: ProductWithSuppliers;
  variant: ProductVariant | null;
  lineKey: string;
};

function expandPickerLines(products: ProductWithSuppliers[]): PickerLine[] {
  return products.flatMap((product) => {
    const variants = visibleVariants(product);
    if (variants.length > 1) {
      return variants.map((variant) => ({
        product,
        variant,
        lineKey: makeSupplyLineKey(product.shopifyProductId, variant.variantId),
      }));
    }
    const only = variants[0] ?? null;
    return [
      {
        product,
        variant: only,
        lineKey: makeSupplyLineKey(product.shopifyProductId, only?.variantId),
      },
    ];
  });
}

type Props = {
  supplyId?: string;
  supplierId?: string;
  supplierName?: string;
  date?: string;
  selectedProductIds?: string[];
  selectedProductQuantities?: Record<string, string>;
};

export default function SupplyProductPickerClient({
  supplyId = '',
  supplierId = '',
  supplierName = '',
  date = '',
  selectedProductIds = [],
  selectedProductQuantities = {},
}: Props) {
  const pageSize = 50;
  const router = useRouter();
  const { setTopbarButtons, setTopbarPage } = useTopbar();
  const [rows, setRows] = useState<ProductWithSuppliers[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [searchInput, setSearchInput] = useState('');
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedTypes, setSelectedTypes] = useState<string[]>([]);
  const [typeOptions, setTypeOptions] = useState<string[]>([]);
  const [selectedIds, setSelectedIds] = useState<string[]>(selectedProductIds);
  const [draftQuantities, setDraftQuantities] = useState<
    Record<string, string>
  >(selectedProductQuantities);
  const [draftPrices, setDraftPrices] = useState<
    Record<string, SupplyPickerPriceOverride>
  >({});
  const [pinnedProducts, setPinnedProducts] = useState<ProductWithSuppliers[]>(
    []
  );
  const [pageIndex, setPageIndex] = useState(0);
  const [cursorStack, setCursorStack] = useState<(string | null)[]>([null]);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [endCursor, setEndCursor] = useState<string | null>(null);
  const [productCreateAdminUrl, setProductCreateAdminUrl] = useState('');
  const [typeMenuOpen, setTypeMenuOpen] = useState(false);
  const [newProductOpen, setNewProductOpen] = useState(false);
  const [menuMounted, setMenuMounted] = useState(false);
  const [typeMenuPosition, setTypeMenuPosition] = useState({ top: 0, left: 0 });
  const [typeTriggerEl, setTypeTriggerEl] = useState<HTMLButtonElement | null>(
    null
  );
  const [typeMenuEl, setTypeMenuEl] = useState<HTMLDivElement | null>(null);
  const [supplierNetBalances, setSupplierNetBalances] = useState<
    Record<string, number>
  >({});
  const requestSeq = useRef(0);
  const typesLoadedRef = useRef(false);

  const getMaxReturnableQuantity = (lineKey: string): number =>
    Math.max(0, supplierNetBalances[lineKey] ?? 0);

  useEffect(() => {
    setTopbarPage({ title: 'Выбар тавару для пастаўкі' });
    setTopbarButtons([]);
    return () => {
      setTopbarButtons([]);
      setTopbarPage(null);
    };
  }, [setTopbarButtons, setTopbarPage]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSearchQuery(searchInput.trim());
    }, 300);
    return () => window.clearTimeout(timer);
  }, [searchInput]);

  const loadPage = useCallback(
    async (options: {
      after: string | null;
      pageIndex: number;
      forceFresh?: boolean;
      resetStack?: boolean;
    }) => {
      const seq = ++requestSeq.current;
      if (options.forceFresh) {
        setRefreshing(true);
      } else {
        setLoading(true);
      }
      setError(null);
      try {
        const data = await fetchProductsCatalogPage({
          search: searchQuery,
          types: selectedTypes,
          after: options.after,
          pageSize,
          includeTypes: !typesLoadedRef.current,
        });
        if (seq !== requestSeq.current) return;

        setRows(data.items);
        setHasNextPage(data.hasNextPage);
        setEndCursor(data.endCursor);
        setPageIndex(options.pageIndex);
        if (options.resetStack) {
          setCursorStack([null]);
        }
        if (data.productCreateAdminUrl) {
          setProductCreateAdminUrl(data.productCreateAdminUrl);
        }
        if (data.productTypes.length > 0) {
          typesLoadedRef.current = true;
          setTypeOptions(data.productTypes);
        }
      } catch (err: unknown) {
        if (seq !== requestSeq.current) return;
        setError(
          err instanceof Error ? err.message : 'Памылка загрузкі прадуктаў'
        );
      } finally {
        if (seq !== requestSeq.current) return;
        if (options.forceFresh) {
          setRefreshing(false);
        } else {
          setLoading(false);
        }
      }
    },
    [searchQuery, selectedTypes, pageSize]
  );

  useEffect(() => {
    void loadPage({ after: null, pageIndex: 0, resetStack: true });
  }, [loadPage]);

  useEffect(() => {
    const supplierIdNumber = Number(supplierId);
    if (!Number.isFinite(supplierIdNumber) || supplierIdNumber <= 0) {
      setSupplierNetBalances({});
      return;
    }
    let cancelled = false;
    fetchSupplierProductBalances(
      supplierIdNumber,
      supplyId ? Number(supplyId) : undefined
    )
      .then((balanceRows) => {
        if (cancelled) return;
        const map: Record<string, number> = {};
        for (const row of balanceRows) {
          const key = makeSupplyLineKey(
            row.shopifyProductId,
            row.shopifyVariantId || undefined
          );
          map[key] = row.netQuantity;
        }
        setSupplierNetBalances(map);
      })
      .catch(() => {
        if (!cancelled) setSupplierNetBalances({});
      });
    return () => {
      cancelled = true;
    };
  }, [supplierId, supplyId]);

  const displayRows = useMemo(() => {
    const seen = new Set(rows.map((row) => row.shopifyProductId));
    const pinned = pinnedProducts.filter(
      (row) => !seen.has(row.shopifyProductId)
    );
    return [...pinned, ...rows];
  }, [rows, pinnedProducts]);

  const pickerLines = useMemo(
    () => expandPickerLines(displayRows),
    [displayRows]
  );

  const toggleType = (type: string) => {
    setSelectedTypes((prev) =>
      prev.includes(type) ? prev.filter((x) => x !== type) : [...prev, type]
    );
  };

  const updateTypeMenuPosition = () => {
    if (!typeTriggerEl) return;
    const rect = typeTriggerEl.getBoundingClientRect();
    const viewportPadding = 8;
    const menuWidth = 256;
    const estimatedMenuHeight = 280;

    const maxLeft = window.innerWidth - menuWidth - viewportPadding;
    const left = Math.max(viewportPadding, Math.min(rect.left, maxLeft));

    let top = rect.bottom + 8;
    if (top + estimatedMenuHeight > window.innerHeight - viewportPadding) {
      top = Math.max(viewportPadding, rect.top - estimatedMenuHeight - 8);
    }

    setTypeMenuPosition({ top, left });
  };

  useEffect(() => {
    setMenuMounted(true);
  }, []);

  useEffect(() => {
    if (!typeMenuOpen) return;
    updateTypeMenuPosition();

    const onDocClick = (event: MouseEvent) => {
      const target = event.target as Node;
      const clickedMenu = typeMenuEl?.contains(target);
      const clickedTrigger = typeTriggerEl?.contains(target);
      if (!clickedMenu && !clickedTrigger) {
        setTypeMenuOpen(false);
      }
    };
    const onViewportChange = () => updateTypeMenuPosition();

    document.addEventListener('mousedown', onDocClick);
    window.addEventListener('resize', onViewportChange);
    window.addEventListener('scroll', onViewportChange, true);
    return () => {
      document.removeEventListener('mousedown', onDocClick);
      window.removeEventListener('resize', onViewportChange);
      window.removeEventListener('scroll', onViewportChange, true);
    };
  }, [typeMenuOpen, typeTriggerEl, typeMenuEl]);

  const toggleLine = (lineKey: string) => {
    setSelectedIds((prev) => {
      if (prev.includes(lineKey)) {
        return prev.filter((x) => x !== lineKey);
      }
      setDraftQuantities((q) => (q[lineKey] ? q : { ...q, [lineKey]: '1' }));
      return [...prev, lineKey];
    });
  };

  const updateQuantity = (lineKey: string, value: string) => {
    setDraftQuantities((prev) => ({ ...prev, [lineKey]: value }));
  };

  const returnToSupply = () => {
    const query = new URLSearchParams();
    if (date) query.set('date', date);
    if (supplierId) query.set('supplierId', supplierId);
    if (supplierName) query.set('supplierName', supplierName);
    if (selectedIds.length > 0)
      query.set('selectedProductIds', selectedIds.join(','));
    if (selectedIds.length > 0) {
      const quantitiesPayload = selectedIds.reduce<Record<string, string>>(
        (acc, id) => {
          const quantity = draftQuantities[id];
          if (typeof quantity === 'string' && quantity.trim() !== '') {
            acc[id] = quantity;
          }
          return acc;
        },
        {}
      );
      query.set('selectedProductQuantities', JSON.stringify(quantitiesPayload));
      const pending = readPendingSupplyProducts(supplyId || undefined);
      const pricesPayload = selectedIds.reduce<
        Record<string, SupplyPickerPriceOverride>
      >((acc, id) => {
        const productId = parseSupplyLineKey(id).productId;
        const fromDraft = findPriceOverrideForProduct(
          draftPrices,
          productId,
          id
        );
        const pendingItem = pending[productId];
        const supplierPrice =
          fromDraft?.supplierPrice != null && fromDraft.supplierPrice > 0
            ? fromDraft.supplierPrice
            : pendingItem?.unitCost != null && pendingItem.unitCost > 0
              ? pendingItem.unitCost
              : undefined;
        const salePrice =
          fromDraft?.salePrice != null && fromDraft.salePrice > 0
            ? fromDraft.salePrice
            : pendingItem?.salePrice != null && pendingItem.salePrice > 0
              ? pendingItem.salePrice
              : undefined;
        if (supplierPrice == null && salePrice == null && !fromDraft?.fromAi) {
          return acc;
        }
        acc[id] = {
          supplierPrice,
          salePrice,
          fromAi:
            fromDraft?.fromAi === true ||
            pendingItem?.fromAi === true ||
            undefined,
        };
        return acc;
      }, {});
      if (Object.keys(pricesPayload).length > 0) {
        query.set('selectedProductPrices', JSON.stringify(pricesPayload));
      }
    }
    query.set('restoreDraft', '1');
    const target = supplyId ? `/supplies/${supplyId}` : '/supplies/new';
    router.push(`${target}?${query.toString()}`);
  };

  const openShopifyCreate = () => {
    if (productCreateAdminUrl) {
      window.open(productCreateAdminUrl, '_blank', 'noopener,noreferrer');
      return;
    }
    const from = rows.find((r) => r.productAdminUrl)?.productAdminUrl;
    if (!from) return;
    const url = new URL(from);
    const storePath = url.pathname.split('/products/')[0];
    const createUrl = `${url.origin}${storePath}/products/new`;
    window.open(createUrl, '_blank', 'noopener,noreferrer');
  };

  const handleAiProductCreated = (created: {
    shopifyProductId: string;
    shopifyVariantId: string;
    title: string;
    quantity: number;
    salePrice: number;
    unitCost: number;
    productAuthor?: string;
    isbn?: string;
    productAdminUrl?: string;
    mainImageUrl?: string | null;
  }) => {
    setError(null);
    if (!created.shopifyProductId.trim()) {
      setError('Тавар створаны, але няма Shopify ID.');
      return;
    }

    const stub = buildCreatedProductStub(created);
    const lineKey = pickerLineKeyForProduct(
      stub.shopifyProductId,
      stub.variants
    );

    const unitCost =
      Number.isFinite(created.unitCost) && created.unitCost > 0
        ? created.unitCost
        : undefined;
    const salePrice =
      Number.isFinite(created.salePrice) && created.salePrice > 0
        ? created.salePrice
        : undefined;

    upsertPendingSupplyProduct(supplyId || undefined, {
      shopifyProductId: stub.shopifyProductId,
      shopifyVariantId: created.shopifyVariantId,
      title: stub.productName,
      productAuthor: stub.productAuthor,
      productType: stub.productType,
      productAdminUrl: stub.productAdminUrl,
      mainImageUrl: stub.mainImageUrl,
      isbn: created.isbn?.trim() || undefined,
      fromAi: true,
      salePrice,
      unitCost,
    });

    setPinnedProducts((prev) => {
      const without = prev.filter(
        (row) => row.shopifyProductId !== stub.shopifyProductId
      );
      return [stub, ...without];
    });
    setSelectedIds((prev) =>
      prev.includes(lineKey) ? prev : [...prev, lineKey]
    );
    const qty =
      Number.isFinite(created.quantity) && created.quantity > 0
        ? String(Math.floor(created.quantity))
        : '1';
    setDraftQuantities((prev) => ({ ...prev, [lineKey]: qty }));
    setDraftPrices((prev) => ({
      ...prev,
      [lineKey]: {
        supplierPrice: unitCost,
        salePrice,
        fromAi: true,
      },
    }));

    // Keep new book visible at top; refresh catalog in background.
    void loadPage({
      after: null,
      pageIndex: 0,
      forceFresh: true,
      resetStack: true,
    }).catch(() => {
      /* stub already pinned; refresh is best-effort */
    });
  };

  const goPrevPage = () => {
    if (pageIndex <= 0 || loading || refreshing) return;
    const prevAfter = cursorStack[pageIndex - 1] ?? null;
    void loadPage({ after: prevAfter, pageIndex: pageIndex - 1 });
  };

  const goNextPage = () => {
    if (!hasNextPage || !endCursor || loading || refreshing) return;
    setCursorStack((prev) => {
      const next = prev.slice(0, pageIndex + 1);
      next.push(endCursor);
      return next;
    });
    void loadPage({ after: endCursor, pageIndex: pageIndex + 1 });
  };

  return (
    <div className="mx-auto w-full max-w-6xl space-y-4">
      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          onClick={() => setNewProductOpen(true)}
          className="rounded-lg border border-gray-200 bg-white px-4 py-2 text-sm font-medium text-gray-700 shadow-sm transition hover:bg-gray-50"
        >
          Дадаць новы тавар
        </button>
        <button
          type="button"
          onClick={returnToSupply}
          className="rounded-lg bg-primary px-4 py-2 text-sm font-medium text-white shadow-sm transition hover:bg-primary-hover"
        >
          Дадаць выбраныя ({selectedIds.length})
        </button>
      </div>

      <BookAiLookupModal
        open={newProductOpen}
        supplierId={supplierId}
        onClose={() => setNewProductOpen(false)}
        onOpenShopifyManual={openShopifyCreate}
        onCreated={handleAiProductCreated}
      />

      {error && (
        <div className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
          {error}
        </div>
      )}

      <div className="rounded-xl border border-gray-200 bg-white shadow-sm">
        <div className="border-b border-gray-100 bg-gray-50/50 px-6 py-4">
          <div className="flex flex-wrap items-center gap-3">
            <div className="flex w-full max-w-xl items-center gap-2 rounded-xl border border-gray-200 bg-white px-3 py-2.5 shadow-sm focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/20">
              <FiSearch className="size-4 shrink-0 text-gray-400" />
              <input
                type="text"
                value={searchInput}
                onChange={(e) => setSearchInput(readFieldValue(e))}
                placeholder="Пошук па назве (па ўсім каталогу)..."
                className="w-full border-0 bg-transparent text-sm text-gray-900 placeholder:text-gray-400 focus:outline-none"
              />
              {searchInput.trim() && (
                <button
                  type="button"
                  onClick={() => {
                    setSearchInput('');
                    setSearchQuery('');
                  }}
                  className="text-gray-400 hover:text-gray-600"
                >
                  <FiX className="size-4" />
                </button>
              )}
            </div>
            <div className="inline-flex items-center gap-1 rounded-xl border border-gray-200 bg-white px-3 py-2 text-sm text-gray-700 shadow-sm">
              <span className="font-medium">Тып</span>
              <button
                type="button"
                ref={setTypeTriggerEl}
                className="inline-flex items-center rounded p-0.5 text-gray-500 transition hover:bg-gray-100 hover:text-gray-700"
                aria-label="Фільтр па тыпе прадукту"
                onClick={() => setTypeMenuOpen((prev) => !prev)}
              >
                <span aria-hidden>{typeMenuOpen ? '▴' : '▾'}</span>
              </button>
            </div>
            <button
              type="button"
              onClick={() =>
                void loadPage({
                  after: cursorStack[pageIndex] ?? null,
                  pageIndex,
                  forceFresh: true,
                })
              }
              disabled={loading || refreshing}
              className="inline-flex size-10 items-center justify-center rounded-xl border border-gray-200 bg-white text-gray-700 shadow-sm transition hover:border-primary/40 hover:bg-primary/10 hover:text-primary disabled:opacity-60"
              aria-label="Абнавіць спіс тавараў"
              title="Абнавіць спіс тавараў"
            >
              {refreshing ? (
                <span className="size-4 animate-spin rounded-full border-2 border-gray-300 border-t-gray-700" />
              ) : (
                <FiRefreshCw className="size-4" aria-hidden />
              )}
            </button>
          </div>
        </div>

        {loading ? (
          <LoadingSpinner
            label="Загрузка тавараў..."
            className="mx-4 my-4 rounded-xl border border-gray-100 bg-gray-50/50 py-12"
            sizeClassName="size-7 border-[3px]"
          />
        ) : pickerLines.length === 0 ? (
          <p className="px-6 py-10 text-center text-sm text-gray-500">
            Нічога не знойдзена. Паспрабуйце іншы пошук або дадайце новы тавар.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="min-w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-gray-200 bg-gray-50/90 text-xs font-semibold uppercase tracking-wide text-gray-500">
                  <th className="px-4 py-3.5"></th>
                  <th className="px-6 py-3.5">Назва</th>
                  <th className="px-4 py-3.5 text-center">Колькасць</th>
                  <th className="px-6 py-3.5 text-right">У наяўнасці</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-100 bg-white">
                {pickerLines.map(({ product: row, variant, lineKey }) => {
                  const rowImageUrl =
                    variant?.imageUrl?.trim() || row.mainImageUrl || null;
                  return (
                    <tr
                      key={lineKey}
                      className="transition hover:bg-gray-50/80"
                    >
                      <td className="px-4 py-3.5">
                        <input
                          type="checkbox"
                          className="size-4 rounded border-gray-300 accent-primary focus:ring-primary"
                          checked={selectedIds.includes(lineKey)}
                          onChange={() => toggleLine(lineKey)}
                        />
                      </td>
                      <td className="px-6 py-3.5 font-medium text-gray-900">
                        <div className="flex items-start gap-3">
                          {rowImageUrl ? (
                            <a
                              href={rowImageUrl}
                              target="_blank"
                              rel="noreferrer"
                              className="shrink-0"
                            >
                              {/* eslint-disable-next-line @next/next/no-img-element */}
                              <img
                                src={rowImageUrl}
                                alt=""
                                className="size-12 rounded-lg object-cover"
                              />
                            </a>
                          ) : null}
                          <div className="min-w-0">
                            <div className="flex flex-wrap items-center gap-2">
                              <span>
                                {formatProductNameWithAuthor(
                                  row.productName,
                                  row.productAuthor
                                )}
                                {variant?.variantName
                                  ? ` · ${variant.variantName}`
                                  : ''}
                              </span>
                              {row.productAdminUrl ? (
                                <a
                                  href={row.productAdminUrl}
                                  target="_blank"
                                  rel="noreferrer"
                                  className="inline-flex text-gray-400 hover:text-primary"
                                  title="Адкрыць у Shopify"
                                >
                                  <FiExternalLink className="size-3.5" />
                                </a>
                              ) : null}
                            </div>
                            {row.productType ? (
                              <p className="mt-0.5 text-xs font-normal text-gray-500">
                                {row.productType}
                              </p>
                            ) : null}
                          </div>
                        </div>
                      </td>
                      <td className="px-4 py-3.5 text-center">
                        {(() => {
                          const raw = draftQuantities[lineKey] ?? '';
                          const parsed = Number(raw);
                          const isReturn =
                            Number.isFinite(parsed) && parsed < 0;
                          const maxReturnable =
                            getMaxReturnableQuantity(lineKey);
                          return (
                            <input
                              type="number"
                              value={raw}
                              onChange={(e) =>
                                updateQuantity(lineKey, readFieldValue(e))
                              }
                              onFocus={() => {
                                if (!selectedIds.includes(lineKey)) {
                                  setSelectedIds((prev) => [...prev, lineKey]);
                                }
                                setDraftQuantities((prev) =>
                                  prev[lineKey]
                                    ? prev
                                    : { ...prev, [lineKey]: '1' }
                                );
                              }}
                              title={
                                maxReturnable > 0
                                  ? `Можна ўвесці ад -${maxReturnable} (вяртанне пастаўшчыку)`
                                  : undefined
                              }
                              className={`mx-auto w-20 rounded-lg border bg-white px-2.5 py-1.5 text-sm text-gray-900 focus-visible:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/25 ${
                                isReturn
                                  ? 'border-amber-300'
                                  : 'border-gray-200'
                              }`}
                              placeholder="0"
                            />
                          );
                        })()}
                      </td>
                      <td className="px-6 py-3.5 text-right tabular-nums text-gray-700">
                        {variant
                          ? variant.quantityInStock
                          : row.shopifyQuantityInStock}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        <div className="flex items-center justify-between border-t border-gray-100 px-6 py-3">
          <p className="text-sm text-gray-500">
            Старонка {pageIndex + 1}
            {hasNextPage ? '+' : ''}
            {searchQuery ? ` · пошук: «${searchQuery}»` : ''}
          </p>
          <div className="flex items-center gap-2">
            <button
              type="button"
              className="rounded-lg border border-gray-200 bg-white px-3 py-1.5 text-sm text-gray-700 transition hover:bg-gray-50 disabled:opacity-50"
              onClick={goPrevPage}
              disabled={pageIndex <= 0 || loading || refreshing}
            >
              Назад
            </button>
            <button
              type="button"
              className="rounded-lg border border-gray-200 bg-white px-3 py-1.5 text-sm text-gray-700 transition hover:bg-gray-50 disabled:opacity-50"
              onClick={goNextPage}
              disabled={!hasNextPage || loading || refreshing}
            >
              Далей
            </button>
          </div>
        </div>
      </div>
      {menuMounted &&
        typeMenuOpen &&
        createPortal(
          <div
            ref={setTypeMenuEl}
            className="fixed z-[70] w-64 rounded-lg border border-gray-200 bg-white p-3 shadow-lg"
            style={{
              top: `${typeMenuPosition.top}px`,
              left: `${typeMenuPosition.left}px`,
            }}
          >
            <p className="mb-2 text-xs font-semibold uppercase tracking-wide text-gray-500">
              Фільтр па тыпе
            </p>
            <div className="max-h-56 space-y-2 overflow-auto pr-1">
              {typeOptions.length === 0 ? (
                <p className="text-xs text-gray-500">Няма тыпаў</p>
              ) : (
                typeOptions.map((type) => (
                  <label
                    key={type}
                    className="flex cursor-pointer items-center gap-2 text-sm text-gray-700"
                  >
                    <input
                      type="checkbox"
                      className="size-4 rounded border-gray-300 accent-primary"
                      checked={selectedTypes.includes(type)}
                      onChange={() => toggleType(type)}
                    />
                    <span className="truncate">{type}</span>
                  </label>
                ))
              )}
            </div>
          </div>,
          document.body
        )}
    </div>
  );
}
