import { Routes } from '@angular/router';

// URL → page. loadComponent loads a page's code only when it is first visited (lazy loading),
// which keeps the first download small.
export const routes: Routes = [
  {
    path: '',
    loadComponent: () => import('./catalog/catalog-page').then((m) => m.CatalogPage),
    title: 'ShopScale',
  },
  {
    path: 'products/:id',
    loadComponent: () => import('./catalog/product-page').then((m) => m.ProductPage),
    title: 'Product · ShopScale',
  },
  { path: '**', redirectTo: '' },
];
