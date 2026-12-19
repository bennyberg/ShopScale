import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { customerToken } from '../../testing/fake-jwt';
import { AuthService } from './auth';
import { authInterceptor } from './auth.interceptor';

describe('authInterceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let auth: AuthService;
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  async function logIn(token = customerToken()) {
    const done = auth.login('dana@example.com', 'secret');
    http.expectOne('/api/auth/login').flush({ accessToken: token });
    await done;
    return token;
  }

  it('sends no token when logged out', () => {
    client.get('/api/products').subscribe();
    expect(http.expectOne('/api/products').request.headers.has('Authorization')).toBe(false);
  });

  it('adds the access token to API calls', async () => {
    const token = await logIn();
    client.get('/api/cart').subscribe();
    expect(http.expectOne('/api/cart').request.headers.get('Authorization')).toBe(
      `Bearer ${token}`,
    );
  });

  it('leaves /api/auth and other sites alone', async () => {
    await logIn();
    client.post('/api/auth/refresh', null).subscribe();
    client.get('https://js.stripe.com/v3').subscribe();
    expect(http.expectOne('/api/auth/refresh').request.headers.has('Authorization')).toBe(false);
    expect(http.expectOne('https://js.stripe.com/v3').request.headers.has('Authorization')).toBe(
      false,
    );
  });

  it('refreshes once on 401 and retries with the new token', async () => {
    await logIn();
    const result = firstValueFrom(client.get<{ items: [] }>('/api/cart'));

    http.expectOne('/api/cart').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    const fresh = customerToken('fresh@example.com');
    http.expectOne('/api/auth/refresh').flush({ accessToken: fresh });
    await settle();
    const retry = http.expectOne('/api/cart');
    expect(retry.request.headers.get('Authorization')).toBe(`Bearer ${fresh}`);
    retry.flush({ items: [] });

    expect(await result).toEqual({ items: [] });
  });

  it('logs out and passes the 401 on when the refresh fails', async () => {
    await logIn();
    const result = firstValueFrom(client.get('/api/cart'));

    http.expectOne('/api/cart').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    http.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(result).rejects.toMatchObject({ status: 401 });
    expect(auth.isLoggedIn()).toBe(false);
  });

  it('does not refresh on other errors', async () => {
    await logIn();
    const result = firstValueFrom(client.get('/api/cart'));
    http.expectOne('/api/cart').flush(null, { status: 503, statusText: 'Unavailable' });
    await expect(result).rejects.toMatchObject({ status: 503 });
    http.expectNone('/api/auth/refresh');
  });
});
