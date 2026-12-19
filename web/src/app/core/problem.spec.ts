import { HttpErrorResponse } from '@angular/common/http';
import { problemMessage } from './problem';

describe('problemMessage', () => {
  const error = (status: number, body: unknown) => new HttpErrorResponse({ status, error: body });

  it('lists validation errors', () => {
    const body = {
      title: 'One or more validation errors occurred.',
      errors: {
        PasswordRequiresDigit: ['Passwords must have at least one digit.'],
        PasswordRequiresUpper: ['Passwords must have at least one uppercase letter.'],
      },
    };
    expect(problemMessage(error(400, body))).toBe(
      'Passwords must have at least one digit. Passwords must have at least one uppercase letter.',
    );
  });

  it('uses the title otherwise', () => {
    expect(problemMessage(error(409, { title: 'Email is already registered.' }))).toBe(
      'Email is already registered.',
    );
  });

  it('explains rate limits and network failures', () => {
    expect(problemMessage(error(429, null))).toContain('Too many attempts');
    expect(problemMessage(error(0, null))).toContain("Can't reach the server");
  });

  it('falls back for anything else', () => {
    expect(problemMessage(new Error('boom'), 'Nope.')).toBe('Nope.');
    expect(problemMessage(error(500, null), 'Nope.')).toBe('Nope.');
  });
});
