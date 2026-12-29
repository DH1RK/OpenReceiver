# Third-party notices

OpenTuner is licensed under the **GNU General Public License v3.0** (see `LICENSE`). The source code of every release is
at https://github.com/DH1RK/OpenReceiver (the tag of the release, e.g. `D00.10`, is the code the program was built from).

The program uses the components below. Versions are those of `OpenReceiver.csproj` and of the files in the release zip;
the licenses of the NuGet packages are the ones named in the package (`.nuspec`). This list is a notice, not legal advice.

## Components in the release zip that are not NuGet packages

| Component | Version | License | Source / more information |
|---|---|---|---|
| FFmpeg shared libraries (folder `ffmpeg\`) | 9.0.2, "full_build" of gyan.dev | **GPL-3.0-or-later** as a whole (the build is configured with `--enable-gpl --enable-version3`; it contains many libraries of their own, for example x264, x265, libaom, dav1d) | FFmpeg source of the version: https://github.com/FFmpeg/FFmpeg/tree/n9.0.2 - the build and its configuration: https://www.gyan.dev/ffmpeg/builds/ and https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2 |
| libmpv (`libmpv-2.dll`) | 0.42.0 (`v0.42.0-269-gafd386480`) | **GPL-2.0-or-later** (the text in the file: "mpv is distributed under the terms of the GNU General Public License Version 2 or later") | https://github.com/mpv-player/mpv - the build: https://github.com/shinchiro/mpv-winbuild-cmake/releases |
| VLC libraries (folder `libvlc\`) | 3.0.24 (NuGet `VideoLAN.LibVLC.Windows`) | LGPL-2.1-or-later (as named in the package; the single plugins were not checked) | https://code.videolan.org/videolan/vlc - the package: https://code.videolan.org/videolan/libvlc-nuget |
| `FTD2XX_NET.dll` | 1.1.0.0 | Copyright FTDI 2009-2013, .NET wrapper for the D2XX driver. Used unmodified, only as the access layer to FTDI's D2XX driver (it passes calls on to the driver). FTDI's "Driver Licence Terms" are included in full: `licenses\FTDI-driver-licence-terms.txt`. The D2XX driver itself is not part of the zip. | https://ftdichip.com/drivers/d2xx-drivers/ - https://ftdichip.com/driver-licence-terms-details/ |
| libiio 1.0 (`libiio\libiio1.dll`) | 1.0.0 (release v1.0.0, unsigned CI build "Windows-VS-2022-x64") | LGPL-2.1-or-later (the library; the iio-utils of the project, which are not in the zip, are GPL-2.0-or-later) | https://github.com/analogdevicesinc/libiio (release: https://github.com/analogdevicesinc/libiio/releases/tag/v1.0.0). Used unmodified, for the spectrum source "ADI Pluto" |
| libusb (`libusb-1.0.dll`, `libiio\libusb-1.0.dll`) | 1.0.27 | LGPL-2.1-or-later (as named in the file) | https://libusb.info, https://github.com/libusb/libusb |
| libserialport (`libiio\libserialport.dll`) | as built for the libiio release (libiio needs 0.1.1 or later) | LGPL-3.0-or-later (the project: "released under the LGPL3+ license") | https://sigrok.org/wiki/Libserialport |
| libxml2 (`libiio\libxml2.dll`) | 2.9.14 | MIT, Copyright (C) Daniel Veillard (text below) | https://gitlab.gnome.org/GNOME/libxml2 |
| Zstandard (`libiio\libzstd.dll`) | 1.5.6 | BSD-3-Clause (the README of zstd 1.5.6: "dual-licensed under BSD OR GPLv2", the BSD in its file `LICENSE`; used here under the BSD, text in `licenses\BSD-3-Clause-zstd.txt`), Copyright (c) Meta Platforms, Inc. and affiliates | https://github.com/facebook/zstd |
| Microsoft Visual C++ runtime (`libiio\msvcp140.dll`, `libiio\vcruntime140.dll`) | VS 2022 | Redistributable files of Microsoft Visual C++ (license terms of the Visual Studio redistributables), copied unchanged from the libiio release | https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files |
| libiio-sharp (compiled into `OpenReceiver.exe`; source in `ThirdParty\libiio-sharp\`) | libiio v1.0.0 + 30 commits (commit 48893bc9), `bindings/csharp` | MIT, Copyright (C) Analog Devices, Inc. (text in `ThirdParty\libiio-sharp\COPYING_MIT.txt` and below) | https://github.com/analogdevicesinc/libiio/tree/main/bindings/csharp |

GPL-3.0-or-later (FFmpeg) and GPL-2.0-or-later (mpv) can be combined with the GPL-3.0 of OpenTuner.
The FFmpeg and libmpv builds can be replaced by other builds (Settings > Playback Paths, see `SETUP.md`).
The libraries in the folder `libiio\` are separate DLLs that OpenTuner loads at run time (libiio-sharp calls only `libiio1.dll`); they can
be replaced by other builds of the same version (the LGPL freedom to change and relink them), e.g. the Windows build of the libiio
release linked in the table. Without the folder the ADI Pluto spectrum source reports "libiio not found" and everything else works.

## WB SDR-Receiver library (folder `otsdr\`)

The receiver of the source "WB SDR-Receiver" is a set of DLLs of its own, loaded only when this source is used. Their license
texts are in `licenses\otsdr\` (the LGPL-2.1 is `licenses\lgpl-2.1.txt`, Apache-2.0 is `licenses\Apache-2.0.txt`).

| Component | Version | License | Source / more information |
|---|---|---|---|
| `ot_sdr.dll`: **WB SDR-Receiver by DH1RK**, based on **OnAir by Kristijonas Adomaitis** (https://on-air.dev) and the OnAir contributors | fork of OnAir | **GPL-3.0-or-later**, with attribution terms under section 7(b) (`OnAir-ADDITIONAL-TERMS.md`, `WB-SDR-ADDITIONAL-TERMS.md`, `OnAir-NOTICE.md`) | https://github.com/DH1RK/ot-sdr-core (the tag with the name of the release is the code the DLL was built from); OnAir: https://github.com/adswill/OnAir-SDR, contributors: https://github.com/adswill/OnAir-SDR/blob/main/CONTRIBUTORS.md |
| in `ot_sdr.dll`, parts of OnAir with authors of their own: GSE / IP and DVB-S2X super-frame code adapted from DecSAT by Arclamp (variants after dontlookup), DVB-T2 tables from gr-dvbt2, character tables (Unicode ISO 8859, welle.io) | - | GPL-3.0(-or-later), MIT (dontlookup), Unicode-3.0 | the whole list of OnAir with all credits: `OnAir-THIRD_PARTY.md` (it also names parts of OnAir that are not in this DLL) |
| in `ot_sdr.dll`, linked statically: GCC runtime (libgcc, libstdc++) | GCC 16.2.0 (MSYS2) | GPL-3.0-or-later with the GCC Runtime Library Exception | https://gcc.gnu.org |
| in `ot_sdr.dll`, linked statically: mingw-w64 runtime and winpthreads | 14.0.0 (MSYS2) | permissive (`mingw-w64-runtime.txt`, `winpthreads.txt`) | https://www.mingw-w64.org |
| in `ot_sdr.dll`, linked statically: Rust core library and compiler builtins | as of the build | MIT OR Apache-2.0 | https://github.com/rust-lang/rust |
| libiio (`libiio.dll`) | 0.26 (MSYS2) | LGPL-2.1-or-later | https://github.com/analogdevicesinc/libiio |
| libusb (`libusb-1.0.dll`) | 1.0.30 (MSYS2) | LGPL-2.1-or-later | https://github.com/libusb/libusb |
| libiconv (`libiconv-2.dll`) | 1.19 (MSYS2) | LGPL-2.1-or-later (the library) | https://www.gnu.org/software/libiconv/ |
| libxml2 (`libxml2-16.dll`) | 2.15.4 (MSYS2) | MIT (`libxml2.txt`) | https://gitlab.gnome.org/GNOME/libxml2 |
| zlib (`zlib1.dll`) | 1.3 line, package 1.4-3 (MSYS2) | Zlib (`zlib.txt`) | https://zlib.net |
| libwinpthread (`libwinpthread-1.dll`; the Airspy library needs it) | 14.0.0 (MSYS2) | permissive (`winpthreads.txt`) | https://www.mingw-w64.org |
| RTL-SDR library (`librtlsdr.dll`), the RTL-SDR Blog version (it also drives the V4 and V4 Lite); libusb is linked into this DLL | RTL-SDR Blog 1.4.0, commit `aed0ea1` | **GPL-2.0-or-later** (text: `licenses\gpl-2.0.txt`); libusb: LGPL-2.1-or-later | https://github.com/rtlsdrblog/rtl-sdr-blog (original: https://github.com/osmocom/rtl-sdr) |
| Airspy library (`libairspy.dll`, for the Airspy R2 and Mini) | airspyone_host 1.0.10 with one patch (see below) | BSD-3-Clause, Copyright (c) Michael Ossmann, Jared Boone, Youssef Touil, Benjamin Vernoux, Ian Gilmour (text: `licenses\otsdr\Airspy-BSD-3-Clause.txt`) | https://github.com/airspy/airspyone_host |

The MSYS2 libraries are used unmodified; the source packages and build recipes are at https://repo.msys2.org/mingw/sources/ and
https://github.com/msys2/MINGW-packages. The DLLs can be replaced by other builds of the same versions. The written offer for
source code below covers the libraries of this folder too.

The radio libraries are separate DLLs that `ot_sdr.dll` loads at run time when a radio of that kind is chosen; they can be replaced
by other builds (they export the same functions). `librtlsdr.dll` is GPL-2.0-or-later and `libairspy.dll` is BSD-3-Clause; each is
used under its own license and is not part of `ot_sdr.dll`. The Airspy library is built from the release source with one change:
`airspy_close()` ended its libusb context before it freed its USB transfers, which crashes with libusb 1.0.27 on Windows; the patch
swaps those two calls. Not in the zip, on purpose: the SDRplay API (proprietary, its license forbids redistribution; whoever wants
to use an SDRplay installs it from https://www.sdrplay.com). The HackRF One is driven by `ot_sdr.dll` itself through its own USB
driver, no library of the HackRF project is used, and the ADI Pluto over USB uses the libiio of this folder.

## Source code of the GPL components (written offer)

The zip contains the FFmpeg build of gyan.dev (GPL-3.0-or-later),
libmpv (GPL-2.0-or-later) and the RTL-SDR library `librtlsdr.dll` (GPL-2.0-or-later) as binaries; the LGPL libraries libiio, libusb and libserialport are binaries of the
libiio release v1.0.0 (their source code: https://github.com/analogdevicesinc/libiio, https://github.com/libusb/libusb,
https://github.com/sigrokproject/libserialport). The source code of the GPL components is public: FFmpeg 9.0.2 at https://github.com/FFmpeg/FFmpeg/tree/n9.0.2,
the build scripts and the list of the libraries inside the "full_build" at https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2
and https://www.gyan.dev/ffmpeg/builds/, mpv at https://github.com/mpv-player/mpv (tag `v0.42.0`), the RTL-SDR library at
https://github.com/rtlsdrblog/rtl-sdr-blog (commit `aed0ea1`, archive https://github.com/rtlsdrblog/rtl-sdr-blog/archive/aed0ea1.tar.gz). If you cannot get the source
code of a component from there, open an issue at https://github.com/DH1RK/OpenReceiver/issues and we will send it to you or tell
you where it is; this offer is valid for three years after the release of the zip (and as long as we distribute the binaries).

## FTDI hardware

FTDI's license allows its D2XX driver only with genuine FTDI components (chips manufactured for and sold by
FTDI); using it with a counterfeit chip may irretrievably damage that chip. Liability of FTDI is limited (clause 6 of its
terms). OpenTuner gives no warranty either (see `LICENSE`).

## Azure Translator (optional translation of the Wideband Chat)

If the user switches "Translate" on in the Wideband Chat, the text of the chat messages is sent to Azure Translator of Microsoft (https://azure.microsoft.com/products/ai-services/ai-translator, terms: https://www.microsoft.com/licensing/terms), with the user's own key, which is read from a file of the user (`.azure_translator_key` in the user directory by default) and is neither part of the program nor stored in its settings. No software of Microsoft for this is part of the zip. Without a key file nothing is sent. The translations are kept on the PC (`settings\translation_cache`).

## Pictures

The signs a station can show over its video (raised hand, thumbs up and so on, built into `OpenReceiver.exe` from
`Data\signs\`) are "Fluent Emoji" of Microsoft, https://github.com/microsoft/fluentui-emoji, MIT license,
Copyright (c) Microsoft Corporation: `licenses\MIT-fluentui-emoji.txt`.

## NuGet packages

| Package | Version | License | Project |
|---|---|---|---|
| CoreAudio | 1.40.0 | MIT | https://github.com/morphx666/CoreAudio |
| Flyleaf.FFmpeg.ABI | 9.0.0 | MIT | https://github.com/SuRGeoNix/Flyleaf.FFmpeg.ABI |
| FlyleafLib | 3.11.17 | LGPL-3.0-or-later | https://github.com/SuRGeoNix/Flyleaf |
| LibUsbDotNet | 3.0.224 | LGPL-3.0-or-later | https://github.com/LibUsbDotNet/LibUsbDotNet |
| LibVLCSharp, LibVLCSharp.WinForms | 3.10.2 | LGPL-2.1-or-later | https://code.videolan.org/videolan/LibVLCSharp |
| Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.DependencyInjection.Abstractions, Microsoft.Extensions.Logging, Microsoft.Extensions.Logging.Abstractions, Microsoft.Extensions.Options, Microsoft.Extensions.Primitives | 10.0.3 | MIT | https://dot.net/ |
| MQTTnet | 5.2.0.1603 | MIT | https://github.com/dotnet/MQTTnet |
| Newtonsoft.Json | 13.0.4 | MIT | https://www.newtonsoft.com/json |
| Serilog | 4.4.0 | Apache-2.0 | https://serilog.net/ |
| Serilog.Sinks.File | 7.0.0 | Apache-2.0 | https://serilog.net/ |
| SharpGen.Runtime, SharpGen.Runtime.COM | 2.4.2-beta | MIT | https://github.com/SharpGenTools/SharpGenTools |
| SocketIOClient, SocketIOClient.Common, SocketIOClient.Serializer | 4.0.5, 4.0.0, 4.0.0.1 | MIT | https://github.com/doghappy/socket.io-client-csharp |
| Vortice.Mathematics | 2.1.1 | MIT | https://github.com/amerkoleci/Vortice.Mathematics |
| Vortice.D3DCompiler, Vortice.Direct2D1, Vortice.Direct3D11, Vortice.DirectComposition, Vortice.DirectX, Vortice.DXGI, Vortice.MediaFoundation, Vortice.XAudio2 | 3.8.3 | MIT | https://github.com/amerkoleci/Vortice.Windows |

## Stream Deck plugin

The plugin file `com.dh1rk.openreceiver.streamDeckPlugin` in the zip has these npm packages built into its `plugin.js`
(versions of `StreamDeckPlugin/package-lock.json`):

| Package | Version | License | Project |
|---|---|---|---|
| @elgato/streamdeck | 3.0.4 | MIT | https://github.com/elgatosf/streamdeck |
| @elgato/utils | 0.6.2 | MIT | https://github.com/elgatosf/streamdeck/tree/main/packages/utils |
| @elgato/schemas | 0.6.0 | MIT | https://github.com/elgatosf/streamdeck/tree/main/packages/schemas |
| ws | 8.22.1 | MIT | https://github.com/websockets/ws |
| zod | 3.25.76 | MIT | https://github.com/colinhacks/zod |
| tslib | 2.8.1 | 0BSD | https://github.com/microsoft/tslib |

The full texts of the licenses are in the folder `licenses\` of the release zip (also in the repository): `lgpl-2.1.txt`,
`lgpl-3.0.txt`, `gpl-2.0.txt`, `Apache-2.0.txt`, `BSD-3-Clause-zstd.txt`, and the FTDI terms `FTDI-driver-licence-terms.txt`; the GPL-3.0 is
`LICENSE` in the root, the MIT license is below. They are the texts of https://www.gnu.org/licenses/ and
https://www.apache.org/licenses/LICENSE-2.0 (the FTDI terms: https://ftdichip.com/driver-licence-terms-details/). The
Apache-2.0 packages (Serilog) bring no NOTICE file that has to be repeated here.

## Copyright holders of the MIT-licensed packages

- libiio-sharp (libiio C# binding): Copyright (C) 2015 Analog Devices, Inc.
- libxml2: Copyright (C) 1998-2012 Daniel Veillard. All Rights Reserved.
- CoreAudio: morphx666
- Flyleaf.FFmpeg.ABI: Copyright (c) 2026 SuRGeoNix
- Microsoft.Extensions.*: Copyright (c) Microsoft Corporation. All rights reserved.
- MQTTnet: .NET Foundation and Contributors
- Newtonsoft.Json: Copyright (c) James Newton-King 2008
- SharpGen.Runtime (incl. COM): (c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci
- SocketIOClient (incl. Common, Serializer): HeroWong
- Vortice.* (incl. Vortice.Mathematics): Copyright (c) Amer Koleci and Contributors
- @elgato/streamdeck, @elgato/utils, @elgato/schemas: Copyright (c) Corsair Memory Inc.
- ws: Copyright (c) 2011 Einar Otto Stangvik, Copyright (c) 2013 Arnout Kazemier and contributors,
  Copyright (c) 2016 Luigi Pinca and contributors
- zod: Copyright (c) 2025 Colin McDonnell

## The MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
