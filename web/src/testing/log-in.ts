import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CartService } from '../app/cart/cart';
import { AuthService } from '../app/core/auth';
import { customerToken } from './fake-jwt';

/** Logs the test user in through the fake backend and answers the cart load that follows. */
export async function logIn(cartItems: { productId: string; qty: number }[] = []): Promise<void> {
  const http = TestBed.inject(HttpTestingController);
  TestBed.inject(CartService); // created now, so its effect sees the login
  const done = TestBed.inject(AuthService).login('dana@example.com', 'secret');
  http.expectOne('/api/auth/login').flush({ accessToken: customerToken() });
  await done;
  TestBed.tick(); // runs effects: CartService now loads the cart
  http.expectOne('/api/cart').flush({ items: cartItems });
  await new Promise((resolve) => setTimeout(resolve));
}
