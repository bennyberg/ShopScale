import { MoneyPipe } from './money.pipe';

describe('MoneyPipe', () => {
  const pipe = new MoneyPipe();

  it('turns cents into a price in the given currency', () => {
    expect(pipe.transform(1999, 'USD')).toBe('$19.99');
    expect(pipe.transform(500, 'EUR')).toBe('€5.00');
    expect(pipe.transform(0, 'USD')).toBe('$0.00');
  });
});
