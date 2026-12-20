FFX Unity {VER}
================

What this is
------------
FFX Unity (FFXU) is a fan-made engine port: it runs FINAL FANTASY X from
your own copy of FINAL FANTASY X/X-2 HD Remaster, inside a new Unity front
end with its own menus, effects and settings. It is not made, endorsed or
supported by Square Enix.

This download contains no game files. You need your own copy of
FINAL FANTASY X/X-2 HD Remaster from Steam, installed. FFXU only reads
the game folder; it never changes it.

Running it
----------
Windows: run FFXUnity-{VER}-windows-x64.exe.
Linux (desktop or Steam Deck desktop mode): make the file executable
(chmod +x FFXUnity-{VER}-linux-x64) and run it.

The first start unpacks the program into a cache folder (below), which
takes a few seconds and shows a small progress window; later starts go
straight in. On the first run FFXU looks for the game in your Steam
libraries and asks you to pick the folder if it cannot find it.

Windows may warn that the program is from an unknown publisher (it is
not code-signed). Choose "More info", then "Run anyway".

The .zip files hold the same program as a plain folder, for anyone who
would rather unpack it themselves: unzip, then run FFXUnity.exe (Windows)
or FFXUnity.x86_64 (Linux) from inside the folder.

Where things live
-----------------
Saves, settings, mods and the log (Player.log):
  Windows: %USERPROFILE%\AppData\LocalLow\ffx-unity\FFX Unity\
  Linux:   ~/.config/unity3d/ffx-unity/FFX Unity/
  (saves are in its documents/ folder)

The unpacked program (a cache; safe to delete at any time):
  Windows: %LOCALAPPDATA%\FFXUnity\
  Linux:   ~/.cache/ffxunity/   (or $XDG_CACHE_HOME/ffxunity/)
  It keeps the newest two versions and removes older ones itself.

Nothing is written beside the downloaded file.

Uninstalling
------------
Delete the downloaded file and the cache folder above. To remove your
saves and settings too, delete the saves-and-settings folder above.

Checking the download
---------------------
SHA256SUMS lists the SHA-256 of each file:
  Linux:   sha256sum -c SHA256SUMS
  Windows: certutil -hashfile <file> SHA256

Licences
--------
FFXU's own code and docs are under the Unlicense (LICENSE) or CC0 1.0
(LICENSE-CC0), whichever you prefer. Code ported from gd-ffx and
ffx-rust keeps its MIT OR Apache-2.0 licence, and bundled fonts and
libraries keep theirs: see THIRD-PARTY-NOTICES.md and the licenses/
folder inside the program.
FINAL FANTASY is a registered trademark of Square Enix Holdings Co., Ltd.
