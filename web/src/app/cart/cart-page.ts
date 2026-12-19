import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { Paged, Product } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';
import { problemMessage } from '../core/problem';
import { CartService } from './cart';

export interface CartLine {
  productId: string;
  qty: number;
  /** Missing when the product was deleted after it went into the cart. */
  product?: Product;
}

/**
 * The cart. The Cart service only knows ids and quantities; names and prices come from one
 * GET /api/products?ids=… call (D30).
 */
@Component({
  selector: 'app-cart-page',
  imports: [RouterLink, MoneyPipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  templateUrl: './cart-page.html',
  styleUrl: './cart-page.scss',
})
export class CartPage {
  readonly cart = inject(CartService);

  readonly maxPerLine = 99; // the Cart service's limit (D31)
  readonly error = signal<string | null>(null);

  /** The ids as one string: the lookup below runs again only when the set of products changes, not the quantities. */
  private readonly ids = computed(() =>
    this.cart
      .items()
      .map((item) => item.productId)
      .sort()
      .join(','),
  );

  /** Returning undefined means "no request" (an empty cart). */
  readonly products = httpResource<Paged<Product>>(() =>
    this.ids() ? { url: '/api/products', params: { ids: this.ids(), pageSize: 100 } } : undefined,
  );

  readonly lines = computed<CartLine[]>(() => {
    const found = new Map(
      (this.products.hasValue() ? this.products.value().items : []).map((p) => [p.id, p]),
    );
    return this.cart.items().map((item) => ({ ...item, product: found.get(item.productId) }));
  });

  /** One total per currency: the shop doesn't convert, and checkout rejects mixed carts (§6.4). */
  readonly totals = computed(() => {
    const sums = new Map<string, number>();
    for (const line of this.lines()) {
      if (line.product) {
        const { currency, priceCents } = line.product;
        sums.set(currency, (sums.get(currency) ?? 0) + priceCents * line.qty);
      }
    }
    return [...sums].map(([currency, cents]) => ({ currency, cents }));
  });

  setQuantity(line: CartLine, qty: number): Promise<void> {
    return this.run(() => this.cart.setQuantity(line.productId, qty));
  }

  remove(line: CartLine): Promise<void> {
    return this.run(() => this.cart.remove(line.productId));
  }

  private async run(change: () => Promise<void>): Promise<void> {
    this.error.set(null);
    try {
      await change();
    } catch (e) {
      this.error.set(problemMessage(e));
    }
  }
}
