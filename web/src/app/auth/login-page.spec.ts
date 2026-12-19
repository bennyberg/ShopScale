import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { customerToken } from '../../testing/fake-jwt';
import { AuthService } from '../core/auth';
import { LoginPage } from './login-page';

describe('LoginPage', () => {
  let fixture: ComponentFixture<LoginPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(LoginPage);
    el = fixture.nativeElement;
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  function fill(email: string, password: string) {
    fixture.componentInstance.form.setValue({ email, password });
  }

  it('shows field errors and sends nothing when the form is invalid', async () => {
    fill('not-an-email', '');
    await fixture.componentInstance.submit();
    await fixture.whenStable();

    http.expectNone('/api/auth/login');
    expect(el.textContent).toContain("doesn't look like an email address");
    expect(el.textContent).toContain('Enter your password.');
  });

  it('logs in and goes back to where the user came from', async () => {
    fixture.componentRef.setInput('returnUrl', '/cart');
    fill('dana@example.com', 'secret');

    const done = fixture.componentInstance.submit();
    http.expectOne('/api/auth/login').flush({ accessToken: customerToken() });
    await done;

    expect(TestBed.inject(AuthService).isLoggedIn()).toBe(true);
    expect(navigate).toHaveBeenCalledWith('/cart');
  });

  it('never follows a return URL to another site', async () => {
    fixture.componentRef.setInput('returnUrl', '//evil.example');
    fill('dana@example.com', 'secret');

    const done = fixture.componentInstance.submit();
    http.expectOne('/api/auth/login').flush({ accessToken: customerToken() });
    await done;

    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('shows the server message on wrong credentials', async () => {
    fill('dana@example.com', 'wrong');

    const done = fixture.componentInstance.submit();
    http
      .expectOne('/api/auth/login')
      .flush({ title: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });
    await done;
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Invalid email or password.');
    expect(navigate).not.toHaveBeenCalled();
  });
});
