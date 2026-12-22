# Retime Tool

Retime speedruns to the frame, and put up to four of them side by side in one video with timers.
For Windows.

![Four runs in Retime Tool](docs/screenshot.png)

## Download

1. Get the zip from the [latest release](https://github.com/sowelilili/RetimeTool/releases/latest).
2. Unzip it anywhere and run `RetimeTool.exe`.

Windows may warn about an unknown publisher. Click **More info**, then **Run anyway**.

You need Windows 10 or 11, 64-bit. ffmpeg is included and you don't need to install .NET.
To import YouTube and Twitch links the app uses yt-dlp. If you don't have it, the app offers to
download it.

## How to use it

1. **Add your videos.** Drop them on the window, or copy a YouTube or Twitch link and press Ctrl+V.
2. **Set start and end.** Find the first frame of the run and press **Set start**. Find the frame
   where timing stops and press **Set end**. The retime is at the bottom right of the panel.
3. **Cut the loads.** Shift+drag over a load on the timeline and press X. To be exact to the frame,
   press A on the first frame to cut and B on the first frame to keep, then X. Right-click a cut to
   restore it.
4. **Copy or export.** The copy button beside the time copies the retime with start, end, frames and
   fps, ready to paste for a mod. **Preview comparison** plays the videos together, and **Export**
   saves that as an MP4. Runs that finish first go black and show their final time.

![A frame of an exported comparison](docs/comparison.png)

More things you can do:

- **Run in several files:** use **... > Append video**. The files count as one run.
- **Compare one section:** select it and press Shift+X. It moves to its own panel.
- **Crop:** use **... > Crop**. Videos are never stretched.
- **Discord:** pick **Size limit** as the quality when you export.

## How the time is counted

- The start frame is counted and the end frame is not. From frame 100 to frame 160 at 60 fps is
  60 frames, or 1.00 s. Frame numbers start at 0.
- To time to the very end of a video, step past its last frame and press **Set end** there.
- Constant frame rate: the time is frames / fps.
- Variable frame rate (marked **VFR**): the time is the difference between the timestamps of the
  two frames.
- Times show 2 decimals. You can pick 1, 2 or 3 in Settings or when you export. They are cut off,
  not rounded, the same as in LiveSplit: 53.1999 s is shown as 53.19.
- The copied retime always has milliseconds. Hover over the time in a panel to see them there.
- The gap on a finished run is the difference between the two times as shown, so the numbers add up.

Some AVI files (those with B-frames) don't store when each frame is shown. The app won't open them,
because the time could be wrong. Convert them to MP4 first.

## Shortcuts

They work on the panel with the blue outline. Press 1 to 4 to pick a panel.

| Key | |
| --- | --- |
| Space | Play or pause |
| Left, Right | 1 frame (Shift: 10 frames, Ctrl: 1 second) |
| Home, End | Go to start, go to end |
| I or [ | Set start |
| O or ] | Set end |
| A, B | Selection start, selection end |
| X | Cut the selection |
| Shift+X | Move the selection to a new panel |
| Esc | Clear the selection |
| G | Go to a time or frame |
| M | Mute |
| Ctrl+C | Copy the retime |
| Ctrl+Z, Ctrl+Y | Undo, redo (each panel has its own) |
| P | Preview the comparison |
| F1 | Show this list in the app |
| Ctrl+V | Import a copied link |
| Ctrl+O, Ctrl+S, Ctrl+E | Open videos, save project, export |

| Mouse | |
| --- | --- |
| Wheel on the video | 1 frame (Shift: 10 frames, Ctrl: 1 second) |
| Drag on the video | Scrub |
| Click or drag on the timeline | Seek |
| Shift+drag on the timeline | Select |
| Wheel on the timeline | Zoom |
| Shift+wheel or middle-drag on the timeline | Scroll |

## Files

Your videos are never changed. Projects are saved as `.retime` files. Settings and your last session
are in `%APPDATA%\RetimeTool`. Downloads go to `Videos\Retime Tool`, which you can change in Settings.

## Building from source

You need the .NET 10 SDK, and `ffmpeg.exe` on your PATH for exporting and for the tests.
[BUILDING.md](BUILDING.md) has the details, including how releases are made.

    dotnet run -c Release --project src/RetimeTool.App
    dotnet test

The tests make their own videos and don't use the network. `RetimeTool.exe --help` lists the
command line options, including exporting without opening the window.

## License

[GPL-3.0](LICENSE). Retime Tool uses FFmpeg, in a build that is also under the GPL.
