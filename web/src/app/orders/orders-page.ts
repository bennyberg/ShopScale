import { httpResource } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, numberAttribute } from '@angular/core';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';
import { Order, Paged } from '../core/models';
import { MoneyPipe } from '../core/money.pipe';

/** The logged-in user's orders, newest first (GET /api/orders). */
@Component({
  selector: 'app-orders-page',
  imports: [DatePipe, RouterLink, MoneyPipe, MatPaginatorModule, MatProgressBarModule],
  templateUrl: './orders-page.html',
  styleUrl: './orders-page.scss',
})
export class OrdersPage {
  private readonly router = inject(Router);

  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });
  readonly pageSize = 10;

  readonly orders = httpResource<Paged<Order>>(() => ({
    url: '/api/orders',
    params: { page: this.page(), pageSize: this.pageSize },
  }));
  readonly items = computed(() => (this.orders.hasValue() ? this.orders.value().items : []));
  readonly totalCount = computed(() =>
    this.orders.hasValue() ? this.orders.value().totalCount : 0,
  );

  changePage(event: PageEvent): void {
    this.router.navigate([], { queryParams: { page: event.pageIndex + 1 } });
  }
}
