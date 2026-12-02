# Rules

Real D-ATIS contains text that makes no sense on VATSIM, such as "hazardous weather available from Flight Service"
or a drone sighting. Rules remove or rewrite that text before it reaches vATIS.

- [How text is processed](#how-text-is-processed)
- [Built-in rules](#built-in-rules)
- [Airport rules](#airport-rules)
- [Deletion rules](#deletion-rules)
- [Frequencies](#frequencies)
- [Changing or adding built-in rules](#changing-or-adding-built-in-rules)

## How text is processed

For each station, in this order:

1. The first two sentences of the D-ATIS (the header and the weather report) are dropped. vATIS supplies those itself.
2. The tail `...ADVS YOU HAVE INFO x` is dropped.
3. The NOTAM heading is normalized to `NOTAMS...`. The forms `NOTICE TO AIRMEN`, `NOTICES TO AIRMEN` and
   `NOTICE TO AIR MISSIONS` (with or without a period) all become the same marker.
4. **Built-in rules** run, then **airport rules**, then **deletion rules** (below).
5. **Frequencies** are handled, position by position (below).
6. Whitespace and punctuation are tidied, and your vATIS contractions are substituted.
7. The text is split at the first `NOTAMS... `. Everything before it goes into *Airport Conditions* and everything
   after it into *NOTAMs*.

Every rule pattern automatically also swallows up to two trailing `,` `.` or `;`, so removing a sentence does not leave
stray punctuation behind. This is also why a rule that matches a *sentence* does not need to include its final period.

To see the result for an airport, open its **Summary** tab and tick *Show what was changed from the real-world text*:
removed words are struck through and words that were put in are highlighted. See [Airports](airports.md#summary).

![The Summary tab showing what the rules removed and what was put in](images/airport-summary.png)

## Built-in rules

Built-in rules apply to every airport. They are defined in
[`src/VatisSync.Core/Rules/builtin-rules.xml`](../src/VatisSync.Core/Rules/builtin-rules.xml) with an id and one or
more patterns; the name and description shown in Settings are in
[`Messages.resx`](../src/VatisSync.Core/Messages/Messages.resx) with the rest of the app's text. Each one can be
switched off. The switches for all airports are in the Settings
window (the gear icon), under *Default rules for all airports*. An airport can have its own set instead, on the
**Settings** tab of its page. See [Settings for one airport](airports.md#settings-for-one-airport).

![The Rules tab of the Settings window: default rules](images/settings-rules.png)

### What counts as a sentence

The patterns use `{S}` as a shorthand for "any text up to a period, but a period between two digits does not end
it". So `118.3` stays in one piece. A pattern written `{S}\bWORD\b{S}` therefore matches the whole sentence
containing `WORD`, from the previous period to the next. Rules that use it remove entire sentences, never part of one.

That is deliberate but has a cost: a matching sentence is removed completely, including anything else useful in it.

### `flight-service-pointers`

Removes sentences that mention any of these whole words or phrases:
`FSS`, `AFSS`, `FLIGHT SERVICE`, `HAZD WX`, `HAZ WX`, `HAZARDOUS WX`.

Flight Service and its hazardous weather briefings do not exist on VATSIM.

Removed in the test capture (15 sentences):

| Airport | Sentence |
|---|---|
| KABQ | HAZARDOUS WX IN THE ABQ AREA CONTACT FSS FOR DETAILS. |
| KBOS | HAZD WX INFO FOR NEW ENGLAND AREA AVAILABLE ON FSS FREQS. |
| KCHS | ATTN ALL ACFT HAZARDOUS WX INFO CNTR WX ADVZY FOR THE CHS AREA ON FLT SVC FREQ. |
| KDJT | HAZD WX INFO AVBL FM IN FLIGHT OR FSS. |
| KFLL | CTC FSS FOR INFO. |
| KHPN | HAZD WX INFO FOR HPN AREA AVAILABLE ON FSS FREQ. |
| KLAX | HAZD WX INFO FOR LAX AREA AVBL FM FSS. |
| KMIA (arr and dep) | HAZD WX INFO FOR MIA AREA AVBL FSS. |
| KOKC | HAZD WX INFO FOR OKC AREA AVBL FM FLT WATCH OR FSS. |
| KONT | HAZD WX INFO FOR SOUTHERN CA AVBL ON FSS FREQUENCIES. |
| KPVD | HAZD WX INFO FOR PVD AREA AVBL FM FSS. |
| KSEA | HAZD WX INFO FOR WESTERN WA CONTACT FLIGHT SERVICE. |
| KTEB | HAZ WX INFO FOR TEB AREA AVBL FM MIV AFSS ON 122.2. |
| PHNL | MORE INFO AT HNL AFSS. |

Limits:
- The keywords must appear. A sentence that only says `FLT SVC` (as opposed to `FLIGHT SERVICE`) is not caught on its
  own. KCHS is removed only because it also says `HAZARDOUS WX`.
- KTEB's sentence includes a frequency (`122.2`). It is removed with the rest, and the frequency feature will
  not see it.

### `drone-laser-reports`

Removes sentences that mention the whole words `UAS`, `UAV`, `DRONE`, `DRONES` or `LASER`.

These are real-time sightings of real aircraft and lasers around a real airport, which have no counterpart on VATSIM.

Removed in the test capture (6 sentences):

| Airport | Sentence |
|---|---|
| KATL (arr and dep) | DRONE OVER TERMINALS B, C, AND D 200FT. |
| KDJT | UAS OPERATING SOUTH OF AIRPORT AT OR BELOW 600 FT. |
| KMEM | UNAUTHORIZED LASER ILLUMINATION EVENT, AT 1012Z, 5 MILES SOUTH WEST OF MEM, TEN THOUSAND FEET, GREEN LASER. |
| KONT | UAS IN THE VICINITY OF ONT AOB 200 FEET. |
| KPVD | DRONE 1 NM NW OF THE FIELD AT OR ABOVE 300 FT AGL. |

Limits: other wordings, such as `UNMANNED AIRCRAFT`, are not matched.

### `tfr-notam-pointers`

Two patterns, in this order:

1. `CHECK NOTAMS` (optionally followed by `FOR ADNL INFO`), together with the whitespace before it, but only when it is
   followed by `...`. This is the pointer that tells pilots to read the NOTAMs.
2. Any sentence containing `TFR IN EFFECT`.

The first pattern exists because of how the NOTAM heading is normalized. The text `CHECK NOTAMS.` becomes
`CHECK NOTAMS...`, which looks exactly like the NOTAM heading and would make the split in step 6 land in the wrong
place. Removing the pointer first keeps the split where it belongs. Removing a sentence that contains only that
pointer would glue its neighbours together and break the split (leaving `NOTAMS....`), so the pointer is removed
without taking the sentence with it.

Removed in the test capture (2 sentences):

| Airport | Sentence |
|---|---|
| KDJT | TFR IN EFFECT CHECK NOTAMS... |
| KFLL | TFR IN EFFECT FOR THE SOUTH FLORIDA AREA. |

Limits: only the exact phrase `TFR IN EFFECT` is matched. Other TFR wording is left alone.

## Airport rules

Not to be confused with an airport's own *settings* (which built-in rules and frequency modes it uses, kept in the
[Airports folder](airports.md#the-airports-folder)). This section is about your own text replacements for a single
airport, which live in a [TOML](https://toml.io) file, the same format as the Airports folder:

```
%APPDATA%\VatisSync\replacements.toml
```

**Open my rules file** in Settings creates it the first time, with a short explanation and an example to uncomment.

```toml
# Rules for San Francisco
[KSFO]
'CLSD' = 'CLOSED'
'CTC GC FOR PUSH' = ''
'(?<!TWY )\bB CLSD\b' = ''   # single quotes: the pattern is taken exactly as written
```

- One table per airport (`[KSFO]`), one rule per line. On the left a regular expression, on the right what to put in
  its place. An empty value removes the match.
- Rules run in the order written.
- Write patterns in single quotes: a backslash then needs no escaping, so `\b` is written `\b`. A pattern that
  itself contains a single quote goes in double quotes instead, where each backslash is doubled (`"\\b"`).
- In a replacement, `\1` refers to the first capture group. `%r` is removed, for compatibility with old rule files.
- Lines starting with `#` are comments. A pattern written twice keeps the last replacement.
- The file is re-read when it changes, so no restart is needed. If it is invalid, the last good copy is kept and a
  warning names the file.
- A pattern that does not compile is skipped, and one that takes more than a second is abandoned.
- The `{S}` shortcut is **not** available here. Write the full pattern.

Tip: match the text as it looks after step 3 above, in capitals, and remember the trailing punctuation is handled
for you.

## Deletion rules

If you delete a piece of text in vATIS, vATIS-Sync notices after the next refresh and removes the same words from
that station from then on. It compares words, not punctuation, and only acts on pure deletions. Edits and additions
are left alone. If you delete a contraction that vATIS inserted (for example `@TB`), the original words are
what gets removed.

## Frequencies

Real ATIS often tells pilots to contact a position on a frequency, and on VATSIM that controller may not be online.
There are no defaults for all airports: every airport has its own frequencies. Each airport lists them in its
settings file (see [The Airports folder](airports.md#the-airports-folder)), and each position gets a choice on the
**Settings** tab of its page (see [Airports](airports.md#settings-for-one-airport)):

- **Keep as is** (default): keep the real-world text.
- **Remove**: remove the instruction.
- **Replace with** one of the airport's listed frequencies, for example `Replace with Ground South, 121.800 (SFO_S_GND)`.
  An airport that lists none offers only the first two.

Replacement frequencies are always chosen by you. They are never guessed or looked up. The name and VATSIM login of a
listed frequency only label it in the list.

If a position is set to a frequency the file no longer lists, it shows `(not in this airport's list)`, the real text is
kept, and the airport's **Summary** tab says why. A listed frequency that is not valid is not offered, and the Summary
says so too.

![An airport's own frequency settings, with positions set to its listed frequencies](images/airport-settings.png)

Positions: clearance delivery, ground, tower, departure, approach, ramp, metering, helicopter control, and
*Other* for a frequency whose position the text does not name (KMIA's `RWY 9 FREQ 123.9`).

### What counts as an instruction

The detector is built into the app (not a regex rule). A frequency is the anchor: it finds frequencies between
118.000 and 136.999, written as digits (`121.9`) or spelled out (`ONE THREE THREE POINT FIVE SEVEN`), and works out
the position from the words around it. Text that names a position but has no frequency (`CONTACT CD 10 MIN PRIOR TO
PUSH`) is never touched.

- **Extent.** An instruction stops at commas, semicolons and the end of the sentence, so neighbours are left alone.
  `DEPG RWY 28C, TWR FREQ 128.3` becomes `DEPG RWY 28C` when tower is on Remove. A trailing qualifier goes with
  it (`CTC GND ON 121.9 FOR CLNC AND TAXI INSTRUCTIONS`, `GROUND ON 123.77 WEST OF RWY 17/35`).
- **Several pairs in one sentence.** `TWR FREQ FOR RWY 10L IS 119.3 TWR FREQ FOR RWY 10R IS 120.2` is handled pair by
  pair; a pair that names no position (`... NORTH 128.975 SOUTH 130.825`) takes the previous pair's position.
- **Several positions in one instruction.** `CD AND GC COMBINED ON 123.9` changes only when every position named
  has the same choice (both Remove, or both Replace with the same frequency). If only clearance is on Remove, the text
  stays, because ground may still be online.
- **Never changed:** the ATIS frequency itself (`DEPARTURE ATIS 118.125`) and Flight Service frequencies.
  The Flight Service built-in rule runs first and removes most of those sentences anyway.
- **Known limit.** When an instruction is woven into a longer list, only its own clause goes: KPHX's
  `CLNC DLVY FREQ 133.7, INT, E13 INT, ...` leaves `INT, E13 INT, ...` behind.

Frequencies are applied after the built-in, airport and deletion rules and before your contractions.

## Changing or adding built-in rules

Rules are tested against captured real data in `tests/VatisSync.Tests`. `BuiltInRulesTests` pins how many sentences
each rule removes from the 88-entry capture and checks that rules only remove text, never change it, and never break
the NOTAM split. After changing a rule, run `dotnet test` and read the sentences the test prints. The numbers should
change only when the rule starts touching different text, so check that before updating them.
