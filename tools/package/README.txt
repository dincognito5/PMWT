PMWT {VERSION} - Poor Man's Watch Timegrapher for Windows (test release)
=========================================================================

PMWT (formerly TickScope; installing it replaces TickScope and keeps your data) measures a
mechanical watch's rate, amplitude and beat error from the sound picked up by a
microphone (ideally a watch stand with a USB microphone). Full instructions are in PMWT-Manual.pdf.

INSTALLING
  Installer:  run PMWT-{VERSION}-Setup.exe. It installs for your Windows account only (no
              administrator rights), adds Start menu and desktop shortcuts, and an uninstaller under
              Settings > Apps > Installed apps.
  Zip:        extract PMWT-{VERSION}-win-x64.zip to a folder and run PMWT.exe. Keep
              QuestPDF.Fonts.Lato.br next to it (PDF reports need it).

  This test release is not digitally signed, so Windows may say "Windows protected your PC".
  Click "More info", then "Run anyway".

  Requires Windows 10 or 11, 64-bit. Nothing else needs to be installed.

GETTING STARTED
  1. Choose your microphone under Input, put the watch on the stand and press Check level.
     Adjust Gain (or press Auto) until the level bar turns green with each tick.
  2. Choose the watch's movement (type to search), or leave the beat rate on Auto-detect.
  3. Press Start and wait about 10 seconds.
  No watch at hand? Choose "Simulated watch (demo)" as the input.

YOUR DATA
  Watches, measurements and settings are stored only on your PC, in %LOCALAPPDATA%\PMWT (where
  PMWT moves TickScope's %LOCALAPPDATA%\TickScope when it first starts). Uninstalling keeps them.

LICENCE
  Copyright 2026 dincognito5. Shared under the PolyForm Noncommercial License 1.0.0 (LICENSE.md):
  free to use, copy, change and share for non-commercial purposes, with the licence included.
  Selling it or using it commercially is not allowed. Movement data: see the manual, chapter 10.

REPORTING PROBLEMS
  Please include the version from the window title, the watch and movement, a screenshot, and, most
  useful of all, a recording: press "Save audio..." right after the problem to save the last 30
  seconds of sound. See "For testers" in the manual.
