import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { customerToken, fakeJwt } from '../../testing/fake-jwt';
import { AuthService, decodeUser } from './auth';

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets pending promise callbacks run (the service awaits HTTP results). */
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  it('logs in in cookie mode and reads the user from the token', async () => {
    const done = auth.login('dana@example.com', 'secret');

    const request = http.expectOne('/api/auth/login');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ email: 'dana@example.com', password: 'secret' });
    expect(request.request.headers.get('X-Refresh-Token-Transport')).toBe('cookie');
    request.flush({ accessToken: customerToken() });
    await done;

    expect(auth.isLoggedIn()).toBe(true);
    expect(auth.user()).toEqual({ id: 'u1', email: 'dana@example.com', roles: ['customer'] });
    expect(localStorage.getItem('shopscale.session')).toBe('1');
  });

  it('registers, then logs in', async () => {
    const done = auth.register({ email: 'a@b.c', password: 'Pw1!xx', name: 'A', phone: null });

    http.expectOne('/api/auth/register').flush({}, { status: 201, statusText: 'Created' });
    await settle();
    http.expectOne('/api/auth/login').flush({ accessToken: customerToken('a@b.c') });
    await done;

    expect(auth.user()?.email).toBe('a@b.c');
  });

  it('shares one refresh request between callers', async () => {
    const first = auth.refresh();
    const second = auth.refresh();
    await settle();

    const request = http.expectOne('/api/auth/refresh'); // only one
    expect(request.request.headers.get('X-Refresh-Token-Transport')).toBe('cookie');
    expect(request.request.body).toBeNull();
    const token = customerToken();
    request.flush({ accessToken: token });

    expect(await first).toBe(token);
    expect(await second).toBe(token);
    expect(auth.accessToken).toBe(token);
  });

  it('logs out when the refresh fails', async () => {
    localStorage.setItem('shopscale.session', '1');
    const result = auth.refresh();
    await settle();
    http.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(await result).toBeNull();
    expect(auth.isLoggedIn()).toBe(false);
    expect(localStorage.getItem('shopscale.session')).toBeNull();
  });

  it('resumes the session at startup only if this browser had one', async () => {
    await auth.restore();
    http.expectNone('/api/auth/refresh'); // a first-time visitor: no pointless 401

    localStorage.setItem('shopscale.session', '1');
    const done = auth.restore();
    await settle();
    http.expectOne('/api/auth/refresh').flush({ accessToken: customerToken() });
    await done;
    expect(auth.isLoggedIn()).toBe(true);
  });

  it('logs out locally even when the server is unreachable', async () => {
    const login = auth.login('dana@example.com', 'secret');
    http.expectOne('/api/auth/login').flush({ accessToken: customerToken() });
    await login;

    const done = auth.logout();
    const request = http.expectOne('/api/auth/logout');
    expect(request.request.headers.get('X-Refresh-Token-Transport')).toBe('cookie');
    request.error(new ProgressEvent('error'));
    await done;

    expect(auth.isLoggedIn()).toBe(false);
  });
});

describe('decodeUser', () => {
  it('reads several roles and non-ASCII text', () => {
    const user = decodeUser(
      fakeJwtUtf8({ sub: 'u2', email: 'zoë@example.com', role: ['admin', 'customer'] }),
    );
    expect(user).toEqual({ id: 'u2', email: 'zoë@example.com', roles: ['admin', 'customer'] });
  });

  it('returns null for something that is not a JWT', () => {
    expect(decodeUser('not-a-token')).toBeNull();
  });

  it('works with the plain helper too', () => {
    expect(decodeUser(fakeJwt({ sub: 'u3', email: 'x@y.z' }))?.roles).toEqual([]);
  });
});

/** Like fakeJwt, but encodes the payload as UTF-8 first, as real JWTs do. */
function fakeJwtUtf8(claims: object): string {
  const bytes = new TextEncoder().encode(JSON.stringify(claims));
  const payload = btoa(String.fromCharCode(...bytes))
    .replace(/=+$/, '')
    .replace(/\+/g, '-')
    .replace(/\//g, '_');
  return `x.${payload}.sig`;
}
