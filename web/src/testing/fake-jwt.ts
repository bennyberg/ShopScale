// Test helper: a token shaped like the User service's JWTs (header.payload.signature). The signature
// is fake; the app never checks it, the gateway and the services do (D36).
export function fakeJwt(claims: Record<string, unknown>): string {
  const encode = (value: object) =>
    btoa(JSON.stringify(value)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'RS256', typ: 'JWT' })}.${encode(claims)}.signature`;
}

export const customerToken = (email = 'dana@example.com') =>
  fakeJwt({ sub: 'u1', email, role: 'customer', exp: Math.floor(Date.now() / 1000) + 900 });
