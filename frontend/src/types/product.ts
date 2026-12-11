export type ProductSupplierPrice = {
  supplierId: number;
  supplierName: string;
  supplierPrice: number;
  salePrice: number;
};

export type ProductUnsyncedSupplier = {
  supplierId: number;
  supplierName: string;
  quantity: number;
};

export type ProductVariant = {
  variantId: string;
  variantName: string;
  quantityInStock: number;
  /** Variant-specific image when Shopify has one; otherwise empty. */
  imageUrl?: string | null;
};

export type ProductOverpaidLine = {
  supplierId: number;
  supplierName: string;
  shopifyProductId: string;
  shopifyVariantId: string;
  shopifyVariantTitle: string;
  overpaidQuantity: number;
};

export type ProductWithSuppliers = {
  shopifyProductId: string;
  productName: string;
  productAuthor: string;
  productType: string;
  productAdminUrl: string;
  mainImageUrl: string | null;
  quantityInStock: number;
  shopifyQuantityInStock: number;
  shopifySalePrice: number;
  hasSupplyQuantityOverride: boolean;
  lastSyncedSupplierName: string;
  suppliers: string[];
  unsyncedSuppliers: ProductUnsyncedSupplier[];
  variants: ProductVariant[];
  supplierPrices: ProductSupplierPrice[];
  overpaidLines: ProductOverpaidLine[];
  vatRatePercent: number;
};
