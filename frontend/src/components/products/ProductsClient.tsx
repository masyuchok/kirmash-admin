'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { FiClock, FiExternalLink, FiSearch, FiSend, FiX } from 'react-icons/fi';
import { useTopbar } from '@/components/topbar/TopbarContext';
import LoadingSpinner from '@/components/ui/LoadingSpinner';
import ProductHistoryModal from '@/components/products/ProductHistoryModal';
import ProposeToBukinistkaModal, {
  type ProposeToBukinistkaDraft,
} from '@/components/products/ProposeToBukinistkaModal';
import {
  createKirmaBukinistkaOffer,
  fetchKirmaProposeEligibility,
} from '@/lib/api/bukinistka-offers';
import {
  fetchProductHistory,
  fetchProductsWithSuppliers,
  syncUnsyncedProductRow,
  updateProductVatRate,
} from '@/lib/api/products';
import { getRowOverpaidQuantity } from '@/lib/products/overpaid';
import type { ProductWithSuppliers } from '@/types/product';
import type { ProductHistory } from '@/types/product-history';

type ProductTableRow = ProductWithSuppliers & {
  supplierId: number | null;
  supplierName: string;
  rowKey: string;
  rowSource: 'shopify' | 'supply';
  isVariantChild: boolean;
  variantName: string;
  shopifyVariantId: string;
};

type ProductHistoryTarget = {
  shopifyProductId: string;
  shopifyVariantId?: string;
  variantTitle?: string;
  supplierId?: number;
  subtitle?: string;
};

const isDefaultVariantTitle = (name: string) =>
  name.trim().toLowerCase() === 'default title';

function defaultGrossUnitCost(row: ProductTableRow): number {
  const prices = row.supplierPrices ?? [];
  if (row.supplierId != null && row.supplierId > 0) {
    const byId = prices.find((p) => p.supplierId === row.supplierId);
    if (byId) return byId.supplierPrice;
  }
  const name = row.supplierName.trim();
  if (name && name !== '—') {
    const byName = prices.find(
      (p) => p.supplierName.trim().toLowerCase() === name.toLowerCase()
    );
    if (byName) return byName.supplierPrice;
  }
  return prices[0]?.supplierPrice ?? 0;
}

export default function ProductsClient() {
  const pageSize = 50;
  const { setTopbarButtons, setTopbarPage } = useTopbar();
  const [rows, setRows] = useState<ProductWithSuppliers[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedProductTypes, setSelectedProductTypes] = useState<string[]>(
    []
  );
  const [selectedSuppliers, setSelectedSuppliers] = useState<string[]>([]);
  const [syncFilter, setSyncFilter] = useState<'all' | 'supply' | 'shopify'>(
    'all'
  );
  const [quantitySortDirection, setQuantitySortDirection] = useState<
    'asc' | 'desc'
  >('desc');
  const [page, setPage] = useState(1);
  const [supplierMenuOpen, setSupplierMenuOpen] = useState(false);
  const [typeMenuOpen, setTypeMenuOpen] = useState(false);
  const [menuMounted, setMenuMounted] = useState(false);
  const [menuPosition, setMenuPosition] = useState({ top: 0, left: 0 });
  const [typeMenuPosition, setTypeMenuPosition] = useState({ top: 0, left: 0 });
  const [syncingRowKey, setSyncingRowKey] = useState<string | null>(null);
  const [recentSyncedQty, setRecentSyncedQty] = useState<
    Record<string, number>
  >({});
  const [collapsedProducts, setCollapsedProducts] = useState<
    Record<string, boolean>
  >({});
  const [historyOpen, setHistoryOpen] = useState(false);
  const [historyLoading, setHistoryLoading] = useState(false);
  const [historyError, setHistoryError] = useState<string | null>(null);
  const [historyData, setHistoryData] = useState<ProductHistory | null>(null);
  const [historySubtitle, setHistorySubtitle] = useState<string | undefined>(
    undefined
  );
  const [proposeOpen, setProposeOpen] = useState(false);
  const [proposeDraft, setProposeDraft] =
    useState<ProposeToBukinistkaDraft | null>(null);
  const [proposeRow, setProposeRow] = useState<ProductTableRow | null>(null);
  const [proposeSubmitting, setProposeSubmitting] = useState(false);
  const [proposeError, setProposeError] = useState<string | null>(null);
  const [savingVatProductId, setSavingVatProductId] = useState<string | null>(
    null
  );
  const supplierTriggerRef = useRef<HTMLButtonElement | null>(null);
  const typeTriggerRef = useRef<HTMLButtonElement | null>(null);
  const supplierMenuRef = useRef<HTMLDivElement | null>(null);
  const typeMenuRef = useRef<HTMLDivElement | null>(null);

  const displayRows = useMemo<ProductTableRow[]>(() => {
    return rows.flatMap((row) => {
      const list: ProductTableRow[] = [];
      list.push({
        ...row,
        supplierId: null,
        supplierName: row.lastSyncedSupplierName.trim() || '—',
        quantityInStock: row.shopifyQuantityInStock,
        rowSource: 'shopify',
        rowKey: `${row.shopifyProductId}::shopify`,
        isVariantChild: false,
        variantName: '',
        shopifyVariantId: '',
      });

      for (const unsynced of row.unsyncedSuppliers) {
        list.push({
          ...row,
          supplierId: unsynced.supplierId,
          rowSource: 'supply',
          rowKey: `${row.shopifyProductId}::supply::${unsynced.supplierId}`,
          supplierName: unsynced.supplierName || '—',
          quantityInStock: unsynced.quantity,
          isVariantChild: false,
          variantName: '',
          shopifyVariantId: '',
        });
      }
      const expanded: ProductTableRow[] = [];
      for (const item of list) {
        const baseRow: ProductTableRow = {
          ...item,
          ...row,
          quantityInStock: item.quantityInStock,
          supplierId: item.supplierId,
          supplierName: item.supplierName,
          rowSource: item.rowSource,
          rowKey: item.rowKey,
          isVariantChild: false,
          variantName: '',
          shopifyVariantId: '',
        };
        expanded.push(baseRow);

        for (const variant of row.variants) {
          const name = variant.variantName.trim();
          if (!name || isDefaultVariantTitle(name)) continue;
          const variantImage = variant.imageUrl?.trim() || null;
          expanded.push({
            ...baseRow,
            isVariantChild: true,
            variantName: name,
            shopifyVariantId: variant.variantId,
            quantityInStock: variant.quantityInStock,
            shopifyQuantityInStock: variant.quantityInStock,
            mainImageUrl: variantImage || baseRow.mainImageUrl,
            rowKey: `${baseRow.rowKey}::variant::${variant.variantId || name}`,
          });
        }
      }

      return expanded;
    });
  }, [rows]);

  const supplierOptions = useMemo(() => {
    const names = displayRows
      .map((row) => row.supplierName)
      .filter((name) => name.trim().length > 0 && name !== '—');
    return Array.from(new Set(names)).sort((a, b) => a.localeCompare(b, 'be'));
  }, [displayRows]);

  const productTypeOptions = useMemo(() => {
    return Array.from(
      new Set(
        rows
          .map((row) => row.productType)
          .filter((type) => type.trim().length > 0)
      )
    ).sort((a, b) => a.localeCompare(b, 'be'));
  }, [rows]);

  const visibleRows = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();

    const filteredBySupplier =
      selectedSuppliers.length === 0
        ? displayRows
        : displayRows.filter((row) =>
            selectedSuppliers.includes(row.supplierName)
          );

    const filtered =
      q.length === 0
        ? filteredBySupplier
        : filteredBySupplier.filter(
            (row) =>
              row.productName.toLowerCase().includes(q) ||
              row.variantName.toLowerCase().includes(q)
          );

    const filteredByType =
      selectedProductTypes.length === 0
        ? filtered
        : filtered.filter((row) =>
            selectedProductTypes.includes(row.productType)
          );

    const filteredBySyncFlag =
      syncFilter === 'all'
        ? filteredByType
        : filteredByType.filter((row) =>
            syncFilter === 'supply'
              ? row.rowSource === 'supply'
              : row.rowSource === 'shopify'
          );

    const visibleByCollapse = filteredBySyncFlag.filter(
      (row) => !row.isVariantChild || !collapsedProducts[row.shopifyProductId]
    );

    const parentRows = visibleByCollapse.filter((row) => !row.isVariantChild);
    const childRowsByParentKey = new Map<string, ProductTableRow[]>();
    for (const row of visibleByCollapse) {
      if (!row.isVariantChild) continue;
      const parentKey = row.rowKey.split('::variant::')[0];
      const list = childRowsByParentKey.get(parentKey) ?? [];
      list.push(row);
      childRowsByParentKey.set(parentKey, list);
    }

    const sortedParents = [...parentRows].sort((a, b) =>
      quantitySortDirection === 'asc'
        ? a.quantityInStock - b.quantityInStock
        : b.quantityInStock - a.quantityInStock
    );

    const treeOrdered: ProductTableRow[] = [];
    for (const parent of sortedParents) {
      treeOrdered.push(parent);
      const children = childRowsByParentKey.get(parent.rowKey);
      if (children && children.length > 0) {
        treeOrdered.push(...children);
      }
    }

    return treeOrdered;
  }, [
    displayRows,
    selectedSuppliers,
    searchQuery,
    selectedProductTypes,
    syncFilter,
    quantitySortDirection,
    collapsedProducts,
  ]);

  const totalPages = Math.max(1, Math.ceil(visibleRows.length / pageSize));
  const pagedRows = useMemo(() => {
    const safePage = Math.min(page, totalPages);
    const start = (safePage - 1) * pageSize;
    return visibleRows.slice(start, start + pageSize);
  }, [visibleRows, page, totalPages]);

  useEffect(() => {
    setPage(1);
  }, [
    searchQuery,
    selectedSuppliers,
    selectedProductTypes,
    syncFilter,
    quantitySortDirection,
  ]);

  const toggleSupplierFilter = (supplier: string) => {
    setSelectedSuppliers((prev) =>
      prev.includes(supplier)
        ? prev.filter((item) => item !== supplier)
        : [...prev, supplier]
    );
  };

  const toggleTypeFilter = (type: string) => {
    setSelectedProductTypes((prev) =>
      prev.includes(type)
        ? prev.filter((item) => item !== type)
        : [...prev, type]
    );
  };

  const updateMenuPosition = () => {
    if (!supplierTriggerRef.current) return;
    const rect = supplierTriggerRef.current.getBoundingClientRect();
    const viewportPadding = 8;
    const menuWidth = 256; // w-64
    const estimatedMenuHeight = 280;

    const maxLeft = window.innerWidth - menuWidth - viewportPadding;
    const left = Math.max(viewportPadding, Math.min(rect.left, maxLeft));

    let top = rect.bottom + 8;
    if (top + estimatedMenuHeight > window.innerHeight - viewportPadding) {
      top = Math.max(viewportPadding, rect.top - estimatedMenuHeight - 8);
    }

    setMenuPosition({ top, left });
  };

  const updateTypeMenuPosition = () => {
    if (!typeTriggerRef.current) return;
    const rect = typeTriggerRef.current.getBoundingClientRect();
    const viewportPadding = 8;
    const menuWidth = 256; // w-64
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
    if (!supplierMenuOpen) return;
    updateMenuPosition();

    const onDocClick = (event: MouseEvent) => {
      const target = event.target as Node;
      const clickedMenu = supplierMenuRef.current?.contains(target);
      const clickedTrigger = supplierTriggerRef.current?.contains(target);
      if (!clickedMenu && !clickedTrigger) {
        setSupplierMenuOpen(false);
      }
    };
    const onViewportChange = () => updateMenuPosition();

    document.addEventListener('mousedown', onDocClick);
    window.addEventListener('resize', onViewportChange);
    window.addEventListener('scroll', onViewportChange, true);
    return () => {
      document.removeEventListener('mousedown', onDocClick);
      window.removeEventListener('resize', onViewportChange);
      window.removeEventListener('scroll', onViewportChange, true);
    };
  }, [supplierMenuOpen]);

  useEffect(() => {
    if (!typeMenuOpen) return;
    updateTypeMenuPosition();

    const onDocClick = (event: MouseEvent) => {
      const target = event.target as Node;
      const clickedMenu = typeMenuRef.current?.contains(target);
      const clickedTrigger = typeTriggerRef.current?.contains(target);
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
  }, [typeMenuOpen]);

  useEffect(() => {
    setTopbarPage({
      title: 'Прадукты',
      subtitle: loading
        ? 'Загрузка…'
        : `Усяго прадуктаў: ${rows.length}${
            selectedSuppliers.length > 0 ||
            searchQuery.trim() ||
            selectedProductTypes.length > 0 ||
            syncFilter !== 'all'
              ? ` · паказана: ${visibleRows.length}`
              : ''
          }`,
    });
    setTopbarButtons([]);
    return () => {
      setTopbarButtons([]);
      setTopbarPage(null);
    };
  }, [
    loading,
    rows.length,
    selectedSuppliers.length,
    selectedProductTypes.length,
    syncFilter,
    searchQuery,
    visibleRows.length,
    setTopbarButtons,
    setTopbarPage,
  ]);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);

    fetchProductsWithSuppliers()
      .then((data) => {
        if (!cancelled) setRows(data);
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

  const reloadProducts = async (
    expectedQtyByProductId?: Record<string, number>
  ) => {
    const data = await fetchProductsWithSuppliers(true);
    if (
      !expectedQtyByProductId ||
      Object.keys(expectedQtyByProductId).length === 0
    ) {
      setRows(data);
      return;
    }

    setRows(
      data.map((item) => {
        const expected = expectedQtyByProductId[item.shopifyProductId];
        if (typeof expected !== 'number') return item;
        // Shopify totalInventory can lag briefly after write; keep freshest known value in UI.
        if (item.shopifyQuantityInStock >= expected) return item;
        return {
          ...item,
          shopifyQuantityInStock: expected,
          quantityInStock:
            item.unsyncedSuppliers.length > 0 ? item.quantityInStock : expected,
        };
      })
    );
  };

  const handleSyncRow = async (row: ProductTableRow) => {
    if (row.rowSource !== 'supply' || !row.supplierId) return;
    setSyncingRowKey(row.rowKey);
    setError(null);
    setSuccess(null);
    try {
      const result = await syncUnsyncedProductRow(
        row.shopifyProductId,
        row.supplierId
      );
      const nextRecent = {
        ...recentSyncedQty,
        [row.shopifyProductId]: result.newAvailable,
      };
      setRecentSyncedQty(nextRecent);
      setRows((prev) =>
        prev.map((item) => {
          if (item.shopifyProductId !== row.shopifyProductId) return item;

          const remainingUnsynced = item.unsyncedSuppliers.filter(
            (s) => s.supplierId !== row.supplierId
          );
          const remainingUnsyncedQty = remainingUnsynced.reduce(
            (sum, s) => sum + s.quantity,
            0
          );

          return {
            ...item,
            unsyncedSuppliers: remainingUnsynced,
            hasSupplyQuantityOverride: remainingUnsynced.length > 0,
            quantityInStock:
              remainingUnsynced.length > 0
                ? remainingUnsyncedQty
                : result.newAvailable,
            shopifyQuantityInStock: result.newAvailable,
            lastSyncedSupplierName:
              row.supplierName || item.lastSyncedSupplierName,
          };
        })
      );
      setSuccess(
        `Сінхранізавана: +${result.syncedQuantity}, было ${result.previousAvailable}, стала ${result.newAvailable}.`
      );
      await reloadProducts(nextRecent);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Памылка сінхранізацыі');
    } finally {
      setSyncingRowKey(null);
    }
  };

  const handleVatRateChange = async (
    row: ProductTableRow,
    nextRate: 5 | 23
  ) => {
    if (row.isVariantChild) return;
    if (row.vatRatePercent === nextRate) return;
    setSavingVatProductId(row.shopifyProductId);
    setError(null);
    setSuccess(null);
    try {
      const saved = await updateProductVatRate({
        shopifyProductId: row.shopifyProductId,
        vatRatePercent: nextRate,
      });
      setRows((prev) =>
        prev.map((item) =>
          item.shopifyProductId === row.shopifyProductId
            ? { ...item, vatRatePercent: saved }
            : item
        )
      );
      setSuccess(`VAT для «${row.productName}» абноўлены: ${saved}%.`);
    } catch (err: unknown) {
      setError(
        err instanceof Error ? err.message : 'Не ўдалося захаваць стаўку VAT'
      );
    } finally {
      setSavingVatProductId(null);
    }
  };

  const toggleCollapsed = (productId: string) => {
    setCollapsedProducts((prev) => ({
      ...prev,
      [productId]: !prev[productId],
    }));
  };

  const closeHistory = () => {
    setHistoryOpen(false);
    setHistoryError(null);
    setHistoryData(null);
    setHistorySubtitle(undefined);
  };

  const openHistory = async (row: ProductTableRow) => {
    const isVariantScope = row.isVariantChild;
    const target: ProductHistoryTarget = {
      shopifyProductId: row.shopifyProductId,
      shopifyVariantId:
        isVariantScope && row.shopifyVariantId.trim()
          ? row.shopifyVariantId
          : undefined,
      variantTitle:
        isVariantScope && row.variantName.trim()
          ? row.variantName.trim()
          : undefined,
      supplierId:
        row.rowSource === 'supply' && row.supplierId
          ? row.supplierId
          : undefined,
    };
    const subtitleParts: string[] = [];
    if (row.isVariantChild && row.variantName.trim()) {
      subtitleParts.push(row.variantName.trim());
    }
    if (
      target.supplierId &&
      row.supplierName.trim() &&
      row.supplierName !== '—'
    ) {
      subtitleParts.push(row.supplierName.trim());
    }

    setHistoryOpen(true);
    setHistoryLoading(true);
    setHistoryError(null);
    setHistoryData(null);
    setHistorySubtitle(
      subtitleParts.length > 0 ? subtitleParts.join(' · ') : undefined
    );

    try {
      const history = await fetchProductHistory(target.shopifyProductId, {
        shopifyVariantId: target.shopifyVariantId,
        variantTitle: target.variantTitle,
        supplierId: target.supplierId,
      });
      setHistoryData(history);
    } catch (err: unknown) {
      setHistoryError(
        err instanceof Error ? err.message : 'Памылка загрузкі гісторыі'
      );
    } finally {
      setHistoryLoading(false);
    }
  };

  const closePropose = () => {
    if (proposeSubmitting) return;
    setProposeOpen(false);
    setProposeDraft(null);
    setProposeRow(null);
    setProposeError(null);
  };

  const resolveProposeVariantId = (row: ProductTableRow): string => {
    const explicit = row.shopifyVariantId.trim();
    if (explicit) return explicit;
    // Parent row hides Default Title variants — still send Shopify's primary variant.
    const first = row.variants
      .find((v) => v.variantId.trim())
      ?.variantId.trim();
    return first || '';
  };

  const openPropose = async (row: ProductTableRow) => {
    if (row.quantityInStock <= 0) return;
    const productLabel = row.isVariantChild
      ? `${row.productName} · ${row.variantName}`
      : row.productName;
    const variantId = resolveProposeVariantId(row);
    setProposeRow({ ...row, shopifyVariantId: variantId });
    setProposeDraft({
      productLabel,
      quantity: row.quantityInStock,
      grossUnitCost: defaultGrossUnitCost(row),
    });
    setProposeError(null);
    setProposeOpen(true);
    try {
      const eligibility = await fetchKirmaProposeEligibility(
        row.shopifyProductId,
        variantId || undefined
      );
      if (!eligibility.canPropose) {
        // Soft warning only — still allow sending another offer.
        setProposeError(
          eligibility.blockReason ||
            'Папярэдняя прапанова яшчэ актыўная; можна даслаць яшчэ адну.'
        );
      }
    } catch {
      // Eligibility check is advisory; do not block propose.
    }
  };

  const submitPropose = async (
    quantity: number,
    grossUnitCost: number,
    syncOnSale: boolean
  ) => {
    if (!proposeRow) return;
    setProposeSubmitting(true);
    setProposeError(null);
    try {
      await createKirmaBukinistkaOffer({
        shopifyProductId: proposeRow.shopifyProductId,
        shopifyVariantId: proposeRow.shopifyVariantId || undefined,
        productName: proposeRow.isVariantChild
          ? `${proposeRow.productName} · ${proposeRow.variantName}`
          : proposeRow.productName,
        productAuthor: proposeRow.productAuthor,
        mainImageUrl: proposeRow.mainImageUrl,
        productAdminUrl: proposeRow.productAdminUrl,
        supplierName:
          proposeRow.supplierName.trim() && proposeRow.supplierName !== '—'
            ? proposeRow.supplierName.trim()
            : null,
        quantity,
        grossUnitCost,
        syncOnSale,
      });
      setProposeOpen(false);
      setProposeDraft(null);
      setProposeRow(null);
      setSuccess('Прапанова дасланая ў Букіністыку.');
    } catch (err: unknown) {
      setProposeError(
        err instanceof Error ? err.message : 'Не ўдалося даслаць прапанову.'
      );
    } finally {
      setProposeSubmitting(false);
    }
  };

  if (loading) {
    return <LoadingSpinner label="Загрузка прадуктаў..." />;
  }

  return (
    <div className="mx-auto w-full max-w-6xl space-y-6">
      {error && (
        <div className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
          {error}
        </div>
      )}
      {success && (
        <div className="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800">
          {success}
        </div>
      )}

      <div className="overflow-hidden rounded-xl border border-gray-200 bg-white shadow-sm">
        <div className="border-b border-gray-100 bg-gray-50/50 px-6 py-4">
          <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wide text-gray-500">
            Пошук па назве
          </label>
          <div className="flex flex-wrap items-center gap-3">
            <div className="flex w-full max-w-xl items-center gap-2 rounded-xl border border-gray-200 bg-white px-3 py-2.5 shadow-sm focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/20">
              <FiSearch className="size-4 shrink-0 text-gray-400" aria-hidden />
              <input
                type="text"
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.currentTarget.value)}
                placeholder="Увядзіце назву прадукту..."
                className="w-full border-0 bg-transparent text-sm text-gray-900 placeholder:text-gray-400 focus:outline-none"
              />
              {searchQuery.trim() && (
                <button
                  type="button"
                  onClick={() => setSearchQuery('')}
                  className="inline-flex size-6 items-center justify-center rounded-md text-gray-400 transition hover:bg-gray-100 hover:text-gray-600"
                  aria-label="Ачысціць пошук"
                >
                  <FiX className="size-4" />
                </button>
              )}
            </div>
            <div className="inline-flex items-center gap-1 rounded-xl border border-gray-200 bg-white px-3 py-2 text-sm text-gray-700 shadow-sm">
              <span className="font-medium">Тып</span>
              <button
                type="button"
                ref={typeTriggerRef}
                className="inline-flex items-center rounded p-0.5 text-gray-500 transition hover:bg-gray-100 hover:text-gray-700"
                aria-label="Фільтр па тыпе прадукту"
                onClick={() => setTypeMenuOpen((prev) => !prev)}
              >
                <span aria-hidden>{typeMenuOpen ? '▴' : '▾'}</span>
              </button>
            </div>
            <label className="inline-flex items-center gap-2 rounded-xl border border-gray-200 bg-white px-3 py-2 text-sm text-gray-700 shadow-sm">
              <span className="font-medium">Крыніца колькасці</span>
              <select
                value={syncFilter}
                onChange={(e) =>
                  setSyncFilter(
                    e.currentTarget.value as 'all' | 'supply' | 'shopify'
                  )
                }
                className="rounded-md border border-gray-200 bg-white px-2 py-1 text-sm text-gray-700 focus-visible:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/20"
              >
                <option value="all">Усе</option>
                <option value="shopify">Толькі Shopify</option>
                <option value="supply">Толькі не сінхранізаваныя</option>
              </select>
            </label>
            <div
              className="inline-flex items-center gap-2 rounded-xl border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-800"
              title="Падсветка радка азначае: колькасць узята з пастаўкі, бо сінхранізацыя з Shopify адключаная."
            >
              <span className="inline-block size-2 rounded-full bg-amber-500" />
              Радкі з пастаўкі без Shopify sync
            </div>
            <div
              className="inline-flex items-center gap-2 rounded-xl border border-violet-200 bg-violet-50 px-3 py-2 text-xs text-violet-800"
              title="Падсветка радка азначае: пастаўшчыку аплочана больш, чым прадана."
            >
              <span className="inline-block size-2 rounded-full bg-violet-500" />
              Пераплочаныя тавары
            </div>
          </div>
        </div>
        {visibleRows.length === 0 ? (
          <div className="px-6 py-16 text-center">
            <p className="text-sm font-medium text-gray-900">
              {rows.length === 0
                ? 'Прадуктаў пакуль няма'
                : 'Нічога не знойдзена'}
            </p>
            <p className="mt-1 text-sm text-gray-500">
              {rows.length === 0
                ? 'Калі ў Shopify з’явяцца прадукты, яны будуць паказаны тут.'
                : 'Змяніце пошук, тып або фільтр пастаўшчыкоў, каб убачыць іншыя прадукты.'}
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="min-w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-gray-200 bg-gray-50/90 text-xs font-semibold uppercase tracking-wide text-gray-500 backdrop-blur-sm">
                  <th className="whitespace-nowrap px-6 py-3.5">Назва</th>
                  <th className="whitespace-nowrap px-6 py-3.5 text-right">
                    <button
                      type="button"
                      className="inline-flex items-center gap-1 rounded text-xs font-semibold uppercase tracking-wide text-gray-500 transition hover:text-gray-700"
                      onClick={() =>
                        setQuantitySortDirection((prev) =>
                          prev === 'asc' ? 'desc' : 'asc'
                        )
                      }
                      aria-label="Сартаваць па колькасці ў наяўнасці"
                    >
                      У наяўнасці
                      <span aria-hidden>
                        {quantitySortDirection === 'asc' ? '↑' : '↓'}
                      </span>
                    </button>
                  </th>
                  <th className="whitespace-nowrap px-6 py-3.5 text-right">
                    У Shopify
                  </th>
                  <th className="whitespace-nowrap px-6 py-3.5 text-right">
                    VAT %
                  </th>
                  <th className="whitespace-nowrap px-6 py-3.5">
                    <div className="inline-flex items-center gap-1">
                      <span>Пастаўшчыкі</span>
                      <button
                        type="button"
                        ref={supplierTriggerRef}
                        className="inline-flex items-center rounded p-0.5 text-gray-500 transition hover:bg-gray-100 hover:text-gray-700"
                        aria-label="Фільтр пастаўшчыкоў"
                        onClick={() => setSupplierMenuOpen((prev) => !prev)}
                      >
                        <span aria-hidden>{supplierMenuOpen ? '▴' : '▾'}</span>
                      </button>
                    </div>
                  </th>
                  <th className="whitespace-nowrap px-6 py-3.5 text-right">
                    Дзеянне
                  </th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-100 bg-white">
                {pagedRows.map((row) => {
                  const overpaidQty = getRowOverpaidQuantity(
                    row.overpaidLines ?? [],
                    {
                      shopifyProductId: row.shopifyProductId,
                      shopifyVariantId: row.shopifyVariantId,
                      variantName: row.variantName,
                      supplierId: row.supplierId,
                      isVariantChild: row.isVariantChild,
                      rowSource: row.rowSource,
                    }
                  );
                  const isOverpaid = overpaidQty > 0;
                  const isSupplyOverride =
                    row.rowSource === 'supply' && row.hasSupplyQuantityOverride;

                  return (
                    <tr
                      key={row.rowKey}
                      className={`transition hover:bg-gray-50/80 ${
                        isOverpaid
                          ? 'bg-violet-50/80'
                          : isSupplyOverride
                            ? 'bg-amber-50/70'
                            : row.isVariantChild
                              ? 'bg-gray-50/40'
                              : ''
                      }`}
                    >
                      <td
                        className={`py-3.5 font-medium text-gray-900 ${row.isVariantChild ? 'pl-12 pr-6' : 'px-6'}`}
                      >
                        <div
                          className={`flex items-start gap-3 ${row.isVariantChild ? 'ml-5' : ''}`}
                        >
                          {!row.isVariantChild &&
                            row.variants.some((variant) => {
                              const name = variant.variantName.trim();
                              return (
                                name.length > 0 && !isDefaultVariantTitle(name)
                              );
                            }) && (
                              <button
                                type="button"
                                onClick={() =>
                                  toggleCollapsed(row.shopifyProductId)
                                }
                                className="mt-0.5 inline-flex size-5 items-center justify-center rounded border border-gray-200 bg-white text-xs text-gray-600 hover:bg-gray-50"
                                aria-label={
                                  collapsedProducts[row.shopifyProductId]
                                    ? 'Разгарнуць варыянты'
                                    : 'Згарнуць варыянты'
                                }
                                title={
                                  collapsedProducts[row.shopifyProductId]
                                    ? 'Разгарнуць варыянты'
                                    : 'Згарнуць варыянты'
                                }
                              >
                                <span aria-hidden>
                                  {collapsedProducts[row.shopifyProductId]
                                    ? '▸'
                                    : '▾'}
                                </span>
                              </button>
                            )}
                          {row.isVariantChild && (
                            <span
                              className="mt-0.5 inline-flex items-center gap-1 text-gray-400"
                              aria-hidden
                            >
                              <span className="h-5 w-px bg-gray-300" />
                              <span className="w-5 border-t border-gray-300" />
                            </span>
                          )}
                          {row.mainImageUrl ? (
                            <a
                              href={row.mainImageUrl}
                              target="_blank"
                              rel="noopener noreferrer"
                              className="inline-flex rounded-md focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/40"
                              aria-label={`Адкрыць арыгінал выявы: ${row.productName}`}
                            >
                              <img
                                src={row.mainImageUrl}
                                alt={row.productName}
                                className="size-8 rounded-md border border-gray-200 object-cover"
                                loading="lazy"
                              />
                            </a>
                          ) : (
                            <div className="size-8 rounded-md border border-gray-200 bg-gray-100" />
                          )}
                          <div className="flex min-w-0 flex-1 items-start gap-2">
                            <div className="min-w-0 space-y-1">
                              {row.productAdminUrl ? (
                                <a
                                  href={row.productAdminUrl}
                                  target="_blank"
                                  rel="noopener noreferrer"
                                  className="inline-flex items-center gap-1 hover:underline"
                                >
                                  {row.isVariantChild
                                    ? row.variantName
                                    : row.productName}
                                  <FiExternalLink
                                    className="size-3.5 shrink-0 text-gray-500"
                                    aria-hidden
                                  />
                                </a>
                              ) : (
                                <span>
                                  {row.isVariantChild
                                    ? row.variantName
                                    : row.productName}
                                </span>
                              )}
                              {isOverpaid && (
                                <span className="inline-flex rounded-full bg-violet-100 px-2 py-0.5 text-[11px] font-medium text-violet-800 ring-1 ring-inset ring-violet-500/25">
                                  пераплата {overpaidQty}
                                </span>
                              )}
                            </div>
                            <button
                              type="button"
                              onClick={() => {
                                void openHistory(row);
                              }}
                              className="inline-flex size-7 shrink-0 items-center justify-center rounded-lg border border-gray-200 bg-white text-gray-500 transition hover:border-primary/30 hover:bg-primary/5 hover:text-primary"
                              aria-label={`Гісторыя: ${row.isVariantChild ? row.variantName : row.productName}`}
                              title="Гісторыя прадукту"
                            >
                              <FiClock className="size-3.5" aria-hidden />
                            </button>
                          </div>
                        </div>
                      </td>
                      <td className="whitespace-nowrap px-6 py-3.5 text-right tabular-nums">
                        <div className="inline-flex items-center gap-2">
                          {row.rowSource === 'supply' &&
                            row.hasSupplyQuantityOverride && (
                              <span className="inline-flex rounded-full bg-amber-100 px-2 py-0.5 text-[11px] font-medium text-amber-800 ring-1 ring-inset ring-amber-500/30">
                                з пастаўкі
                              </span>
                            )}
                          {row.quantityInStock <= 0 ? (
                            <span className="inline-flex rounded-full bg-red-50 px-2.5 py-0.5 text-xs font-medium text-red-700 ring-1 ring-inset ring-red-600/20">
                              0
                            </span>
                          ) : (
                            <span className="text-gray-700">
                              {row.quantityInStock}
                            </span>
                          )}
                        </div>
                      </td>
                      <td className="whitespace-nowrap px-6 py-3.5 text-right tabular-nums text-gray-700">
                        {row.shopifyQuantityInStock}
                      </td>
                      <td className="whitespace-nowrap px-6 py-3.5 text-right">
                        {row.isVariantChild ? (
                          <span className="text-gray-400">—</span>
                        ) : (
                          <select
                            value={row.vatRatePercent === 5 ? 5 : 23}
                            disabled={
                              savingVatProductId === row.shopifyProductId
                            }
                            onChange={(e) => {
                              const value =
                                Number(e.target.value) === 5 ? 5 : 23;
                              void handleVatRateChange(row, value);
                            }}
                            className="rounded-md border border-gray-200 bg-white px-2 py-1 text-sm text-gray-700 tabular-nums focus-visible:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/20 disabled:opacity-50"
                            aria-label={`Стаўка VAT для ${row.productName}`}
                            title="Стаўка VAT прадукту"
                          >
                            <option value={5}>5%</option>
                            <option value={23}>23%</option>
                          </select>
                        )}
                      </td>
                      <td className="px-6 py-3.5 text-gray-700">
                        {row.supplierName}
                      </td>
                      <td className="whitespace-nowrap px-6 py-3.5 text-right">
                        <div className="inline-flex flex-wrap items-center justify-end gap-2">
                          <button
                            type="button"
                            onClick={() => {
                              void openPropose(row);
                            }}
                            disabled={row.quantityInStock <= 0}
                            className="inline-flex size-8 items-center justify-center rounded-lg border border-gray-200 bg-white text-gray-700 transition hover:border-primary/30 hover:bg-primary/5 hover:text-primary disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:border-gray-200 disabled:hover:bg-white disabled:hover:text-gray-700"
                            aria-label="Прапанаваць у Букіністыку"
                            title="Прапанаваць у Букіністыку"
                          >
                            <FiSend className="size-3.5" aria-hidden />
                          </button>
                          <button
                            type="button"
                            onClick={() => {
                              void openHistory(row);
                            }}
                            className="inline-flex size-8 items-center justify-center rounded-lg border border-gray-200 bg-white text-gray-700 transition hover:border-primary/30 hover:bg-primary/5 hover:text-primary"
                            aria-label={`Гісторыя: ${row.isVariantChild ? row.variantName : row.productName}`}
                            title="Гісторыя прадукту"
                          >
                            <FiClock className="size-3.5" aria-hidden />
                          </button>
                          {row.rowSource === 'supply' && row.supplierId ? (
                            <button
                              type="button"
                              onClick={() => handleSyncRow(row)}
                              disabled={syncingRowKey === row.rowKey}
                              className="inline-flex items-center gap-2 rounded-lg border border-primary/30 bg-primary/5 px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-primary/10 disabled:opacity-50"
                            >
                              {syncingRowKey === row.rowKey && (
                                <span className="size-3.5 animate-spin rounded-full border-2 border-primary/30 border-t-primary" />
                              )}
                              Сінхранізаваць
                            </button>
                          ) : null}
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {visibleRows.length > 0 && (
          <div className="flex items-center justify-between border-t border-gray-100 px-6 py-3">
            <p className="text-sm text-gray-500">
              Старонка {Math.min(page, totalPages)} з {totalPages}
            </p>
            <div className="flex items-center gap-2">
              <button
                type="button"
                className="rounded-lg border border-gray-200 bg-white px-3 py-1.5 text-sm text-gray-700 transition hover:bg-gray-50 disabled:opacity-50"
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                disabled={page <= 1}
              >
                Назад
              </button>
              <button
                type="button"
                className="rounded-lg border border-gray-200 bg-white px-3 py-1.5 text-sm text-gray-700 transition hover:bg-gray-50 disabled:opacity-50"
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                disabled={page >= totalPages}
              >
                Далей
              </button>
            </div>
          </div>
        )}
      </div>
      {menuMounted &&
        supplierMenuOpen &&
        createPortal(
          <div
            ref={supplierMenuRef}
            className="fixed z-[70] w-64 rounded-lg border border-gray-200 bg-white p-3 shadow-lg"
            style={{
              top: `${menuPosition.top}px`,
              left: `${menuPosition.left}px`,
            }}
          >
            <p className="mb-2 text-xs font-semibold uppercase tracking-wide text-gray-500">
              Фільтр пастаўшчыкоў
            </p>
            <div className="max-h-56 space-y-2 overflow-auto pr-1">
              {supplierOptions.length === 0 ? (
                <p className="text-xs text-gray-500">Няма пастаўшчыкоў</p>
              ) : (
                supplierOptions.map((supplier) => (
                  <label
                    key={supplier}
                    className="flex items-center gap-2 text-sm font-normal normal-case text-gray-700"
                  >
                    <input
                      type="checkbox"
                      className="size-4 rounded border-gray-300 accent-primary focus:ring-primary"
                      checked={selectedSuppliers.includes(supplier)}
                      onChange={() => toggleSupplierFilter(supplier)}
                    />
                    <span className="truncate" title={supplier}>
                      {supplier}
                    </span>
                  </label>
                ))
              )}
            </div>
          </div>,
          document.body
        )}
      {menuMounted &&
        typeMenuOpen &&
        createPortal(
          <div
            ref={typeMenuRef}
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
              {productTypeOptions.length === 0 ? (
                <p className="text-xs text-gray-500">Няма тыпаў</p>
              ) : (
                productTypeOptions.map((type) => (
                  <label
                    key={type}
                    className="flex items-center gap-2 text-sm font-normal normal-case text-gray-700"
                  >
                    <input
                      type="checkbox"
                      className="size-4 rounded border-gray-300 accent-primary focus:ring-primary"
                      checked={selectedProductTypes.includes(type)}
                      onChange={() => toggleTypeFilter(type)}
                    />
                    <span className="truncate" title={type}>
                      {type}
                    </span>
                  </label>
                ))
              )}
            </div>
          </div>,
          document.body
        )}
      <ProductHistoryModal
        open={historyOpen}
        loading={historyLoading}
        error={historyError}
        history={historyData}
        subtitle={historySubtitle}
        onClose={closeHistory}
      />
      <ProposeToBukinistkaModal
        open={proposeOpen}
        draft={proposeDraft}
        submitting={proposeSubmitting}
        error={proposeError}
        onClose={closePropose}
        onSubmit={(quantity, grossUnitCost, syncOnSale) => {
          void submitPropose(quantity, grossUnitCost, syncOnSale);
        }}
      />
    </div>
  );
}
