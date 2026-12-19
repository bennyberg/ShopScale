import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { logIn } from '../testing/log-in';
import { App } from './app';

describe('App', () => {
  let fixture: ComponentFixture<App>;
  let el: HTMLElement;
  let http: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(App);
    el = fixture.nativeElement;
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  it('renders the toolbar with a link home and login links', () => {
    const brand = el.querySelector('a.brand');
    expect(brand?.textContent).toContain('ShopScale');
    expect(brand?.getAttribute('href')).toBe('/');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
    expect(el.querySelector('a[href="/register"]')).not.toBeNull();
  });

  it('shows the user and the number of items in the cart', async () => {
    await logIn([
      { productId: 'p1', qty: 2 },
      { productId: 'p2', qty: 1 },
    ]);
    await fixture.whenStable();

    expect(el.textContent).toContain('dana@example.com');
    expect(el.querySelector('a[href="/login"]')).toBeNull();
    expect(el.querySelector('.mat-badge-content')?.textContent).toBe('3');
  });

  it('logs out', async () => {
    await logIn();
    await fixture.whenStable();

    const done = fixture.componentInstance.logout();
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await done;
    await fixture.whenStable();

    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });
});
