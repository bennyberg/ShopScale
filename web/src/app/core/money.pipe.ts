import { Pipe, PipeTransform } from '@angular/core';

/**
 * A pipe formats a value inside a template: {{ product.priceCents | money: product.currency }}.
 * Turns whole cents into a localized price, e.g. 1999 + "USD" → "$19.99".
 */
@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(cents: number, currency: string): string {
    return new Intl.NumberFormat('en-US', { style: 'currency', currency }).format(cents / 100);
  }
}
