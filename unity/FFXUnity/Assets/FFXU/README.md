# FFXU Unity assets

| Folder | Assembly / purpose | Owning lane or area |
| --- | --- | --- |
| `Api` | `FFXU.Api`: game-state data and generated bindings | Game-state bindings |
| `Gd` | `FFXU.Gd`: Godot-style math used by ported code | Math compatibility |
| `Interop` | `FFXU.Interop`: managed native-library bindings | Native interop |
| `Runtime` | `FFXU.Runtime`: views, host and UI; placeholder boot and FPS display | Runtime/feature lanes (placeholder: Unity scaffold) |
| `Editor` | `FFXU.Editor`: editor-only project tools and build checks | Unity scaffold / editor tooling |
| `Plugins` | Local per-platform native core binaries | Native core (folder layout: Unity scaffold) |
| `Tests/EditMode`, `Tests/PlayMode` | `FFXU.Tests.EditMode`, `FFXU.Tests.PlayMode` | The lane that owns the feature under test |
| `Settings` | URP pipeline, renderer, volume and boot material assets | Unity scaffold |

The namespace root is `FFXU`. Assembly references are explicit; Unity engine modules are provided implicitly by Unity (`Api` and `Gd` need only CoreModule APIs). The scene entry point is `../Scenes/Boot.unity`. See `docs/building.md` at the repository root for build, test and native plug-in instructions.
