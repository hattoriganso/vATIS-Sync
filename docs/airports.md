# Airports

Everything about the airport list on the left of the window: where the airports come from, what the words under them
mean, what each airport's page shows, and where an airport's own settings are kept.

- [Where the airports come from](#where-the-airports-come-from)
- [The airport list](#the-airport-list)
- [An airport's page](#an-airports-page)
- [Settings for one airport](#settings-for-one-airport)
- [The Airports folder](#the-airports-folder)

![The main window: the Overview, with the airport list on the left](images/overview.png)

## Where the airports come from

The list is filled only from the vATIS profile you have open. There is no way to type an airport in: an airport that is
not in your profile cannot be synced, so listing it would do nothing.

- **When it is read.** When the app starts, and when you press **Refresh** in the left column. It is not checked again by
  itself, so a station you add in vATIS appears after the next Refresh.
- **Which stations count.** A station is used only if it has a preset named exactly `D-ATIS`. Capital letters and the
  hyphen matter: `d-atis`, `DATIS` and `D ATIS` do not match. The app writes the real-world text into that preset.
  A brand-new, empty station has no such preset, so it is skipped. The Log names every skipped station
  (`Skipped 1 station in your vATIS profile with no preset named "D-ATIS": KJFK.`).
- **What an airport is.** The first four letters of the station name. `KMIA_A` (arrival) and `KMIA_D` (departure) are two
  stations of one airport, `KMIA`.
- **If vATIS cannot be read.** A yellow bar says `Couldn't sync with vATIS, retrying in N seconds`, and the countdown
  runs down by itself. When it ends the app tries again, and starts a new 15-second countdown if that fails, until vATIS
  answers. **Retry now** tries immediately and restarts the countdown if that fails too. Every failed attempt and every
  success is written to the Log.

  ![The window while vATIS is not answering: an empty list, a countdown and a yellow bar](images/discovery-waiting.png)

- **Nothing is remembered.** The list starts empty each time the app starts and fills as vATIS answers. Each airport's
  own settings are kept on disk anyway (see [The Airports folder](#the-airports-folder)).

## The airport list

The **Overview** tile at the top shows the overall status, your stations and the Log. The airports are listed under
**AIRPORTS**, with a small status word under each:

| Word | Meaning |
|---|---|
| **Not started** | In the profile, but the sync has not written anything into vATIS for it yet. |
| **Offline** | The real-world D-ATIS text has been written into its vATIS station, but the ATIS is not connected. |
| **Live** | At least one of its stations is connected with the real-world text, so the ATIS is on the air. |
| **No D-ATIS available** | There is no current real-world D-ATIS to put in it. In amber when one of its stations is connected (the ATIS is live without it); in grey when none is, since nothing needs doing. |
| **Disregarded** | You disregarded a change, so vATIS differs from the real-world ATIS. Shown in amber until the two agree again (see [Approving changes](approval.md#when-vatis-no-longer-matches)). The airport's page has a **Resync** button for it. |
| **Needs review** | A runway change is waiting for your decision, so nothing has been written for this airport yet. Shown in amber over every other word (see [How you are told](approval.md#how-you-are-told)). |
| **Not in profile** | It was in the list, but a later read of the profile did not include it. It stays listed, in amber, for the rest of the session so you notice. Its settings are kept and nothing is synced for it. If vATIS reports it again, it goes back to normal. |

When an airport's stations differ, it shows the one that matters most: Needs review, then Disregarded, then a live
station with no D-ATIS available, then Live, Offline, an offline station with no D-ATIS available, and Not started.

The dot beside each airport is filled when one of its stations is connected and a ring when none is. It is green,
and turns amber for **Needs review**, **Disregarded** and a live **No D-ATIS available**: the ATIS is live, but it is not
what the real world says.

An empty profile (no station with a D-ATIS preset) marks every listed airport **Not in profile** and shows a warning.

Here KPHX needs review: its word and its dot are amber, and so is its row under **Your stations**.

![The Overview with one airport waiting for review](images/overview-review.png)

## An airport's page

Under the airport's name are two tabs. **Summary** is shown first; each airport remembers which tab you last used for the
rest of the session.

### Summary

One card for each station of the airport. A card shows:

- where the station stands, in the same words as the airport list (for example `Live: on the network with the real-world text.`),
- which information letter this is and how long ago it was issued, for example `Information P, issued 12 minutes ago.`,
- the **Airport conditions** and **NOTAMs** text, as it would be written into vATIS.

The checkbox **Show what was changed from the real-world text** compares that text with the raw real-world D-ATIS:
words that were taken out are struck through in red, and words that were put in (a replacement frequency, for example)
are highlighted in green.

![The Summary tab of KMIA, with the comparison switched on](images/airport-summary.png)

In this picture a built-in rule took out the Flight Service sentence, and KMIA's own frequency setting replaced two
frequencies with `118.300`.

It works before you press Start. The app downloads the real-world D-ATIS from atis.info (the same source the sync uses)
and applies this airport's rules and frequency settings itself. It writes nothing into vATIS.

- It follows the settings: change a rule or frequency and the text updates a moment later.
- A download is reused for a minute, so moving between airports does not download again each time. **Update now** forces
  a fresh download.
- If an airport has no real-world D-ATIS, or it is more than an hour and three quarters old, the card says so instead of
  showing text. If the download fails but an older copy exists, the older copy is shown with a yellow note.
- It leaves out two things that live in vATIS: your vATIS contractions, and text you deleted by hand (see
  [Deletion rules](rules.md#deletion-rules)). The real text written into vATIS may differ from the preview in those two ways.

### Settings

The rules and frequency settings for this airport. See the next section.

## Settings for one airport

Two kinds of settings can differ from airport to airport: which [built-in rules](rules.md#built-in-rules) are on, and how
each position's [frequencies](rules.md#frequencies) are handled.

- **Rules.** The gear icon opens the Settings window. On its Rules tab, the **Global rules** apply to every airport
  that has no local rules. On an airport's Settings tab, untick **Use the global rules** to give that airport local
  rules, which start as a copy of the global rules as they are at that moment. Tick it to use the global rules again.
- **Frequencies.** There are no defaults: each airport lists its own frequencies in its file, by hand (see
  [The Airports folder](#the-airports-folder)). **Open this airport's file** opens it, creating it with an example
  first if the airport has none. The list is read again when you save the file. Each position then offers **Keep as is**,
  **Remove**, or one of the listed frequencies.
- Settings are saved as soon as you change them. While the sync is running, changes apply the next time you press Start.

![The Settings tab of KMIA: the global rules, and its own frequencies](images/airport-settings.png)

## The Airports folder

Each airport's own settings are saved in a file of their own:

```
%APPDATA%\VatisSync\Airports\KSFO.toml
```

**Open the airports folder**, on the Rules tab of the Settings window, opens this folder in Explorer.

- The file is written the moment you change that airport's settings, and read when the airport appears in your profile
  and whenever the file changes.
- It is kept whether or not the airport is in the profile that is open, so settings survive between sessions even while
  the airport is not loaded. The sync uses every file in the folder, listed or not.
- An airport that uses the global rules and lists no frequencies has no file; one that goes back to that loses its
  file.
- The format is [TOML](https://toml.io), so the file can have comments. The app puts short explanations at the top of
  every file it writes:

```toml
# vATIS-Sync settings for KSFO only.
# The app writes this file whenever you change this airport's settings. You can edit it by hand; the app
# reads it again when it changes. Comments you add are not kept the next time the app saves it.

# true: this airport uses the global rules chosen in Settings. false: it uses its own local rules below.
use-global-rules = false
# Built-in rules switched OFF for this airport (only used when use-global-rules is false).
# Rule names: flight-service-pointers, drone-laser-reports, tfr-notam-pointers
disabled-rules = ["drone-laser-reports"]

# This airport's frequencies, one [[frequency]] block each. They are offered on the airport's Settings tab.
# frequency is required, such as "121.800". name and login (the VATSIM login) are optional and only label it.
[[frequency]]
frequency = "118.200"
name = "Clearance Delivery"
login = "SFO_DEL"

[[frequency]]
frequency = "121.800"
name = "Ground"
login = "SFO_GND"

[[frequency]]
frequency = "120.500"
name = "Local South"
login = "SFO_S_TWR"

[[frequency]]
frequency = "120.950"
name = "Local North"
login = "SFO_N_TWR"

# What to do with each position: mode is "Remove" or "Replace". With "Replace", frequency is one listed above.
# Positions left out keep the real-world text. Positions: ClearanceDelivery, Ground, Tower, Departure, Approach, Ramp, Metering, Helicopter, Other
[positions]
ClearanceDelivery = { mode = "Replace", frequency = "118.200" }
Ground = { mode = "Replace", frequency = "121.800" }
Tower = { mode = "Replace", frequency = "120.500" }
Ramp = { mode = "Remove" }
```

Editing by hand:

- The app reads the file again when you save it, and rewrites it whenever you change that airport on its page. A comment
  you add is not kept when it does.
- Keys that are missing mean "use the global rules" and "keep the real-world text". Keys the app does not know are
  ignored, and so are positions or modes it does not recognize, and `[[frequency]]` blocks without a frequency.
- A `Replace` must name a frequency from the list, written the same way (`121.800`, not `121.8`). Otherwise the real
  text is kept and the airport's Summary tab says why.
- Settings written by older versions (`use-default-frequencies` and `[frequencies]`) are ignored. Their
  `use-default-rules` is still read as `use-global-rules`, and is written under the new name the next time the app saves.
- A frequency must be an 8.33 kHz channel between 118.000 and 136.990, written like `121.900` or `121.905`. Trailing
  zeros are optional, so `125.5` is 125.500, and two decimals may stand for a 25 kHz channel, so `121.72` is 121.725.
  An invalid one is kept in the file but not offered, and the airport's Summary tab says why.
- If a file cannot be read (it is not valid TOML), the app sets it aside as `KSFO.toml.broken`, warns you, and uses the
  default settings for that airport. What you wrote is not overwritten. A file that cannot be read after you save it
  while the app is running stays where it is with a warning, and the page keeps its last settings until you fix it.
