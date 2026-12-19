import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { logIn } from '../../testing/log-in';
import { ConfigService } from '../core/config';
import { Order, OrderStatus, Payment } from '../core/models';
import { OrderPage, POLL_MS } from './order-page';
import { StripeLoader } from './stripe-payment';
import { fakeStripe } from '../../testing/fake-stripe';

const order = (status: OrderStatus, cancelReason: string | null = null): Order => ({
  id: 'o1234567-aaaa',
  status,
  cancelReason,
  totalCents: 2500,
  currency: 'USD',
  lines: [{ productId: 'p1', name: 'Teapot', qty: 2, unitPriceCents: 1250, lineTotalCents: 2500 }],
  createdAt: '2026-12-19T08:00:00Z',
  updatedAt: '2026-12-19T08:00:00Z',
});

const payment = (provider: 'fake' | 'stripe'): Payment => ({
  orderId: 'o1234567-aaaa',
  status: 'Pending',
  provider,
  clientSecret: provider === 'stripe' ? 'pi_123_secret_456' : 'fake_pi_secret',
  amountCents: 2500,
  currency: 'USD',
  failureReason: null,
});

describe('OrderPage', () => {
  let fixture: ComponentFixture<OrderPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const ORDER_URL = '/api/orders/o1234567-aaaa';
  const PAYMENT_URL = '/api/payments/order/o1234567-aaaa';

  beforeEach(async () => {
    localStorage.clear();
    // Only the poll timer is fake: the test moves time on by hand.
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    // jsdom reports pages as hidden by default; the page doesn't poll a hidden tab.
    vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
    TestBed.configureTestingModule({
      imports: [OrderPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    await logIn();
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  /** Lets promise callbacks run (real timer; only setInterval is fake). */
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  /**
   * Runs change detection: a resource's reload() and new requests go out only then. Unlike
   * whenStable(), it doesn't wait for open requests, which the test answers itself.
   */
  async function step() {
    await settle();
    TestBed.tick();
  }

  async function open(first: Order, publishableKey = '') {
    TestBed.inject(ConfigService)['value'] = { stripePublishableKey: publishableKey };
    fixture = TestBed.createComponent(OrderPage);
    fixture.componentRef.setInput('id', 'o1234567-aaaa');
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne(ORDER_URL).flush(first);
    await step();
  }

  /** One poll: moves the clock on and answers what the page asks for. */
  async function tick(answer?: { order?: Order; payment?: Payment | 404 }) {
    vi.advanceTimersByTime(POLL_MS);
    await step();
    if (answer?.order) http.expectOne(ORDER_URL).flush(answer.order);
    await step();
    if (answer?.payment === 404)
      http.expectOne(PAYMENT_URL).flush(null, { status: 404, statusText: 'Not Found' });
    else if (answer?.payment) http.expectOne(PAYMENT_URL).flush(answer.payment);
    await step();
  }

  it('shows the progress and the lines', async () => {
    await open(order('ReservingStock'));

    const steps = [...el.querySelectorAll('.steps li')].map((li) => [
      li.className,
      li.textContent?.trim(),
    ]);
    expect(steps.map((s) => s[0])).toEqual(['done', 'current', 'todo', 'todo']);
    expect(el.textContent).toContain('Teapot');
    expect(el.textContent).toContain('2 × $12.50');
    expect(el.querySelector('tfoot')?.textContent).toContain('$25.00');
  });

  it('polls every 2 seconds until the order is final, then stops', async () => {
    await open(order('Submitted'));

    await tick({ order: order('ReservingStock') });
    expect(el.querySelector('.steps .current')?.textContent).toContain('Reserving stock');

    await tick({ order: order('Cancelled', 'Out of stock') });
    expect(el.querySelector('.cancelled')?.textContent).toContain('Out of stock');
    expect(el.querySelector('a[href="/cart"]')).not.toBeNull();

    vi.advanceTimersByTime(POLL_MS * 3);
    await step();
    http.expectNone(ORDER_URL); // final: no more requests
  });

  it('does not poll while the tab is hidden', async () => {
    await open(order('Submitted'));
    vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);

    vi.advanceTimersByTime(POLL_MS * 3);
    await step();
    http.expectNone(ORDER_URL);
  });

  it('waits for the payment to exist, then offers the fake gateway buttons', async () => {
    await open(order('AwaitingPayment'));
    http.expectOne(PAYMENT_URL).flush(null, { status: 404, statusText: 'Not Found' });
    await step();
    expect(el.textContent).toContain('Preparing the payment');

    await tick({ order: order('AwaitingPayment'), payment: payment('fake') });

    const buttons = [...el.querySelectorAll('.payment button')].map((b) => b.textContent?.trim());
    expect(buttons).toEqual(['Simulate successful payment', 'Simulate declined card']);
  });

  it('simulates a payment and follows the order to Confirmed', async () => {
    await open(order('AwaitingPayment'));
    http.expectOne(PAYMENT_URL).flush(payment('fake'));
    await step();

    (el.querySelector('.payment button') as HTMLButtonElement).click();
    const simulate = http.expectOne(`${PAYMENT_URL}/simulate`);
    expect(simulate.request.body).toEqual({ outcome: 'succeeded' });
    simulate.flush({});
    await step();
    http.expectOne(ORDER_URL).flush(order('AwaitingPayment')); // the reload right after
    await step();
    expect(el.textContent).toContain('Waiting for confirmation');

    await tick({ order: order('Confirmed') });
    expect(el.querySelector('.confirmed')?.textContent).toContain('Thank you');
    expect([...el.querySelectorAll('.steps li')].every((li) => li.className === 'done')).toBe(true);
    // The saga took the bought items out of the cart: the badge reloads it.
    http.expectOne('/api/cart').flush({ items: [] });
  });

  it('shows the Stripe card form when Payment uses Stripe', async () => {
    const loader = TestBed.inject(StripeLoader);
    const load = vi.spyOn(loader, 'load').mockResolvedValue(fakeStripe().stripe);

    await open(order('AwaitingPayment'), 'pk_test_abc');
    http.expectOne(PAYMENT_URL).flush(payment('stripe'));
    await step();

    expect(el.querySelector('app-stripe-payment')).not.toBeNull();
    expect(el.textContent).toContain('4242 4242 4242 4242');
    expect(load).toHaveBeenCalledWith('pk_test_abc');
  });

  it('explains a missing publishable key instead of showing a broken form', async () => {
    await open(order('AwaitingPayment'), '');
    http.expectOne(PAYMENT_URL).flush(payment('stripe'));
    await step();

    expect(el.querySelector('app-stripe-payment')).toBeNull();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('no Stripe publishable key');
  });

  it('cancels an order', async () => {
    await open(order('Submitted'));

    const cancel = [...el.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Cancel order'),
    )!;
    cancel.click();
    http
      .expectOne(`${ORDER_URL}/cancel`)
      .flush(order('Submitted'), { status: 202, statusText: 'Accepted' });
    await step();
    http.expectOne(ORDER_URL).flush(order('Cancelled', 'Cancelled by customer'));
    await step();

    expect(el.textContent).toContain('Cancelled by customer');
    expect(
      [...el.querySelectorAll('button')].some((b) => b.textContent?.includes('Cancel order')),
    ).toBe(false);
  });

  it('shows why a cancel was refused', async () => {
    await open(order('AwaitingPayment'));
    http.expectOne(PAYMENT_URL).flush(payment('fake'));
    await step();

    const done = fixture.componentInstance.cancel();
    http
      .expectOne(`${ORDER_URL}/cancel`)
      .flush(
        { title: 'An order in status Confirmed can no longer be cancelled.' },
        { status: 409, statusText: 'Conflict' },
      );
    await done;
    await step();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('can no longer be cancelled');
  });

  it('says so when the order does not exist, and stops polling', async () => {
    TestBed.inject(ConfigService)['value'] = { stripePublishableKey: '' };
    fixture = TestBed.createComponent(OrderPage);
    fixture.componentRef.setInput('id', 'o1234567-aaaa');
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne(ORDER_URL).flush(null, { status: 404, statusText: 'Not Found' });
    await step();

    expect(el.textContent).toContain("doesn't exist");
    vi.advanceTimersByTime(POLL_MS * 2);
    await step();
    http.expectNone(ORDER_URL);
  });
});
