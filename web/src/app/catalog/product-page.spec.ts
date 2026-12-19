import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Product } from '../core/models';
import { ProductPage } from './product-page';

describe('ProductPage', () => {
  let fixture: ComponentFixture<ProductPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  beforeEach(() => {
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
});
