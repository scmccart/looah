# Proposal

## Why

`gc.lua` of the official suite failed once on Windows, on the release PR of 0.1.0, at line 212. It stops the collector, makes userdata that only weak tables hold, and expects them to be there. In looah `collectgarbage("stop")` has no effect (D-065), so a .NET collection at that moment, by any test of the process, removes them. The lines alone failed 3 of 200,000 times, and never when something held the userdata. Such a failure can block a release.

## What Changes

- **The suite's runner keeps userdata made while the collector is stopped,** until the script collects or restarts it, as in PUC-Rio Lua. It wraps `collectgarbage` and `newproxy` in what it runs before each file.
- **D-065 says so,** where it lists what the tuning options don't do.

**Out of scope:** a `stop` that has an effect in looah, which .NET has no way to give; retries; changes to the vendored files or new skips.

## Impact

Tests only, after 0.1.0. Checked with the affected lines run 200,000 times while another thread collects, and with the suite on every tier.
