# Iteration 178 — Plugins Deployment demo

## Goal

Exercise the Deployment dashboard in an isolated browser session.

## Added and updated

Development and two release fixtures share a small set of managed script and configuration snapshots. Fetch exposes an upstream configuration commit. Sync, Preview, Apply, selective Commit and Revert update the appropriate local state. Successful operations have linked history summaries and reports.

## Current capability

Review and apply Development or a Release, deploy an older Release, switch environment on a Release baseline, compare file content and inspect completed reports. Installed reports the applied script version while preserving its enabled placement.

## Deliberately deferred

No persistence, real Git or runtime I/O, distributed failure recovery, ahead/diverged Git scenarios or file uploads. The Web instructions require a conflict when switching a Development baseline to Production, but the Plugins PUT Environment OpenAPI omits 409. The demo blocks that request locally pending contract alignment.

## Validation

Production and demo builds succeeded. Headless Chrome drove the built dashboard through file review, commit, selective and full revert, fetch and fast-forward, Development preview/apply, Release apply and rollback, rejected and successful environment switches, report/history navigation and Installed version verification.

## Decisions

Keep deployment fixtures and HTTP handlers in src/mocks. Compare file content to the applied snapshot for Runtime Diff and to the target branch snapshot for Preview.