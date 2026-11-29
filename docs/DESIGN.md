# Design direction

How vATIS-Sync should look, sound and behave, and why. New UI follows this file; the antislop rules check work
against it. Everything here describes what the app already does, except where a line says it is still open.

Reading this as: a Windows desktop utility for VATSIM controllers, open beside vATIS and CRC during a session, in a
native Windows style. Dial: ENERGY 1 / RHYTHM 1 / MOTION 1.

## Who it is for, and what that means

The user is a controller working traffic. Their attention belongs to the radar and the frequency, not to this app.

- The app stays quiet until something needs a decision. A runway or approach change is the only thing it asks about,
  and the first fill after Start never asks.
- It never takes the screen or the keyboard. A change waiting for review shows as a small strip in a corner that
  cannot receive keystrokes; the comparison window opens only when the controller clicks Review. The sound is off by
  default.
- When it acts, it says what it did in one line, in the Log and in a short message card.

## Dials

| Dial | Value | Why |
|---|---|---|
| ENERGY | 1 | A tool on a second monitor during a session. It should look like part of Windows, not ask to be looked at. |
| RHYTHM | 1 | Every page is the same kind of thing (a list, a summary, settings), so it uses the same layout. Uniform on purpose. |
| MOTION | 1 | Hover and focus states, plus message cards that come in (0.2 s) so a new message is noticed and fade out (0.25 s) when they clear. Nothing else moves. |

## Identity

The app looks native to Windows so it sits next to vATIS and CRC without standing out: Segoe UI, Segoe Fluent Icons,
small radii, flat surfaces. Its own character comes from what it shows, not from decoration:

- **The D-ATIS text as written.** Airport conditions and NOTAMs appear in monospace boxes, upper case, exactly as vATIS
  will receive them. That aviation text is the one place capitals belong.
- **The change view.** Removed text in red with a strikethrough, added text in green, unchanged text plain. The same
  red and green mean the same thing everywhere else in the app.

## Color

Every color is a named role in `src/VatisSync/Themes/Palette.Light.xaml`, with the same names in
`Palette.Dark.xaml` and `Palette.HighContrast.xaml`. Styles and windows use the names, never a hex value.

- **One blue** (`Accent`): selection, the focus ring, primary fills. Blue text uses `AccentText`, a shade that reads on
  gray.
- **Status colors keep one meaning each**: green for in step or written, amber for a warning or a disregarded change,
  red for an error or removed text. Each comes as text, mark (dots and borders), wash (soft background) and fill (big
  buttons). Solid color fills are kept for the main action: the Start / Stop button (green to start, red to stop)
  and at most one blue primary button in a window.
- **Neutrals** for everything else. The sidebar and Settings window are a shade grayer than the main surface.
- **Themes**: light, dark, and Windows High Contrast, which uses the colors the user chose in Windows whatever the app
  setting says. Dark colors are lighter versions of the same roles so they read on dark gray.
- **Contrast**: text at least 4.5:1, marks and outlines (including `ControlBorder`, the outline of text boxes, lists
  and tabs) at least 3:1, in every theme. `ThemeTests` checks every pair in use for dark and light; in light it skips
  the few pairs that use a Windows system color.

## Type

| Use | Font | Size and weight |
|---|---|---|
| Body, controls | Segoe UI | 13 |
| Hints, notes, small labels | Segoe UI | 12, `TextSecondary` |
| Section and card titles | Segoe UI | 15 SemiBold |
| Status headline ("Up to date"), approval headline | Segoe UI | 18 SemiBold |
| Page title (Overview, airport code) | Segoe UI | 22 SemiBold |
| D-ATIS text, Log lines | Consolas | monospace, so the text reads exactly as vATIS gets it |
| Icons | Segoe Fluent Icons, falling back to Segoe MDL2 Assets | 18 in the top bar and sidebar, 16 in message cards, 14 in the Start / Stop button, 13 in other buttons |

Segoe UI because it is the Windows system font: the app should read like the rest of the desktop. Headings and
labels are sentence case; no all-caps labels.

## Shape, space and depth

- Corner radius 4 for buttons, inputs, tabs, boxes and cards; 3 for menu items and Log lines; 6 for message cards and
  the focus ring, which sits just outside the control.
- Surfaces are flat and separated by a 1 px border or a change in shade. The only shadow is under dropdown popups,
  because they float over other content.
- No gradients, glow, blur or background patterns.

## Words

All on-screen text lives in one file, `src/VatisSync.Core/Messages/Messages.resx`: messages, labels, buttons, hints,
tooltips and screen-reader names. The XAML names a text with `{t:Text key}`, and a test fails if a label is written
straight into the XAML.

- Short and plain. Say what happened, then what happens next or what to do: "Couldn't get a fresh real-world D-ATIS
  ({reason}). Showing the last copy."
- Use the controller's words: D-ATIS, NOTAMs, station, position, runway, approach. Spell out anything the app made up.
- Buttons name their action: Start, Resync, Review, Later, Open log folder.
- Contractions are fine ("Couldn't"). Sentence case. No em dashes, no exclamation marks, no marketing words.
- An error says what went wrong and what the app does about it. A setting it cannot use says why and where to fix it.

## States

Every view that shows data has an empty, a loading and an error state with text, never a blank area or a spinner
alone. Status is never shown by color alone: a dot comes with a word, removed text has a strikethrough as well as red.

## Keyboard

Every control should be reachable with Tab and show the focus ring (2 px `Accent`); buttons, tabs, lists, checkboxes
and dropdowns use that style. A full keyboard walk through every window has not been done yet. The review strip is the
one exception by design: it never takes keyboard focus, so typing in vATIS or CRC can never answer it.
