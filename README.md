# PMWT — Poor Man's Watch Timegrapher

PMWT turns a computer and a microphone into a timegrapher: it listens to a mechanical watch and measures how well it
keeps time, the way a watchmaker's timing machine does. It runs on Windows and Linux.

- **Rate** (seconds a day), **amplitude** (degrees), **beat error** (milliseconds) and **beat rate** (bph), live, with a
  timing trace, the averaged beat sound and a history graph.
- **Positional tests** (dial up, crown down and so on) and **PDF reports**.
- **Your watches**: a record of each watch, its measurements over the years, and **time checks** that follow its drift
  in real wear against internet time.
- A built-in list of about 90 common **movements** with their beat rates and lift angles, to which you add your own.
- **Tuning-fork watches** (Bulova Accutron and others) and **Omega co-axial** movements (rate only).
- A **simulated watch** to try everything without a watch or microphone.

PMWT is a hobby project in test release. Its figures follow the usual rules of thumb for hobbyists; it is not a
certified timing instrument.

## What you need

- A 64-bit PC with Windows 10 or 11, or a 64-bit Linux desktop (Debian 12 or later, Ubuntu 22.04 or later, or similar)
  with PulseAudio or PipeWire sound.
- A microphone that hears the watch well. A **watch stand with a built-in microphone** works best, or a **piezo contact
  pickup** pressed against the case. An ordinary desk or laptop microphone rarely hears enough. (Suction-cup
  "telephone pickups" are usually induction coils, which hear magnetic fields rather than sound, and pick up little
  from a mechanical watch.)

  PMWT was developed with an inexpensive **TGBC** stand (labelled 数字校表仪, "digital watch timing instrument"), sold
  online as a "TGBC USB timegrapher" for PCs: a plastic cradle that clamps the watch over a built-in pickup, and shows
  up as an ordinary USB microphone, with no driver to install. It hears most watches well; on some quieter movements
  the signal is weak, and a longer **Averaging window** or firmer contact helps. Any similar stand should work.
- A quiet room: fans, keyboards and vibration reach the microphone through the desk.
- An internet connection only for calibrating the microphone clock and for time checks.

## Installing

**Windows.** Run `PMWT-<version>-Setup.exe`. It installs for your Windows account only (no administrator rights), with
a Start menu entry, an optional desktop shortcut and an uninstaller in Settings → Apps. Or extract
`PMWT-<version>-win-x64.zip` to a folder and run `PMWT.exe`, keeping `QuestPDF.Fonts.Lato.br` beside it (the PDF reports
need it). The program is self-contained: nothing else needs to be installed. It is not code-signed yet, so Windows
SmartScreen may say "Windows protected your PC"; choose **More info → Run anyway**.

**Linux.** Install the package, which also brings in the few system libraries it needs, then start PMWT from the
application menu or with `pmwt`:

```bash
sudo apt install ./pmwt_<version>_amd64.deb
```

Start it as yourself, not with `sudo`: as root it can't reach your desktop's sound.

The full manual (`PMWT-Manual.pdf`, also `docs/manual/PMWT-Manual.html`) covers installing, measuring and every window.

## Measuring a watch

1. Choose your microphone under **Input**, put the watch on the stand and press **Check level**. Adjust **Gain**, or
   press **Auto**, until the level bar is green with each tick (peaks of −10 to −3 dB) and *clipping!* doesn't show.
2. Choose one of **your watches**, which sets its movement, beat rate and lift angle; or choose the **movement** from
   the list; or type the **beat rate** (or leave *Auto-detect*) and the **lift angle**. The amplitude is only as right
   as the lift angle.
3. Press **Start** and wait for the averaging window to fill (10 seconds by default). Rate, amplitude and beat error
   turn green, amber or red against common rules of thumb.
4. For a positional test, choose the position and press **Record**, turn the watch, let it settle, and record the next.
5. Add notes if useful (state of wind, before or after a service), then **Save to history** and/or **PDF report…**.

No watch at hand? Choose **Simulated watch (demo)** as the input, or start PMWT with `--demo`.

If beats are missed, lower the **Trigger** level; if noise is counted as beats, raise it. On Windows, turn off audio
enhancements and automatic gain control for the microphone if readings are unstable.

### Input level and signal
- **Gain** is the microphone's input level, the same setting as in the system's sound settings. PMWT puts it back as
  it was when it closes. **Auto** sets it so the ticks peak at about −6 dB.
- **Signal** shows how far the beats stand out from the background between them: *good* from 8×, *fair* from 4×,
  *poor* below. Gain doesn't change it, since it raises the beats and the background alike. To improve it, seat the
  watch firmly against the microphone, try another position, and keep away from vibration and fans.
- **Remember for watch** saves the gain and trigger level with the selected watch.

### Microphone clock
Every rate is timed by the microphone's own clock, and a USB microphone's clock is often a few seconds a day off.
**Calibrate clock…** measures it against internet time. It needs no watch: start it, leave the computer awake for
30–60 minutes or overnight, and save once the ± figure is small (under 0.2 s/day, say). The correction is kept per
microphone and applied to every rate.

### Tuning-fork watches
Choose the movement (Bulova Accutron 214 or 218, ESA 9162/9164, Omega f300), or **360 Hz tuning fork**, **300 Hz** or
**480 Hz** as the beat rate. Only the rate is measured, from the phase of the fork's hum: a fork has no balance, so
beat error and amplitude don't apply. 360 Hz is also the 6th harmonic of 60 Hz mains, so take the watch off the stand
once to check PMWT then hears no hum.

### When readings are held back or marked
- **No figures for the first seconds**: results appear once at least 8 beats over 3 seconds are in the window, so a
  handful of beats can't produce figures like +500 s/day.
- **"Beats too irregular to measure"**: the beats scatter far more than a working watch's do. The watch may be
  hesitating, knocking or badly out of beat, or the signal is very poor.
- **Amplitude *uncertain*** (amber; * on reports): tick and tock disagree by more than 20°, or a reading is above about
  360°, more than a lever escapement can swing. Treat it as a rough figure; reports don't assess it.
- **Amplitude *one side only*** († on reports): only the tick or the tock showed a clear third sound. The figure is
  sound, since the balance swings equally far both ways, but it couldn't be checked against the other side.
- **Co-axial escapement (rate only)**: Omega co-axial tick and tock sound unlike each other, so beat error and
  amplitude are shown as *n/a*.

### Displays
- **Timing trace**: each dot is a beat, plotted as its time ahead of a perfect watch. A rising line means the watch
  gains; the gap between the tick (green) and tock (amber) lines is the beat error.
- **Average beat sound**: the ticks' and tocks' sound, each averaged over recent beats. The red line marks the first
  sound (unlocking), the dashed line the third (drop); the time between them gives the amplitude.
- **History**: rate, amplitude or beat error over the session.

### My watches and time checks
**My watches…** keeps each watch's details (brand, model, reference, serial number, movement, beat rate, lift angle,
notes) and every saved measurement, with a chart of rate and amplitude over time. Any measurement can become a PDF
report; reports include earlier measurements, so you can follow a watch before and after a service.

**Time checks…** follows a watch in real wear: type the time the watch will show, and press **Mark** (or Space) the
moment it does. PMWT logs how far ahead or behind it is against internet time; check again a day or more later to see
its rate. It works for any watch, quartz included.

### Movement database
About 90 calibers: common modern ones (ETA, Sellita, Seiko, Miyota, Rolex), Omega co-axials, Soviet calibers (Poljot,
Vostok, Raketa and others), American pocket-watch sizes and tuning-fork movements. Type in the movement box to search,
for example `poljot` or `2824`. The lift angles are commonly cited or forum-compiled values, not manufacturer data, so
check them against a service manual where you can. Add your own movements in **Database…**: the lift angle is in the
movement's technical documentation, and most modern Swiss and Japanese lever movements are between 50° and 53°.
Built-in entries can be edited too; **Restore built-in entries** undoes those changes.

## Your data

Everything is kept on your computer, in `%LOCALAPPDATA%\PMWT` on Windows or `~/.local/share/PMWT` on Linux: the
database (`tickscope.db`: your watches, measurements, time checks and movements), `settings.json`, and a daily backup in
`Backups`. **My watches → Data & backup…** backs up and restores the database, or moves it to another folder, such as a
shared folder on a NAS to use it from several computers (one at a time; PMWT warns if it's open elsewhere). Set the
`PMWT_DATA_DIR` environment variable to use a different data folder, for example to try things out without touching
your real data. PMWT sends nothing anywhere, apart from asking an internet time server for the time.

## Reporting problems

Please include the version (shown in the window title), the watch and movement, what you saw, and, most useful of all,
a recording: press **Save audio…** straight after the problem to save the last 30 seconds of sound. Recordings make
it possible to replay exactly what PMWT heard.

## How it works

The analysis is in `src/TickScope.Core/Analysis/BeatAnalyzer.cs` and `BeatTemplate.cs`:
- The microphone signal goes through a 1 kHz high-pass filter and becomes a smoothed envelope.
- A threshold that adapts to the background detects each beat, which is numbered as a tick or a tock.
- Each beat is aligned by cross-correlation to a running average of its kind. The averaged sound shows the faint start
  of the first sound that single beats lose in noise. Beat times refer to the steep rise of the drop (third) sound, or
  higher up it when a weaker sound runs into it.
- A beat the trigger missed (a quiet watch) is looked for by its shape where it was due, and timed if it matches.
- The beat rate is detected from the intervals between sounds, or, for watches with extra sounds between beats, from
  how the pattern of sounds repeats every oscillation.
- **Rate and beat error** come from a robust least-squares fit `t = a + P·n + e·[tock]`: *P* gives the rate, *e* the
  beat error.
- **Amplitude** comes from the lift time Δt between the first sound and the drop on the averaged tick and tock:
  `A = LA / (2·sin(π·Δt/T))`, with *T* the balance period and *LA* the lift angle.
- **Tuning forks** are followed by the phase of the hum's clearest harmonic (`TuningForkAnalyzer.cs`).

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The code is in `src/`: `TickScope.Core` (analysis,
database and reports) and `TickScope.Desktop` (the Avalonia user interface), with tests in `tests/TickScope.Tests`.

```bash
dotnet test
```

Some tests replay real watch recordings from `tests/TickScope.Tests/Recordings`. Recordings are personal, so they are
never committed (`*.wav` is ignored); without them, those tests are skipped rather than failed.

Run it, or publish a self-contained build (for Linux, use `-r linux-x64` and `-o publish-linux`):

```bash
dotnet run --project src/TickScope.Desktop -- --demo
```

```bash
dotnet publish src/TickScope.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Delete `publish`, `publish-linux` and `src/TickScope.Desktop/obj/Release` before publishing by hand: publishing over an
earlier build can leave out the compiled windows.

### Packages
`tools/package/build-package.ps1` builds the Windows packages in `dist/`: the setup (a self-extracting installer made
with Windows' built-in IExpress, around `tools/package/install.ps1`), the zip, and `PMWT-Manual.pdf`, printed from the
HTML manual with Microsoft Edge.

```bash
powershell -ExecutionPolicy Bypass -File tools/package/build-package.ps1
```

`tools/package/build-deb.sh` builds the Linux package in `dist-linux/` with `dpkg-deb`, on Linux or in WSL. Without
the .NET SDK there (as in WSL), publish to `publish-linux` on Windows first and pass `--skip-publish`.

```bash
sh tools/package/build-deb.sh
```

Libraries: Avalonia (user interface), NAudio (WASAPI capture on Windows), libpulse (capture on Linux), ScottPlot
(plots), Microsoft.Data.Sqlite, and QuestPDF (Community licence, free for individuals and small businesses).

## Licence

Copyright 2026 dincognito5. PMWT is shared under the
[PolyForm Noncommercial License 1.0.0](LICENSE.md): anyone may use, copy, change and share it, changed or not, for any
non-commercial purpose (personal use, hobby, study, research, charities, schools, public bodies), as long as the licence
and its `Required Notice:` lines go with every copy. Selling it, or using it or a changed version commercially, is not
allowed. The libraries keep their own licences (MIT for Avalonia, NAudio and ScottPlot; QuestPDF's Community licence).

### Movement data sources

The built-in movement list (`src/TickScope.Core/Data/movements.csv`) is compiled from other people's work, which this
licence does not cover. Most modern entries are commonly cited values; the rest come, with thanks, from:
- [WatchRepairTalk](https://www.watchrepairtalk.com/) forum members — pocket-watch lift angles (24 entries).
- [WatchUSeek](https://www.watchuseek.com/) forum members — a thread on Russian lift angles (about 20 Soviet calibers).
- [Ranfft](https://ranfft.org/), [OmegaForums](https://omegaforums.net/) and
  [Caliber Corner](https://calibercorner.com/lift-angle/) — Omega co-axial calibers (16 entries).

Each entry's notes name its source.
