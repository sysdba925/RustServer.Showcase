# Iteration 146 — Control offline Rust permissions filesystem access

## Change

- Production Bootstrap adds `rustserver-control` to `rustserver-game` when provisioning service accounts.
- Control can create `server/<identity>/cfg/users.cfg` before the first Rust installation, while the game process is stopped.
- The grant is idempotent and uses the existing game-data group and directory ACLs; it does not create `users.cfg` itself.
- The group provides wider Rust game-data write access, not permissions restricted exclusively to `users.cfg`.

## Validation

- Added a static Bootstrap regression contract for Control group membership and provisioning of the game identity directory.
- Real `Clean → Bootstrap → Server Permissions Apply` is still pending verification on a fresh VM; no VM or release was changed as part of this commit.
