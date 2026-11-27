# CatalogContent / Wipe

Implemented through `POST /api/wipe`. Requires an explicit confirmation request header; clears all eight Catalog data tables plus Local `media` and sibling `abandoned` content. No schema/history deletion, no cross-provider atomicity; media errors return `503` and a subsequent Wipe retries cleanup. See `docs/api-contract.md` and `docs/storage-and-migration.md`.
