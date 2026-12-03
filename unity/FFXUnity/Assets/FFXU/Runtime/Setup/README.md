# First-run setup

Launch FFX Unity without options. It looks for the Steam copy in command-line, environment,
remembered, and Steam order. It reads Steam's installation records and never modifies them.
It checks the archive and executable and estimates cache space. If the path isn't usable,
paste a path or use the browser. The required files are `FFX.exe` and `data/FFX_Data.vbf`;
select the folder that Steam opens via **Properties → Installed Files → Browse**.

On-demand import is the default. The full import prepares canonical maps, layers and
characters; the displayed 9.7 GiB / 4½ min measurement includes previews and is an upper
estimate for this selection. Steam saves, where found, are copied only on request and do
not replace existing FFX Unity saves. Setup remembers the folder and language in
`setup.json` under the FFXU data directory. Importer format checks replace stale cache entries
as requested. Switching installs while playing saves the new folder for the next launch.

For testing use `--selftest-firstrun` or `--selftest-firstrun=bad --game-dir=DIR` in a
private GUI sandbox. Use `--selftest-firstrun=missing-runtime` with a fixture missing
`msvcr110.dll`, or `--selftest-firstrun=boot-error` with a valid fixture to simulate
the folder disappearing after validation. Pass `--data-dir` under `.scratch` and pass `FFX_NO_STEAM=1`, `FFXU_DATA_DIR`, `FFXU_STEAM_ROOT` and
`FFXU_STEAM_SAVES_DIR` explicitly via the sandbox's `--env` flags. The fake app manifest
can point at a symlink or a tree of read-only symlinks to the local copy (the embedded game
may read loose files beyond the two required by discovery). Never use the owner's save folder.
