import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';
import { CartService } from '../cart/cart';
import { AuthService } from '../core/auth';
import { Product } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';
import { problemMessage } from '../core/problem';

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
  private readonly auth = inject(AuthService);
  private readonly cart = inject(CartService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  readonly id = input.required<string>();

  readonly product = httpResource<Product>(() => `/api/products/${encodeURIComponent(this.id())}`);

  readonly notFound = computed(() => {
    const error = this.product.error();
    return error instanceof HttpErrorResponse && error.status === 404;
  });

  readonly adding = signal(false);

  /** Carts belong to logged-in users: anyone else logs in first and comes back here. */
  async addToCart(): Promise<void> {
    if (!this.auth.isLoggedIn()) {
      await this.router.navigate(['/login'], { queryParams: { returnUrl: this.router.url } });
      return;
    }
    this.adding.set(true);
    try {
      await this.cart.add(this.id());
      this.snackBar
        .open('Added to cart', 'View cart', { duration: 4000 })
        .onAction()
        .subscribe(() => this.router.navigate(['/cart']));
    } catch (e) {
      this.snackBar.open(problemMessage(e, "Couldn't add it to the cart."), 'OK', {
        duration: 6000,
      });
    } finally {
      this.adding.set(false);
    }
  }
}
