# khaiusage-feed

A Claude Code mod that keeps the KhaiUSAGE tray app up to date with your Claude
Code quota, from every Claude Code session (terminal, the Code tab of Claude
Desktop, VS Code). It does not use the status line, sends no request and spends
no tokens.

## What it does

- Reads the session's rate-limit windows (`$.session.usage().rateLimits`) when
  the session starts, when a window moves by a whole point (`session.measure`),
  and when a turn ends (`turn.complete`, at most once every 60 seconds).
- Builds the statusLine-shaped JSON the KhaiUSAGE Collector already reads, with
  only the `five_hour` and `seven_day` windows:
  `{"rate_limits":{"five_hour":{"used_percentage":N,"resets_at":EPOCH_SECONDS},"seven_day":{...}}}`.
  Nothing else (paths, project, model, conversation) is ever included.
- Runs `KhaiUSAGE.Collector.exe` from the KhaiUSAGE install folder
  (`<plugin folder>\..\..\KhaiUSAGE.Collector.exe`) with that JSON on stdin,
  with a 5 second timeout, never more than one at a time per session, and never
  waits for it: a slow, failing or missing Collector cannot slow down or break
  the session. A Collector that does not run is noted once per session in the
  debug log (`claude --debug`), without the figures.

It never calls a model, the network, or writes files itself, and has no options.

## Install

Install it from KhaiUSAGE: Settings, section "Claude Code", `Install mod`. That
runs the official commands against the `mod` folder of the installed app:

```text
claude plugin marketplace add "<KhaiUSAGE folder>\mod"
claude plugin install khaiusage-feed@khaiusage --scope user
```

Then start a new Claude Code session, or run `/reload-plugins` in open ones.
Requires Claude Code 2.1.286 or later.

## Develop

```text
claude plugin validate mod\khaiusage-feed
claude plugin test mod\khaiusage-feed
```
