import {
  apiCredentials,
  getApiBaseUrl,
  readErrorMessage,
} from '@/lib/api/common';

export type BukinistkaSupplyDirection = 'ToKirma' | 'FromKirma';
export type BukinistkaSupplySource = 'kirmaSupply';

export type BukinistkaSupplyRow = {
  id: string;
  supplyId: number;
  supplyLineId: number;
  direction: BukinistkaSupplyDirection;
  source: BukinistkaSupplySource;
  occurredAtUtc: string;
  productName: string;
  productAuthor: string;
  mainImageUrl: string | null;
  quantity: number;
  unitCost: number | null;
  note: string | null;
  soldQty: number;
  paidQty: number;
  quantityToPay: number;
  unpaidAmount: number;
};

function readNumber(...values: unknown[]): number {
  for (const value of values) {
    const n = Number(value);
    if (Number.isFinite(n)) return n;
  }
  return 0;
}

function readOptionalNumber(...values: unknown[]): number | null {
  for (const value of values) {
    if (value == null || value === '') continue;
    const n = Number(value);
    if (Number.isFinite(n)) return n;
  }
  return null;
}

function readString(...values: unknown[]): string {
  for (const value of values) {
    if (typeof value === 'string') return value;
  }
  return '';
}

function mapRow(row: Record<string, unknown>): BukinistkaSupplyRow {
  const directionRaw = readString(row.direction, row.Direction);
  const mainImage =
    typeof row.mainImageUrl === 'string'
      ? row.mainImageUrl
      : typeof row.MainImageUrl === 'string'
        ? row.MainImageUrl
        : null;

  return {
    id: readString(row.id, row.Id),
    supplyId: readNumber(row.supplyId, row.SupplyId),
    supplyLineId: readNumber(row.supplyLineId, row.SupplyLineId),
    direction: directionRaw === 'FromKirma' ? 'FromKirma' : 'ToKirma',
    source: 'kirmaSupply',
    occurredAtUtc: readString(row.occurredAtUtc, row.OccurredAtUtc),
    productName: readString(row.productName, row.ProductName) || '—',
    productAuthor: readString(row.productAuthor, row.ProductAuthor),
    mainImageUrl: mainImage?.trim() ? mainImage.trim() : null,
    quantity: readNumber(row.quantity, row.Quantity),
    unitCost: readOptionalNumber(row.unitCost, row.UnitCost),
    note: (() => {
      const note = readString(row.note, row.Note).trim();
      return note || null;
    })(),
    soldQty: readNumber(row.soldQty, row.SoldQty),
    paidQty: readNumber(row.paidQty, row.PaidQty),
    quantityToPay: readNumber(row.quantityToPay, row.QuantityToPay),
    unpaidAmount: readNumber(row.unpaidAmount, row.UnpaidAmount),
  };
}

export async function fetchBukinistkaSupplies(): Promise<
  BukinistkaSupplyRow[]
> {
  const res = await fetch(`${getApiBaseUrl()}/bukinistka/supplies`, {
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося загрузіць пастаўкі.')
    );
  }
  const data = (await res.json()) as Record<string, unknown>;
  const itemsRaw = data.items ?? data.Items;
  if (!Array.isArray(itemsRaw)) return [];
  return itemsRaw.map((item) => mapRow(item as Record<string, unknown>));
}

export type BukinistkaSupplyCreateLineInput = {
  odooProductId: number;
  productName: string;
  productAuthor?: string;
  quantity: number;
  unitCost: number;
};

export type BukinistkaSupplyCreateInput = {
  date: string;
  products: BukinistkaSupplyCreateLineInput[];
};

export async function createBukinistkaSupplyFromKirma(
  input: BukinistkaSupplyCreateInput
): Promise<{ supplyId: number }> {
  const res = await fetch(`${getApiBaseUrl()}/bukinistka/supplies`, {
    method: 'POST',
    credentials: apiCredentials,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      date: input.date,
      products: input.products.map((p) => ({
        odooProductId: p.odooProductId,
        productName: p.productName,
        productAuthor: p.productAuthor ?? '',
        quantity: p.quantity,
        unitCost: p.unitCost,
      })),
    }),
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося стварыць пастаўку.')
    );
  }
  const data = (await res.json()) as Record<string, unknown>;
  const supplyId = readNumber(data.supplyId, data.SupplyId);
  if (supplyId <= 0) {
    throw new Error('Сервер не вярнуў id пастаўкі.');
  }
  return { supplyId };
}

export async function updateBukinistkaSupplyDate(
  supplyId: number,
  date: string
): Promise<void> {
  const res = await fetch(
    `${getApiBaseUrl()}/bukinistka/supplies/${supplyId}`,
    {
      method: 'PATCH',
      credentials: apiCredentials,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ date }),
    }
  );
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося абнавіць дату пастаўкі.')
    );
  }
}

export async function updateBukinistkaSupplyLineQuantity(
  supplyLineId: number,
  quantity: number
): Promise<void> {
  const res = await fetch(
    `${getApiBaseUrl()}/bukinistka/supplies/lines/${supplyLineId}`,
    {
      method: 'PATCH',
      credentials: apiCredentials,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ quantity }),
    }
  );
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося абнавіць колькасць.')
    );
  }
}

export async function deleteBukinistkaSupplyLine(
  supplyLineId: number
): Promise<void> {
  const res = await fetch(
    `${getApiBaseUrl()}/bukinistka/supplies/lines/${supplyLineId}`,
    {
      method: 'DELETE',
      credentials: apiCredentials,
    }
  );
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося выдаліць радок пастаўкі.')
    );
  }
}
