// k6 load test (D66): anonymous visitors browsing the catalog through the gateway, the traffic that
// makes Product and the gateway scale. Run it from the repo root (README: "Autoscaling demo"):
//
//   docker run --rm -i --network host -e VUS=60 grafana/k6:2.4.0 run - < tests/load/browse.js
//
// Settings (environment variables): BASE_URL (default http://localhost:8088), VUS = simultaneous
// visitors at the peak (default 40), HOLD = how long the peak lasts (default 3m).
import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE = `${__ENV.BASE_URL || 'http://localhost:8088'}/api`;
const VUS = Number(__ENV.VUS || 40);

export const options = {
  // Ramp up, hold the peak, ramp down: the autoscaler adds pods during the peak and removes
  // them about 2 minutes after the end (its scale-down window).
  stages: [
    { duration: '30s', target: VUS },
    { duration: __ENV.HOLD || '3m', target: VUS },
    { duration: '30s', target: 0 },
  ],
  // The run fails if more than 1% of requests fail or the p95 latency goes above 1 s.
  thresholds: {
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<1000'],
  },
};

// Runs once before the test: the category slugs and product ids the visitors pick from.
export function setup() {
  const categories = http.get(`${BASE}/categories`).json().map((c) => c.slug);
  const products = http.get(`${BASE}/products?pageSize=100`).json().items.map((p) => p.id);
  if (!categories.length || !products.length) throw new Error('the catalog is empty: is the cluster up?');
  return { categories, products };
}

const pick = (list) => list[Math.floor(Math.random() * list.length)];
const words = ['pro', 'set', 'book', 'mini', 'smart', 'steel'];

// One visitor's loop: what each simulated user does, again and again, with a pause in between.
export default function ({ categories, products }) {
  const roll = Math.random();
  let res;
  if (roll < 0.35) {
    res = http.get(`${BASE}/products?category=${pick(categories)}&page=1&pageSize=20`, { tags: { name: 'list by category' } });
  } else if (roll < 0.55) {
    res = http.get(`${BASE}/products?search=${pick(words)}&pageSize=20`, { tags: { name: 'search' } });
  } else if (roll < 0.9) {
    res = http.get(`${BASE}/products/${pick(products)}`, { tags: { name: 'product page' } });
  } else {
    // What a cart page does: names and prices for a few products in one call (D30).
    const ids = [pick(products), pick(products), pick(products)].join(',');
    res = http.get(`${BASE}/products?ids=${ids}`, { tags: { name: 'cart lookup' } });
  }
  check(res, { 'status 200': (r) => r.status === 200 });
  sleep(0.2 + Math.random() * 0.6); // a short "think time" between clicks
}
