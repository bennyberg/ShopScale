import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { Product } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';

/** One product. The route is /products/:id; the router puts :id into the id input. */
@Component({
  selector: 'app-product-page',
  imports: [
    RouterLink,
    MoneyPipe,
    MatButtonModule,
    MatChipsModule,
    MatIconModule,
    MatProgressBarModule,
  ],
  templateUrl: './product-page.html',
  styleUrl: './product-page.scss',
})
export class ProductPage {
  readonly id = input.required<string>();

  readonly product = httpResource<Product>(() => `/api/products/${encodeURIComponent(this.id())}`);

  readonly notFound = computed(() => {
    const error = this.product.error();
    return error instanceof HttpErrorResponse && error.status === 404;
  });
}
