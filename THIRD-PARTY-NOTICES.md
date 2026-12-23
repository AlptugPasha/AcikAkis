# Third-party notices / Üçüncü taraf bileşenler

AçıkAkış is a modified version of [CouchSubs](https://github.com/yorulmazsinan/couchsubs), Copyright (C) 2026 Sinan
Yorulmaz, and is licensed under the GNU AGPL-3.0 (see [LICENSE](LICENSE) and [NOTICE](NOTICE)). It includes or downloads
the following third-party components. The full license texts are in the [licenses](licenses) folder, which is also placed
next to the application. "CouchSubs" below refers to the upstream code AçıkAkış is built from.

## Native library (`couchsubs_native.dll`, statically linked)

| Component | License | Source |
|---|---|---|
| chiaki-ng (`libchiaki`, Remote Play; modified, see `third-party/chiaki-ng/DEGISIKLIKLER.md`) | AGPL-3.0 with OpenSSL exception | https://github.com/chiaki-ng/chiaki-ng |
| nanopb | zlib | https://github.com/nanopb/nanopb |
| Jerasure | BSD-3-Clause | https://github.com/ceph/jerasure |
| GF-Complete | BSD-3-Clause | https://github.com/ceph/gf-complete |
| curl | curl license (MIT/X derivative) | https://curl.se |
| OpenSSL 3 | Apache-2.0 | https://www.openssl.org |
| json-c | MIT | https://github.com/json-c/json-c |
| libevent | BSD-3-Clause | https://libevent.org |
| miniupnpc | BSD-3-Clause | https://miniupnp.tuxfamily.org |
| SDL 3 (controllers) | zlib | https://github.com/libsdl-org/SDL |
| Opus (audio) | BSD-3-Clause | https://opus-codec.org |
| FFmpeg 7.1.2 (`libavcodec` H.264/H.265 decoders, `libswscale`, `libavutil`; built without GPL or nonfree parts) | LGPL-2.1-or-later | https://ffmpeg.org |
| GNU libiconv | LGPL-2.1-or-later | https://www.gnu.org/software/libiconv/ |
| `vl_rbsp.h` (bit reader in libchiaki) | MIT, Copyright 2013 Advanced Micro Devices, Inc. | https://gitlab.freedesktop.org/mesa/mesa |
| GCC runtime (libgcc, libstdc++), MinGW-w64 runtime, winpthreads | GPL-3.0 with GCC Runtime Library Exception; ZPL/MIT/BSD | https://gcc.gnu.org, https://www.mingw-w64.org |

MIT License text (TizenSdb.Core, Apps2Samsung): Permission is hereby granted, free of charge, to any person obtaining a
copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS
OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Fonts

| Component | License | Source |
|---|---|---|
| Barlow Condensed (Medium, Bold), Copyright 2017 The Barlow Project Authors | SIL Open Font License 1.1 | https://github.com/jpt/barlow |

Used unmodified for the condensed, game-like look of translated menu and box text (screen text). The license text ships
next to the font files (`windows/src/CouchSubs.App/Fonts/OFL.txt`). The game's own typeface is not included.

## Game translation packs

This repository and its releases contain **no** game translation packs, game text, game screenshots or cover art. The app
can read a pack file that the user adds; the user is responsible for having the right to use it.

## Windows app

The Turkish command glossary in `UiCommands.cs` and the controller-icon detection in
`ButtonIcons.MarkFree` were adapted on 2026-11-20 from [GameTranslator's UiPrompts](https://gitlab.com/sefflex/GameTranslator/-/blob/2492049b8435962b05933075978dd52084c67bfc/windows/src/GameTranslator.Core/UiPrompts.cs)
and [IconWords](https://gitlab.com/sefflex/GameTranslator/-/blob/2492049b8435962b05933075978dd52084c67bfc/windows/src/GameTranslator.Core/IconWords.cs), by emir-kaya (Sefflex).
IconWords credits [Nino Game Translator's VisionReader](https://github.com/yunusdemirbag/nino-game-translator/blob/83c138fbf87292c800082270e4b33e771bae3df1/core/Sources/CouchSubsCore/Pipeline/VisionReader.swift)
for the `withIcons` and `withEdgeIcons` rules by Yunus Demirbağ. Both projects are based on
CouchSubs, Copyright (C) 2026 Sinan Yorulmaz. These adaptations are licensed under AGPL-3.0-only (see [LICENSE](LICENSE)).

| Component | License | Source |
|---|---|---|
| .NET runtime and WPF | MIT | https://github.com/dotnet |
| TizenSdb.Core (Samsung TV connection) | MIT, Copyright (c) Patrick Stel | https://github.com/PatrickSt1991/tizen-sdb |
| Apps2Samsung (Samsung sign-in and certificate request flow, adapted) | MIT, Copyright (c) 2025 Patrick Stel | https://github.com/Jellyfin2Samsung/Samsung-Jellyfin-Installer |
| Velopack | MIT | https://github.com/velopack/velopack |
| Google.Protobuf (used by Microsoft.ML.Tokenizers) | BSD-3-Clause | https://github.com/protocolbuffers/protobuf |
| Html Agility Pack (reads GitHub release notes as text and links) | MIT, ZZZ Projects | https://github.com/zzzprojects/html-agility-pack |
| CTranslate2 4.9.0 (Windows CPU and NVIDIA CUDA inference) | MIT | https://github.com/OpenNMT/CTranslate2 |
| Python 3.12 embedded runtime | Python Software Foundation License | https://www.python.org/downloads/release/python-31210/ |
| NumPy (CTranslate2 wheel dependency) | BSD-3-Clause | https://github.com/numpy/numpy |
| PyYAML (CTranslate2 wheel dependency) | MIT | https://github.com/yaml/pyyaml |
| Microsoft.ML.Tokenizers | MIT | https://github.com/dotnet/machinelearning |
| System.Security.Cryptography.ProtectedData | MIT | https://github.com/dotnet/runtime |
| Microsoft WebView2 SDK | BSD-3-Clause | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| Greenlight protocol reference | MIT | https://github.com/unknownskl/greenlight |
| Node.js 22.14.0 runtime (Xbox helper) | MIT and bundled third-party licenses | https://github.com/nodejs/node |
| xal-node (Xbox Microsoft device-code authentication) | MIT | https://github.com/unknownskl/xal-node |
| xbox-webapi (home console discovery) | MIT | https://github.com/unknownskl/xbox-webapi |
| xbox-xcloud-player (WebRTC video reception) | MIT | https://github.com/unknownskl/xbox-xcloud-player |
| ip-address (ICE/Teredo address handling) | MIT | https://github.com/beaugunderson/ip-address |
| jose (Xbox token handling, bundled dependency) | MIT | https://github.com/panva/jose |
| uuid (bundled dependency) | MIT | https://github.com/uuidjs/uuid |
| uuid4 (bundled dependency) | ISC | https://www.npmjs.com/package/uuid4 |
| events (bundled browser EventEmitter) | MIT | https://github.com/browserify/events |
| SSH.NET (LG TV connection) | MIT | https://github.com/sshnet/SSH.NET |
| BouncyCastle.Cryptography (used by SSH.NET) | MIT | https://github.com/bcgit/bc-csharp |
| Microsoft.Extensions.Logging.Abstractions (used by SSH.NET) | MIT | https://github.com/dotnet/runtime |
| QRCoder 1.6.0 (QR code of the "Show on another device" address) | MIT | https://github.com/codebude/QRCoder |
| ONNX Runtime 1.24.4 (`onnxruntime.dll`, `Microsoft.ML.OnnxRuntime.DirectML`; advanced text recognition) | MIT | https://github.com/microsoft/onnxruntime |

The full copyright and license notices for Greenlight, the Xbox helper's bundled libraries, and the bundled Node.js
runtime are in `windows/xbox-bridge/licenses/` in the source tree and `xbox-bridge/licenses/` in the Windows package.
The Xbox helper adapts Greenlight's home-streaming protocol sequence; the full Greenlight application is not bundled.

CTranslate2, Python, NumPy and PyYAML are not in this repository. `araclar/ct2-kur.ps1` downloads the unmodified official
files from python.org and PyPI (with fixed SHA-256 values) into a separate `ct2` folder; they run as a separate process and
their license texts come with them. The Microsoft Visual C++ runtime and `DirectML.dll` are not distributed with AçıkAkış
either: the copies that belong to Windows are used.

FFmpeg is built from the unmodified upstream release with `araclar/yerel-derle.sh`. You can rebuild
`couchsubs_native.dll` with your own FFmpeg, libiconv or other library using the same script and replace the file next to
`AcikAkis.exe`.

## Downloaded on first use (Windows)

| Component | License | Source |
|---|---|---|
| OPUS-MT English→Turkish translation model (`opus-mt-tc-big-en-tr`, CTranslate2 conversion) | CC BY 4.0 | Language Technology Research Group, University of Helsinki — https://huggingface.co/Helsinki-NLP/opus-mt-tc-big-en-tr, conversion https://huggingface.co/Unbakedcookie/live-translator-models |
| PP-OCRv6 small text detection and recognition models (advanced text recognition, Windows option only) | Apache-2.0, Baidu / PaddlePaddle | https://huggingface.co/PaddlePaddle/PP-OCRv6_small_det_onnx, https://huggingface.co/PaddlePaddle/PP-OCRv6_small_rec_onnx (pinned revision) |
| NVIDIA CUDA 12.8 cuBLAS and runtime (Windows GPU option only) | NVIDIA CUDA Toolkit license; downloaded license at `cuda-12.8/CUDA-LICENSE.txt` | https://developer.download.nvidia.com/compute/cuda/redist/ |

The model is downloaded as a SHA-256-verified CTranslate2 float16 conversion from the pinned source above. CouchSubs uses int8 computation on CPU and float16 on a compatible NVIDIA CUDA GPU.

The PP-OCRv6 models are downloaded unmodified from the pinned revisions above and verified with SHA-256 before use.

## Trademarks

AçıkAkış is an unofficial, independent application. It is not affiliated with, endorsed or certified by Sony Interactive
Entertainment, Microsoft, NVIDIA, Intel, LG, Samsung, Google, any game publisher, CouchSubs or chiaki-ng. "PlayStation",
"PS5", "DualSense" and "DualShock" are trademarks of Sony Interactive Entertainment Inc. Xbox is a trademark of Microsoft
Corporation. All other names belong to their owners and are used only to say what the app works with.
