// TypeScript shapes of the JSON the gateway returns. They mirror the C# records in
// src/Services/Product/Product.Api/Contracts/ProductContracts.cs (ASP.NET Core writes camelCase).

export interface Category {
  id: string;
  name: string;
  slug: string;
}

export interface Product {
  id: string;
  name: string;
  description: string;
  /** Money is whole cents plus an ISO 4217 code, as everywhere in ShopScale (§5). */
  priceCents: number;
  currency: string;
  categories: Category[];
  /** Units that can still be ordered. */
  available: number;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}
