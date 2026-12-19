import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';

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
  {
    path: 'login',
    loadComponent: () => import('./auth/login-page').then((m) => m.LoginPage),
    title: 'Log in · ShopScale',
  },
  {
    path: 'register',
    loadComponent: () => import('./auth/register-page').then((m) => m.RegisterPage),
    title: 'Register · ShopScale',
  },
  {
    path: 'cart',
    canActivate: [authGuard], // logged-in users only; others go to /login?returnUrl=/cart
    loadComponent: () => import('./cart/cart-page').then((m) => m.CartPage),
    title: 'Cart · ShopScale',
  },
  {
    path: 'orders',
    canActivate: [authGuard],
    loadComponent: () => import('./orders/orders-page').then((m) => m.OrdersPage),
    title: 'My orders · ShopScale',
  },
  {
    path: 'orders/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./orders/order-page').then((m) => m.OrderPage),
    title: 'Order · ShopScale',
  },
  { path: '**', redirectTo: '' },
];
