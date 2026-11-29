// Client for the Products module API (/api/products). Decimals travel as invariant strings.
import { apiFile, apiGet, apiPost, apiPut, withQuery, type DownloadedFile, type RequestOptions } from './api';

export interface Product {
  id: string;
  code: string;
  name: string;
  unitPrice: string | null;
  packageTare: string | null;
  shelfLifeDays: number | null;
  barcodePrefix: string | null;
  ingredients: string | null;
  /** Target net weight in kg, e.g. "0.250". */
  targetWeight: string | null;
  /** Allowed amount below the target in kg. */
  lowerTolerance: string | null;
  /** Allowed amount above the target in kg. */
  upperTolerance: string | null;
  isActive: boolean;
  updatedAt: string;
  /** How the product is sold and ordered; a piece weighs the target weight. */
  saleUnit: SaleUnit;
  /** Cost per kg, e.g. "412.50". */
  unitCost: string | null;
  /** The product barcode (not the weight-embedded prefix). */
  barcode: string | null;
  /** Whether the product is managed by lot (batch) numbers. */
  lotTracking: boolean;
  /** The stock code (SKU) for stock and ERP; the PLU stays the scale code. */
  sku: string | null;
}

export type SaleUnit = 'Kg' | 'Piece';

export interface ProductInput {
  code: string;
  name: string;
  unitPrice: string | null;
  packageTare: string | null;
  shelfLifeDays: number | null;
  barcodePrefix: string | null;
  ingredients: string | null;
  targetWeight: string | null;
  lowerTolerance: string | null;
  upperTolerance: string | null;
  saleUnit: SaleUnit;
  unitCost: string | null;
  barcode: string | null;
  lotTracking: boolean;
  sku: string | null;
}

/** Fields of the product card that the API validates. */
export const productFields = ['code', 'name', 'unitPrice', 'packageTare', 'shelfLifeDays', 'barcodePrefix', 'ingredients', 'targetWeight', 'lowerTolerance', 'upperTolerance', 'saleUnit', 'unitCost', 'barcode', 'lotTracking', 'sku'] as const;
export type ProductField = (typeof productFields)[number];

export function listProducts(search: string, includeInactive: boolean, options?: RequestOptions): Promise<Product[]> {
  const path = withQuery('/api/products', { search: search.trim(), includeInactive: includeInactive ? true : undefined });
  return apiGet<Product[]>(path, options);
}

export function createProduct(input: ProductInput): Promise<Product> {
  return apiPost<Product>('/api/products', input);
}

export function updateProduct(id: string, input: ProductInput): Promise<Product> {
  return apiPut<Product>(`/api/products/${id}`, input);
}

export function setProductActive(id: string, active: boolean): Promise<Product> {
  return apiPost<Product>(`/api/products/${id}/${active ? 'activate' : 'deactivate'}`);
}

/** What an Excel import does with one row. */
export type ImportStatus = 'New' | 'Update' | 'Unchanged' | 'Skip' | 'Error';

export interface ImportRow {
  /** Row number in Excel. */
  row: number;
  code: string | null;
  name: string | null;
  status: ImportStatus;
  /** Field name to resource keys; only for rows with errors. */
  errors: Record<string, string[]> | null;
}

export interface ImportPreview {
  new: number;
  update: number;
  unchanged: number;
  skipped: number;
  errors: number;
  /** Header texts of the file that match no column. */
  unknownColumns: string[];
  rows: ImportRow[];
}

export interface ImportResult {
  created: number;
  updated: number;
  unchanged: number;
  skipped: number;
  errors: number;
  unknownColumns: string[];
  errorRows: ImportRow[];
}

function importForm(file: File, updateExisting: boolean): FormData {
  const form = new FormData();
  form.append('file', file);
  form.append('updateExisting', updateExisting ? 'true' : 'false');
  return form;
}

/** Reads the Excel file on the server and says what an import would do; nothing is saved. */
export function previewImport(file: File, updateExisting: boolean, options?: RequestOptions): Promise<ImportPreview> {
  return apiPost<ImportPreview>('/api/products/import/preview', importForm(file, updateExisting), options);
}

/** Imports the Excel file. The server reads the file again, so send the same file as for the preview. */
export function importProducts(file: File, updateExisting: boolean, options?: RequestOptions): Promise<ImportResult> {
  return apiPost<ImportResult>('/api/products/import', importForm(file, updateExisting), options);
}

/** The Excel template, with headers in the current language. */
export function downloadImportTemplate(): Promise<DownloadedFile> {
  return apiFile('/api/products/import/template');
}

/** Fallback name of the downloaded template. */
export const importTemplateFallbackName = 'product-import-template.xlsx';

/** Resource key of the column header that names a product field, for error messages. */
export function importColumnKey(field: string): string | null {
  const name = importColumnNames[field];
  return name ? `products.ImportColumn${name}` : null;
}

const importColumnNames: Record<string, string> = {
  code: 'Code',
  name: 'Name',
  saleUnit: 'SaleUnit',
  unitPrice: 'UnitPrice',
  unitCost: 'UnitCost',
  packageTare: 'PackageTare',
  shelfLifeDays: 'ShelfLifeDays',
  targetWeight: 'TargetWeight',
  lowerTolerance: 'LowerTolerance',
  upperTolerance: 'UpperTolerance',
  barcode: 'Barcode',
  barcodePrefix: 'BarcodePrefix',
  lotTracking: 'LotTracking',
  sku: 'Sku',
  ingredients: 'Ingredients',
};
