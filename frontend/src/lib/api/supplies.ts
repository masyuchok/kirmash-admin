import type { SupplyDetails, SupplyListItem } from '@/types/supply';
import {
  apiCredentials,
  getApiBaseUrl,
  readErrorMessage,
} from '@/lib/api/common';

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

/** Raw element from GET /Supply (camelCase or PascalCase). */
function mapSupplyJsonToListItem(raw: unknown): SupplyListItem {
  const r = raw as Record<string, unknown>;

  const idRaw = r.id ?? r.Id;
  const supplierIdRaw = r.supplierId ?? r.SupplierId;
  const supplierIdNum =
    typeof supplierIdRaw === 'number'
      ? supplierIdRaw
      : typeof supplierIdRaw === 'string'
        ? Number(supplierIdRaw)
        : NaN;

  const idNum =
    typeof idRaw === 'number'
      ? idRaw
      : typeof idRaw === 'string'
        ? Number(idRaw)
        : NaN;

  const nameRaw = r.supplierName ?? r.SupplierName;
  const supplierName =
    typeof nameRaw === 'string' && nameRaw.length > 0 ? nameRaw : '—';

  const productNumber = readInt(
    r.productNumber ?? r.ProductNumber ?? r.booksNumber ?? r.BooksNumber
  );
  const totalQuantityRaw =
    r.totalQuantity ?? r.TotalQuantity ?? r.quantityTotal ?? r.QuantityTotal;
  const totalQuantity =
    totalQuantityRaw == null ? productNumber : readInt(totalQuantityRaw);

  const dateVal = r.date ?? r.Date;
  let date = '';
  if (typeof dateVal === 'string') {
    date = dateVal;
  } else if (dateVal && typeof dateVal === 'object') {
    const d = dateVal as { year?: number; month?: number; day?: number };
    if (d.year != null && d.month != null && d.day != null) {
      date = `${String(d.year).padStart(4, '0')}-${String(d.month).padStart(2, '0')}-${String(d.day).padStart(2, '0')}`;
    }
  }

  const noteRaw = r.note ?? r.Note;
  const note = typeof noteRaw === 'string' ? noteRaw.trim() : '';

  return {
    id: String(Number.isFinite(idNum) ? idNum : ''),
    supplierId: Number.isFinite(supplierIdNum) ? supplierIdNum : 0,
    supplierName,
    date,
    productNumber,
    totalQuantity,
    note,
  };
}

/**
 * GET /Supply — matches `SupplyController` route `[controller]` → "Supply".
 */
export async function fetchSupplies(): Promise<SupplyListItem[]> {
  const res = await fetch(`${getApiBaseUrl()}/Supply`, {
    method: 'GET',
    credentials: apiCredentials,
  });
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося загрузіць пастаўкі');
    throw new Error(msg);
  }
  const data = (await res.json()) as unknown;
  if (!Array.isArray(data)) {
    throw new Error('Некарэктны адказ сервера');
  }
  return data.map(mapSupplyJsonToListItem);
}

function mapDateToIso(dateVal: unknown): string {
  if (typeof dateVal === 'string') return dateVal;
  if (dateVal && typeof dateVal === 'object') {
    const d = dateVal as { year?: number; month?: number; day?: number };
    if (d.year != null && d.month != null && d.day != null) {
      return `${String(d.year).padStart(4, '0')}-${String(d.month).padStart(2, '0')}-${String(d.day).padStart(2, '0')}`;
    }
  }
  return '';
}

export async function fetchSupplyById(id: number): Promise<SupplyDetails> {
  const res = await fetch(`${getApiBaseUrl()}/Supply/${id}`, {
    method: 'GET',
    credentials: apiCredentials,
  });
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося загрузіць пастаўку');
    throw new Error(msg);
  }
  const raw = (await res.json()) as Record<string, unknown>;
  const productsRaw = raw.products ?? raw.Products;
  const products = Array.isArray(productsRaw)
    ? productsRaw.map((row) => {
        const r = row as Record<string, unknown>;
        const quantity = readInt(r.quantity ?? r.Quantity);
        return {
          shopifyProductId: String(
            r.shopifyProductId ?? r.ShopifyProductId ?? ''
          ),
          shopifyVariantId: String(
            r.shopifyVariantId ?? r.ShopifyVariantId ?? ''
          ),
          quantity,
          supplierPrice: readNumber(r.supplierPrice ?? r.SupplierPrice),
          vatRatePercent: readNumber(
            r.vatRatePercent ?? r.VatRatePercent ?? 23
          ),
          marginPercent: readNumber(r.marginPercent ?? r.MarginPercent),
          salePrice: readNumber(r.salePrice ?? r.SalePrice),
          syncWithShopify: Boolean(
            r.syncWithShopify ?? r.SyncWithShopify ?? true
          ),
          isReturnFinalized: Boolean(
            r.isReturnFinalized ?? r.IsReturnFinalized ?? quantity < 0
          ),
        };
      })
    : [];

  const noteRaw = raw.note ?? raw.Note;
  return {
    id: readInt(raw.id ?? raw.Id),
    supplierId: readInt(raw.supplierId ?? raw.SupplierId),
    supplierName: String(raw.supplierName ?? raw.SupplierName ?? ''),
    date: mapDateToIso(raw.date ?? raw.Date),
    note: typeof noteRaw === 'string' ? noteRaw : '',
    products,
  };
}

export type SupplyCatalogProduct = {
  shopifyProductId: string;
  shopifyVariantId: string;
  productName: string;
  vatRatePercent: number;
  supplierPrice: number;
};

export async function fetchSupplyCatalogProducts(
  supplierId?: number
): Promise<SupplyCatalogProduct[]> {
  const query = supplierId && supplierId > 0 ? `?supplierId=${supplierId}` : '';
  const res = await fetch(
    `${getApiBaseUrl()}/Supply/catalog-products${query}`,
    {
      method: 'GET',
      credentials: apiCredentials,
      cache: 'no-store',
    }
  );
  if (!res.ok) {
    const msg = await readErrorMessage(
      res,
      'Не ўдалося загрузіць тавары з паставак'
    );
    throw new Error(msg);
  }
  const data = (await res.json()) as unknown;
  if (!Array.isArray(data)) return [];
  return data.map((row) => {
    const r = row as Record<string, unknown>;
    return {
      shopifyProductId: String(r.shopifyProductId ?? r.ShopifyProductId ?? ''),
      shopifyVariantId: String(r.shopifyVariantId ?? r.ShopifyVariantId ?? ''),
      productName: String(r.productName ?? r.ProductName ?? ''),
      vatRatePercent: readNumber(r.vatRatePercent ?? r.VatRatePercent ?? 23),
      supplierPrice: readNumber(r.supplierPrice ?? r.SupplierPrice),
    };
  });
}

export type SupplySupplierProductBalance = {
  shopifyProductId: string;
  shopifyVariantId: string;
  netQuantity: number;
};

export async function fetchSupplierProductBalances(
  supplierId: number,
  excludeSupplyId?: number
): Promise<SupplySupplierProductBalance[]> {
  const params = new URLSearchParams({ supplierId: String(supplierId) });
  if (excludeSupplyId && excludeSupplyId > 0) {
    params.set('excludeSupplyId', String(excludeSupplyId));
  }
  const res = await fetch(
    `${getApiBaseUrl()}/Supply/supplier-product-balances?${params}`,
    {
      method: 'GET',
      credentials: apiCredentials,
      cache: 'no-store',
    }
  );
  if (!res.ok) {
    const msg = await readErrorMessage(
      res,
      'Не ўдалося загрузіць баланс тавараў пастаўшчыка'
    );
    throw new Error(msg);
  }
  const data = (await res.json()) as unknown;
  if (!Array.isArray(data)) return [];
  return data.map((row) => {
    const r = row as Record<string, unknown>;
    return {
      shopifyProductId: String(r.shopifyProductId ?? r.ShopifyProductId ?? ''),
      shopifyVariantId: String(r.shopifyVariantId ?? r.ShopifyVariantId ?? ''),
      netQuantity: readInt(r.netQuantity ?? r.NetQuantity),
    };
  });
}

export async function deleteSupply(id: number): Promise<void> {
  const res = await fetch(`${getApiBaseUrl()}/Supply/${id}`, {
    method: 'DELETE',
    credentials: apiCredentials,
  });
  if (!res.ok) {
    const msg = await readErrorMessage(res, 'Не ўдалося выдаліць пастаўку');
    throw new Error(msg);
  }
}
