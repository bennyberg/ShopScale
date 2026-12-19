import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { AuthService } from './core/auth';
import { authInterceptor } from './core/auth.interceptor';
import { ConfigService } from './core/config';

// The app's dependency injection setup, like builder.Services in a .NET Program.cs.
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // withComponentInputBinding: route and query parameters are passed to the page's input()s.
    provideRouter(routes, withComponentInputBinding()),
    // authInterceptor adds the access token to API calls and refreshes it on 401 (D70).
    provideHttpClient(withFetch(), withInterceptors([authInterceptor])),
    // Runs before the first page renders; the app waits for the returned promise. Loads the config,
    // then resumes the session (a new access token from the refresh cookie) if there was one.
    provideAppInitializer(async () => {
      const config = inject(ConfigService);
      const auth = inject(AuthService);
      await config.load();
      await auth.restore();
    }),
  ],
};
