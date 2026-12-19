import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  provideRouter,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { customerToken } from '../../testing/fake-jwt';
import { AuthService } from './auth';
import { authGuard, safeReturnUrl } from './auth.guard';

describe('authGuard', () => {
  const run = () =>
    TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url: '/cart' } as RouterStateSnapshot),
    );

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('sends anonymous visitors to the login page with a return URL', () => {
    const result = run() as UrlTree;
    expect(result.toString()).toBe('/login?returnUrl=%2Fcart');
  });

  it('lets logged-in users through', async () => {
    const done = TestBed.inject(AuthService).login('a@b.c', 'x');
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/login')
      .flush({ accessToken: customerToken() });
    await done;
    expect(run()).toBe(true);
  });
});

describe('safeReturnUrl', () => {
  it('keeps paths inside the app', () => {
    expect(safeReturnUrl('/cart')).toBe('/cart');
    expect(safeReturnUrl('/products/1?x=2')).toBe('/products/1?x=2');
  });

  it('falls back to the home page for anything else', () => {
    for (const url of [
      undefined,
      null,
      '',
      'https://evil.example',
      '//evil.example',
      '/\\evil.example',
    ]) {
      expect(safeReturnUrl(url)).toBe('/');
    }
  });
});
