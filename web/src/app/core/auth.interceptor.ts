import {
  HttpErrorResponse,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth';

/**
 * An interceptor runs around every HttpClient request, like middleware in ASP.NET Core.
 *
 * This one adds "Authorization: Bearer <access token>" to API calls. If the API answers 401 (the
 * 15-minute token expired), it gets a new token with the refresh cookie and retries the request
 * once. If refreshing fails too, the user is logged out and the 401 reaches the caller.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  // /api/auth/* uses the refresh cookie, not the access token; other URLs aren't our API.
  if (!request.url.startsWith('/api/') || request.url.startsWith('/api/auth/')) {
    return next(request);
  }

  const auth = inject(AuthService);
  const token = auth.accessToken;
  if (!token) {
    return next(request);
  }

  return send(request, token, next).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }
      return from(auth.refresh()).pipe(
        switchMap((newToken) =>
          newToken ? send(request, newToken, next) : throwError(() => error),
        ),
      );
    }),
  );
};

function send(request: HttpRequest<unknown>, token: string, next: HttpHandlerFn) {
  // Requests are immutable: clone() makes a copy with the extra header.
  return next(request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
}
