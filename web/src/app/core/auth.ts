import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Who is logged in, read from the access token's claims (§5: sub, email, role). */
export interface SessionUser {
  id: string;
  email: string;
  roles: string[];
}

export interface RegisterRequest {
  email: string;
  password: string;
  name: string;
  phone: string | null;
}

interface TokenResponse {
  accessToken: string;
}

/**
 * Asks the User service to put the refresh token into an HttpOnly cookie instead of the JSON body
 * (D70). JavaScript can't read that cookie, so this service never sees the refresh token at all.
 */
const COOKIE_MODE = new HttpHeaders({ 'X-Refresh-Token-Transport': 'cookie' });

/**
 * "This browser has a session": set at login, removed at logout. Not a secret; it only tells the
 * app whether to try /auth/refresh when a page loads, since it can't see the HttpOnly cookie itself.
 */
const SESSION_FLAG = 'shopscale.session';

/**
 * Login state (D70). The access token lives only in memory (a signal), so a reload loses it; the
 * app then calls /auth/refresh, which the browser sends with the refresh cookie, to get a new one.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly token = signal<string | null>(null);
  private refreshing: Promise<string | null> | null = null;

  readonly user = computed(() => {
    const token = this.token();
    return token ? decodeUser(token) : null;
  });
  readonly isLoggedIn = computed(() => this.user() !== null);

  /** The current access token, for the interceptor. */
  get accessToken(): string | null {
    return this.token();
  }

  async login(email: string, password: string): Promise<void> {
    const response = await firstValueFrom(
      this.http.post<TokenResponse>(
        '/api/auth/login',
        { email, password },
        { headers: COOKIE_MODE },
      ),
    );
    this.setToken(response.accessToken);
  }

  /** Registers, then logs in with the same credentials. */
  async register(request: RegisterRequest): Promise<void> {
    await firstValueFrom(this.http.post('/api/auth/register', request));
    await this.login(request.email, request.password);
  }

  /**
   * Gets a new access token with the refresh cookie. Resolves to null (and logs out) if that fails.
   *
   * Refresh tokens are single-use (D17): two refreshes with the same cookie look like a stolen
   * token, and the server then revokes the whole session. So callers share one request in flight,
   * and a Web Lock makes other tabs of this site wait their turn; by then the browser has the new
   * cookie, so their refresh is valid too.
   */
  refresh(): Promise<string | null> {
    this.refreshing ??= this.withRefreshLock(() =>
      firstValueFrom(
        this.http.post<TokenResponse>('/api/auth/refresh', null, { headers: COOKIE_MODE }),
      ),
    )
      .then(
        (response) => {
          this.setToken(response.accessToken);
          return response.accessToken;
        },
        () => {
          this.clear();
          return null;
        },
      )
      .finally(() => (this.refreshing = null));
    return this.refreshing;
  }

  /** At startup: resume the session if this browser had one. */
  async restore(): Promise<void> {
    if (localStorage.getItem(SESSION_FLAG)) {
      await this.refresh();
    }
  }

  /** Revokes the refresh token and deletes its cookie. Logged out locally even if that call fails. */
  async logout(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/logout', null, { headers: COOKIE_MODE }));
    } catch {
      // The server is unreachable: the token expires on its own.
    } finally {
      this.clear();
    }
  }

  private setToken(token: string): void {
    this.token.set(token);
    localStorage.setItem(SESSION_FLAG, '1');
  }

  private clear(): void {
    this.token.set(null);
    localStorage.removeItem(SESSION_FLAG);
  }

  private withRefreshLock<T>(work: () => Promise<T>): Promise<T> {
    // navigator.locks: one holder at a time across all tabs of this origin. Missing in old browsers
    // and in the jsdom test environment; then just run.
    return typeof navigator !== 'undefined' && navigator.locks
      ? navigator.locks.request('shopscale-refresh', work)
      : work();
  }
}

/**
 * Reads the claims from a JWT: its middle part is base64url-encoded JSON. No signature check here;
 * the gateway and the services verify every token (D36). This is only for showing who is logged in.
 */
export function decodeUser(token: string): SessionUser | null {
  try {
    const base64 = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
    const claims = JSON.parse(new TextDecoder().decode(bytes));
    const role = claims.role;
    return {
      id: claims.sub,
      email: claims.email,
      roles: Array.isArray(role) ? role : role ? [role] : [],
    };
  } catch {
    return null;
  }
}
