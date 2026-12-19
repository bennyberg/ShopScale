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

// Order service (src/Services/Order/Order.Api/Contracts/OrderContracts.cs).

/** The checkout saga's path (§7): Submitted → ReservingStock → AwaitingPayment → Confirmed, or Cancelled. */
export type OrderStatus =
  | 'Submitted'
  | 'ReservingStock'
  | 'AwaitingPayment'
  | 'Confirmed'
  | 'Shipped'
  | 'Delivered'
  | 'Cancelled';

export interface OrderLine {
  productId: string;
  name: string;
  qty: number;
  unitPriceCents: number;
  lineTotalCents: number;
}

export interface Order {
  id: string;
  status: OrderStatus;
  cancelReason: string | null;
  totalCents: number;
  currency: string;
  lines: OrderLine[];
  createdAt: string;
  updatedAt: string;
}

/** Statuses after which nothing changes by itself, so the page stops polling. */
export const FINAL_STATUSES: readonly OrderStatus[] = [
  'Confirmed',
  'Shipped',
  'Delivered',
  'Cancelled',
];

/** The customer may cancel until the payment succeeded (§6.4). */
export const CANCELLABLE_STATUSES: readonly OrderStatus[] = [
  'Submitted',
  'ReservingStock',
  'AwaitingPayment',
];

// Payment service (src/Services/Payment/Payment.Api/Controllers/PaymentsController.cs).

export interface Payment {
  orderId: string;
  status: 'Pending' | 'Succeeded' | 'Failed' | 'Cancelled' | 'Refunded';
  /** "stripe" (test mode) or "fake" (no Stripe keys, D53). */
  provider: 'stripe' | 'fake';
  clientSecret: string | null;
  amountCents: number;
  currency: string;
  failureReason: string | null;
}
