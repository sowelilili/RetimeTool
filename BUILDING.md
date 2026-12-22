# Building Retime Tool

Windows, 64-bit, with the .NET 10 SDK, or a .NET 9 SDK from 9.0.200 on. The program itself runs on .NET 8,
and so do the tests, which need that runtime installed.

    dotnet build -c Release
    dotnet run -c Release --project src/RetimeTool.App

## Tests

They need `ffmpeg.exe` on the PATH, and open the window for a moment now and then.

    dotnet test -c Release

GitHub's machines have no graphics driver, so there the window is drawn by Mesa on the processor. If it
cannot be shown there at all, the tests that open it are skipped with a warning on the run. On your own PC
they are never skipped.

## The package

    packaging\package.ps1 -Version 1.0.0
    packaging\smoke-test.ps1 -Zip dist\RetimeTool-1.0.0-win-x64.zip -Version 1.0.0

The first makes the zip and its checksum in `dist`: one folder with the program, .NET inside it, and
ffmpeg. It downloads ffmpeg from the address pinned in `packaging\fetch.ps1` and refuses it if the checksum
is another one; `-Ffmpeg <path to ffmpeg.exe>` takes one you have. The second unpacks the zip into a folder
with an awkward name and tries it with neither .NET nor ffmpeg on the PATH. If Windows does not let you run
the scripts, put `powershell -ExecutionPolicy Bypass -File` in front.

When a library changes its version, `package.ps1` stops until `THIRD-PARTY-NOTICES.md` names the new one.

`packaging\icon.ico` is the icon of the exe, the window and the taskbar, with every size from 16 to 256.
`packaging\icon.png` is the same picture at 256 pixels, for pages about the program; the build does not use it.

## A release

On `main`, with CI green:

    git tag v1.0.0
    git push origin v1.0.0

The Release workflow tests, packages and tries the package, and then publishes it with its checksum and
notes made from the commits. The version comes from the tag and nowhere else. A tag with a suffix, such as
`v1.1.0-beta.1`, becomes a pre-release, and a tag that is not on `main` is refused.

To see beforehand what would come out, start the Release workflow by hand on the Actions page (**Run
workflow**). It does everything but publish, and keeps the zip with the run for two weeks.
