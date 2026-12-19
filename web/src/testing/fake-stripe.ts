// Test helper.
/** Just enough of Stripe.js for the component: elements → payment element → mount. */
export function fakeStripe() {
  const handlers: Record<string, () => void> = {};
  const element = {
    on: vi.fn((event: string, handler: () => void) => (handlers[event] = handler)),
    mount: vi.fn(() => handlers['ready']?.()),
    destroy: vi.fn(),
  };
  const elements = { create: vi.fn(() => element) };
  const stripe = {
    elements: vi.fn(() => elements),
    confirmPayment: vi.fn(),
  };
  return { stripe: stripe as never, raw: stripe, elements, element };
}
