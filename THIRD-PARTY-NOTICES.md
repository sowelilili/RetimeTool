# Third-party notices

Retime Tool is free software under the GNU General Public License, version 3 (`LICENSE.txt` in the
package, `LICENSE` in the repository). Its source is at https://github.com/sowelilili/RetimeTool, under
the tag of the release you have.

The Windows package also contains the programs and libraries below. Longer licence texts are in its
`licenses` folder. No font is included: the app reads Segoe UI and the other fonts of the Windows it
runs on. If those are missing it falls back to ProggyClean (MIT, Copyright (c) 2004, 2005 Tristan
Grimmer), which is part of Dear ImGui.

## Libraries in the program

| Package | Version | Licence | Source |
| --- | --- | --- | --- |
| FFmpeg.AutoGen | 7.1.1 | LGPL-3.0 | https://github.com/Ruslan-B/FFmpeg.AutoGen/tree/d90d69ba6287e040ea09e68e0fc66c641ec77a34 |
| ImGui.NET | 1.91.6.1 | MIT; its cimgui.dll holds cimgui (MIT) and Dear ImGui 1.91.6 (MIT) | https://github.com/ImGuiNET/ImGui.NET/tree/8e26803be78b344fd68834817905405b3cdffb94 |
| NAudio.Core | 2.2.1 | MIT | https://github.com/naudio/NAudio/tree/v2.2.1 |
| NAudio.Wasapi | 2.2.1 | MIT | https://github.com/naudio/NAudio/tree/v2.2.1 |
| OpenTK.Audio.OpenAL | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Compute | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Core | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Graphics | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Input | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Mathematics | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Windowing.Common | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Windowing.Desktop | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.Windowing.GraphicsLibraryFramework | 4.9.4 | MIT | https://github.com/opentk/opentk/tree/4.9.4 |
| OpenTK.redist.glfw | 3.4.0.44 | Zlib (GLFW 3.4) | https://github.com/glfw/glfw/tree/3.4 |
| Sdcb.FFmpeg.runtime.windows-x64 | 7.1.0 | GPL-3.0, see below | https://github.com/sdcb/FFmpeg.AutoGen |
| SkiaSharp | 2.88.9 | MIT | https://github.com/mono/SkiaSharp/tree/9699cdf046a989423a5e5eca68e7fd813486d81c |
| SkiaSharp.NativeAssets.Win32 | 2.88.9 | MIT; Skia itself BSD-3-Clause | https://github.com/mono/SkiaSharp/tree/9699cdf046a989423a5e5eca68e7fd813486d81c |
| System.Runtime.CompilerServices.Unsafe | 6.0.0 | MIT | https://github.com/dotnet/runtime/tree/v6.0.0 |

The licence of FFmpeg.AutoGen, of GLFW and of SkiaSharp, with the notices for everything inside Skia,
are in `licenses`.

## .NET

`RetimeTool.exe` contains the .NET 10 runtime, Copyright (c) .NET Foundation and Contributors. The exact
version and its source are in `licenses/dotnet-runtime-VERSION.txt`, its licence (MIT) and notices
beside that. Microsoft's own build of the runtime for Windows, which is what is included, is under the
.NET Library License: https://dotnet.microsoft.com/dotnet_library_license.htm (Microsoft explains which
files that is about at https://github.com/dotnet/core/blob/main/license-information-windows.md).

## ffmpeg.exe

FFmpeg 7.1, the "essentials" build by Gyan Doshi (https://www.gyan.dev/ffmpeg/builds/), unmodified, under
the GNU General Public License, version 3. Copyright (c) 2000-2024 the FFmpeg developers.

- Package: https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip
- Source of FFmpeg: https://github.com/FFmpeg/FFmpeg/tree/b08d7969c550a804a59511c7b83f2dd8cc0499b8
- How it was configured, and with which libraries: `licenses/ffmpeg-README.txt`

| Library in it | Licence | Source |
| --- | --- | --- |
| AMF | MIT, headers only | https://github.com/GPUOpen-LibrariesAndSDKs/AMF/tree/3db6164 |
| aom | BSD-2-Clause | https://aomedia.googlesource.com/aom/+/3817481261 |
| AviSynthPlus | GPL-2.0-or-later, headers only | https://github.com/AviSynth/AviSynthPlus/tree/c6649361 |
| ffnvcodec | MIT, headers only | https://github.com/FFmpeg/nv-codec-headers/tree/9934f17 |
| freetype | FTL or GPL-2.0-or-later | https://gitlab.freedesktop.org/freetype/freetype/-/tree/VER-2-13-3 |
| fribidi | LGPL-2.1-or-later | https://github.com/fribidi/fribidi/tree/v1.0.16 |
| gsm | TU Berlin licence (permissive) | https://www.quut.com/gsm/gsm-1.0.22.tar.gz |
| harfbuzz | MIT style | https://github.com/harfbuzz/harfbuzz/tree/c7ef6a2e |
| lame | LGPL-2.0-or-later | https://sourceforge.net/projects/lame/files/lame/3.100/ |
| libass | ISC | https://github.com/libass/libass/tree/5298859 |
| libgme | LGPL-2.1-or-later | https://github.com/libgme/game-music-emu/tree/0.6.3 |
| opencore-amr | Apache-2.0 | https://sourceforge.net/projects/opencore-amr/files/opencore-amr/opencore-amr-0.1.6.tar.gz/download |
| libssh | LGPL-2.1 | https://gitlab.com/libssh/libssh-mirror/-/tree/libssh-0.11.1 |
| libtheora | BSD-3-Clause | https://github.com/xiph/theora/tree/v1.1.1 |
| libwebp | BSD-3-Clause | https://chromium.googlesource.com/webm/libwebp/+/220ee529 |
| oneVPL | MIT | https://github.com/intel/libvpl/tree/v2.13.0 |
| openmpt | BSD-3-Clause | https://github.com/OpenMPT/openmpt/tree/1a29ac622 |
| opus | BSD-3-Clause | https://github.com/xiph/opus/tree/ff6dea5e |
| rubberband | GPL-2.0-or-later | https://github.com/breakfastquay/rubberband/tree/v1.8.1 |
| SDL | Zlib | https://github.com/libsdl-org/SDL/tree/1edaad172 |
| speex | BSD-3-Clause | https://github.com/xiph/speex/tree/1de1260 |
| srt | MPL-2.0 | https://github.com/Haivision/srt/tree/a7b3711 |
| VAAPI (libva) | MIT | https://github.com/intel/libva/tree/2.23.0 |
| vidstab | GPL-2.0-or-later | https://github.com/georgmartius/vid.stab/tree/8dff7ad |
| vmaf | BSD-2-Clause-Patent | https://github.com/Netflix/vmaf/tree/d95b69e0 |
| vo-amrwbenc | Apache-2.0 | https://sourceforge.net/projects/opencore-amr/files/vo-amrwbenc/vo-amrwbenc-0.1.3.tar.gz/download |
| vorbis | BSD-3-Clause | https://github.com/xiph/vorbis/tree/84c02369 |
| vpx | BSD-3-Clause | https://chromium.googlesource.com/webm/libvpx/+/32de9c2be |
| x264 | GPL-2.0-or-later | https://code.videolan.org/videolan/x264/-/tree/c24e06c2e184345ceb33eb20a15d1024d9fd3497 |
| x265 | GPL-2.0-or-later | https://bitbucket.org/multicoreware/x265_git/src/a009ec077 |
| xvid | GPL-2.0-or-later | https://downloads.xvid.com/downloads/xvidcore-1.3.7.tar.gz |
| zeromq | MPL-2.0 | https://github.com/zeromq/libzmq/tree/v4.3.5 |
| zimg | WTFPL | https://github.com/sekrit-twc/zimg/tree/7143181 |

Its description does not give versions for these, which come from the MSYS2 distribution
(https://packages.msys2.org, sources at https://repo.msys2.org/mingw/sources/): bzip2 (bzip2-1.0.6),
fontconfig (MIT style), GMP and Nettle (LGPL-3.0-or-later or GPL-2.0-or-later), GnuTLS
(LGPL-2.1-or-later), libiconv (LGPL-2.1-or-later), libxml2 (MIT), OpenJPEG (BSD-2-Clause), xz (0BSD) and
zlib (Zlib). The program itself says bzip2 1.0.8, GnuTLS 3.6.16, Nettle 3.10 and zlib 1.3.1.

## The FFmpeg libraries

`avcodec-61.dll`, `avformat-61.dll`, `avutil-59.dll`, `swresample-5.dll` and `swscale-8.dll`
come unmodified from the NuGet package Sdcb.FFmpeg.runtime.windows-x64 7.1.0, under the GNU General
Public License, version 3. They name themselves `n7.1-58-g10aaf84f85-20241215`: the build of
15 December 2024 by the FFmpeg-Builds project (once BtbN/FFmpeg-Builds), variant win64-gpl-shared.

- Source of FFmpeg: https://github.com/FFmpeg/FFmpeg/tree/10aaf84f855dbcedb8ee2e3fce307e9b98320946
- The scripts that built it, which fetch every library at the commit named here:
  https://github.com/FFmpeg-Builds/FFmpeg-Builds/tree/dc38e41621fd62eec41a467dad15462efdb0d516
- How it was configured: every one of these files contains the full command line

| Library in it | Licence | Source |
| --- | --- | --- |
| mingw-std-threads | BSD-2-Clause | https://github.com/meganz/mingw-std-threads/tree/c931bac289dd431f1dd30fc4a5d1a7be36668073 |
| mingw | MinGW-w64 runtime licence (ZPL-2.1 and others) | https://sourceforge.net/p/mingw-w64/mingw-w64/ci/c0313ec3381521db6c5e3aca746ff1e3e29208d7/tree/ (git: https://git.code.sf.net/p/mingw-w64/mingw-w64) |
| libiconv | LGPL-2.1-or-later | https://git.savannah.gnu.org/git/libiconv.git commit ef22b8c17144737d4c082363bd59cc0e551e77fd |
| zlib | Zlib | https://github.com/madler/zlib/tree/ef24c4c7502169f016dcd2a26923dbaf3216748c |
| fftw3 | GPL-2.0-or-later | https://github.com/FFTW/fftw3/tree/187045ea647ba19c55db5f503d11bd811ee6b56e |
| freetype | FTL or GPL-2.0-or-later | https://gitlab.freedesktop.org/freetype/freetype/-/tree/3f3e3de34ee3613d621b643c58a40b93148e0932 |
| fribidi | LGPL-2.1-or-later | https://github.com/fribidi/fribidi/tree/68162babff4f39c4e2dc164a5e825af93bda9983 |
| gmp | LGPL-3.0-or-later or GPL-2.0-or-later | https://github.com/BtbN/gmplib/tree/a37099c122488caf8c0afa48f21b38d8b98e7ffc |
| libogg | BSD-3-Clause | https://github.com/xiph/ogg/tree/db5c7a49ce7ebda47b15b78471e78fb7f2483e22 |
| libxml2 | MIT | https://github.com/GNOME/libxml2/tree/5737466a31830c017867e3831a329c8f605c877b |
| openssl | Apache-2.0 | https://github.com/openssl/openssl/tree/openssl-3.2.3 |
| xz | 0BSD | https://github.com/tukaani-project/xz/tree/dbca3d078ec581600600abebbb18769d3d713914 |
| fontconfig | MIT style | https://gitlab.freedesktop.org/fontconfig/fontconfig/-/tree/3bb79f0a4ac7977942d75a16a9e7ac9cb353509d |
| harfbuzz | MIT style | https://github.com/harfbuzz/harfbuzz/tree/5e584ee7d90d767e1d68030aa2b04b950a0bc9f9 |
| libsamplerate | BSD-2-Clause | https://github.com/libsndfile/libsamplerate/tree/4858fb016550d677de2356486bcceda5aed85a72 |
| libudfread | LGPL-2.1-or-later | https://code.videolan.org/videolan/libudfread/-/tree/b3e6936a23f8af30a0be63d88f4695bdc0ea26e1 |
| libvorbis | BSD-3-Clause | https://github.com/xiph/vorbis/tree/84c023699cdf023a32fa4ded32019f194afcdad0 |
| opencl | Apache-2.0 | https://github.com/KhronosGroup/OpenCL-Headers/tree/4ea6df132107e3b4b9407f903204b5522fdffcd6 |
| opencl loader | Apache-2.0 | https://github.com/KhronosGroup/OpenCL-ICD-Loader/tree/92280246c8e30795f08362425510d6acfc5c3f0d |
| vmaf | BSD-2-Clause-Patent | https://github.com/Netflix/vmaf/tree/8cde19dcb0f96e11a3cfb17809f10ae23623bca7 |
| amf | MIT | https://github.com/GPUOpen-LibrariesAndSDKs/AMF/tree/8f5a645e89380549368eec68935b151b238aa17b |
| aom | BSD-2-Clause | https://aomedia.googlesource.com/aom/+/37c5c4e6aa461b264642505a089503fa78f0bae3 |
| libpng | libpng-2.0 | https://github.com/glennrp/libpng/tree/c1cc0f3f4c3d4abd11ca68c59446a29ff6f95003 |
| libaribb24 | LGPL-3.0 | https://github.com/nkoriyama/aribb24/tree/5e9be272f96e00f15a2f3c5f8ba7e124862aec38 |
| avisynth | GPL-2.0-or-later, headers only | https://github.com/AviSynth/AviSynthPlus/tree/452cea0511397719e9d1861dc8cb47a73a591623 |
| chromaprint | MIT and LGPL-2.1 | https://github.com/acoustid/chromaprint/tree/aa67c95b9e486884a6d3ee8b0c91207d8c2b0551 |
| dav1d | BSD-2-Clause | https://code.videolan.org/videolan/dav1d/-/tree/f8d2620d82dc769833cf3e708b806ec35529b168 |
| davs2 | GPL-2.0-or-later | https://github.com/pkuvcl/davs2/tree/b41cf117452e2d73d827f02d3e30aa20f1c721ac |
| libdvdcss | GPL-2.0-or-later | https://code.videolan.org/videolan/libdvdcss/-/tree/d0b6a291c24eda3727ad5c7a14956fc1fc82446d |
| libdvdread | GPL-2.0-or-later | https://code.videolan.org/videolan/libdvdread/-/tree/ba2227bb8619724c2bfadcc4d8f25d741a3398ac |
| libdvdnav | GPL-2.0-or-later | https://code.videolan.org/videolan/libdvdnav/-/tree/9831fe01488bd0e9d1e3521195da6940cd8415eb |
| ffnvcodec | MIT | https://github.com/FFmpeg/nv-codec-headers/tree/9934f17316b66ce6de12f3b82203a298bc9351d8 |
| frei0r | GPL-2.0-or-later, header only | https://github.com/dyne/frei0r/tree/9178c72e59112c40b6b45a54c03e47c245b80cdd |
| gme | LGPL-2.1-or-later | https://github.com/libgme/game-music-emu/tree/cb2c1ccc7563ed58321cc3b6b8507b9015192b80 |
| kvazaar | BSD-3-Clause | https://github.com/ultravideo/kvazaar/tree/6b7f065bd8c1e265b50bafa7e84248fb09a391c9 |
| libaribcaption | MIT | https://github.com/xqq/libaribcaption/tree/41a014d245adf66f425a8317a031477dd1f80c67 |
| libass | ISC | https://github.com/libass/libass/tree/159cefc9074a9b816d62c6b4251521ab515ecaca |
| libbluray | LGPL-2.1-or-later | https://code.videolan.org/videolan/libbluray/-/tree/bb5bc108ec695889855f06df338958004ff289ef |
| brotli | MIT | https://github.com/google/brotli/tree/841f672884d2d67aae9dcf4725860aafadc5da2b |
| lcms2 | MIT | https://github.com/mm2/Little-CMS/tree/91abcceaffb0d0921f208381ab2b60fee59de79c |
| libjxl | BSD-3-Clause | https://github.com/libjxl/libjxl/tree/8a39b30133c880c873ca7e2bd0911f5c8dcda49f |
| libmp3lame | LGPL-2.0-or-later | https://svn.code.sf.net/p/lame/svn/trunk/lame revision 6531 |
| libopus | BSD-3-Clause | https://github.com/xiph/opus/tree/7db26934e4156597cb0586bb4d2e44dccdde1a59 |
| mbedtls | Apache-2.0 or GPL-2.0-or-later | https://github.com/ARMmbed/mbedtls/tree/v3.6.2 |
| librist | BSD-2-Clause | https://code.videolan.org/rist/librist/-/tree/c526858020ce14c1ef156c0c68a655ba8dfe8b00 |
| libssh | LGPL-2.1 | https://gitlab.com/libssh/libssh-mirror/-/tree/d2e5b69b025fce75fb67a0135c4febd9711834e0 |
| libtheora | BSD-3-Clause | https://github.com/xiph/theora/tree/7180717276af1ebc7da15c83162d6c5d6203aabf |
| libvpx | BSD-3-Clause | https://chromium.googlesource.com/webm/libvpx/+/6f0c446c7b88d384a1c09caf33ec132e7ee24aea |
| libwebp | BSD-3-Clause | https://chromium.googlesource.com/webm/libwebp/+/4c85d860ea4ebddd47e4718880036268a80c1492 |
| libzmq | MPL-2.0 | https://github.com/zeromq/libzmq/tree/1f7580ab7d5c2508de30ba8dcbbf2fd103daab5c |
| lv2 | ISC | https://github.com/lv2/lv2/tree/b59021e44cc39c47031c58994323ebf1a37011d1 |
| serd | ISC | https://github.com/drobilla/serd/tree/0534897c68317cfc12cde0ae3af6683350fd08b0 |
| zix | ISC | https://github.com/drobilla/zix/tree/39e30fdc4016337c5e41413600e337879949fac5 |
| sord | ISC | https://github.com/drobilla/sord/tree/af0663da39d5526b081ab6a6c791240958c7032d |
| sratom | ISC | https://github.com/lv2/sratom/tree/18c968e208a38320cb22acd88df2b9093e1590d5 |
| lilv | ISC | https://github.com/lv2/lilv/tree/a6bb43656b4a891c93a70772f00774579885286c |
| onevpl | MIT | https://github.com/intel/libvpl/tree/5f6bd8a1e753c8f63a3fd8b36894d6968b808a6d |
| openal | LGPL-2.0-or-later | https://github.com/kcat/openal-soft/tree/43a2a7835a5dcc815ec140100a80ef0cd836357b |
| opencore-amr | Apache-2.0 | https://sourceforge.net/p/opencore-amr/code/ci/7dba8c32238418ce0b316a852b2224df586ca896/tree/ (git: https://git.code.sf.net/p/opencore-amr/code) |
| openh264 | BSD-2-Clause | https://github.com/cisco/openh264/tree/6746bc48f1ee9b3165200a8fad329acfdf01621b |
| openjpeg | BSD-2-Clause | https://github.com/uclouvain/openjpeg/tree/05de3bfdfed79f4e56d041bb970c5ec4f4c84716 |
| openmpt | BSD-3-Clause | https://source.openmpt.org/svn/openmpt/trunk/OpenMPT revision 22290 |
| rav1e | BSD-2-Clause | https://github.com/xiph/rav1e/tree/0b743163beb4a981fc8855f6e44ef0662025bd4e |
| rubberband | GPL-2.0-or-later | https://github.com/breakfastquay/rubberband/tree/a19a891b3619ecea00f5c402006fe95b9c4d8a7f |
| sdl | Zlib | https://github.com/libsdl-org/SDL/tree/ba433e4a5d9857ff56233d20c688962c23140ef0 |
| soxr | LGPL-2.1-or-later | https://sourceforge.net/p/soxr/code/ci/945b592b70470e29f917f4de89b4281fbbd540c0/tree/ (git: https://git.code.sf.net/p/soxr/code) |
| srt | MPL-2.0 | https://github.com/Haivision/srt/tree/5f16494f584e52b08a5dcdc55fe891d01d02f3a4 |
| svtav1 | BSD-3-Clause-Clear | https://gitlab.com/AOMediaCodec/SVT-AV1/-/tree/c642bb04462b25d0d3881494a4e2a5487460722b |
| twolame | LGPL-2.1-or-later | https://github.com/njh/twolame/tree/90b694b6125dbe23a346bd5607a7fb63ad2785dc |
| uavs3d | BSD-3-Clause | https://github.com/uavs3/uavs3d/tree/1fd04917cff50fac72ae23e45f82ca6fd9130bd8 |
| libva | MIT | https://github.com/intel/libva/tree/25381db75af9ff7bb15eb08b4bda95d09cf669b0 |
| vidstab | GPL-2.0-or-later | https://github.com/georgmartius/vid.stab/tree/8dff7ad3c10ac663745f2263037f6e42b993519c |
| vulkan | Apache-2.0 or MIT, headers only | https://github.com/KhronosGroup/Vulkan-Headers/tree/v1.3.302 |
| shaderc | Apache-2.0 | https://github.com/google/shaderc/tree/9634bcd356c257e72a06bc995e1d40964d6a8375 |
| spirv-cross | Apache-2.0 | https://github.com/KhronosGroup/SPIRV-Cross/tree/9040e0d25dc545a6d725276bdbd0362791c81f14 |
| libplacebo | LGPL-2.1-or-later | https://code.videolan.org/videolan/libplacebo/-/tree/5788a82f459f617a999c4d56278d54d0edfc7b81 |
| vvenc | BSD-3-Clause-Clear | https://github.com/fraunhoferhhi/vvenc/tree/7cf1e5ffc5aeb33b81fa9401df9fd53ef1dae6d1 |
| x264 | GPL-2.0-or-later | https://code.videolan.org/videolan/x264/-/tree/da14df5535fd46776fb1c9da3130973295c87aca |
| x265 | GPL-2.0-or-later | https://bitbucket.org/multicoreware/x265_git/src/fa2770934b8f3d88aa866c77f27cb63f69a9ed39 |
| xavs2 | GPL-2.0-or-later | https://github.com/pkuvcl/xavs2/tree/eae1e8b9d12468059bdd7dee893508e470fa83d8 |
| xvid | GPL-2.0-or-later | https://svn.xvid.org/trunk/xvidcore revision 2200 (user anonymous, no password) |
| zimg | WTFPL | https://github.com/sekrit-twc/zimg/tree/034b7cf5339e576080e61fd53f566387687ff4d6 |
| zvbi | LGPL-2.0-or-later and GPL-2.0-or-later | https://github.com/zapping-vbi/zvbi/tree/a48ab3a0d72efe9968ebafa34c425c892e4afa50 |

## If a source is gone

Should one of these addresses stop working, open an issue at
https://github.com/sowelilili/RetimeTool/issues and the source will be found for you.

## The MIT licence

It applies to:

- ImGui.NET, Copyright (c) 2017 Eric Mellino and ImGui.NET contributors
- Dear ImGui, Copyright (c) 2014-2024 Omar Cornut
- cimgui, Copyright (c) 2015 Stephan Dilly
- NAudio, Copyright 2020 Mark Heath
- OpenTK, Copyright (c) 2006-2019 Stefanos Apostolopoulos for the Open Toolkit project
- SkiaSharp, Copyright (c) 2015-2016 Xamarin, Inc., Copyright (c) 2017-2018 Microsoft Corporation
- System.Runtime.CompilerServices.Unsafe, Copyright (c) .NET Foundation and Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense,
and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION
WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
