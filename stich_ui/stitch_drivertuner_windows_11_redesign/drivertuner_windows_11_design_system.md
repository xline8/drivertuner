---
name: "DriverTuner — Windows 11 Dark Mica"
description: "A native Windows 11 Fluent Design system for DriverTuner, built around Dark Mica surfaces, subtle 1px borders, restrained accent blue, and clear typographic hierarchy."
---

## Overview

DriverTuner is a native Windows 11 desktop utility (C# / .NET 10, WPF, WPF-UI) that helps laptop owners inspect, select, restore, and safely revert OEM GPU settings after installing retail AMD or NVIDIA drivers. The design language combines Windows 11 Settings, Microsoft Fluent Design, and macOS-level attention to spacing and typography.

The interface prioritizes clarity, trust, and restraint over visual complexity. Every screen uses Dark Mica tonal layering, subtle 1px hairline separators, comfortable spacing, and plain-English explanations so non-technical users understand what a setting does before applying it.

### Do's and Don'ts

- **Do** use Dark Mica tonal surfaces (`surface`, `surface-container-low`, `surface-container`) with subtle 1px `outline-variant` borders.
- **Do** use sentence case for all headings, labels, and controls, and verb-first labels for buttons.
- **Do** keep technical details (Registry keys, hardware IDs, INF names) secondary or inside collapsed expanders.
- **Don't** use generic SaaS dashboard cards, heavy drop shadows, neon gradients, gaming RGB accents, or unnecessary charts.
- **Don't** use em dashes (`—`) in user-facing copy, or developer jargon where plain English works.
- **Don't** invent capabilities that are not part of DriverTuner.

## Colors

The palette is anchored in Windows 11 Dark Mica neutrals paired with a restrained Fluent accent blue (`#60CDFF` / `#B4E4FF`). Semantic colors are reserved strictly for synchronization and safety states: green for synced/active, amber for attention/missing/changed, and red for failures or rollback/destructive actions.

```yaml
colors:
  success: "#6CCB5F"
  on-success: "#0B2908"
  success-container: "#183A14"
  on-success-container: "#C8F5C0"
  warning: "#FFB955"
  on-warning: "#291800"
  warning-container: "#452B00"
  on-warning-container: "#FFDDB4"
  light:
    primary: "#006687"
    on-primary: "#FFFFFF"
    primary-container: "#60CDFF"
    on-primary-container: "#005572"
    secondary: "#3F6376"
    on-secondary: "#FFFFFF"
    secondary-container: "#C2E8FE"
    on-secondary-container: "#45697C"
    tertiary: "#835500"
    on-tertiary: "#FFFFFF"
    tertiary-container: "#FCB347"
    on-tertiary-container: "#6E4700"
    error: "#BA1A1A"
    on-error: "#FFFFFF"
    error-container: "#FFDAD6"
    on-error-container: "#93000A"
    background: "#F6FAFE"
    on-background: "#171C1F"
    surface: "#F6FAFE"
    surface-dim: "#D6DADE"
    surface-bright: "#F6FAFE"
    surface-container-lowest: "#FFFFFF"
    surface-container-low: "#F0F4F8"
    surface-container: "#EAEEF2"
    surface-container-high: "#E4E9ED"
    surface-container-highest: "#DFE3E7"
    on-surface: "#171C1F"
    surface-variant: "#D9E4EC"
    on-surface-variant: "#3E484E"
    outline: "#6E797F"
    outline-variant: "#BDC8CF"
    inverse-surface: "#2C3134"
    inverse-on-surface: "#EDF1F5"
    inverse-primary: "#74D1FF"
  dark:
    primary: "#B4E4FF"
    on-primary: "#003548"
    primary-container: "#60CDFF"
    on-primary-container: "#005572"
    secondary: "#A7CCE1"
    on-secondary: "#0A3446"
    secondary-container: "#264B5D"
    on-secondary-container: "#96BACF"
    tertiary: "#FFD6A4"
    on-tertiary: "#452B00"
    tertiary-container: "#FCB347"
    on-tertiary-container: "#6E4700"
    error: "#FFB4AB"
    on-error: "#690005"
    error-container: "#93000A"
    on-error-container: "#FFDAD6"
    background: "#0F1417"
    on-background: "#DFE3E7"
    surface: "#0F1417"
    surface-dim: "#0F1417"
    surface-bright: "#353A3D"
    surface-container-lowest: "#0A0F12"
    surface-container-low: "#171C1F"
    surface-container: "#1B2023"
    surface-container-high: "#262B2E"
    surface-container-highest: "#303539"
    on-surface: "#DFE3E7"
    surface-variant: "#3E484E"
    on-surface-variant: "#BDC8CF"
    outline: "#889299"
    outline-variant: "#3E484E"
    inverse-surface: "#DFE3E7"
    inverse-on-surface: "#2C3134"
    inverse-primary: "#006687"
```

## Typography

Because Segoe UI Variable is a Windows system font not hosted on Google Fonts, **Wix Madefor Display** is used for page titles and section headings, **Instrument Sans** for body copy, controls, and descriptions, and **Red Hat Mono** for Registry paths, hardware IDs, and driver version numbers. All numeric indicators, timestamps, and counts use `tabular-nums`.

```yaml
typography:
  display-lg:
    fontFamily: "Wix Madefor Display"
    fontSize: 36px
    fontWeight: 600
    lineHeight: 44px
    letterSpacing: -0.5px
  display-lg-mobile:
    fontFamily: "Wix Madefor Display"
    fontSize: 28px
    fontWeight: 600
    lineHeight: 34px
    letterSpacing: -0.25px
  headline-lg:
    fontFamily: "Wix Madefor Display"
    fontSize: 24px
    fontWeight: 600
    lineHeight: 32px
    letterSpacing: -0.2px
  headline-md:
    fontFamily: "Wix Madefor Display"
    fontSize: 18px
    fontWeight: 600
    lineHeight: 24px
    letterSpacing: 0px
  title-md:
    fontFamily: "Instrument Sans"
    fontSize: 15px
    fontWeight: 600
    lineHeight: 20px
    letterSpacing: 0px
  body-md:
    fontFamily: "Instrument Sans"
    fontSize: 14px
    fontWeight: 400
    lineHeight: 20px
    letterSpacing: 0px
  body-sm:
    fontFamily: "Instrument Sans"
    fontSize: 12px
    fontWeight: 400
    lineHeight: 16px
    letterSpacing: 0px
  label-lg:
    fontFamily: "Instrument Sans"
    fontSize: 14px
    fontWeight: 500
    lineHeight: 20px
    letterSpacing: 0px
  label-sm:
    fontFamily: "Instrument Sans"
    fontSize: 12px
    fontWeight: 500
    lineHeight: 16px
    letterSpacing: 0.1px
  mono-sm:
    fontFamily: "Red Hat Mono"
    fontSize: 12px
    fontWeight: 400
    lineHeight: 16px
    letterSpacing: 0px
```

## Layout & Spacing

The desktop window uses a persistent 220px left navigation rail (`Home`, `History`, `Advanced`) and a fluid main content area with a comfortable maximum width (`920px`) centered or left-aligned with consistent horizontal margins (`32px`). Spacing follows a strict 4px base unit with 8px, 12px, 16px, 24px, and 32px steps.

```yaml
spacing:
  gutter-xs: 4px
  gutter-sm: 8px
  gutter-md: 12px
  gutter-lg: 16px
  gutter-xl: 24px
  section: 32px
  page-margin: 32px
```

## Elevation & Depth

Hierarchy relies on **tonal surface steps** and **1px hairline borders** (`outline-variant` at low visual weight), matching Windows 11 Settings cards (`surface-container-low` / `surface-container`) sitting on the Dark Mica `surface` backdrop. Shadows are omitted on standard content rows and reserved solely for floating dialogs such as the Safety Confirmation Dialog.

## Shapes

Corners follow Windows 11 Fluent geometry: `4px` for checkboxes, badges, and small controls; `8px` for primary buttons, inputs, and list rows; `12px` for Settings-style grouped containers and modal dialogs.

```yaml
rounded:
  sm: 4px
  DEFAULT: 8px
  md: 8px
  lg: 12px
  full: 9999px
```

## Motion & Micro-interaction

Interactions feel immediate and native, with crisp 100ms state transitions on hover, focus, and checkbox toggles, and 180ms deceleration for expandable sections and modal dialogs.

```yaml
motion:
  state-change:
    duration: 100ms
    delay: 0ms
    timingFunction: ease-out
  surface-enter:
    duration: 180ms
    delay: 0ms
    timingFunction: cubic-bezier(0.2, 0, 0, 1)
  surface-exit:
    duration: 120ms
    delay: 0ms
    timingFunction: cubic-bezier(0.3, 0, 1, 1)
```

## Voice & Content Strategy

- **Tone:** Calm, direct, reassuring, and plain-spoken. Explain what a setting does in everyday language before showing technical details.
- **Capitalisation:** Sentence case across all titles, navigation items, section headers, and buttons.
- **Action labels:** Verb-first phrases naming the outcome (`Apply selected (5)`, `Restore backup`, `Open backup folder`, `Keep changes`, `Revert now`).
- **Formatting:** Never use em dashes (`—`). Use `tabular-nums` for dates, counts, and countdowns.

## Components

Component implementations live as individual HTML sticker sheet files in
`components/`. Each file contains the canonical, styled HTML components with
`<!-- COMPONENT: name -->` comment markers. Read each file before use.

- **Badge** → `@components/badge.html` — `badge-numeric`, `badge-dot`
- **Button** → `@components/button.html` — `button-primary`, `button-icon`, `button-with-icon`
- **Card** → `@components/card.html` — `card-elevated`, `card-action`, `card-interactive`, `card-interactive-2`
- **List** → `@components/list.html` — `list-single`, `list-two-line`, `list-leading-icon`, `list-trailing-action`, `list-interactive`, `list-interactive-2`
- **Typography** → `@components/typography.html` — `typography-display`, `typography-body`, `typography-label`
