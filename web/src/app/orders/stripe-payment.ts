import {
  Component,
  DestroyRef,
  ElementRef,
  Injectable,
  afterNextRender,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import type { Stripe, StripeElements, StripePaymentElement } from '@stripe/stripe-js';

/**
 * Loads Stripe.js from Stripe's servers (it must come from js.stripe.com, never be bundled).
 * The "pure" entry point loads nothing until load() is called, and the dynamic import keeps the
 * library out of the first download. A service of its own, so tests can replace it.
 */
@Injectable({ providedIn: 'root' })
export class StripeLoader {
  async load(publishableKey: string): Promise<Stripe | null> {
    const { loadStripe } = await import('@stripe/stripe-js/pure');
    return loadStripe(publishableKey);
  }
}

/**
 * Stripe's Payment Element (D71): Stripe draws the card form in an iframe, so card numbers never
 * touch our page or servers. Confirming the PaymentIntent (identified by its client secret, which
 * Payment created) sends the card straight to Stripe; Stripe then tells Payment by webhook, and
 * the checkout saga confirms the order.
 */
@Component({
  selector: 'app-stripe-payment',
  imports: [MatButtonModule],
  template: `
    <div #mount class="mount"></div>
    @if (error()) {
      <p class="error" role="alert">{{ error() }}</p>
    }
    <button mat-flat-button [disabled]="!ready() || busy()" (click)="pay()">{{ label() }}</button>
  `,
  styles: `
    .mount {
      min-height: 120px;
      margin-bottom: 16px;
    }
    .error {
      color: var(--mat-sys-error);
    }
  `,
})
export class StripePayment {
  private readonly loader = inject(StripeLoader);

  readonly publishableKey = input.required<string>();
  readonly clientSecret = input.required<string>();
  readonly label = input('Pay');
  /** Emitted when Stripe accepted the payment; the order becomes Confirmed once the webhook arrives. */
  readonly paid = output<void>();

  private readonly mount = viewChild.required<ElementRef<HTMLElement>>('mount');
  readonly ready = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  private stripe: Stripe | null = null;
  private elements: StripeElements | null = null;
  private element: StripePaymentElement | null = null;

  constructor() {
    // The form needs a real DOM element to draw into, which exists only after rendering.
    afterNextRender(() => this.setUp());
    inject(DestroyRef).onDestroy(() => this.element?.destroy());
  }

  private async setUp(): Promise<void> {
    try {
      this.stripe = await this.loader.load(this.publishableKey());
      if (!this.stripe) {
        throw new Error('Stripe.js did not load');
      }
      this.elements = this.stripe.elements({ clientSecret: this.clientSecret() });
      this.element = this.elements.create('payment');
      this.element.on('ready', () => this.ready.set(true));
      this.element.mount(this.mount().nativeElement);
    } catch {
      this.error.set("Couldn't load the card form. Check your connection and reload the page.");
    }
  }

  async pay(): Promise<void> {
    if (!this.stripe || !this.elements) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      const result = await this.stripe.confirmPayment({
        elements: this.elements,
        // Cards complete here; only payment methods that need a bank's page leave and come back.
        redirect: 'if_required',
        confirmParams: { return_url: window.location.href },
      });
      if (result.error) {
        // e.g. "Your card was declined." Stripe's messages are written for customers.
        this.error.set(result.error.message ?? 'The payment did not go through.');
      } else {
        this.paid.emit();
      }
    } finally {
      this.busy.set(false);
    }
  }
}
