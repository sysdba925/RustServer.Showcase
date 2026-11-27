# UC-15 — Replace Existing Runtime C# Script (MVP)

## Goal

Replace one existing installed Oxide .cs file with a selected matching .cs upload without bypassing Staging + Development source controls.

## Preconditions

- Environment is Staging; the applied Baseline source is Development.
- Target script exists, is unambiguous, and is tracked by the Baseline Plugins Git commit and not excluded by local Git ignore.
- Physical runtime bytes still match the Baseline; no pending edits are overwritten.
- The uploaded .cs is at most 2 MiB, nonempty, valid UTF-8, and its filename exactly matches the target name.

## Flow

1. Operator selects an installed script and a same-named .cs replacement file.
2. Backend validates the file and atomically replaces the existing Runtime script under an exclusive mutation guard, preserving Enabled/Disabled placement.
3. Backend returns operation result, physical state and persistent operation ID.
4. Operator reviews Runtime Diff.
5. Operator explicitly selects the changed script for existing Commit + Push Runtime workflow.

## Deliberately outside MVP

No ZIP extraction or application, multi-file mapping, arbitrary plugin creation, Git mutation during .cs upload, production upload, Oxide RCON reload, or server restart. Opaque ZIP storage is a separate endpoint. UC-13 still defines the full future package updater.
