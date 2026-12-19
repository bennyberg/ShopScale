import { HttpErrorResponse } from '@angular/common/http';

/**
 * A readable message from a failed API call. The services answer with ProblemDetails (RFC 7807,
 * §5): { title, status, errors? }; validation errors list messages per field.
 */
export function problemMessage(
  error: unknown,
  fallback = 'Something went wrong. Please try again.',
): string {
  if (!(error instanceof HttpErrorResponse)) {
    return fallback;
  }
  if (error.status === 0) {
    return "Can't reach the server. Is the API running?";
  }
  if (error.status === 429) {
    return 'Too many attempts. Please wait a minute and try again.';
  }
  const body = error.error as { title?: string; errors?: Record<string, string[]> } | null;
  const details = body?.errors ? Object.values(body.errors).flat() : [];
  if (details.length > 0) {
    return details.join(' ');
  }
  return body?.title ?? fallback;
}
