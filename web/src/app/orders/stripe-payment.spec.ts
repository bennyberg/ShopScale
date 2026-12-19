import { ComponentFixture, TestBed } from '@angular/core/testing';
import { fakeStripe } from '../../testing/fake-stripe';
import { StripeLoader, StripePayment } from './stripe-payment';

describe('StripePayment', () => {
  let fixture: ComponentFixture<StripePayment>;
  let el: HTMLElement;
  let fake: ReturnType<typeof fakeStripe>;

  async function create(loaded: unknown = undefined) {
    fake = fakeStripe();
    TestBed.configureTestingModule({ imports: [StripePayment] });
    vi.spyOn(TestBed.inject(StripeLoader), 'load').mockResolvedValue(
      (loaded === undefined ? fake.stripe : loaded) as never,
    );
    fixture = TestBed.createComponent(StripePayment);
    fixture.componentRef.setInput('publishableKey', 'pk_test_abc');
    fixture.componentRef.setInput('clientSecret', 'pi_1_secret_2');
    fixture.componentRef.setInput('label', 'Pay $25.00');
    el = fixture.nativeElement;
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve)); // lets the async setup finish
    await fixture.whenStable();
  }

  const button = () => el.querySelector('button') as HTMLButtonElement;

  it('mounts the Payment Element for the PaymentIntent', async () => {
    await create();

    expect(fake.raw.elements).toHaveBeenCalledWith({ clientSecret: 'pi_1_secret_2' });
    expect(fake.elements.create).toHaveBeenCalledWith('payment');
    expect(fake.element.mount).toHaveBeenCalledWith(el.querySelector('.mount'));
    expect(button().textContent?.trim()).toBe('Pay $25.00');
    expect(button().disabled).toBe(false); // enabled once the element said "ready"
  });

  it('confirms without leaving the page and reports success', async () => {
    await create();
    fake.raw.confirmPayment.mockResolvedValue({ paymentIntent: { status: 'succeeded' } });
    const paid = vi.fn();
    fixture.componentInstance.paid.subscribe(paid);

    await fixture.componentInstance.pay();

    expect(fake.raw.confirmPayment).toHaveBeenCalledWith({
      elements: fake.elements,
      redirect: 'if_required',
      confirmParams: { return_url: window.location.href },
    });
    expect(paid).toHaveBeenCalled();
  });

  it("shows Stripe's message when the card is declined", async () => {
    await create();
    fake.raw.confirmPayment.mockResolvedValue({ error: { message: 'Your card was declined.' } });
    const paid = vi.fn();
    fixture.componentInstance.paid.subscribe(paid);

    await fixture.componentInstance.pay();
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Your card was declined.');
    expect(paid).not.toHaveBeenCalled();
    expect(button().disabled).toBe(false); // can try another card
  });

  it('says so when Stripe.js cannot load', async () => {
    await create(null);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      "Couldn't load the card form",
    );
    expect(button().disabled).toBe(true);
  });

  it('removes the form when the page is left', async () => {
    await create();
    fixture.destroy();
    expect(fake.element.destroy).toHaveBeenCalled();
  });
});
