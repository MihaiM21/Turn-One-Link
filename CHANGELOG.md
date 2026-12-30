# Changelog

## 1.3.0

The first public version.

- Records laps in Assetto Corsa Competizione, EA SPORTS F1 25 (with the 2026 Season Pack, on PC and consoles) and
  iRacing. Assetto Corsa is experimental.
- Every lap is written to your PC first and sent when there is a connection.
- Sign in from the browser, with a code.
- The gap to your best lap on your phone, over your own network.
- Updates itself when you close it.

Since the test builds:

- The gap on the phone is to your own best lap in every sim. It used the game's own figure, which F1 25 doesn't have.
- ACC tracks where the timing line isn't where the track starts, such as Silverstone, are measured from the line.
- ACC no longer leaves an empty session behind while it loads.
- The full telemetry log is off unless you want it: it wrote about 10 MB a minute.
- The address for the phone and for consoles is the one on your home network, also with a VPN on.
- Opening Link twice shows the one that is already running.
- Starting without a connection, or while Turn One restarts, no longer signs you out. Link opens and records at once.
- When your sign-in ends while Link runs, it says so and keeps recording. The laps go up after you sign in again.
- A lap Turn One doesn't accept stays on your PC and the session says so, instead of "Uploaded".
- One lap Turn One has trouble with no longer holds up the ones after it.
- A session that was open when Windows shut down, or when Link was closed by force, is finished at the next start.
- Waiting for a sim takes far less of the processor: about 1% of one core instead of 25%.
- A new window, in the look of the site. It says what Link is doing, and draws a bar for every lap: the taller, the
  quicker, and filled once it is on Turn One. A new version, or anything that needs you, shows up there too.
- The icon by the clock shows whether Link records, and when it needs you.
- Link can start with Windows. What closing the window does is a setting, not a question every time.
- The phone keeps its code and address, and you can type the code. Link finds a free port by itself.
- An update that is ready installs when you close Link, and there is a key to do it at once.
- The panel with speed, gear and pedals is gone; the log moved to Settings.
