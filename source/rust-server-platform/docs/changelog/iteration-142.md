# Iteration 142 — Shell Auth topology rendering

Replace only the Python renderer and tests introduced in PR #14 with Bash.
Nginx and initial Auth readiness settings still derive from RUSTSERVER_AUTH_URL;
loopback validation, port limits and existing configuration preservation remain.
Update Bootstrap callers, test fixtures, CI and the operator rendering command.
Earlier embedded Python registry migrations and their prerequisites are unchanged.

Validation: focused shell renderer tests pass with only Bash/sed on PATH,
including custom ports, IPv6, invalid inputs and unsafe topology paths.
Full Bootstrap/Installer tests run in CI; this local sandbox lacks /dev/fd
needed for existing process substitutions. No host installation was performed.
