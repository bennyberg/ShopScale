import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { OrdersPage } from './orders-page';

describe('OrdersPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [OrdersPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists the orders with links, totals and statuses', async () => {
    const fixture = TestBed.createComponent(OrdersPage);
    fixture.detectChanges();
    const request = http.expectOne((r) => r.url === '/api/orders');
    expect(request.request.params.get('page')).toBe('1');
    request.flush({
      items: [
        {
          id: 'aaaaaaaa-1',
          status: 'Confirmed',
          cancelReason: null,
          totalCents: 2500,
          currency: 'USD',
          lines: [{}, {}],
          createdAt: '2026-12-19T08:00:00Z',
          updatedAt: '',
        },
        {
          id: 'bbbbbbbb-2',
          status: 'Cancelled',
          cancelReason: 'Out of stock',
          totalCents: 999,
          currency: 'USD',
          lines: [{}],
          createdAt: '2026-12-18T08:00:00Z',
          updatedAt: '',
        },
      ],
      page: 1,
      pageSize: 10,
      totalCount: 2,
    });
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;

    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows).toHaveLength(2);
    expect(rows[0].querySelector('a')?.getAttribute('href')).toBe('/orders/aaaaaaaa-1');
    expect(rows[0].textContent).toContain('$25.00');
    expect(rows[1].querySelector('.status')?.textContent).toBe('Cancelled');
    expect(el.querySelector('mat-paginator')).toBeNull();
  });

  it('says when there are no orders yet', async () => {
    const fixture = TestBed.createComponent(OrdersPage);
    fixture.detectChanges();
    http
      .expectOne((r) => r.url === '/api/orders')
      .flush({ items: [], page: 1, pageSize: 10, totalCount: 0 });
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No orders yet.');
  });
});
