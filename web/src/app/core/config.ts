import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Settings that differ per environment. Read from /config.json at startup (D69). */
export interface AppConfig {
  /** Stripe publishable key (pk_test_…). Empty means the fake payment gateway (D53). */
  stripePublishableKey: string;
}

/**
 * Loads /config.json once, before the app starts (see provideAppInitializer in app.config.ts).
 * In the container, nginx writes that file from environment variables, so one image works in
 * every environment. `ng serve` uses public/config.json instead.
 */
@Injectable({ providedIn: 'root' })
export class ConfigService {
  private readonly http = inject(HttpClient);
  private value: AppConfig = { stripePublishableKey: '' };

  get config(): AppConfig {
    return this.value;
  }

  async load(): Promise<void> {
    this.value = await firstValueFrom(this.http.get<AppConfig>('/config.json'));
  }
}
