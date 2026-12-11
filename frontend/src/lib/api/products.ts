import {
  apiCredentials,
  getApiBaseUrl,
  readErrorMessage,
} from '@/lib/api/common';
import type { ProductWithSuppliers } from '@/types/product';
import type {
  ProductHistory,
  ProductHistoryQuery,
} from '@/types/product-history';

function readString(v: unknown): string {
  return typeof v === 'string' ? v : '';
}

function readInt(v: unknown): number {
  if (typeof v === 'number' && Number.isFinite(v)) return v;
  if (typeof v === 'string' && v.trim() !== '') {
    const n = Number(v);
    return Number.isFinite(n) ? n : 0;
  }
  return 0;
}

function readNumber(v: unknown): number {
  if (typeof v === 'number' && Number.isFinite(v)) return v;
  if (typeof v === 'string' && v.trim() !== '') {
    const n = Number(v);
    return Number.isFinite(n) ? n : 0;
  }
  return 0;
}

export async function fetchProductsWithSuppliers(
  forceFresh = false
): Promise<ProductWithSuppliers[]> {
  const suffix = forceFresh ? `?_=${Date.now()}` : '';
  const res = await fetch(`${getApiBaseUrl()}/Products${suffix}`, {
    method: 'GET',
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося загрузіць прадукты');
    throw new Error(msg);
  }

  const data = (await res.json()) as unknown;
  if (!Array.isArray(data)) {
    throw new Error('Некарэктны адказ сервера');
  }

  return data.map((row) => mapProductWithSuppliersRow(row));
}

export type ProductCatalogPage = {
  items: ProductWithSuppliers[];
  hasNextPage: boolean;
  endCursor: string | null;
  productCreateAdminUrl: string;
  productTypes: string[];
};

export async function fetchProductsCatalogPage(options: {
  search?: string;
  types?: string[];
  after?: string | null;
  pageSize?: number;
  includeTypes?: boolean;
}): Promise<ProductCatalogPage> {
  const params = new URLSearchParams();
  const search = options.search?.trim();
  if (search) params.set('search', search);
  if (options.types && options.types.length > 0) {
    params.set('types', options.types.join(','));
  }
  if (options.after?.trim()) params.set('after', options.after.trim());
  if (options.pageSize && options.pageSize > 0) {
    params.set('pageSize', String(options.pageSize));
  }
  if (options.includeTypes) params.set('includeTypes', 'true');

  const suffix = params.toString() ? `?${params.toString()}` : '';
  const res = await fetch(`${getApiBaseUrl()}/Products/catalog${suffix}`, {
    method: 'GET',
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося загрузіць прадукты');
    throw new Error(msg);
  }

  const data = (await res.json()) as Record<string, unknown>;
  const itemsRaw = data.items ?? data.Items;
  const items = Array.isArray(itemsRaw)
    ? itemsRaw.map((row) => mapProductWithSuppliersRow(row))
    : [];
  const typesRaw = data.productTypes ?? data.ProductTypes;
  const productTypes = Array.isArray(typesRaw)
    ? typesRaw.filter(
        (t): t is string => typeof t === 'string' && t.trim().length > 0
      )
    : [];

  return {
    items,
    hasNextPage: Boolean(data.hasNextPage ?? data.HasNextPage),
    endCursor:
      typeof (data.endCursor ?? data.EndCursor) === 'string'
        ? String(data.endCursor ?? data.EndCursor)
        : null,
    productCreateAdminUrl: readString(
      data.productCreateAdminUrl ?? data.ProductCreateAdminUrl
    ),
    productTypes,
  };
}

function mapProductWithSuppliersRow(row: unknown): ProductWithSuppliers {
  const r = row as Record<string, unknown>;
  const suppliersRaw = r.suppliers ?? r.Suppliers;
  const suppliers = Array.isArray(suppliersRaw)
    ? suppliersRaw.filter(
        (s): s is string => typeof s === 'string' && s.trim().length > 0
      )
    : [];
  const supplierPricesRaw = r.supplierPrices ?? r.SupplierPrices;
  const supplierPrices = Array.isArray(supplierPricesRaw)
    ? supplierPricesRaw.map((item) => {
        const p = item as Record<string, unknown>;
        return {
          supplierId: readInt(p.supplierId ?? p.SupplierId),
          supplierName: readString(p.supplierName ?? p.SupplierName),
          supplierPrice: readNumber(p.supplierPrice ?? p.SupplierPrice),
          salePrice: readNumber(p.salePrice ?? p.SalePrice),
        };
      })
    : [];
  const unsyncedSuppliersRaw = r.unsyncedSuppliers ?? r.UnsyncedSuppliers;
  const unsyncedSuppliers = Array.isArray(unsyncedSuppliersRaw)
    ? unsyncedSuppliersRaw.map((item) => {
        const s = item as Record<string, unknown>;
        return {
          supplierId: readInt(s.supplierId ?? s.SupplierId),
          supplierName: readString(s.supplierName ?? s.SupplierName),
          quantity: readInt(s.quantity ?? s.Quantity),
        };
      })
    : [];
  const variantsRaw = r.variants ?? r.Variants;
  const variants = Array.isArray(variantsRaw)
    ? variantsRaw.map((item) => {
        const v = item as Record<string, unknown>;
        return {
          variantId: readString(v.variantId ?? v.VariantId),
          variantName: readString(v.variantName ?? v.VariantName),
          quantityInStock: readInt(v.quantityInStock ?? v.QuantityInStock),
          imageUrl: readString(v.imageUrl ?? v.ImageUrl) || null,
        };
      })
    : [];

  const overpaidLinesRaw = r.overpaidLines ?? r.OverpaidLines;
  const overpaidLines = Array.isArray(overpaidLinesRaw)
    ? overpaidLinesRaw.map((item) => {
        const o = item as Record<string, unknown>;
        return {
          supplierId: readInt(o.supplierId ?? o.SupplierId),
          supplierName: readString(o.supplierName ?? o.SupplierName),
          shopifyProductId: readString(
            o.shopifyProductId ?? o.ShopifyProductId
          ),
          shopifyVariantId: readString(
            o.shopifyVariantId ?? o.ShopifyVariantId
          ),
          shopifyVariantTitle: readString(
            o.shopifyVariantTitle ?? o.ShopifyVariantTitle
          ),
          overpaidQuantity: readInt(o.overpaidQuantity ?? o.OverpaidQuantity),
        };
      })
    : [];

  const vatRateRaw = readNumber(r.vatRatePercent ?? r.VatRatePercent);
  const vatRatePercent = vatRateRaw === 5 ? 5 : 23;

  return {
    shopifyProductId: readString(r.shopifyProductId ?? r.ShopifyProductId),
    productName: readString(r.productName ?? r.ProductName) || '—',
    productAuthor: readString(r.productAuthor ?? r.ProductAuthor),
    productType: readString(r.productType ?? r.ProductType),
    productAdminUrl: readString(r.productAdminUrl ?? r.ProductAdminUrl),
    mainImageUrl: readString(r.mainImageUrl ?? r.MainImageUrl) || null,
    quantityInStock: readInt(r.quantityInStock ?? r.QuantityInStock),
    shopifyQuantityInStock: readInt(
      r.shopifyQuantityInStock ?? r.ShopifyQuantityInStock
    ),
    shopifySalePrice: readNumber(r.shopifySalePrice ?? r.ShopifySalePrice),
    hasSupplyQuantityOverride: Boolean(
      r.hasSupplyQuantityOverride ?? r.HasSupplyQuantityOverride ?? false
    ),
    lastSyncedSupplierName: readString(
      r.lastSyncedSupplierName ?? r.LastSyncedSupplierName
    ),
    suppliers,
    unsyncedSuppliers,
    variants,
    supplierPrices,
    overpaidLines,
    vatRatePercent,
  };
}

export async function updateProductVatRate(payload: {
  shopifyProductId: string;
  vatRatePercent: 5 | 23;
}): Promise<number> {
  const res = await fetch(
    `${getApiBaseUrl()}/Products/${encodeURIComponent(payload.shopifyProductId)}/vat-rate`,
    {
      method: 'PATCH',
      headers: { 'Content-Type': 'application/json' },
      credentials: apiCredentials,
      body: JSON.stringify({ vatRatePercent: payload.vatRatePercent }),
    }
  );
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося захаваць стаўку VAT');
    throw new Error(msg);
  }
  const data = (await res.json()) as Record<string, unknown>;
  const rate = readNumber(data.vatRatePercent ?? data.VatRatePercent);
  return rate === 5 ? 5 : 23;
}

function readNullableInt(v: unknown): number | null {
  if (v == null) return null;
  const n = readInt(v);
  return Number.isFinite(n) ? n : null;
}

export async function fetchProductHistory(
  shopifyProductId: string,
  query: ProductHistoryQuery = {}
): Promise<ProductHistory> {
  const params = new URLSearchParams();
  if (query.shopifyVariantId?.trim()) {
    params.set('shopifyVariantId', query.shopifyVariantId.trim());
  }
  if (query.supplierId != null && query.supplierId > 0) {
    params.set('supplierId', String(query.supplierId));
  }
  if (query.variantTitle?.trim()) {
    params.set('variantTitle', query.variantTitle.trim());
  }
  const suffix = params.toString() ? `?${params.toString()}` : '';
  const encodedId = encodeURIComponent(shopifyProductId);
  const res = await fetch(
    `${getApiBaseUrl()}/Products/${encodedId}/history${suffix}`,
    {
      method: 'GET',
      credentials: apiCredentials,
      cache: 'no-store',
    }
  );
  if (!res.ok) {
    const msg = await readErrorMessage(
      res,
      'Не ўдалося загрузіць гісторыю прадукту'
    );
    throw new Error(msg);
  }

  const data = (await res.json()) as Record<string, unknown>;
  const suppliesRaw = data.supplies ?? data.Supplies;
  const salesRaw = data.sales ?? data.Sales;
  const paymentsRaw = data.payments ?? data.Payments;
  const bukinistkaOffersRaw = data.bukinistkaOffers ?? data.BukinistkaOffers;
  const consignmentTransfersRaw =
    data.consignmentTransfers ?? data.ConsignmentTransfers;

  const supplies = Array.isArray(suppliesRaw)
    ? suppliesRaw.map((item) => {
        const s = item as Record<string, unknown>;
        return {
          date: readString(s.date ?? s.Date),
          supplyId: readInt(s.supplyId ?? s.SupplyId),
          supplierId: readInt(s.supplierId ?? s.SupplierId),
          supplierName: readString(s.supplierName ?? s.SupplierName),
          shopifyVariantId: readString(
            s.shopifyVariantId ?? s.ShopifyVariantId
          ),
          variantTitle: readString(s.variantTitle ?? s.VariantTitle),
          quantity: readInt(s.quantity ?? s.Quantity),
        };
      })
    : [];

  const sales = Array.isArray(salesRaw)
    ? salesRaw.map((item) => {
        const s = item as Record<string, unknown>;
        return {
          dateUtc: readString(s.dateUtc ?? s.DateUtc),
          source: readString(s.source ?? s.Source),
          orderNumber: readString(s.orderNumber ?? s.OrderNumber),
          reportId: readNullableInt(s.reportId ?? s.ReportId),
          shopifyVariantId: readString(
            s.shopifyVariantId ?? s.ShopifyVariantId
          ),
          variantTitle: readString(s.variantTitle ?? s.VariantTitle),
          quantity: readInt(s.quantity ?? s.Quantity),
        };
      })
    : [];

  const payments = Array.isArray(paymentsRaw)
    ? paymentsRaw.map((item) => {
        const p = item as Record<string, unknown>;
        return {
          dateUtc: readString(p.dateUtc ?? p.DateUtc),
          expenseId: readInt(p.expenseId ?? p.ExpenseId),
          reportId: readInt(p.reportId ?? p.ReportId),
          supplierId: readNullableInt(p.supplierId ?? p.SupplierId),
          supplierName: readString(p.supplierName ?? p.SupplierName),
          invoiceNumber: readString(p.invoiceNumber ?? p.InvoiceNumber),
          shopifyVariantId: readString(
            p.shopifyVariantId ?? p.ShopifyVariantId
          ),
          variantTitle: readString(p.variantTitle ?? p.VariantTitle),
          quantity: readInt(p.quantity ?? p.Quantity),
        };
      })
    : [];

  const bukinistkaOffers = Array.isArray(bukinistkaOffersRaw)
    ? bukinistkaOffersRaw.map((item) => {
        const o = item as Record<string, unknown>;
        return {
          dateUtc: readString(o.dateUtc ?? o.DateUtc),
          offerId: readInt(o.offerId ?? o.OfferId),
          shopifyVariantId: readString(
            o.shopifyVariantId ?? o.ShopifyVariantId
          ),
          variantTitle: readString(o.variantTitle ?? o.VariantTitle),
          quantity: readInt(o.quantity ?? o.Quantity),
          grossUnitCost: readNumber(o.grossUnitCost ?? o.GrossUnitCost),
          isAssignment: Boolean(o.isAssignment ?? o.IsAssignment ?? false),
        };
      })
    : [];

  const consignmentTransfers = Array.isArray(consignmentTransfersRaw)
    ? consignmentTransfersRaw.map((item) => {
        const c = item as Record<string, unknown>;
        return {
          dateUtc: readString(c.dateUtc ?? c.DateUtc),
          transferId: readInt(c.transferId ?? c.TransferId),
          sellerName: readString(c.sellerName ?? c.SellerName),
          shopifyVariantId: readString(
            c.shopifyVariantId ?? c.ShopifyVariantId
          ),
          variantTitle: readString(c.variantTitle ?? c.VariantTitle),
          quantity: readInt(c.quantity ?? c.Quantity),
          decreaseStock: Boolean(c.decreaseStock ?? c.DecreaseStock ?? false),
        };
      })
    : [];

  return {
    shopifyProductId: readString(
      data.shopifyProductId ?? data.ShopifyProductId
    ),
    productName: readString(data.productName ?? data.ProductName),
    supplies,
    sales,
    payments,
    bukinistkaOffers,
    consignmentTransfers,
  };
}

export async function syncUnsyncedProductRow(
  shopifyProductId: string,
  supplierId: number
): Promise<{
  syncedQuantity: number;
  previousAvailable: number;
  newAvailable: number;
}> {
  const res = await fetch(`${getApiBaseUrl()}/Products/sync-unsynced`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    credentials: apiCredentials,
    body: JSON.stringify({ shopifyProductId, supplierId }),
  });
  if (!res.ok) {
    const msg = await readErrorMessage(
      res,
      'Не ўдалося сінхранізаваць радок з Shopify'
    );
    throw new Error(msg);
  }
  const data = (await res.json()) as {
    syncedQuantity?: number;
    previousAvailable?: number;
    newAvailable?: number;
  };
  return {
    syncedQuantity:
      typeof data.syncedQuantity === 'number' ? data.syncedQuantity : 0,
    previousAvailable:
      typeof data.previousAvailable === 'number' ? data.previousAvailable : 0,
    newAvailable: typeof data.newAvailable === 'number' ? data.newAvailable : 0,
  };
}
