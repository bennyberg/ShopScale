import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, numberAttribute } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { MatChipListboxChange, MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';
import { Category, Paged, Product } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';

/**
 * The product list: category filter, name search and paging.
 *
 * The filters live in the URL (?category=books&search=tea&page=2), so a filtered page can be
 * bookmarked and the back button works. The router copies each query parameter into the matching
 * input() below (withComponentInputBinding in app.config.ts). Changing a filter just navigates to
 * a new URL; the inputs change, and httpResource fetches again.
 */
@Component({
  selector: 'app-catalog-page',
  imports: [
    RouterLink,
    MoneyPipe,
    MatCardModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatPaginatorModule,
    MatProgressBarModule,
  ],
  templateUrl: './catalog-page.html',
  styleUrl: './catalog-page.scss',
})
export class CatalogPage {
  private readonly router = inject(Router);

  // Query parameters. A signal input: read it by calling it, e.g. this.category().
  readonly category = input<string>();
  readonly search = input<string>();
  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });

  readonly pageSize = 12;

  /**
   * httpResource sends a GET whenever a signal it reads changes, and exposes the response as
   * signals: value(), isLoading(), error(). No subscribe/unsubscribe needed.
   */
  readonly categories = httpResource<Category[]>(() => '/api/categories');

  readonly products = httpResource<Paged<Product>>(() => ({
    url: '/api/products',
    params: {
      page: this.page(),
      pageSize: this.pageSize,
      ...(this.category() ? { category: this.category()! } : {}),
      ...(this.search() ? { search: this.search()! } : {}),
    },
  }));

  /**
   * computed: a signal derived from other signals, recalculated when they change.
   * hasValue() first: reading value() while the resource is in an error state throws.
   */
  readonly items = computed(() => (this.products.hasValue() ? this.products.value().items : []));
  readonly totalCount = computed(() =>
    this.products.hasValue() ? this.products.value().totalCount : 0,
  );
  readonly categoryList = computed(() =>
    this.categories.hasValue() ? this.categories.value() : [],
  );

  selectCategory(event: MatChipListboxChange): void {
    this.navigate({ category: event.value || null, page: null });
  }

  submitSearch(text: string): void {
    this.navigate({ search: text.trim() || null, page: null });
  }

  changePage(event: PageEvent): void {
    this.navigate({ page: event.pageIndex + 1 });
  }

  /** null removes a parameter from the URL; the others are kept (queryParamsHandling: 'merge'). */
  private navigate(params: Record<string, string | number | null>): void {
    this.router.navigate([], { queryParams: params, queryParamsHandling: 'merge' });
  }
}
