# Iteration 143 — Clean-install registry compatibility

Remove the unsupported application-level HealthHost introduced by PR #14.
Fresh Auth registrations inherit Defaults.HealthHost and retain the topology
port. Registry rendering rejects a different Auth host before emitting output;
it never changes the shared host of other services. Update Auth registration
validation and add a released-parser key-contract regression test.

No Updater release or manual repair is required for a fresh installation with
the supplied topology. Existing registry files remain preserved. Arbitrary
per-application health hosts require a future compatible Updater bundle.
