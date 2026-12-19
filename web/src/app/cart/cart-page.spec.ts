import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { logIn } from '../../testing/log-in';
import { Product } from '../core/models';
import { CartPage } from './cart-page';

const product = (id: string, name: string, priceCents: number): Product => ({
  id,
  name,
  description: '',
  priceCents,
  currency: 'USD',
  categories: [],
  available: 10,
});

describe('CartPage', () => {
  let fixture: ComponentFixture<CartPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [CartPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(items: { productId: string; qty: number }[], products: Product[]) {
    await logIn(items);
    fixture = TestBed.createComponent(CartPage);
    el = fixture.nativeElement;
    fixture.detectChanges();
    if (items.length > 0) {
      const lookup = http.expectOne((r) => r.url === '/api/products');
      expect(lookup.request.params.get('ids')).toBe(
        items
          .map((i) => i.productId)
          .sort()
          .join(','),
      );
      lookup.flush({ items: products, page: 1, pageSize: 100, totalCount: products.length });
    }
    await fixture.whenStable();
  }

  it('shows names, prices, line totals and the total', async () => {
    await open(
      [
        { productId: 'p1', qty: 2 },
        { productId: 'p2', qty: 1 },
      ],
      [product('p1', 'Teapot', 1250), product('p2', 'Mug', 500)],
    );

    expect(el.textContent).toContain('Teapot');
    expect(el.textContent).toContain('$25.00'); // 2 × 12.50
    expect(el.textContent).toContain('Mug');
    expect(el.querySelector('.sum')?.textContent).toContain('$30.00');
  });

  it('marks products that no longer exist', async () => {
    await open([{ productId: 'gone', qty: 1 }], []);
    expect(el.textContent).toContain('No longer available');
  });

  it('says when the cart is empty, without a product lookup', async () => {
    await open([], []);
    expect(el.textContent).toContain('Your cart is empty.');
  });

  it('changes a quantity through the Cart service, without looking the products up again', async () => {
    await open([{ productId: 'p1', qty: 1 }], [product('p1', 'Teapot', 1250)]);

    (el.querySelector('button[aria-label="One more"]') as HTMLButtonElement).click();
    const patch = http.expectOne('/api/cart/items/p1');
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ qty: 2 });
    patch.flush({ items: [{ productId: 'p1', qty: 2 }] });
    await fixture.whenStable();

    expect(el.querySelector('.sum')?.textContent).toContain('$25.00');
    http.expectNone((r) => r.url === '/api/products');
  });

  it('removes a line', async () => {
    await open([{ productId: 'p1', qty: 1 }], [product('p1', 'Teapot', 1250)]);

    (el.querySelector('button[aria-label="Remove"]') as HTMLButtonElement).click();
    const del = http.expectOne('/api/cart/items/p1');
    expect(del.request.method).toBe('DELETE');
    del.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(el.textContent).toContain('Your cart is empty.');
  });

  it('shows the Cart service limit when it refuses', async () => {
    await open([{ productId: 'p1', qty: 1 }], [product('p1', 'Teapot', 1250)]);

    (el.querySelector('button[aria-label="One more"]') as HTMLButtonElement).click();
    http.expectOne('/api/cart/items/p1').flush(
      {
        title: 'One or more validation errors occurred.',
        errors: { Qty: ['At most 99 units of one product.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('At most 99 units');
  });

  function checkoutButton(): HTMLButtonElement {
    return [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Checkout'))!;
  }

  it('checks out with an Idempotency-Key and opens the order', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await open([{ productId: 'p1', qty: 1 }], [product('p1', 'Teapot', 1250)]);

    checkoutButton().click();
    const request = http.expectOne('/api/orders/checkout');
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/);
    request.flush({ orderId: 'o1', status: 'Submitted' }, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(['/orders', 'o1']);
  });

  it('keeps the key after a server error, so a retry cannot create a second order', async () => {
    await open([{ productId: 'p1', qty: 1 }], [product('p1', 'Teapot', 1250)]);

    const first = fixture.componentInstance.checkout();
    const firstRequest = http.expectOne('/api/orders/checkout');
    firstRequest.flush(
      { title: 'Cart service is unavailable.' },
      { status: 503, statusText: 'Unavailable' },
    );
    await first;
    await fixture.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Cart service is unavailable.',
    );

    const second = fixture.componentInstance.checkout();
    const secondRequest = http.expectOne('/api/orders/checkout');
    expect(secondRequest.request.headers.get('Idempotency-Key')).toBe(
      firstRequest.request.headers.get('Idempotency-Key'),
    );
    secondRequest.flush(
      { title: 'The cart is empty.' },
      { status: 422, statusText: 'Unprocessable' },
    );
    await second;

    // After a definite answer (422), the next attempt is a new checkout with a new key.
    const third = fixture.componentInstance.checkout();
    const thirdRequest = http.expectOne('/api/orders/checkout');
    expect(thirdRequest.request.headers.get('Idempotency-Key')).not.toBe(
      secondRequest.request.headers.get('Idempotency-Key'),
    );
    thirdRequest.flush(
      { title: 'The cart is empty.' },
      { status: 422, statusText: 'Unprocessable' },
    );
    await third;
  });

  it('cannot check out a cart with two currencies', async () => {
    await open(
      [
        { productId: 'p1', qty: 1 },
        { productId: 'p2', qty: 1 },
      ],
      [product('p1', 'Teapot', 1250), { ...product('p2', 'Mug', 500), currency: 'EUR' }],
    );
    expect(checkoutButton().disabled).toBe(true);
    expect(el.textContent).toContain('one currency');
  });
});
