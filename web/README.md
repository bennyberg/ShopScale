# ShopScale storefront

The Angular storefront of ShopScale. How to run, test and deploy it: the "Storefront (Angular)" section of the
[main README](../README.md); design decisions: D14 and D67–D71 in [DESIGN.md](../DESIGN.md).

- `src/app/catalog/`: the catalog and product pages
- `src/app/auth/`: login and register pages
- `src/app/cart/`: the cart service and page
- `src/app/orders/`: checkout's order page (live status, payment, cancel), the Stripe card form, "My orders"
- `src/app/core/`: shared pieces (runtime config, login state, the token interceptor and route guard, API models, error messages, the money pipe)
- `src/testing/`: helpers for the unit tests
- `nginx/default.conf.template`: how the container serves the app and forwards `/api`
- `nginx/05-secrets-to-env.envsh`: reads the Stripe publishable key into `/config.json` at startup
