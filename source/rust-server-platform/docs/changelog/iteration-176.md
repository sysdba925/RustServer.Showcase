# Iteration 176 — Control and Versions demo coverage

## Goal

Display the existing Control and Versions screens without backend services.

## Added and updated

The demo registers 30 Control handlers and two Versions handlers. Lifecycle, configuration, permissions, network access, wipe and release workflows use local fixtures.

## Current capability

The first operation lookup returns a terminal result with the accepted identifier. The Manual Update workflow and Release Apply attempt provide corresponding readbacks.

## Deliberately deferred

Full backend validation, infrastructure changes, persistent storage and mocks for other services remain outside this iteration.

## Validation

Both Vite builds passed. A Chrome session on dev:demo exercised all 32 routes in 41 requests and checked operation results. The ordinary distribution contained no demo release fixture or worker script.

## Decisions

Keep operation records in page memory and reuse existing typed fixtures for runtime and version reads.