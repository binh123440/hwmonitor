# Copilot Instructions - LiteTelemetryMonitor

## Core Priorities

1. Performance of the app is priority number one.
2. Keep code short, direct, and easy to maintain.
3. Write clear comments for non-trivial logic.

## Coding Rules

- Prefer simple control flow and small methods.
- Avoid over-engineering and deep abstraction layers.
- Minimize allocations in hot paths (timer/update loops).
- Avoid LINQ, reflection, and boxing in frequently executed code.
- Reuse existing objects/services when possible.
- Keep dependencies minimal and lightweight.
- Favor predictable runtime behavior over clever patterns.
- If agent wants to build the app for testing, use build.bat file that already exists in the project directory.

## Performance Rules

- Never block the UI thread with long-running work.s
- In update loops, avoid unnecessary string/object creation.
- Update UI values only when needed.
- Dispose all unmanaged or heavy resources correctly.
- If a change risks performance regression, choose the faster implementation.

## Comment Rules

- Comment the why, not the obvious what.
- Add comments for complex parsing, threading, or platform-specific behavior.
- Keep comments concise and precise.
- For critical sections, include assumptions and edge-case notes.

## Project-Specific Guidelines

- Keep overlay rendering lightweight and stable.
- Keep telemetry refresh logic efficient and resilient to missing sensors.
- Keep FPS integration optional and fail-safe when PresentMon is unavailable.
- Preserve compatibility-first behavior for different hardware and game setups.

## Quality Checklist Before Finalizing Changes

- Code remains concise.
- Performance impact is reviewed first.
- Comments are added where logic is not self-explanatory.
- No unnecessary complexity is introduced.
