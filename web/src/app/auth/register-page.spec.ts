import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { customerToken } from '../../testing/fake-jwt';
import { RegisterPage } from './register-page';

describe('RegisterPage', () => {
  let fixture: ComponentFixture<RegisterPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let navigate: ReturnType<typeof vi.spyOn>;
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [RegisterPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(RegisterPage);
    el = fixture.nativeElement;
    await fixture.whenStable();
    fixture.componentInstance.form.setValue({
      email: 'new@example.com',
      name: 'New User',
      phone: ' ',
      password: 'Passw0rd!',
    });
  });

  afterEach(() => http.verify());

  it('registers, logs in and goes home', async () => {
    const done = fixture.componentInstance.submit();

    const register = http.expectOne('/api/auth/register');
    expect(register.request.body).toEqual({
      email: 'new@example.com',
      name: 'New User',
      password: 'Passw0rd!',
      phone: null, // blank phone → null
    });
    register.flush({}, { status: 201, statusText: 'Created' });
    await settle();
    http.expectOne('/api/auth/login').flush({ accessToken: customerToken('new@example.com') });
    await done;

    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('shows the password rules the server reports', async () => {
    const done = fixture.componentInstance.submit();
    http
      .expectOne('/api/auth/register')
      .flush(
        {
          title: 'One or more validation errors occurred.',
          errors: {
            PasswordRequiresNonAlphanumeric: [
              'Passwords must have at least one non alphanumeric character.',
            ],
          },
        },
        { status: 400, statusText: 'Bad Request' },
      );
    await done;
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'at least one non alphanumeric character',
    );
    http.expectNone('/api/auth/login');
  });

  it('says when the email is taken', async () => {
    const done = fixture.componentInstance.submit();
    http
      .expectOne('/api/auth/register')
      .flush({ title: 'Email is already registered.' }, { status: 409, statusText: 'Conflict' });
    await done;
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Email is already registered.',
    );
  });

  it('checks the password length before sending', async () => {
    fixture.componentInstance.form.controls.password.setValue('abc');
    await fixture.componentInstance.submit();
    http.expectNone('/api/auth/register');
  });
});
