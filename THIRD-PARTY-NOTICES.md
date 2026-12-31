# Third-party notices

The native platform, game bridge, snapshot/state adapters and related code are
ported from [gd-ffx](https://github.com/yutamago/gd-ffx), available under either
the [MIT](upstream/gd-ffx/LICENSE-MIT) or [Apache-2.0](upstream/gd-ffx/LICENSE-APACHE)
license. The game core links to [ffx-rust](https://github.com/yutamago/ffx-rust),
also available under either the [MIT](upstream/ffx-rust/LICENSE-MIT) or
[Apache-2.0](upstream/ffx-rust/LICENSE-APACHE) license. At native build time,
FFXU exports the pinned `ffx-rust` commit into `.build/ffx-rust-patched/` and
applies the carried patches listed in `docs/upstream/carried-patches.txt`
(keeping the original licence and copyright notices intact). The native Anywhere
loader adapts `ffx-host/src/harness.rs` from the pinned ffx-rust submodule
under those same licences; copyright (c) 2026 the ffx-rust contributors.

The C# Atel VM (`unity/FFXUnity/Assets/FFXU/Game/Atel/Vm/`, lane C2) follows
ffx-rust's `ffx-script` interpreter (`src/vm/bridge/run.rs`, `signal.rs`,
`bridge.rs`) and `ffx-bridge`'s x87 rules (`src/x87.rs`), and the native record
it replays (`native/ffx-unity-core/src/atel_shadow.rs`) runs that interpreter;
both under those same licences, copyright (c) 2026 the ffx-rust contributors.

The live text adapter uses the ffx-rust `ffx-system`, `ffx-battle`,
`ffx-kernel`, and `ffx-text` ports for macro and character handling under
those same terms. No dictionary or character-table data is bundled.

The classic importer (`native/ffx-import`), game-state C# generator
(`native/ffx-state-cs`), `StateReader.cs`, and the native classic, encounter,
effect-owner, Esc, Flash and media modules are derived from gd-ffx,
commit `dc64581`. Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.).
They are dual-licensed MIT OR Apache-2.0; full texts are in both crates.
The C ABI's classic, Flash and media entry points (`native/ffx-unity-core/src/abi/`)
port gd-ffx's GDExtension methods at the same revision. The importer reads Flash
movies with Ruffle's [`swf`](https://crates.io/crates/swf) crate (MIT OR Apache-2.0)
and JPEG art with `jpeg-decoder` (MIT OR Apache-2.0); `ffxu doctor` hashes with
RustCrypto's `sha2` (MIT OR Apache-2.0). Other Rust dependencies are listed with
their licences in `native/Cargo.lock` (`cargo metadata`); none is GPL-only.

The Unity `FfxGame`, `GameHost`, `GameStateView` and boot settings ports
are derived from gd-ffx at the same revision and under the same licenses.
The DirectInput key table follows ffx-rust at `0bdfabe4` (MIT OR Apache-2.0).

The Unity classic world (including materials, shaders, content loading, posing,
effects, cloth, screen effects, and Besaid checks) is likewise derived from gd-ffx at `dc64581`, MIT OR
Apache-2.0. Runtime glTF loading uses [Unity glTFast](https://docs.unity3d.com/Packages/com.unity.cloud.gltfast@6.21/manual/index.html)
6.21.0, copyright Unity Technologies and the glTFast authors, Apache-2.0.
Dynamic glTF extras use [Json.NET](https://www.newtonsoft.com/json) (MIT),
from Unity’s `com.unity.nuget.newtonsoft-json` package.

The developer state overlay, benchmark and scripted save/load checks follow
gd-ffx's `DebugView.cs`, `BenchTest.cs`, `SaveTest.cs` and `LoadTest.cs` at
`dc64581`, under MIT OR Apache-2.0.

The Unity media views follow gd-ffx's `Remaster/AudioReplacementView.cs` and
`Remaster/MovieView.cs` at `dc64581`, under MIT OR Apache-2.0.

The game mix's time-stretch (`native/ffx-unity-core/src/stretch.rs`) is written
for this project. Its pitch-synchronous overlap-add follows the method of
[Sonic](https://github.com/waywardgeek/sonic) by Bill Cox (Apache-2.0); no code
is taken from it, so no licence text applies.

The duel's rules in the native library (`native/ffx-unity-core/src/battle_sync/duel.rs` and `weapon_slots.rs`) are ported
from the desktop `ffx-multiplayer` mod (Unlicense OR CC0-1.0).

Neither the original game nor its assets are distributed with this project.

The game UI bundles Lato Regular, Lato Semibold and Lato Bold (the subtitles and other bare lines), copyright
Łukasz Dziedzic, under the
[SIL Open Font License 1.1](unity/FFXUnity/Assets/FFXU/Runtime/UI/Lato-LICENSE.txt).

The mod HUD font registry (API 14, lane B320) additionally bundles:
- **Cinzel Bold**, copyright 2020 The Cinzel Project Authors, under the
  [SIL Open Font License 1.1](unity/FFXUnity/Assets/FFXU/Runtime/UI/Cinzel-OFL.txt).
- **Barlow Semi Condensed SemiBold and Bold**, copyright 2017 The Barlow Project Authors, under the
  [SIL Open Font License 1.1](unity/FFXUnity/Assets/FFXU/Runtime/UI/BarlowSemiCondensed-OFL.txt).
- **Rubik SemiBold**, copyright 2015 The Rubik Project Authors, under the
  [SIL Open Font License 1.1](unity/FFXUnity/Assets/FFXU/Runtime/UI/Rubik-OFL.txt).

The bundled `boss-bars` Lua mod (`unity/FFXUnity/Assets/StreamingAssets/mods/boss-bars/`) adapts the design,
boss catalog, palettes, and layout rules of `ffx-bossbars` (Unlicense OR CC0-1.0).

The duel records and rules (`unity/FFXUnity/Assets/FFXU/Runtime/Modding/Net/Pvp*.cs`, lane mp-duel-records) are ported
from the pure duel code of the desktop `ffx-multiplayer` mod (Unlicense OR CC0-1.0).

## Standalone C# readers

`FFXU.Game.Archive`, `FFXU.Game.Atel`, and the save field names in
`FFXU.Game.Saves` (sources in `unity/FFXUnity/Assets/FFXU/Game/`) adapt [Atel#](https://github.com/yutamago/ffx-atel-sharp)
from commit `eabe4b2`, under the MIT license below. The data readers and the
Steam save container reader additionally port `ffx-kernel`, `ffx-monster`,
`ffx-battle`, and `ffx-harness` from ffx-rust `0bdfabe4`, under
[MIT](upstream/ffx-rust/LICENSE-MIT) OR [Apache-2.0](upstream/ffx-rust/LICENSE-APACHE);
used here under MIT: Copyright (c) 2026 the ffx-rust contributors, with the same
permission notice and disclaimer as Atel#'s below.
The test project uses xUnit (Apache-2.0) and Microsoft.NET.Test.Sdk (MIT).

### Atel# MIT license

Copyright (c) 2026 Yutamago

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

The `ffxu doctor` cache space probe uses `rustix` (Apache-2.0 WITH
LLVM-exception OR Apache-2.0 OR MIT) on Unix and `windows-sys` (MIT OR
Apache-2.0) on Windows.

## GPU upscalers

`unity/FFXUnity/Assets/FFXU/Runtime/Look/Upscale/` integrates three MIT-licensed
GPU upscalers (each keeping its copyright and permission notice in its shader
and config source files):

- **AMD FidelityFX Super Resolution 1 (FSR 1, v1.20210629)** — EASU and RCAS via
  `ffx_a.hlsl` and `ffx_fsr1.hlsl` bundled in Unity's `com.unity.render-pipelines.core`,
  copyright (c) 2021 Advanced Micro Devices, Inc., MIT License.
- **AMD FidelityFX SDK v2.4.0 (FSR 3 Optical Flow v5 and Frame Interpolation)** —
  `unity/FFXUnity/Assets/FFXU/Runtime/Look/FrameGen/Resources/FfxuFsr3OpticalFlow.compute`
  and `FfxuFsr3Interpolate.compute` ported from `Kits/FidelityFX/framegeneration/fsr3/include/gpu/`
  ([GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK)),
  copyright (C) 2026 Advanced Micro Devices, Inc., MIT License.
- **NVIDIA Image Scaling SDK (NIS, v1.0.3)** — `FfxuUpscaleNis.compute` and
  `NisConfig.cs` ported from `NIS_Scaler.h` and `NIS_Config.h`
  ([NVIDIAGameWorks/NVIDIAImageScaling](https://github.com/NVIDIAGameWorks/NVIDIAImageScaling)),
  copyright (c) 2022 NVIDIA CORPORATION & AFFILIATES, MIT License.
- **Anime4K (v3.2)** — `FfxuUpscaleAnime4k.shader` ported from
  `Anime4K_Upscale_CNN_x2_S.glsl` and `Anime4K_Upscale_CNN_x2_M.glsl`
  ([bloc97/Anime4K](https://github.com/bloc97/Anime4K)),
  copyright (c) 2019-2021 bloc97, MIT License.

## Ambient occlusion

`StableSSAO.shader` includes Unity's `SSAO.hlsl` and `Random.hlsl` and uses
passes from `ScreenSpaceAmbientOcclusion.shader` in the Universal and Core
Render Pipeline packages, copyright © 2020 Unity Technologies ApS,
[Unity Companion License](https://unity.com/legal/licenses/unity-companion-license).
The package sources are not bundled in this repository.

## Anti-aliasing

`unity/FFXUnity/Assets/FFXU/Runtime/Look/AntiAliasing/` integrates two
permissively licensed post-process anti-aliasing shaders shipped in Unity's
`com.unity.render-pipelines.universal` package (included directly via
`#include`, with no GPL/LGPL code):

- **NVIDIA FXAA 3.11** — `FfxuFxaa.shader` includes `FXAA3_11.hlsl`,
  authored by Timothy Lottes, copyright (c) 2014-2015 NVIDIA CORPORATION,
  BSD 3-Clause License.
- **SMAA (Enhanced Subpixel Morphological Antialiasing)** — `FfxuSmaa.shader`
  includes `SubpixelMorphologicalAntialiasing.hlsl` and reads URP's precomputed
  `AreaTex` / `SearchTex` lookup tables, copyright (c) 2013 Jorge Jimenez,
  Jose I. Echevarria, Belen Masia, Fernando Navarro, and Diego Gutierrez,
  MIT License. The lookup tables are not copied into this repository: at run
  time they are read from URP's `PostProcessData` asset, which the project's
  renderer (`PC_Renderer.asset`) references, so they ship with the player.

FXAA 3.11's licence (compiled into the shipped FXAA shader):

> Copyright (c) 2014-2015, NVIDIA CORPORATION. All rights reserved.
>
> Redistribution and use in source and binary forms, with or without
> modification, are permitted provided that the following conditions are met:
>
> - Redistributions of source code must retain the above copyright notice,
>   this list of conditions and the following disclaimer.
> - Redistributions in binary form must reproduce the above copyright notice,
>   this list of conditions and the following disclaimer in the documentation
>   and/or other materials provided with the distribution.
> - Neither the name of NVIDIA CORPORATION nor the names of its contributors
>   may be used to endorse or promote products derived from this software
>   without specific prior written permission.
>
> THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS ``AS IS'' AND ANY EXPRESS
> OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
> OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO
> EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT,
> INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
> BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
> DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY
> OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
> NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE,
> EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Lua mods (MoonSharp)

`unity/FFXUnity/Assets/Plugins/MoonSharp/` vendors the interpreter of
[MoonSharp](https://github.com/moonsharp-devs/moonsharp) 2.0.0.0 (tag
`v2.0.0.0`, `src/MoonSharp.Interpreter`), the Lua engine that runs FFXU's Lua
mods (lane B62, `docs/modding.md`). Copyright (c) 2014-2016 Marco Mastropaolo;
parts of its string library come from KopiLua, copyright (c) 2012 LoDC. BSD
3-Clause License (full text below, also in `Plugins/MoonSharp/LICENSE.txt`).
Only the interpreter is vendored (no debugger, REPL or icon). FFXU's four small
changes, each marked `FFXU patch (lane B62)` (the fourth `(lane B599)`) in the source:

1. `Platforms/PlatformAutoDetector.cs`: Unity 6 is detected as Unity
   (`UNITY_5_3_OR_NEWER`), and the default script loader refuses files (mods load
   scripts only through FFXU's sandboxed `require`).
2. `Script.cs`: a debugger without the byte-code capability is not sent the byte
   code as text on each load (FFXU's per-call time budget is a debugger hook).
3. `ScriptOptions.cs`, `Script.cs`, `Errors/ScriptRuntimeException.cs`,
   `CoreLib/ErrorHandlingModule.cs`, `CoreLib/CoroutineModule.cs`,
   `Execution/VM/Processor/Processor.cs`,
   `Execution/VM/Processor/Processor_InstructionLoop.cs`,
   `Interop/LuaStateInterop/LuaBase.cs`, `CoreLib/StringLib/KopiLua_StrLib.cs`:
   optional `MaxStringLength` cap (for `..`, `string.gsub` and `string.format`),
   `NativeStepCheck` hook inside pattern-matching loops and large `..`/`LuaLBuffer`
   writes, `MaxCallDepth` cap on CLR-to-Lua re-entry, and `Uncatchable`
   propagation past `pcall`/`xpcall`/`coroutine.resume` (including stopping nested
   `xpcall` message decoration at the catching frame) so a mod cannot bypass its
   memory, UI or time budget or overflow the CLR stack.
4. `DataTypes/DynValue.cs`: `SetNumber`, a number the host keeps in a table is
   changed in place instead of allocated again; `rawget` and `next` give copies.

MoonSharp's licence (compiled into the shipped player):

```
Copyright (c) 2014-2016, Marco Mastropaolo
All rights reserved.

Parts of the string library are based on the KopiLua project (https://github.com/NLua/KopiLua)
Copyright (c) 2012 LoDC

Visual Studio Code debugger code is based on code from Microsoft vscode-mono-debug project (https://github.com/Microsoft/vscode-mono-debug).
Copyright (c) Microsoft Corporation - released under MIT license.

Remote Debugger icons are from the Eclipse project (https://www.eclipse.org/).
Copyright of The Eclipse Foundation

The MoonSharp icon is (c) Isaac, 2014-2015

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of the {organization} nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Release launcher crates

The single-file release launcher (`native/ffxu-launcher/`, lane B574) links the
Rust crates [ruzstd](https://github.com/KillingSpark/zstd-rs) 0.7.3 (zstd
decoding; MIT, copyright (c) 2019 Moritz Borcherding),
[sha2](https://github.com/RustCrypto/hashes) 0.10.8 and its RustCrypto
dependencies (MIT OR Apache-2.0), libc (Linux) and windows-sys (Windows; MIT OR
Apache-2.0, copyright (c) Microsoft Corporation). FFXU uses each under MIT. The
crate list, every copyright line and the MIT text are in
[native/ffxu-launcher/THIRD-PARTY-NOTICES.md](native/ffxu-launcher/THIRD-PARTY-NOTICES.md),
which every release package carries as `licenses/launcher/THIRD-PARTY-NOTICES.md`.
