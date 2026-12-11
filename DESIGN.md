---
name: DriverTuner
description: Calm, instrument-grade Windows 11 desktop utility for safely migrating OEM GPU tuning onto retail WHQL drivers.
colors:
  accent-blue: "#60cdff"
  accent-foreground: "#b4e4ff"
  on-accent: "#003548"
  success-dot: "#6ccb5f"
  success-surface: "#183a14"
  success-foreground: "#c8f5c0"
  warning-dot: "#ffb955"
  warning-surface: "#452b00"
  warning-foreground: "#ffddb4"
  error-surface: "#93000a"
  error-foreground: "#ffdad6"
  error-banner-surface: "#361317"
  mica-canvas: "#0f1417"
  rail-surface: "#0a0f12"
  card-surface: "#171c1f"
  nested-surface: "#1b2023"
  elevated-surface: "#262b2e"
  hover-surface: "#303539"
  card-border: "#3e484e"
  divider: "#2b3338"
  active-control-border: "#889299"
  primary-text: "#dfe3e7"
  muted-text: "#bdc8cf"
  subtle-mono: "#889299"
typography:
  page-title:
    fontFamily: "Segoe UI Variable Display, Segoe UI"
    fontSize: "24px"
    fontWeight: 600
    lineHeight: "32px"
  section-title:
    fontFamily: "Segoe UI Variable Display, Segoe UI"
    fontSize: "18px"
    fontWeight: 600
    lineHeight: "24px"
  card-title:
    fontFamily: "Segoe UI Variable Text, Segoe UI"
    fontSize: "14.5px"
    fontWeight: 600
    lineHeight: "20px"
  body:
    fontFamily: "Segoe UI Variable Text, Segoe UI"
    fontSize: "13.5px"
    fontWeight: 400
    lineHeight: "20px"
  caption:
    fontFamily: "Segoe UI Variable Text, Segoe UI"
    fontSize: "12.5px"
    fontWeight: 400
    lineHeight: "18px"
  mono-caption:
    fontFamily: "Cascadia Mono, Consolas"
    fontSize: "12px"
    fontWeight: 400
    lineHeight: "17px"
    fontFeature: "tnum"
rounded:
  sm: "4px"
  md: "8px"
  lg: "12px"
  full: "9999px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "24px"
  shell-x: "32px"
components:
  card-default:
    backgroundColor: "{colors.card-surface}"
    textColor: "{colors.primary-text}"
    rounded: "{rounded.lg}"
    padding: "18px 20px"
  nested-card:
    backgroundColor: "{colors.nested-surface}"
    textColor: "{colors.primary-text}"
    rounded: "{rounded.md}"
    padding: "12px 14px"
  error-banner:
    backgroundColor: "{colors.error-banner-surface}"
    textColor: "{colors.error-foreground}"
    rounded: "{rounded.md}"
    padding: "11px 14px"
  sidebar-rail:
    backgroundColor: "{colors.rail-surface}"
    textColor: "{colors.primary-text}"
    padding: "16px 12px"
    width: "220px"
  status-footer:
    backgroundColor: "{colors.rail-surface}"
    textColor: "{colors.subtle-mono}"
    padding: "6px 16px"
  status-pill:
    rounded: "{rounded.sm}"
    padding: "3px 8px"
---

# Design System: DriverTuner

## Overview

**Creative North Star: "The Calm Flight Deck"**

DriverTuner is an instrument-grade Windows 11 system utility designed to feel like a quiet, trustworthy native Windows Settings control panel rather than a gaming peripheral suite. Because the app writes Windows GPU registry settings and restarts live display adapters under Administrator elevation, visual calm is a functional safety mechanism: users must be able to read what will change, spot drift immediately, and trust every reversible safeguard without wading through visual noise.

Built on C# / .NET 10, WPF, and WPF-UI 3.0.5 with a native Dark Mica window backdrop, the interface uses Stitch-aligned solid Dark Mica tonal elevation (`#0A0F12` rail -> `#0F1417` canvas -> `#171C1F` cards -> `#1B2023` nested rows/headers -> `#262B2E` interactive surfaces) paired with native Windows 11 typography (`Segoe UI Variable Display/Text` + `Cascadia Mono`).

Confirmed anti-references: gamer/RGB aesthetics (neon glows, aggressive gradients, dark-red/lime marketing chips), permanent promotional banners, custom drop shadows on cards, and em-dash or internal-jargon copy.

**Key Characteristics:**
- Native Windows 11 Dark Mica shell with crisp solid tonal elevation steps and zero decorative drop shadows.
- Plain-English intent at the top of the visual hierarchy; raw registry keys and hex payloads relegated to `Cascadia Mono` subtitles with tabular numerals.
- Persistent `220px` left navigation rail (`Home`, `History`, `Advanced`) with a `3px` Windows 11 accent blue active indicator.
- Explicit WCAG AA/AAA semantic status pills (`Active`/`Synced`/`Available`, `Missing`/`Changed`/`Needs attention`) and destructive `Restore backup` styling.

## Colors

### Accent & Semantic
- **Accent Blue** (`#60CDFF` primary fill, `#003548` on-primary text, `#B4E4FF` accent foreground): Primary CTAs (`Apply selected`, `Compare`, `Capture snapshot`, `Keep changes`), active navigation indicator, underline tab indicator, and countdown progress bar.
- **Success** (`#6CCB5F` 6px status dot, `#183A14` pill surface, `#C8F5C0` text): `Synced`, `Active`, and `Available` states.
- **Warning** (`#FFB955` 6px status dot, `#452B00` pill surface, `#FFDDB4` text): `Missing`, `Changed`, `Needs attention`, and reboot notices.
- **Destructive / Error** (`#93000A` button fill, `#FFDAD6` text, `#361317` inline banner): Reserved strictly for destructive `Restore backup` / `Remove` actions and dismissible error banners.

### Neutral Dark Mica Surface Ladder
- **Rail & Titlebar** (`#0A0F12` / `SubtleSurfaceBrush`)
- **Canvas** (`#0F1417` / `WindowFallbackBrush`)
- **Settings Card** (`#171C1F` / `CardSurfaceBrush`)
- **Nested Row / Group Header / Dialog** (`#1B2023` / `NestedSurfaceBrush`)
- **Secondary Button / Active Pill** (`#262B2E` / `ElevatedSurfaceBrush`)
- **Hover Surface** (`#303539` / `HoverSurfaceBrush`)
- **Borders:** `#3E484E` (`CardBorderBrush`), `#2B3338` (`DividerBrush`), `#889299` (`ActiveControlBorderBrush`, verified >= 3:1 WCAG 1.4.11).
- **Text:** `#DFE3E7` (`PrimaryTextBrush`), `#BDC8CF` (`MutedTextBrush`), `#889299` (`SubtleMonoBrush`).

## Typography

- **Display:** `Segoe UI Variable Display, Segoe UI` (`24px/32px` Page Title, `18px/24px` Section Title)
- **Body:** `Segoe UI Variable Text, Segoe UI` (`14.5px/20px` Card Title, `13.5px/20px` Body, `12.5px/18px` Caption)
- **Monospace:** `Cascadia Mono, Consolas` (`12px/17px`, `Typography.NumeralAlignment="Tabular"`)

## Layout & Components

- **Window Shell:** `1180x780` default (`740x600` minimum, `PerMonitorV2` DPI-aware), `220px` left rail compacting to `164px` below `860px`, fluid content capped at `920px`.
- **Home:** OEM Profile Status card with per-GPU summary tiles (`Synced` / `Needs attention`), 2-column Installed Graphics cards, OEM Settings section (`Expand all`/`Collapse all`, search + `All`/`Active`/`Missing`/`Changed` segmented status filter, per-GPU cards with sibling `Select all`/`Clear` buttons, opt-in checkboxes starting at 0 selected, `Show full value` expander), and an edge-to-edge **Sticky Bottom Apply Bar** (`N settings selected` + `Save selection` + primary `Apply selected (N)`).
- **History:** Grouped Settings-style backup list with `Available` pills, per-backup `Open folder` + destructive `Restore backup`, collapsible `Included settings (N)` registry preview, and collapsed `Activity log`.
- **Advanced:** Fluent underline 3-tab layout (`Build profile` 3-step cards + Dark Fluent `DataGrid` + Selected Row Inspector; `Optional settings` categorized Settings-style toggle cards + NVIDIA power controls + collapsible NVAPI table; `Snapshots & tools` saved snapshot selector + inline diff summary + unified Maintenance tools card with Screen safety test, AMD audio extension info, and OEM Extension INF packages).
- **Safety Confirmation Dialog (`WatchdogDialog`):** `460px` topmost dialog (`#1B2023`) with monitor icon header, nested `#171C1F` countdown card (`Automatic rollback in` / `15 seconds` + 6px accent progress bar), and `#171C1F` footer with fail-safe initial focus on `Revert now` (`IsCancel="True"`) beside primary `Keep changes`.
