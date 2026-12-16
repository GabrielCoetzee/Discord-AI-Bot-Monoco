# Time

The configured time zone that every clock the model reads is expressed in. Rules that span features are in `ARCHITECTURE.md` at the repo root.

### Times

**Times anyone names are read in `Bot:TimeZone` (default `Africa/Johannesburg`), not UTC.** Asked to "remind me at 22:00" the bot was shown the current time in UTC, wrote the timestamp in UTC, and the reminder arrived at midnight.

**Every clock the model can read had to move together, and there were five.** Live context's "Current time", the `[Name at …]` stamp on every transcript line (`ConversationBuilder.ToChatMessage`), the line in `system-prompt.txt` that told the model that prefix was UTC, `ReadChannelHistory`'s own stamps, and the "Sworn to deliver it at …" confirmation the model relays verbatim. Fixing the parser alone, or the live-context line alone, leaves two clocks in one prompt — and "remind me an hour after his last message" then straddles both, which at `low` reasoning effort resolves however it likes. `ConversationContextTests` pins that the transcript stamp agrees with the clock above it and that neither says UTC.

`Recall`'s `(recorded yyyy-MM-dd)` was a sixth, and stayed in UTC after the other five moved: `RecordedAt` is stamped with `DateTimeOffset.UtcNow` and was printed unconverted, so a fact recorded between midnight and 02:00 local time showed the previous day. It goes through `IBotTimeZone.Local` now; the stored stamp stays UTC. The preview of a reminder held in a DM states its hour the way the scheduling confirmation does, through the same call.

- **Discord exposes nobody's timezone**, so there is nothing to resolve per person and a configured zone is the only thing available. Someone elsewhere can still be served, but only by saying so: a remembered fact reaches live context and the model can reckon from it, and `ScheduleMessage` honours an explicit offset exactly as written. The setting is what stops the common case being wrong by default.
- **A timestamp carrying its own offset is honoured; one without is read in the zone.** Never in the host's local time — App Service runs in UTC, so trusting the host is the same bug in different clothes. Parsing stays `InvariantCulture` throughout, which is why an ambiguous date like `03/04` does not swap day and month between machines.
- **Whether an offset was stated is decided by the parser, never by matching the text.** A regex got it wrong both ways and *both* wrong answers fell through to the host clock: `12-12-2026` read `-2026` as an offset, and the legal hour-only `+02` was not recognised as one. `DateTime.TryParse` with `RoundtripKind` reports exactly the distinction — `Unspecified` for a bare timestamp, `Utc` for a trailing Z, `Local` when an offset was stated and the parser converted it.
- **A timestamp too far out to represent is refused, not thrown.** Applying a positive offset to a year-1 timestamp, or a negative one to a year-9999 timestamp, throws out of range — on a path that runs after the hourly permit is spent. `DateTime.TryParse` accepts both, so no malformed input is needed.
- **CI does not run the tests** (`main_monoco-discord-bot.yml` builds and publishes only), so `TheCurrentTimeIsReportedInTheConfiguredZone` only ever runs locally. If `Africa/Johannesburg` does not resolve on the Linux image the fallback is a silent UTC — the original bug with a warning line. Check the App Service log for `Unknown time zone` after deploying.
- **An unknown zone id falls back to UTC with a warning** rather than refusing to start: a bad setting must not take the bot off Discord, and a silent fallback would leave the original bug in place with nothing to explain it.
- `BotTimeZoneTests` asserts a stated offset by comparing **two configured zones** rather than against a literal. Reading an offset through the host clock and reapplying the configured one is lossless on a host that happens to sit in that zone, so a literal passes on a SAST development machine and fails in App Service — the mutant survived exactly that way.
- **Unverified in the app.** That the model now writes local timestamps because live context says so is a prompt-shaped expectation, not a guarantee; check a real reminder against the clock.

- **DateTimeTools** — `ConvertTimezone`. There is deliberately no "what time is it" tool; the current time is injected into the live context instead, because cheap models forget to call it.

### Testing

Tests cover time reading (`BotTimeZoneTests` — a bare timestamp read in the configured zone, a stated offset honoured whatever is configured, an unknown zone falling back to UTC, a year that looks like an offset, an hour-only offset, and both overflow directions; and `MessengerToolsTests` for the same through the scheduling tool), `Recall`'s dates in the zone (`MemoryToolsTests`), and DateTimeTools.
