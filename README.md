# Retime Tool

Retimes speedrun videos to the frame and puts up to four of them side by side in one video, with
timers. Videos that finish early go black and show their time.

## Running it

Windows, 64-bit, with the .NET 10 SDK or a newer one:

    dotnet run -c Release --project src/RetimeTool.App

After a build the program is `src\RetimeTool.App\bin\Release\net10.0\win-x64\RetimeTool.exe`.
Exporting needs `ffmpeg.exe` on the PATH, beside the program, or named in Settings. Importing links
needs `yt-dlp.exe`; if there is none, the app offers to download the official one and checks it
against its published checksum.

## Using it

1. Drop videos on the window. One dropped on a lane that is filled asks whether to append or replace.
   YouTube and Twitch links go in with **Import link** or Ctrl+V.
2. In each lane, find the first frame of the run and press **Set start**, find the frame it ends on
   and press **Set end**. The lane's time is in its lower right corner, and the button beside it
   copies the retime with frames, timestamps and fps for a moderator.
3. To take out a load, Shift+drag over it on the timeline, or mark its first frame with A and the
   first frame after it with B, then press X. Right-click a cut to put it back.
   To compare a part with something instead, mark it and press Shift+X: it moves to a panel of its own.
   The arrow beside the scissors and the right-click menu also copy it, or open what was cut out before.
4. **Preview comparison** plays the result, **Export** writes it.

Under **...** in each lane: append another recording, crop the picture, change places, volume.

### Cropping

**... > Crop picture** draws a box on the whole picture. Drag its corners or sides to any shape, drag
inside it to move it, or turn the wheel to make it larger or smaller. Shift on a corner keeps the
shape it has, and **Shape** holds it to 16:9, 4:3, 1:1 or that of the lane's cell. The arrow keys move
it by one pixel, with Shift by ten. Enter, Esc or **Done** leaves. What is inside is shown whole in the
comparison, with black beside it if its shape is not the cell's, and never stretched.

## How the time is counted

- The **start** frame is the first one shown. The **end** frame is the one on which the time stops,
  and is not part of it: from frame 100 to frame 160 at 60 fps is 60 frames, 1.000 s.
- To time up to the very end of a video, step past its last frame ("end of video") and set the end
  there.
- With a constant frame rate the time is frames / fps. With a variable one (marked **VFR**) it is
  the difference of the two frames' timestamps.
- Times are cut off after the millisecond, never rounded up. The gap on a finished lane is the
  difference of the two times as shown.
- An export shows, at every instant, the source frame that was on screen at that instant. Its number
  of frames is fixed beforehand and counted again in the finished file.

AVI files with B-frames are refused, because they do not say when their frames are shown.

## Keys

They work on the lane with the blue outline; 1 to 4 choose it.

| Key | |
| --- | --- |
| Space | play, pause |
| Left, Right | one frame; with Shift ten, with Ctrl one second |
| Home, End | start and end of the run |
| I or [, O or ] | set start, set end |
| A, B, X | mark the beginning and end of a cut, cut it |
| Shift+X | move the marked range to a new panel |
| G | go to a time or a frame |
| M | mute |
| Ctrl+Z, Ctrl+Y | undo, redo, for this lane only; a move between two lanes is undone in both, unless the other was changed since |
| Ctrl+C | copy the retime |
| P | preview the comparison |
| Ctrl+S, Ctrl+O, Ctrl+E | save, open, export |

On the picture the wheel steps frames (Shift ten, Ctrl one second) and dragging left or right
scrubs. On the timeline click or drag to seek, wheel to zoom, Shift+wheel or middle-drag to scroll.

## Files

Projects are `.retime` files; the videos themselves are only ever read. Settings and the session are
in `%APPDATA%\RetimeTool`, downloads in `Retime Tool` in your Videos folder unless Settings says
otherwise. `RetimeTool.exe --help` lists the options for running without a window.

## Tests

    dotnet test

They make their own small videos with ffmpeg, in which every frame carries its number, and read the
numbers back out of the exports. No test uses the network. `RETIMETOOL_BENCH=<video>` adds speed
measurements on a real recording.

## Licence

GPL-3.0, see [LICENSE](LICENSE). The app uses the FFmpeg libraries, in a build that is itself under the GPL.
