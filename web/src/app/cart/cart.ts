import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../core/auth';

/** A cart line as the Cart service returns it: ids and quantities only (D30). */
export interface CartItem {
  productId: string;
  qty: number;
}

interface CartResponse {
  items: CartItem[];
}

/**
 * The logged-in user's cart, shared by the toolbar badge, the product page and the cart page.
 * Every change goes to the Cart service, and its answer (the whole cart) replaces the local copy,
 * so the server stays the source of truth.
 */
@Injectable({ providedIn: 'root' })
export class CartService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  readonly items = signal<CartItem[]>([]);
  readonly count = computed(() => this.items().reduce((sum, item) => sum + item.qty, 0));

  constructor() {
    // An effect runs now and again whenever a signal it reads changes: load the cart at login,
    // forget it at logout.
    effect(() => {
      if (this.auth.isLoggedIn()) {
        this.load().catch(() => this.items.set([]));
      } else {
        this.items.set([]);
      }
    });
  }

  async load(): Promise<void> {
    this.set(await firstValueFrom(this.http.get<CartResponse>('/api/cart')));
  }

  /** Adds to the quantity already in the cart (D31). */
  async add(productId: string, qty = 1): Promise<void> {
    this.set(
      await firstValueFrom(this.http.post<CartResponse>('/api/cart/items', { productId, qty })),
    );
  }

  async setQuantity(productId: string, qty: number): Promise<void> {
    this.set(
      await firstValueFrom(this.http.patch<CartResponse>(`/api/cart/items/${productId}`, { qty })),
    );
  }

  async remove(productId: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/cart/items/${productId}`));
    this.items.update((items) => items.filter((item) => item.productId !== productId));
  }

  private set(cart: CartResponse): void {
    this.items.set(cart.items);
  }
}
