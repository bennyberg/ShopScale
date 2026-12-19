import { provideHttpClient, withFetch } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { ConfigService } from './core/config';

// The app's dependency injection setup, like builder.Services in a .NET Program.cs.
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // withComponentInputBinding: route and query parameters are passed to the page's input()s.
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withFetch()),
    // Runs before the first page renders; the app waits for the returned promise.
    provideAppInitializer(() => inject(ConfigService).load()),
  ],
};
