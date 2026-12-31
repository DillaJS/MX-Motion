# MX Motion

**Smoother cursor movement and window dragging on high-refresh Windows displays.**

[Download the Windows x64 preview](https://github.com/DillaJS/MX-Motion/releases/download/v1.1.5/MX-Motion-1.1.5-win-x64.zip) · [Release notes and checksum](https://github.com/DillaJS/MX-Motion/releases/tag/v1.1.5) · [Build from source](#build-from-source) · [0BSD license](LICENSE)

**AI disclosure** — MX Motion was built entirely with AI using **Astra 6.3**. I described the problem, tested the results on my desktop and gave feedback. Astra 6.3 wrote all the original code.

I switched from a G502 HERO to an MX Master 3S. I loved the new mouse, but on my 240 Hz screen I could see every step when I dragged a window. I wanted to keep both the mouse and the display settings. MX Motion fills in smaller steps between mouse reports. The hardware polling rate stays the same, and the extra smoothing can add a little delay.

<img src="docs/controls.png" width="340" alt="MX Motion controls with smoothing and optional Windows startup enabled and a 1,000 Hz target">

## Try it in seven seconds

1. On a 64-bit Intel or AMD Windows PC, extract the [Windows ZIP](https://github.com/DillaJS/MX-Motion/releases/download/v1.1.5/MX-Motion-1.1.5-win-x64.zip) and open **MX Motion.exe**. The preview is unsigned and includes its .NET runtime. Smoothing starts when you open it.
2. Click **Compare window dragging**. Grab the comparison window anywhere and move it left and right at a steady pace until it says to release.
3. The first 3.5 seconds show ordinary movement. Smoothing kicks in for the second 3.5 seconds. Your previous settings resume afterward. Try dragging a regular window, too.

<img src="docs/compare.png" width="480" alt="The comparison window measures window moves per second, median gap and MX Motion CPU usage in each half">

**Ctrl + Alt + F10** turns smoothing off. The close button hides the controls. Right-click the tray icon and choose **Exit** to completely stop the app. Startup is optional and off on a fresh portable setup. If you turn it on, MX Motion runs in the tray with smoothing enabled at sign-in. To remove the app, turn startup off, exit, then delete the extracted folder.

## What changes

MX Motion takes the distance Windows has already measured and spreads it across smaller steps. Those steps also move a window you’re dragging. Smoothing trades some response time for more even motion. Test how it feels when you change direction and when you let go.

- **Target cursor rate** sets the pace for generated movement. Choose 250, 500, 750 or 1,000 Hz. A mouse that reports at 125 Hz still sends roughly 125 reports per second. Windows can combine updates, and slow moves can run out of whole pixels.
- **Scrolling** pauses pointer smoothing so Windows handles movement directly while the wheel spins. Smoothing resumes automatically 160 ms after the last vertical or horizontal wheel tick. Your target rate stays the same.
- **Window moves/s** counts observed position changes during active movement. **Median gap** gives the typical time between them. Neither measures monitor frames or physical polling. **CPU usage** is this app's average share of total CPU capacity in each half.
- The app estimates the incoming pace and generally passes through faster input. It acts on the Windows pointer across devices. It doesn’t select a particular mouse, change DPI, flash firmware, install a driver or change Enhance pointer precision.

## Where it helps

The original setup was an MX Master 3S over Logi Bolt on a 240 Hz Windows desktop, with a G502 HERO for comparison. Other mice and displays need real-world testing. If you see freezes or disconnections with MX Motion turned off, check the connection first.

This preview is for ordinary desktop work. Smoothing can add delay, particularly during uneven input. Its effects vary across applications. Turn it off for games, drawing or precision work. Elevated apps, raw input, protected environments and some custom window frames may behave differently. Run with regular user permissions.

## What the app sees

While enabled, a Windows mouse hook receives movement, wheel and button events. The app checks window and cursor state, then uses Windows input functions to emit **movement only**. No account, telemetry or network requests. The comparison runs in memory. The app saves a changed rate at `%LOCALAPPDATA%\MX Motion\rate.txt` and creates a per-user Startup shortcut only when requested. The packaged runtime can extract native files to a local cache.

See [input handling](MXMotionApp/Pump.cs), [movement](MXMotionApp/Movement.cs), [drag timing](MXMotionApp/DragPace.cs) and [preferences](MXMotionApp/Preferences.cs).

## Build from source

Use the [.NET 10 SDK for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run these commands from the repository root in PowerShell. The preview uses SDK 10.0.405 with the .NET 10.0.16 runtime.

```powershell
dotnet run --project .\MXMotionChecks\Checks.csproj -c Release
dotnet publish .\MXMotionApp\MXMotion.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish
```

The default checks use simulated movement. If another instance is running, opening the app brings that instance forward. Exit it from the tray before comparing builds.

## Feedback

In [Issues](https://github.com/DillaJS/MX-Motion/issues/new?template=drag-feedback.md), tell us your mouse, connection, monitor refresh rate, version of Windows and whether the second half felt smoother, about the same or worse. Did an ordinary window stop when you let go? No screenshots or desktop recordings needed.

## License

MX Motion is free and open source under the [BSD Zero Clause License (0BSD)](LICENSE). You can use, modify, share or sell it, including in commercial projects. Attribution is optional. The bundled .NET components retain their own licenses and notices in the Windows ZIP.

MX Motion is an independent project. Logitech does not sponsor or endorse it.
