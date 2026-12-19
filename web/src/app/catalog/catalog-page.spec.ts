import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Paged, Product } from '../core/models';
import { CatalogPage } from './catalog-page';

// provideHttpClientTesting swaps the real HTTP backend for a fake one: each test checks which
// requests the page sent (expectOne) and answers them itself (flush). No server needed.

const product = (id: string, name: string, available = 3): Product => ({
  id,
  name,
  description: `About ${name}`,
  priceCents: 1250,
  currency: 'USD',
  categories: [],
  available,
});

const page = (items: Product[], totalCount = items.length): Paged<Product> => ({
  items,
  page: 1,
  pageSize: 12,
  totalCount,
});

describe('CatalogPage', () => {
  let fixture: ComponentFixture<CatalogPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [CatalogPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CatalogPage);
    el = fixture.nativeElement;
  });

  afterEach(() => http.verify()); // fails the test if a request was sent but never answered

  async function answer(
    products: Paged<Product>,
    categories = [{ id: 'c1', name: 'Books', slug: 'books' }],
  ) {
    fixture.detectChanges(); // renders and starts the requests
    http.expectOne('/api/categories').flush(categories);
    http.expectOne((r) => r.url === '/api/products').flush(products);
    await fixture.whenStable();
  }

  it('shows the products and the category chips', async () => {
    await answer(page([product('p1', 'Teapot'), product('p2', 'Mug', 0)]));

    const titles = [...el.querySelectorAll('mat-card-title')].map((t) => t.textContent?.trim());
    expect(titles).toEqual(['Teapot', 'Mug']);
    expect(el.textContent).toContain('$12.50');
    expect(el.textContent).toContain('3 in stock');
    expect(el.textContent).toContain('Out of stock');
    expect(el.querySelector('a[href="/products/p1"]')).not.toBeNull();

    const chips = [...el.querySelectorAll('mat-chip-option')].map((c) => c.textContent?.trim());
    expect(chips).toEqual(['All', 'Books']);
  });

  it('sends the filters from the URL to the API', async () => {
    fixture.componentRef.setInput('category', 'books');
    fixture.componentRef.setInput('search', 'tea');
    fixture.componentRef.setInput('page', '2');
    fixture.detectChanges(); // renders and starts the requests

    http.expectOne('/api/categories').flush([]);
    const request = http.expectOne((r) => r.url === '/api/products');
    expect(request.request.params.get('category')).toBe('books');
    expect(request.request.params.get('search')).toBe('tea');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('12');
    request.flush(page([]));
  });

  it('leaves out filters that are not set', async () => {
    fixture.detectChanges(); // renders and starts the requests
    http.expectOne('/api/categories').flush([]);
    const request = http.expectOne((r) => r.url === '/api/products');
    expect(request.request.params.keys().sort()).toEqual(['page', 'pageSize']);
    request.flush(page([]));
    await fixture.whenStable();

    expect(el.textContent).toContain('No products match.');
  });

  it('puts a search in the URL and goes back to page 1', async () => {
    await answer(page([product('p1', 'Teapot')]));
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    fixture.componentInstance.submitSearch('  green tea ');

    expect(navigate).toHaveBeenCalledWith([], {
      queryParams: { search: 'green tea', page: null },
      queryParamsHandling: 'merge',
    });
  });

  it('shows a paginator only when there is more than one page', async () => {
    await answer(page([product('p1', 'Teapot')], 30));
    expect(el.querySelector('mat-paginator')).not.toBeNull();
  });

  it('says so when the API fails', async () => {
    fixture.detectChanges(); // renders and starts the requests
    http.expectOne('/api/categories').flush([]);
    http
      .expectOne((r) => r.url === '/api/products')
      .flush(null, { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain("Couldn't load products");
  });

  it('still shows products when the categories fail to load', async () => {
    fixture.detectChanges();
    http.expectOne('/api/categories').flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne((r) => r.url === '/api/products').flush(page([product('p1', 'Teapot')]));
    await fixture.whenStable();

    expect(el.querySelector('mat-card-title')?.textContent).toContain('Teapot');
    expect([...el.querySelectorAll('mat-chip-option')].map((c) => c.textContent?.trim())).toEqual([
      'All',
    ]);
  });
});
