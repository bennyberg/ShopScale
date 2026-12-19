# ShopScale storefront

The Angular storefront of ShopScale. How to run, test and deploy it: the "Storefront (Angular)" section of the
[main README](../README.md); design decisions: D14 and D67–D71 in [DESIGN.md](../DESIGN.md).

- `src/app/catalog/`: the catalog and product pages
- `src/app/core/`: shared pieces (runtime config, API models, the money pipe)
- `nginx/default.conf.template`: how the container serves the app and forwards `/api`
