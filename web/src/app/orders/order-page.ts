import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CartService } from '../cart/cart';
import { ConfigService } from '../core/config';
import { CANCELLABLE_STATUSES, FINAL_STATUSES, Order, OrderStatus, Payment } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';
import { problemMessage } from '../core/problem';
import { StripePayment } from './stripe-payment';

/** How often the page asks for news while the checkout saga is still working (D74). */
export const POLL_MS = 2000;

const STEPS: { status: OrderStatus; label: string }[] = [
  { status: 'Submitted', label: 'Order received' },
  { status: 'ReservingStock', label: 'Reserving stock' },
  { status: 'AwaitingPayment', label: 'Waiting for payment' },
  { status: 'Confirmed', label: 'Confirmed' },
];

/**
 * One order, followed live. Checkout answers right away (202) and the checkout saga does the rest
 * in the background (§7), so this page polls GET /api/orders/{id} every 2 seconds until the
 * order is final. While it waits for payment it shows Stripe's card form, or, with the fake
 * gateway (D53), buttons that decide the payment's outcome.
 */
@Component({
  selector: 'app-order-page',
  imports: [
    DatePipe,
    RouterLink,
    MoneyPipe,
    StripePayment,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
  ],
  templateUrl: './order-page.html',
  styleUrl: './order-page.scss',
})
export class OrderPage {
  private readonly http = inject(HttpClient);
  private readonly cart = inject(CartService);
  readonly publishableKey = inject(ConfigService).config.stripePublishableKey;

  readonly id = input.required<string>();

  readonly order = httpResource<Order>(() => `/api/orders/${encodeURIComponent(this.id())}`);

  /** The order as last seen. Kept while a poll is in flight or fails once, so nothing flickers. */
  readonly current = computed(() => (this.order.hasValue() ? this.order.value() : null));
  readonly status = computed(() => this.current()?.status);
  readonly isFinal = computed(() => {
    const status = this.status();
    return status !== undefined && FINAL_STATUSES.includes(status);
  });
  readonly canCancel = computed(() => {
    const status = this.status();
    return status !== undefined && CANCELLABLE_STATUSES.includes(status);
  });
  readonly notFound = computed(() => {
    const error = this.order.error();
    return error instanceof HttpErrorResponse && error.status === 404;
  });

  /** Asked for only while the order waits for payment. 404 until Payment has created it. */
  readonly payment = httpResource<Payment>(() =>
    this.status() === 'AwaitingPayment'
      ? `/api/payments/order/${encodeURIComponent(this.id())}`
      : undefined,
  );
  readonly paymentInfo = computed(() => (this.payment.hasValue() ? this.payment.value() : null));

  readonly steps = computed(() => {
    const status = this.status();
    const reached = STEPS.findIndex((s) => s.status === status);
    const done = status !== undefined && FINAL_STATUSES.includes(status) && status !== 'Cancelled';
    return STEPS.map((step, i) => ({
      ...step,
      state: done || i < reached ? 'done' : i === reached ? 'current' : 'todo',
    }));
  });

  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  /** Set after a payment was handed over, until the saga confirms the order. */
  readonly paymentSent = signal(false);

  constructor() {
    const timer = setInterval(() => this.poll(), POLL_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer)); // stop when the page is left

    // A confirmed order's items have been taken out of the cart (ClearCart, §7): refresh the badge.
    effect(() => {
      if (this.status() === 'Confirmed') {
        this.cart.load().catch(() => {});
      }
    });
  }

  private poll(): void {
    if (document.hidden || this.notFound()) {
      return; // nobody is looking, or there is nothing to wait for
    }
    if (!this.isFinal() && !this.order.isLoading()) {
      this.order.reload();
    }
    if (this.status() === 'AwaitingPayment' && !this.paymentInfo() && !this.payment.isLoading()) {
      this.payment.reload();
    }
  }

  /** Fake gateway only (D53): decide the payment's outcome, as Stripe would. */
  simulate(outcome: 'succeeded' | 'failed'): Promise<void> {
    return this.run(async () => {
      await firstValueFrom(
        this.http.post(`/api/payments/order/${encodeURIComponent(this.id())}/simulate`, {
          outcome,
        }),
      );
      this.paymentSent.set(true);
      this.order.reload();
    });
  }

  onPaid(): void {
    this.paymentSent.set(true);
    this.order.reload();
  }

  cancel(): Promise<void> {
    return this.run(async () => {
      await firstValueFrom(
        this.http.post(`/api/orders/${encodeURIComponent(this.id())}/cancel`, null),
      );
      this.order.reload(); // 202: the saga cancels it; polling shows Cancelled shortly
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (e) {
      this.error.set(problemMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
