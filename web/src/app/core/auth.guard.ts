import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth';

/**
 * A route guard decides whether a page may open. This one lets logged-in users through and sends
 * everyone else to /login, remembering where they wanted to go (?returnUrl=/cart).
 */
export const authGuard: CanActivateFn = (_route, state) =>
  inject(AuthService).isLoggedIn() ||
  inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });

/** Only paths inside this app: "/cart" yes; "https://evil.example" or "//evil.example" no. */
export function safeReturnUrl(url: string | undefined | null): string {
  return url && url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\') ? url : '/';
}
