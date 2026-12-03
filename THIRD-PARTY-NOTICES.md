# Third-party notices

The native platform, game bridge, snapshot/state adapters and related code are
ported from [gd-ffx](https://github.com/yutamago/gd-ffx), available under either
the [MIT](upstream/gd-ffx/LICENSE-MIT) or [Apache-2.0](upstream/gd-ffx/LICENSE-APACHE)
license. The game core links to [ffx-rust](https://github.com/yutamago/ffx-rust),
also available under either the [MIT](upstream/ffx-rust/LICENSE-MIT) or
[Apache-2.0](upstream/ffx-rust/LICENSE-APACHE) license.

The classic importer (`native/ffx-import`), game-state C# generator
(`native/ffx-state-cs`), `StateReader.cs`, and the native classic, encounter,
effect-owner, Esc, Flash and media modules are derived from gd-ffx,
commit `dc64581`. Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.).
They are dual-licensed MIT OR Apache-2.0; full texts are in both crates.

The Unity `FfxGame`, `GameHost`, `GameStateView` and boot settings ports
are derived from gd-ffx at the same revision and under the same licenses.
The DirectInput key table follows ffx-rust at `0bdfabe4` (MIT OR Apache-2.0).

The Unity classic world (including materials, shaders, content loading, posing,
and Besaid checks) is likewise derived from gd-ffx at `dc64581`, MIT OR
Apache-2.0. Runtime glTF loading uses [Unity glTFast](https://docs.unity3d.com/Packages/com.unity.cloud.gltfast@6.21/manual/index.html)
6.21.0, copyright Unity Technologies and the glTFast authors, Apache-2.0.
Dynamic glTF extras use [Json.NET](https://www.newtonsoft.com/json) (MIT),
from Unity’s `com.unity.nuget.newtonsoft-json` package.

Neither the original game nor its assets are distributed with this project.
