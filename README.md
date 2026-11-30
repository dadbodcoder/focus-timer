# Overlay Timer

An always-on-top timer widget for Windows with three modes: **Focus (Pomodoro)**, **Stopwatch** and **Countdown**.
It's based on [clemensv/stopwatch](https://github.com/clemensv/stopwatch). It's a single small `.exe` and needs nothing installed beyond the .NET Framework that comes with Windows.

## Build & run
```powershell
.\build.ps1
.\OverlayTimer.exe
```

## Download & share
GitHub Actions builds the app on every push to `main`. You can download that build from the run's **Artifacts** section on the Actions tab.
To publish a zip you can share, push a version tag. This creates a GitHub Release with `OverlayTimer-vX.Y.Z.zip` attached:
```powershell
git tag v1.0.1
git push origin v1.0.1
```
To run it, unzip and run `OverlayTimer.exe`. It needs Windows 10 or 11, which already include the .NET Framework 4.8 it uses. The exe isn't code-signed, so Windows SmartScreen may say "Windows protected your PC" the first time. Click **More info → Run anyway**.

## Using it
- **Drag** the widget anywhere. **Double-click** it to start or pause. **Hover** over it to show the play, reset and mode buttons.
- **Right-click** it to switch modes, set the countdown length or focus timings, change the size or background opacity, turn sound on or off, turn on click-through, or set it to start with Windows.
- **Scroll** over an idle countdown to change its length: 1 minute per notch, or 10 seconds with Shift held.
- **Focus mode** cycles focus → short break → focus …, with a long break after every N sessions. It plays a chime, flashes the widget and shows a Windows notification at each switch. Pressing Reset once rewinds the current phase. Pressing it again restarts the cycle.
- **Countdown** keeps counting after it reaches zero and shows the overtime in red.
- The **tray icon** is how you get the widget back after hiding it or turning on click-through. Left-click it to show or hide the widget. Right-click it for the menu.
- Settings and the widget's position are saved to `%APPDATA%\OverlayTimer\settings.ini`. Focus stats are saved to `daily.csv` and `sessions.csv` in the same folder.

## Quirks (each can be turned off under right-click → Quirks)
- **Breathing dot:** while a focus session is running, the dot pulses about every 4 s. During breaks it slows to about every 7 s.
- **Sleepy:** after 5+ minutes paused, the label changes to "zzz…" and the widget fades to 40%. Hover over it to wake it up.
- **Session dots:** one red dot for each focus session you finish today. They reset at midnight.
- **Break tips:** each break notification includes a random suggestion (stretch, water, 20-20-20…) and your total for today.
- **Last 10 seconds:** a soft tick each second, and the digits pop and grow slightly.
- **Fade when the mouse is near:** the widget goes see-through when your cursor gets close. Rest the cursor on it for about 0.6 s to bring it back.
- **Snap:** drop it within about 36 px of a screen edge or corner and it snaps there with a small bounce.
- **Fullscreen dimming:** when a fullscreen app is on the same monitor, the widget shrinks to 70% and fades. An alarm brings it back for 10 s.
- **Stay-focused nudge:** after 30 s in a distraction app or site during a focus session, the widget wiggles. It wiggles again every 2 minutes if you stay. Edit the list under Quirks → Distraction apps & sites.
- **Shake to reset:** shake the widget left and right quickly while dragging it.
- **Task label:** right-click → Set task… shows the task under the timer and saves it with each session.
- **Stats:** the first line of the right-click menu (or tray → Focus stats…) opens today's total, your 🔥 streak, a 7-day bar chart, and today's sessions. Hovering over the widget shows the same summary.

## Global hotkeys
| Keys | Action |
|---|---|
| Ctrl+Alt+Space (or Ctrl+Alt+P if another app uses Space) | Start / pause |
| Ctrl+Alt+R | Reset |
| Ctrl+Alt+H | Show / hide |
| Ctrl+Alt+M | Next mode |
| Ctrl+Alt+T | Toggle click-through |

## License
[MIT](LICENSE) (c) 2026 Aakash Radhakrishnan
