# Iteration 175 — Web demo mode bootstrap

## Goal

Verify a browser-only MSW integration for RustServer.Web.

## Added and updated

Dedicated dev:demo and build:demo commands serve the dashboard at the site root. Demo builds use dist-demo.

## Current capability

The Control status request returns a stopped server. Other API calls fail locally.

## Deliberately deferred

All further simulated reads, mutations and deployment remain outside this stage.

## Validation

Chrome confirmed the status response and a blocked Versions request. Both builds and 24 routing/configuration tests passed. Production output was checked for worker and mock code.

## Decisions

Start MSW before mounting React. Ship the worker only in the demo distribution.