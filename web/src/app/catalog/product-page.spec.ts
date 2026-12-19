import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { logIn } from '../../testing/log-in';
import { Product } from '../core/models';
import { ProductPage } from './product-page';

describe('ProductPage', () => {
  let fixture: ComponentFixture<ProductPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [ProductPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ProductPage);
    fixture.componentRef.setInput('id', 'p1');
    el = fixture.nativeElement;
  });

  afterEach(() => http.verify());

  it('shows the product', async () => {
    const product: Product = {
      id: 'p1',
      name: 'Teapot',
      description: 'Holds 1 litre.',
      priceCents: 2400,
      currency: 'EUR',
      categories: [{ id: 'c1', name: 'Kitchen', slug: 'kitchen' }],
      available: 0,
    };
    fixture.detectChanges(); // renders and starts the requests
    http.expectOne('/api/products/p1').flush(product);
    await fixture.whenStable();

    expect(el.querySelector('h1')?.textContent).toBe('Teapot');
    expect(el.textContent).toContain('€24.00');
    expect(el.textContent).toContain('Holds 1 litre.');
    expect(el.textContent).toContain('Out of stock');
    expect(el.querySelector('mat-chip')?.textContent).toContain('Kitchen');
  });

  it('says the product is gone on 404', async () => {
    fixture.detectChanges(); // renders and starts the requests
    http.expectOne('/api/products/p1').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(el.textContent).toContain("doesn't exist");
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  const teapot: Product = {
    id: 'p1',
    name: 'Teapot',
    description: '',
    priceCents: 2400,
    currency: 'EUR',
    categories: [],
    available: 5,
  };

  async function showTeapot() {
    fixture.detectChanges();
    http.expectOne('/api/products/p1').flush(teapot);
    await fixture.whenStable();
  }

  function addButton(): HTMLButtonElement {
    return [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Add to cart'))!;
  }

  it('sends anonymous visitors to log in first', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await showTeapot();

    addButton().click();
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/' } });
    http.expectNone('/api/cart/items');
  });

  it('adds the product to the cart when logged in', async () => {
    await logIn();
    await showTeapot();

    addButton().click();
    const add = http.expectOne('/api/cart/items');
    expect(add.request.body).toEqual({ productId: 'p1', qty: 1 });
    add.flush({ items: [{ productId: 'p1', qty: 1 }] });
    await fixture.whenStable();

    expect(document.body.textContent).toContain('Added to cart'); // the snack bar
  });

  it('cannot add a product that is out of stock', async () => {
    fixture.detectChanges();
    http.expectOne('/api/products/p1').flush({ ...teapot, available: 0 });
    await fixture.whenStable();
    expect(addButton().disabled).toBe(true);
  });
});
