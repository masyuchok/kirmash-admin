import {
  apiCredentials,
  getApiBaseUrl,
  readErrorMessage,
} from '@/lib/api/common';

export type ConsignmentSeller = {
  id: number;
  companyName: string;
  nip: string;
  countryCode: string;
  address: string;
  city: string;
  postalCode: string;
  email: string | null;
  phone: string | null;
};

export type ConsignmentSellerUpsert = {
  companyName: string;
  nip?: string | null;
  countryCode: string;
  address: string;
  city: string;
  postalCode?: string | null;
  email?: string | null;
  phone?: string | null;
};

export type ConsignmentTransferListItem = {
  id: number;
  sellerId: number;
  sellerName: string;
  sellerCountryCode: string;
  transferredAtUtc: string;
  decreaseStock: boolean;
  note: string | null;
  totalQuantity: number;
  remainingQuantity: number;
  lineCount: number;
};

export type ConsignmentTransferLine = {
  id: number;
  shopifyProductId: string;
  shopifyVariantId: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  remainingQuantity: number;
  odooProductId: number | null;
};

export type ConsignmentInvoiceSummary = {
  id: number;
  invoiceNumber: string;
  invoiceDateUtc: string;
  vatReportId: number;
  vatReportRowId: number | null;
  totalQuantity: number;
  grossAmount: number;
};

export type ConsignmentTransferDetails = {
  id: number;
  sellerId: number;
  seller: ConsignmentSeller;
  transferredAtUtc: string;
  decreaseStock: boolean;
  note: string | null;
  createdAtUtc: string;
  lines: ConsignmentTransferLine[];
  invoices: ConsignmentInvoiceSummary[];
};

export type ConsignmentTransferCreate = {
  sellerId: number;
  transferredAtUtc: string;
  decreaseStock: boolean;
  note?: string | null;
  lines: {
    shopifyProductId: string;
    shopifyVariantId?: string;
    productName: string;
    quantity: number;
    unitPrice: number;
  }[];
};

export type ConsignmentInvoiceCreate = {
  invoiceNumber: string;
  invoiceDateUtc: string;
  vatRatePercent?: number | null;
  lines: {
    transferLineId: number;
    quantity: number;
    unitPrice: number;
  }[];
};

export type ConsignmentInvoiceResult = {
  invoiceId: number;
  vatReportId: number;
  vatReportRowId: number | null;
  periodYear: number;
  periodMonth: number;
  invoiceNumber: string;
  reportType: string;
  grossAmount: number;
};

function readString(...vals: unknown[]): string {
  for (const v of vals) {
    if (typeof v === 'string') return v;
  }
  return '';
}

function readInt(...vals: unknown[]): number {
  for (const v of vals) {
    if (typeof v === 'number' && Number.isFinite(v)) return v;
    if (typeof v === 'string' && v.trim() !== '') {
      const n = Number(v);
      if (Number.isFinite(n)) return n;
    }
  }
  return 0;
}

function readNumber(...vals: unknown[]): number {
  return readInt(...vals);
}

function readNullableInt(...vals: unknown[]): number | null {
  for (const v of vals) {
    if (v == null) continue;
    if (typeof v === 'number' && Number.isFinite(v)) return v;
    if (typeof v === 'string' && v.trim() !== '') {
      const n = Number(v);
      if (Number.isFinite(n)) return n;
    }
  }
  return null;
}

function mapSeller(raw: Record<string, unknown>): ConsignmentSeller {
  return {
    id: readInt(raw.id, raw.Id),
    companyName: readString(raw.companyName, raw.CompanyName),
    nip: readString(raw.nip, raw.Nip),
    countryCode: readString(raw.countryCode, raw.CountryCode),
    address: readString(raw.address, raw.Address),
    city: readString(raw.city, raw.City),
    postalCode: readString(raw.postalCode, raw.PostalCode),
    email: (() => {
      const v = raw.email ?? raw.Email;
      return typeof v === 'string' && v.trim() ? v : null;
    })(),
    phone: (() => {
      const v = raw.phone ?? raw.Phone;
      return typeof v === 'string' && v.trim() ? v : null;
    })(),
  };
}

function mapTransferListItem(
  raw: Record<string, unknown>
): ConsignmentTransferListItem {
  return {
    id: readInt(raw.id, raw.Id),
    sellerId: readInt(raw.sellerId, raw.SellerId),
    sellerName: readString(raw.sellerName, raw.SellerName),
    sellerCountryCode: readString(raw.sellerCountryCode, raw.SellerCountryCode),
    transferredAtUtc: readString(raw.transferredAtUtc, raw.TransferredAtUtc),
    decreaseStock: Boolean(raw.decreaseStock ?? raw.DecreaseStock ?? false),
    note: (() => {
      const v = raw.note ?? raw.Note;
      return typeof v === 'string' && v.trim() ? v : null;
    })(),
    totalQuantity: readInt(raw.totalQuantity, raw.TotalQuantity),
    remainingQuantity: readInt(raw.remainingQuantity, raw.RemainingQuantity),
    lineCount: readInt(raw.lineCount, raw.LineCount),
  };
}

function mapTransferDetails(
  raw: Record<string, unknown>
): ConsignmentTransferDetails {
  const sellerRaw = (raw.seller ?? raw.Seller ?? {}) as Record<string, unknown>;
  const linesRaw = raw.lines ?? raw.Lines;
  const invoicesRaw = raw.invoices ?? raw.Invoices;
  return {
    id: readInt(raw.id, raw.Id),
    sellerId: readInt(raw.sellerId, raw.SellerId),
    seller: mapSeller(sellerRaw),
    transferredAtUtc: readString(raw.transferredAtUtc, raw.TransferredAtUtc),
    decreaseStock: Boolean(raw.decreaseStock ?? raw.DecreaseStock ?? false),
    note: (() => {
      const v = raw.note ?? raw.Note;
      return typeof v === 'string' && v.trim() ? v : null;
    })(),
    createdAtUtc: readString(raw.createdAtUtc, raw.CreatedAtUtc),
    lines: Array.isArray(linesRaw)
      ? linesRaw.map((item) => {
          const l = item as Record<string, unknown>;
          return {
            id: readInt(l.id, l.Id),
            shopifyProductId: readString(
              l.shopifyProductId,
              l.ShopifyProductId
            ),
            shopifyVariantId: readString(
              l.shopifyVariantId,
              l.ShopifyVariantId
            ),
            productName: readString(l.productName, l.ProductName),
            quantity: readInt(l.quantity, l.Quantity),
            unitPrice: readNumber(l.unitPrice, l.UnitPrice),
            remainingQuantity: readInt(
              l.remainingQuantity,
              l.RemainingQuantity
            ),
            odooProductId: readNullableInt(l.odooProductId, l.OdooProductId),
          };
        })
      : [],
    invoices: Array.isArray(invoicesRaw)
      ? invoicesRaw.map((item) => {
          const i = item as Record<string, unknown>;
          return {
            id: readInt(i.id, i.Id),
            invoiceNumber: readString(i.invoiceNumber, i.InvoiceNumber),
            invoiceDateUtc: readString(i.invoiceDateUtc, i.InvoiceDateUtc),
            vatReportId: readInt(i.vatReportId, i.VatReportId),
            vatReportRowId: readNullableInt(i.vatReportRowId, i.VatReportRowId),
            totalQuantity: readInt(i.totalQuantity, i.TotalQuantity),
            grossAmount: readNumber(i.grossAmount, i.GrossAmount),
          };
        })
      : [],
  };
}

async function parseJson(res: Response): Promise<Record<string, unknown>> {
  return (await res.json()) as Record<string, unknown>;
}

export async function fetchConsignmentSellers(): Promise<ConsignmentSeller[]> {
  const res = await fetch(`${getApiBaseUrl()}/consignment/sellers`, {
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося загрузіць прадаўцоў')
    );
  }
  const data = await res.json();
  return Array.isArray(data)
    ? data.map((row) => mapSeller(row as Record<string, unknown>))
    : [];
}

export async function createConsignmentSeller(
  input: ConsignmentSellerUpsert
): Promise<ConsignmentSeller> {
  const res = await fetch(`${getApiBaseUrl()}/consignment/sellers`, {
    method: 'POST',
    credentials: apiCredentials,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося стварыць прадаўца')
    );
  }
  return mapSeller(await parseJson(res));
}

export async function fetchConsignmentTransfers(): Promise<
  ConsignmentTransferListItem[]
> {
  const res = await fetch(`${getApiBaseUrl()}/consignment/transfers`, {
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося загрузіць перадачы')
    );
  }
  const data = await res.json();
  return Array.isArray(data)
    ? data.map((row) => mapTransferListItem(row as Record<string, unknown>))
    : [];
}

export async function fetchConsignmentTransfer(
  id: number
): Promise<ConsignmentTransferDetails> {
  const res = await fetch(`${getApiBaseUrl()}/consignment/transfers/${id}`, {
    credentials: apiCredentials,
    cache: 'no-store',
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося загрузіць перадачу')
    );
  }
  return mapTransferDetails(await parseJson(res));
}

export async function createConsignmentTransfer(
  input: ConsignmentTransferCreate
): Promise<ConsignmentTransferDetails> {
  const res = await fetch(`${getApiBaseUrl()}/consignment/transfers`, {
    method: 'POST',
    credentials: apiCredentials,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  });
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося стварыць перадачу')
    );
  }
  return mapTransferDetails(await parseJson(res));
}

export async function createConsignmentInvoice(
  transferId: number,
  input: ConsignmentInvoiceCreate
): Promise<ConsignmentInvoiceResult> {
  const res = await fetch(
    `${getApiBaseUrl()}/consignment/transfers/${transferId}/invoice`,
    {
      method: 'POST',
      credentials: apiCredentials,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(input),
    }
  );
  if (!res.ok) {
    throw new Error(
      await readErrorMessage(res, 'Не ўдалося выставіць фактуру')
    );
  }
  const raw = await parseJson(res);
  return {
    invoiceId: readInt(raw.invoiceId, raw.InvoiceId),
    vatReportId: readInt(raw.vatReportId, raw.VatReportId),
    vatReportRowId: readNullableInt(raw.vatReportRowId, raw.VatReportRowId),
    periodYear: readInt(raw.periodYear, raw.PeriodYear),
    periodMonth: readInt(raw.periodMonth, raw.PeriodMonth),
    invoiceNumber: readString(raw.invoiceNumber, raw.InvoiceNumber),
    reportType: readString(raw.reportType, raw.ReportType),
    grossAmount: readNumber(raw.grossAmount, raw.GrossAmount),
  };
}
