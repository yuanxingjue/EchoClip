# Changelog

All notable changes to EchoClip are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [1.1.7] - 2026-12-28

### Added

- Configurable `searchMode` in `config.json`. `"fuzzy"` is the default and restores the 1.1.5 matching behavior (contiguous matches first, ordered English subsequence matching as a fallback); `"strict"` keeps the 1.1.6 behavior (contiguous keyword matches only).
- `searchMode` is case-insensitive, supports hot reload, and immediately refreshes an open panel's results. Configs without the field, including existing user configs, default to `"fuzzy"`; unsupported values are rejected with a tray warning while the previous valid config remains active.

## [1.1.6] - 2026-12-28

### Fixed

- Search no longer uses the scattered ordered-subsequence fallback for ASCII terms. Searching `github` now returns only records whose normalized text contains the contiguous keyword `github` (case-insensitive), instead of also returning long records that merely contain `g`, `i`, `t`, `h`, `u`, `b` in order.
- Multiple space-separated terms still all have to match; each term must be a contiguous occurrence and terms can appear in any order.

## [1.1.5] - 2026-12-28

### Fixed

- Eliminated the post-open color gradient and light window corners. The off-screen pre-rendered palette now keeps its zero-tint `DesktopAcrylicController` in the Active state with a custom `SystemBackdropConfiguration` (`IsInputActive = true`) instead of the inactive white Fallback; revealing the already-active frame no longer triggers a material transition after the window appears.
- The four rounded corners now reveal the real desktop background through the transparent XAML edge instead of exposing a light acrylic fallback. `FallbackColor` is kept in sync with the dark/light theme when system transparency effects are unavailable.
- Controlled z-order and high-frequency pixel measurements over a white target show a single direct transition to the final body color, with no intermediate gradient; over a dark target the corners exactly expose the dark background behind the palette.

## [1.1.4] - 2026-12-28

### Fixed

- Eliminated the blank first frame when opening the palette. The window is kept rendered just off-screen while closed and moved on-screen as a single pre-painted topmost frame; newly refreshed result rows no longer fade in after reveal.
- Fixed false ellipses on short clipboard texts whose normalized preview is shorter than the raw text because of line breaks, repeated spaces, or leading/trailing whitespace. The `…` marker now appears only when visible characters actually exceed the snippet limit.

## [1.1.3] - 2026-12-28

### Fixed

- Removed the black edge visible when the translucent panel is placed over light backgrounds. The window no longer uses an opaque DWM frame or DWM-rounded outline; the themed XAML rounded surface now supplies both color and alpha all the way to the edge.
- Verified identical edge and interior pixels over a white background at `opacity: 0.80` and `opacity: 0.94`, with transparency revealing the white window at the rounded corners.

## [1.1.2] - 2026-12-28

### Fixed

- `opacity` now makes the panel background genuinely translucent. The custom `ClearAcrylicBackdrop` removes the built-in tint/luminosity paint from the acrylic controller, leaving the configured alpha surface in control of the background.
- Verified that `opacity: 0.80` reveals a light window behind the dark panel instead of remaining visually opaque.

## [1.1.1] - 2026-12-25

### Fixed

- Removed the light rim around the dark panel by using a borderless popup surface with no non-client inset and matching the remaining DWM edge color to the interface surface.
- Unified the footer and body background tone.

## [1.1.0] - 2026-12-25

### Added

- Default dark skin, with optional `theme: "light"`.
- Configurable `opacity` (0.30–1.0) for the panel background.
- Dark documentation screenshots and appearance verification.

## [1.0.0] - 2026-12-25

### Added

- Windows 11 native WinUI 3 clipboard history with `Alt+E` invocation.
- Chinese/English search, action list, full-text preview, pin, delete, pause, and retention policies.
- SQLCipher database encryption with a DPAPI-protected key.
- Plain-text-only clipboard capture and return paste using `Ctrl+V`.
