# Changelog

PMWT (called TickScope up to 1.10) follows [semantic versioning](https://semver.org/): patch releases fix things, minor releases add features,
major releases change saved data in incompatible ways. The version is set in `Directory.Build.props`.

## 1.12.0 — 2026-11-30

### Smaller built-in movement list
- The built-in list now has about 90 movements: commonly cited modern calibers, Omega co-axials, the Soviet calibers
  from the WatchUSeek thread, the WatchRepairTalk pocket-watch sizes, tuning forks and Christopher Ward's CW-001 and
  CW-002. The ~3,800 entries from the WatchmakingTools.com lift angle list are gone: its terms don't allow
  republishing it, and PMWT is now shared publicly.
- A database that already has those entries keeps them; nothing is removed from it. Add any other movement yourself
  in **Database…**.
- `tools/movement-seed/build-seed.ps1` builds the list on its own, without the compiled list.

## 1.11.2 — 2026-11-03

- The movement list has Christopher Ward's CW-001 (SH21) and CW-002 (True GMT), at 28,800 bph. Neither has a
  published lift angle, so both use 51°, the usual value for a Swiss lever 4 Hz movement. An existing database gets
  them on the next start.

## 1.11.1 — 2026-11-02

- PMWT has its own icon: a watch with a green seconds hand, for `PMWT.exe`, its shortcuts, every window's title bar
  and taskbar button, and the Linux menu entry. It is drawn by `tools/icon/make-icon.ps1` (each size from 16 to
  256 pixels on its own, so small sizes stay crisp).

## 1.11.0 — 2026-11-02

### Renamed: TickScope is now PMWT, the Poor Man's Watch Timegrapher
- Window titles, messages, reports, the manual (`PMWT-Manual.pdf`), `PMWT.exe`, the setup, the Start menu and Apps
  entries, and the Linux package and command (`pmwt`, in `/opt/pmwt`) all carry the new name.
- Your data comes along. The first time PMWT starts, it moves `%LOCALAPPDATA%\TickScope` (`~/.local/share/TickScope`
  on Linux) to `%LOCALAPPDATA%\PMWT` (`~/.local/share/PMWT`): database, settings, backups and the NAS location. If it
  can't (TickScope still running on this computer), it uses the old folder and moves it on a later start; an
  existing PMWT folder is never replaced. `PMWT_DATA_DIR` names a different data folder (`TICKSCOPE_DATA_DIR` still
  works).
- The database file keeps its name (`tickscope.db`), so a database on a NAS works with every computer during the
  change, and PMWT and TickScope warn each other when the other has it open.
- The PMWT setup replaces TickScope: it removes TickScope's program files, shortcuts and Apps entry, and suggests a
  PMWT folder next to where TickScope was. The Linux `pmwt` package replaces `tickscope`.
- The code's projects and namespaces keep the old name (`TickScope.Core`, `TickScope.Desktop`).

## 1.10.10 — 2026-11-02

### Fixes
- An impossible reading on one side no longer pulls the amplitude up. When the tick or the tock reads above 360°
  (more than a lever escapement can swing: it took an earlier sound for its drop) and the other side reads
  plausibly, the amplitude comes from the plausible side. A Poljot 3133 dial up read tick 456° / tock 297°, shown as
  360°; now 297°. Both sides are still shown, and the reading stays marked uncertain (*), since a side misread that
  far says the beat sounds are hard to read.

## 1.10.9 — 2026-11-01

### Amplitude from one side only is marked
- When only the tick or only the tock shows a clear third sound (a Poljot 3133 tock is a cluster of similar sounds),
  the amplitude comes from that side alone. That is physically sound, as the balance swings equally far both ways,
  but it could not be checked against the other side, and it looked no different from a checked reading. It is now
  marked "one side only" in the main window (with a tooltip saying which side), † in the positions list, history and
  reports, with a footnote on the report. Unlike uncertain readings (*), it is still assessed. Earlier saved sessions
  are marked too.

## 1.10.8 — 2026-10-31

### Steadier readings
- Far fewer timing restarts. When a beat sound's average settles with its timing point slightly elsewhere (up to
  3 ms), the beats timed so far are moved by the same amount instead of being thrown away. On a Poljot 3133 the tock's
  timing point moved 1.5 ms about 5 s in, which restarted the timing three times in 30 s: readings vanished for
  seconds and then jumped about (+2 to +18 s/d with the beat rate set). It now reads +2 to +3.5 s/d throughout, with
  no restart, with the beat rate set or not. Across all test recordings, restarts went from 43 to 19. A move to a
  different sound altogether (over 3 ms) still restarts, as before.

## 1.10.7 — 2026-10-28

### Fixes
- With the beat rate set, beat error now agrees with Auto-detect on watches where a weaker sound runs straight into
  the loud one. Beats are timed half-way up their loud sound's rise; on the Helbros a weaker sound 2–5 ms before each
  tock never fell below half between them, so the point landed on the weaker sound, and where that was depended on how
  the two blended in the average: 2.0–2.7 ms with the beat rate set against 0.3 ms with Auto-detect (an independent
  check gives about 0.7). A sound that takes over 2 ms to climb from half to its peak is now timed at three quarters
  of its height. Helbros: 0.2 ms; a Seiko 5126 crown right: 2.3 → 0.6 ms. Clean rises are untouched: every other
  recording reads as before, and amplitudes are measured as before.
- Still to do: one 21,600 bph watch crown left, whose tock is a long spread-out sound, reads 5.2 ms with the beat
  rate set against 0.4 with Auto-detect. Use Auto-detect for it.

## 1.10.6 — 2026-10-28

### Fixes
- Auto-detect finds the beat rate of a watch that makes extra sounds between beats. A serviced Helbros at 21,600 bph
  had one or two more after every tock, 35–100 ms later, so the intervals between sounds were a mix of 50, 64, 116 and
  167 ms and no beat rate was ever found. When the usual check fails, Auto-detect now looks for the fastest standard
  beat rate at which the whole pattern of sounds repeats every oscillation (two beats). It locked after 2.4 s, at
  +33 s/d and 0.3 ms. Watches it already recognised are detected exactly as before.

## 1.10.5 — 2026-10-26

### Fixes (found on a Seiko 7005, crown right)
- No false beat error of a whole lift time on watches whose first sound is barely above the background. The trigger
  caught such a beat sometimes on its faint first sound and sometimes on its loud one, 15–27 ms apart, too far for
  the alignment to bridge: with the beat rate set, every tock was timed on its faint sound for 20 s (beat error 14.5 ms
  instead of about 0), then timing restarted and the reading was marked irregular. Beats caught on another sound than
  usual are now lined up by their loud sound when it clearly stands out, or left out. The beat rate set and Auto-detect
  now agree (0.0–0.1 ms); an earlier 21,600 bph recording with Auto-detect also went from 4.3 to 0.6 ms.
- When a beat's first sound is too faint to find in the average, the timing point is the loud sound's rise, rather
  than a bump in its decay (which had put tocks 5 ms late) or the soft start (which moved and restarted timing).
- Readings on other recordings are unchanged or within a few tenths.

## 1.10.4 — 2026-10-26

### Licence
- TickScope is now shared under the PolyForm Noncommercial License 1.0.0 (`LICENSE.md`), copyright 2026 dincognito5:
  free to use, copy, change and share for non-commercial purposes; not to be sold or used commercially. The licence
  is included in the installer, the zip and the Linux package (also as `/usr/share/doc/tickscope/copyright`).
- The sources of the built-in movement list are credited in the README and the manual; that data stays its
  compilers' work and is not covered by TickScope's licence.

## 1.10.3 — 2026-10-26

### Fixes
- Tooltips no longer cover the button they describe. They appeared at the mouse pointer, and near the bottom of the
  screen flipped up over the button and caught the click: **Time checks…** in My watches seemed to do nothing the
  first time (since 1.9.0). They now sit just below their control, or just above it when there is no room.

## 1.10.2 — 2026-10-26

### Fixes
- My watches no longer asks to save changes that weren't made, on opening it or moving to another watch (since
  1.9.0). The beat rate and movement boxes report changes when they merely lose focus or catch up with a new
  watch, so the form is now compared with the watch as saved; changing a field and putting it back also no longer
  counts as a change. Opening Time checks no longer quietly saves an unchanged watch first.

## 1.10.1 — 2026-10-26

### Fixes (found testing on Debian under WSL)
- A data folder that can't be written to (for example one made by starting TickScope with `sudo`, which belongs to
  root) gives a message naming the folder instead of crashing on start.
- Started as root, TickScope can't reach the desktop's sound server, and only the simulated watch was offered, with a
  cut-off pactl error. It now says it is running as root and should be started as yourself. The manual's
  troubleshooting table covers both.

## 1.10.0 — 2026-10-25

### Linux
- TickScope runs on 64-bit Linux (Debian, Ubuntu and similar) from the same code as on Windows, and installs from a
  `.deb` package: `sudo apt install ./tickscope_1.10.0_amd64.deb`, then start it from the application menu or with
  `tickscope`. Data is kept in `~/.local/share/TickScope`; a database on a NAS can be shared with Windows computers.
- Microphone input through PulseAudio, or PipeWire's PulseAudio service on current desktops: the Input list shows the
  recording devices (not the "monitor" sources that record the speakers), recording is at the device's own sample rate,
  and the gain slider sets the device's input level (−30 to +12 dB), put back as it was on exit.
- The computer is kept from sleeping while calibrating the microphone clock (with `systemd-inhibit`).
- Logging out or ending TickScope with a signal closes it as if by hand, so the input level is restored, settings are
  saved and the database is released.
- `tools/package/build-deb.sh` builds the package. The manual has a Linux installation section.

## 1.9.0 — 2026-10-25

### New user interface toolkit (first step towards Linux)
- The app is rebuilt on Avalonia instead of WPF, so the same windows can later run on Linux. Everything works as
  before: the main window, My watches, Time checks, Data & backup, the movement database and clock calibration have
  the same layout, buttons and messages. The analysis, database, reports and settings are unchanged, so existing data
  and settings carry over.
- What looks or behaves differently:
  - The plots' labels are readable at high display scaling (they were tiny before).
  - Message boxes are TickScope's own dark windows rather than Windows' light ones.
  - In the movement database, double-click a cell to edit it.
  - The movement picker is a search box with its own drop-down list: type to filter, Up/Down and Enter to pick,
    Escape to go back.
- Smaller download: TickScope.exe is about 120 MB instead of 180 MB.
- Microphone input still uses Windows' audio system (WASAPI); Linux audio comes next.
- **Save audio…** writes the WAV file with TickScope's own code (32-bit float, mono, as before).

## 1.8.1 — 2026-10-25

- Reports no longer judge amplitudes they can't trust. A vintage Seiko 7005 report marked every position's amplitude
  uncertain (tick 342° / tock 171° and the like) yet averaged them into "Horizontal amplitude 258°: healthy". Averages
  that include uncertain readings are now marked * (in the summary, the history table, the positions summary on screen
  and My watches), and the assessment says they are not assessed instead of calling them healthy or low.
- Looked into a beat error of about 4 ms with Auto-detect on the same Seiko (0.5 ms with the beat rate set): its tock
  has two similar sounds 3.3 ms apart, and an average started from an untypical first beat can favour the wrong one
  for a while. Starting the averages from the most typical early beat fixed that watch but upset the weak-signal
  Miyota 8215 recordings, so the analysis is unchanged; the manual's troubleshooting now says to set the beat rate.

## 1.8.0 — 2026-10-25

### Database location, backup and restore
- **Data & backup…** (in My watches): move the watch database to any folder, such as a NAS share, to use the same
  watches from several computers. Settings (microphones, gain, clock calibration) stay on each computer; the chosen
  folder is kept in `database-location.txt` next to them. Moving copies the database (or, if the folder already has
  one, asks whether to use it or replace it, backing up whatever is replaced) and restarts TickScope.
- While open, TickScope marks the database as in use (`tickscope.db.inuse`, refreshed every 2 minutes, ignored once
  stale or left by a TickScope that is no longer running) and warns before opening one that is in use on another
  computer: SQLite files on network shares can be damaged by two computers writing at once. On network drives
  connections are not pooled, so the file is closed between uses.
- If the chosen folder can't be reached at start-up (NAS off), TickScope offers to try again or use the database on
  this computer for that session.
- **Back up now…** and **Restore from a backup…** (which shows what the backup holds, refuses files that aren't TickScope
  databases or come from a newer version, and backs up the current data first). Backups use SQLite's online backup,
  so they are consistent even while TickScope is running.
- Automatic daily backups on each computer, the last 14 kept, in `%LOCALAPPDATA%\TickScope\Backups`.

### Fixes
- Time checks and My watches were taller than the screen at high display scaling (225 % on a small laptop). Dialogs
  now fit the screen's work area, and the time checks window is more compact.

## 1.7.4 — 2026-10-24

- Tuning forks whose hum wobbles (a second Accutron: about ±0.13 ms on the fundamental, repeating every 0.3 and
  0.85–0.9 s) gave a rate swinging between +1.5 and −6.3 s/day. The rate now uses every harmonic at least 20 dB above
  the background (not only those near the loudest), drops any that disagree with the rest (a slipped cycle), and
  weights the steadier ones more, capped so no single harmonic decides. That watch now reads −4.3 to −5.6 over a 10 s
  window and settles at −4.8 over 20 s; the first Accutron is unchanged within 0.15 s/day.
- Fork results appear after 8 s of hum rather than 3, since a wobble over a few seconds can be worth several s/day.

## 1.7.3 — 2026-10-24

- Auto gain with a tuning fork: its closing message judged the signal with the tick-based quality check, which reads
  any steady hum as poor, so it could wrongly say the beats barely stand out. A fork is now judged by its hum level
  (it only warns below 10 dB), and the messages and tooltip talk about the hum. The gain it sets was already right:
  on the Accutron recordings, peaks of −10 to −1 dB without clipping, hum 31–41 dB above the background.

## 1.7.2 — 2026-10-24

### Fixes (found on a Bulova Accutron 214)
- Saving a tuning-fork measurement to history failed with "Cannot store 'NaN' values" (a fork has no beat error).
- The fork rate is now the median of all the strong harmonics, followed in parallel, instead of the loudest one alone.
  The Accutron's 1st, 2nd and 7th harmonics were all strong and agreed to 0.1–0.3 s/day, but which was loudest changed
  with position and with when measuring started, so readings moved by that much. Now they agree to 0.03 s/day. The
  beat-rate tile lists the harmonics used.

## 1.7.1 — 2026-10-24

### Installer
- The setup now opens a window to choose **where to install** (type a folder or **Browse…**; it suggests the previous
  location when updating), whether to create a **desktop shortcut**, and whether to **start TickScope** when done.
  Folders that can't be written to (Program Files without administrator rights) get a clear message instead of a
  failed install.
- Reinstalling to a different folder removes the old copy of the program.
- Uninstalling removes only TickScope's own files, never the whole folder, since the folder may now be one the user
  chose and keeps other things in.

## 1.7.0 — 2026-10-24

### Time checks: a watch's drift over days
- **Time checks…** (in My watches) compares a saved watch with internet time now and then. Type the time the watch will
  show (or press **Next minute**), and press **Mark** or Space the moment it shows it; TickScope logs how far ahead or
  behind it is. Checks a day or more apart give its real-world rate, and the log shows the change and rate between
  checks, the average over the run (least squares, with an uncertainty) and a drift chart. Works for any watch,
  including quartz, Spring Drive and tuning forks; no microphone needed.
- The reference is internet time carried forward by the computer's high-resolution timer, re-read every 10 minutes and
  good to half the time server's round trip. The window also shows how far the Windows clock is out (on the test PC,
  2 s fast). Without internet the Windows clock is used and each check records which reference it used.
- The Mark button registers when pressed rather than released. "I have just set the watch" starts a new run; notes such
  as "worn" or "dial up overnight" can be added and edited. Rates are only given for checks at least an hour apart:
  a quarter-second press error would swamp anything shorter.
- Database schema 6: `time_checks` table (deleted with the watch).

## 1.6.1 — 2026-10-24

### Distribution
- **Installation and user manual** (`docs/manual`, printed to PDF): installing, microphone setup, clock calibration,
  measuring, results, positional tests and reports, watches and history, the movement database, co-axial and
  tuning-fork watches, troubleshooting, and what testers should send.
- `tools/package/build-package.ps1` builds a tester package in `dist/`: a self-extracting setup made with Windows'
  own IExpress (installs per user without administrator rights, Start menu and desktop shortcuts, the manual, and an
  uninstaller under Settings → Apps that keeps the user's data), a zip of the same files, and the manual PDF.

### Fixes
- Movement database: the beat-rate and co-axial column headers are no longer cut off; the help text says to leave the
  beat rate empty for auto-detect and to give tuning forks in Hz.

## 1.6.0 — 2026-10-24

### Tuning-fork watches
- Bulova Accutron and other tuning-fork watches can be measured: choose **360 Hz tuning fork** (or 300 / 480 Hz, or
  type a frequency such as `360 Hz`) as the beat rate, or one of the new built-in movements: Bulova Accutron 214 and
  218, ESA 9162 and 9164, Omega 1220 / 1250 / 1260 (f300).
- The rate comes from following the phase of the fork's hum against an exact reference tone, on whichever harmonic
  stands out most from the background. Tested on simulated forks: within 0.1 s/day after 25 s. The timing trace
  shows the time gained, and the beat-sound plot shows the hum's level per harmonic.
- Only the rate is measured (no balance: beat error and amplitude are *n/a*); lift angle, co-axial and trigger are
  greyed out. The Signal readout shows **Hum: N dB** instead. Reports assess forks against their original
  specification of about a minute a month (±2 s/day).
- Forks are stored as beat rates at two beats per vibration (360 Hz = 2,592,000 bph), so watches, history and reports
  need no database change. Built-in movements were updated (seed version 5).
- Mains hum can sit on the same frequencies (360 Hz is the 6th harmonic of 60 Hz): check that no hum is heard with the
  watch removed.

## 1.5.0 — 2026-10-24

### Microphone clock calibration
- **Calibrate clock…** measures how far the microphone's own clock is off, against internet time. Every rate is timed
  by that clock, and a USB microphone's is commonly a few seconds a day out (1 ppm = 0.0864 s/day). It needs no watch
  or sound: leave it running 30–60 minutes (or overnight), then save. The result is kept per microphone and applied to
  rates and the timing trace from then on; the rate tile says *clock-corrected*.
- Readings are tied to the computer's high-resolution timer rather than the Windows clock, so Windows adjusting its
  time during a calibration does not matter. A steady network delay cancels out; the ± figure comes from how much the
  time readings wander. Lost audio samples are detected and do not skew the result. The computer is kept awake while
  it runs.

### Tests
- Omega 9900 crown down, left and right recordings (about −25 to −30 s/day, confirmed by an independent measurement
  that does not use beat detection).

## 1.4.0 — 2026-10-23

### Quiet watches (found on a Miyota 8215)
- New **Signal** readout next to the level bar: how far the beats stand out from the background between them (good,
  fair or poor, with the ratio). Healthy recordings give 10–80×; the Miyota's beats stood only about 2× above a steady
  background. Gain does not change it, since gain raises the beats and the background alike, so **Auto** now says so
  when the signal is poor instead of leaving it looking like a level problem.
- Beats the trigger misses are now looked for by their sound's shape where they are due, and timed like the others
  when they match. On the Miyota this took the beats used from 105 to about 135 (dial up) and from 54 to about 86
  (dial down) in 30 s. Recordings with clear beats are unchanged. Beats found this way are not averaged into the
  beat sound, so faint or misread ones cannot change it.

### Fixes
- With few recent beats (a quiet watch), the dropout guard accepted any sound near the right time; off-beat noise
  then dragged the timing away. It now checks those beats too, against a prediction from fewer beats.
- A beat prediction could collapse to the start of its window when its outlier refit failed.
- *Beats too irregular to measure* no longer lingers after timing restarts.

## 1.3.0 — 2026-10-23

### Co-axial escapements
- New **Co-axial escapement (rate only)** setting, on movements (the Omega co-axial calibers are marked
  automatically), watches and the main window. A co-axial's tick and tock come from different parts and sound unlike
  each other, so no sound marks the same event both ways: only the rate is measured; beat error and amplitude are
  shown as *n/a* on screen and on reports. On an Omega 9900, lever-style timing showed about 2 ms of beat error that
  was not real and restarted its timing repeatedly; co-axial mode gives a steady rate with no restarts.
- Timing from the start of the first sound was tried for co-axial beat error and rejected: 3–4 ms and unstable.

### Erratic watches (a vintage Seiko 5126 in poor condition)
- No figures until the averaging window holds at least 8 beats spanning 3 seconds.
- Results are held back, with the status *Beats too irregular to measure*, when beats scatter more than 1.5 ms around
  a steady rate (healthy watches: 0.02–0.1 ms). Previously such stretches gave rates like +617 or −454 s/d.
- Amplitudes above about 360° (more than a lever escapement can swing) are marked *uncertain*, with the reason in the
  tooltip and report.

### Data
- Database schema 5: co-axial flag on movements, watches and saved positions; existing co-axial movements are marked
  on upgrade.

## 1.2.1 — 2026-10-23

- The movement drop-downs open instantly (was about 9 s): only the visible rows of the ~3,900 movements are now
  created, and the list is loaded in one go.

## 1.2.0 — 2026-10-23

### Input level
- **Check level** listens without timing so the gain can be set first; the level bar shows beat peaks in green
  (good), amber (quiet or very hot) or red (clipping).
- **Gain** slider for the microphone's Windows input level, and **Auto** to set it from the ticks (peaks around
  −6 dB), with a clear message when the gain is already at its limit. The original level is restored on exit.
- Clipping is detected from flat-topped samples rather than level alone, so loud but undistorted input (above full
  scale after Windows gain) is no longer reported as clipping.
- Gain (per microphone) and trigger level can be remembered per watch, and are saved with each history session.

### Measurement fixes (found on an ETA 6498-1 at 18,000 bph)
- The dropout guard could reject every beat for the rest of a measurement after an early bad prediction (crown right:
  10 beats accepted in 30 s). It now predicts only from the last 3 s of beats, and timing restarts if nothing has
  been accepted for 2 s.
- Each beat sound's timing reference is fixed only once it has settled (and re-anchored if it later moves), and is
  taken at the middle of the drop sound's rise rather than its foot. The timing trace now agrees with the reported
  beat error, and beat error no longer depends on when measuring started.
- Amplitude is shown as *uncertain* (amber on screen, * on reports) when tick and tock disagree by more than 20°.
- Beat error values can differ from 1.1 for the same watch: 1.1 could fix its reference on the wrong part of the sound.

## 1.1.0 — 2026-10-23

### Movement database
- Added modern Omega co-axial calibers: 2500 (A–D), 8400, 8500, 8501, 8605, 8800, 8806, 8807, 8900, 8906,
  9300/9301, 9900, 9901, 9920 and 3861. Lift angles 38° (36° for the 8806/8807; the 3861's is disputed and noted).
  Beat rates are filled in only where a source gives them; the others auto-detect.
- Each co-axial entry notes that amplitude readings are not reliable for co-axial escapements on an ordinary
  timegrapher, TickScope included; rate and beat error are unaffected.
- Existing databases get the new entries on next start; your own edits are kept.

## 1.0.0 — 2026-10-23

First tracked release. Watch recordings, reports and app data are kept out of the repository; recording-based
regression tests run only where the recordings exist locally.

### Measuring
- Live rate, amplitude, beat error and beat rate (auto-detected or fixed) from a USB microphone, with timing trace,
  averaged tick/tock beat sound and rate/amplitude/beat-error history graphs.
- Beats are aligned to running averages of the tick and tock sounds, so timing stays consistent even when the
  first sound is faint, and amplitude is measured on the averaged sound.
- Audio is captured with a 200 ms buffer and analysed on its own thread; if samples are still lost, the
  measurement restarts at the gap instead of skewing the rate (shown in the status bar).
- Simulated watch for trying the app without a watch (`TickScope.exe --demo`).
- **Save audio…** saves the last 30 s of input as a WAV file.

### Watches and history
- **My watches**: your watches with their details, movement, beat rate and lift angle.
- Recorded positions can be saved as a measurement session; each watch keeps its history with a rate/amplitude chart.
- PDF reports for the current or any saved session, with positional results, assessment, timing traces and history.

### Movement database
- About 3,860 built-in calibers from 104 makers, including vintage, discontinued and Soviet movements, compiled
  from public lift-angle lists (sources in each entry's notes and in the README). Type-to-search in the movement box.
- Movements and watches can have an unknown beat rate (auto-detect).
- Built-in entries added by updates are merged into existing databases without touching the user's own edits.
