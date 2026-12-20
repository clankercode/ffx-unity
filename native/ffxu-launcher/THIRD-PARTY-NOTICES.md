# Launcher third-party notices

The single-file launcher (`FFXUnity-<version>-linux-x64`, `FFXUnity-<version>-windows-x64.exe`) is FFXU's own code
(MIT OR Apache-2.0, like the rest of `native/`). It is built with these Rust crates, each offered under the MIT licence
(several also under Apache-2.0; FFXU uses them under MIT). Their copyright lines, then the MIT licence text that
applies to each:

| Crate | Version | Used for | Copyright |
| --- | --- | --- | --- |
| Rust standard library (`std`, `core`, `alloc`) | toolchain | everything | The Rust Project Developers |
| ruzstd | 0.7.3 | reading the zstd-compressed player | (c) 2019 Moritz Borcherding |
| sha2 | 0.10.8 | checking the player's SHA-256 | (c) 2006-2009 Graydon Hoare, (c) 2009-2013 Mozilla Foundation, (c) 2016 Artyom Pavlov |
| digest | 0.10.7 | (sha2) | (c) 2017 Artyom Pavlov |
| block-buffer | 0.10.4 | (sha2) | (c) 2018-2019 The RustCrypto Project Developers |
| crypto-common | 0.1.7 | (sha2) | (c) 2021 RustCrypto Developers |
| cpufeatures | 0.2.17 | (sha2) | (c) 2020-2025 The RustCrypto Project Developers |
| generic-array | 0.14.7 | (sha2) | (c) 2015 Bartłomiej Kamiński |
| typenum | 1.20.1 | (sha2) | (c) 2014 Paho Lurie-Gregg |
| cfg-if | 1.0.5 | (sha2) | (c) 2014 Alex Crichton |
| libc | 0.2.191 | (Linux only) | The Rust Project Developers |
| windows-sys | 0.59.0 | the progress window and error box (Windows only) | (c) Microsoft Corporation |
| windows-targets, windows_x86_64_msvc | 0.52.6 | (windows-sys) | (c) Microsoft Corporation |

No GPL or LGPL code is in the launcher. The packer (`ffxu-pack`, never shipped) calls the `zstd` command-line tool
at package time; nothing of it is in the package.

## MIT licence

```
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
```
