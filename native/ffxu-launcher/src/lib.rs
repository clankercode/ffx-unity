//! FFXU one-file launcher (lane B574): the package format, packing, and the extract-once cache.
//!
//! A package is `[launcher program][payload][meta][trailer]`:
//! - payload: one zstd frame holding a small archive of the player folder (format below);
//! - meta: `<label>\0<player program, relative, '/'-separated>` (UTF-8);
//! - trailer (72 bytes): `FFXUPKG1`, format u32, meta length u32, payload offset u64, payload length u64,
//!   SHA-256 of the payload (32 bytes), `FFXUEND1`. Numbers are little-endian.
//!
//! Archive (inside the zstd frame): `FFXUARC1`, total file bytes u64, entry count u64, then entries
//! `kind u8 (1 dir, 2 file), mode u32, path length u16, path, [size u64, data]`, then kind 0.
//!
//! The cache folder holds one folder per build id (`<label>-<first 12 hex of the payload hash>`). A folder is
//! complete only when its marker file (written last, holding the full payload hash) matches; extraction goes
//! to a `.tmp-` folder that is renamed into place, under a lock file, so a killed extract leaves only a
//! `.tmp-` folder that the next run deletes.

use std::fs::{self, File};
use std::io::{self, BufReader, BufWriter, Read, Seek, SeekFrom, Write};
use std::path::{Path, PathBuf};

use sha2::{Digest, Sha256};

pub const TRAILER_MAGIC: &[u8; 8] = b"FFXUPKG1";
pub const TRAILER_END: &[u8; 8] = b"FFXUEND1";
pub const TRAILER_LEN: u64 = 72;
pub const FORMAT_VERSION: u32 = 1;
pub const ARCHIVE_MAGIC: &[u8; 8] = b"FFXUARC1";
/// Written last into a finished build folder; holds the payload's SHA-256 in hex.
pub const MARKER: &str = ".ffxu-complete";
const LOCK: &str = ".lock";
const TMP_PREFIX: &str = ".tmp-";
const META_MAX: u32 = 4096;
const KIND_END: u8 = 0;
const KIND_DIR: u8 = 1;
const KIND_FILE: u8 = 2;

/// Every failure carries a message meant for the player (it ends up in a message box or on stderr).
#[derive(Debug)]
pub struct Error(pub String);

impl std::fmt::Display for Error {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for Error {}

pub type Result<T> = std::result::Result<T, Error>;

fn io_err(what: impl std::fmt::Display, e: io::Error) -> Error {
    Error(format!("{what}: {e}"))
}

const DAMAGED: &str = "The FFX Unity package is damaged or incomplete";

fn damaged(detail: impl std::fmt::Display) -> Error {
    Error(format!("{DAMAGED} ({detail}). Download it again."))
}

pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

/// Where the payload sits in a package and what it is.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Payload {
    pub offset: u64,
    pub len: u64,
    pub sha256: [u8; 32],
    pub label: String,
    pub exe: String,
}

impl Payload {
    pub fn hash_hex(&self) -> String {
        hex(&self.sha256)
    }

    /// Folder name in the cache: the label (letters, digits, `.`, `-`, `_` only) and 12 hex digits of the hash.
    pub fn build_id(&self) -> String {
        let label: String = self
            .label
            .chars()
            .map(|c| if c.is_ascii_alphanumeric() || matches!(c, '.' | '-' | '_') { c } else { '_' })
            .take(48)
            .collect();
        let label = if label.is_empty() || label.starts_with('.') { format!("b{label}") } else { label };
        format!("{label}-{}", &self.hash_hex()[..12])
    }
}

/// Reads the trailer and meta at the end of `file`. A file without a trailer (a bare launcher, or a package
/// cut short by a download) is refused with a clear message.
pub fn find_payload(file: &mut File) -> Result<Payload> {
    let file_len = file.metadata().map_err(|e| io_err("Could not read the package", e))?.len();
    if file_len < TRAILER_LEN {
        return Err(damaged("no package trailer"));
    }
    let mut t = [0u8; TRAILER_LEN as usize];
    file.seek(SeekFrom::Start(file_len - TRAILER_LEN))
        .and_then(|_| file.read_exact(&mut t))
        .map_err(|e| io_err("Could not read the package", e))?;
    if &t[0..8] != TRAILER_MAGIC || &t[64..72] != TRAILER_END {
        return Err(damaged("no package trailer"));
    }
    let u32_at = |i: usize| u32::from_le_bytes(t[i..i + 4].try_into().unwrap());
    let u64_at = |i: usize| u64::from_le_bytes(t[i..i + 8].try_into().unwrap());
    let version = u32_at(8);
    if version != FORMAT_VERSION {
        return Err(Error(format!(
            "This FFX Unity package uses format {version}; this launcher reads format {FORMAT_VERSION}."
        )));
    }
    let meta_len = u32_at(12);
    let (offset, len) = (u64_at(16), u64_at(24));
    let sha256: [u8; 32] = t[32..64].try_into().unwrap();
    let end = offset
        .checked_add(len)
        .and_then(|v| v.checked_add(meta_len as u64))
        .and_then(|v| v.checked_add(TRAILER_LEN));
    if meta_len > META_MAX || end != Some(file_len) {
        return Err(damaged("sizes in the trailer do not match the file"));
    }
    let mut meta = vec![0u8; meta_len as usize];
    file.seek(SeekFrom::Start(offset + len))
        .and_then(|_| file.read_exact(&mut meta))
        .map_err(|e| io_err("Could not read the package", e))?;
    let meta = String::from_utf8(meta).map_err(|_| damaged("meta is not text"))?;
    let (label, exe) = meta.split_once('\0').ok_or_else(|| damaged("meta has no program name"))?;
    safe_rel(exe)?;
    Ok(Payload { offset, len, sha256, label: label.to_string(), exe: exe.to_string() })
}

/// A relative '/'-separated path that cannot leave its folder.
pub fn safe_rel(p: &str) -> Result<PathBuf> {
    let bad = p.is_empty()
        || p.len() > 1024
        || p.starts_with('/')
        || p.contains(['\\', ':', '\0'])
        || p.split('/').any(|c| c.is_empty() || c == "." || c == "..");
    if bad {
        return Err(damaged(format!("unsafe path {p:?}")));
    }
    Ok(p.split('/').collect())
}

// ---------------------------------------------------------------- packing

#[derive(Clone, Debug)]
pub struct Entry {
    pub rel: String,
    pub dir: bool,
    pub mode: u32,
    pub size: u64,
    pub src: PathBuf,
}

/// Every folder and file under `root`, folders before their contents, names sorted. Symbolic links are
/// refused (a player folder has none, and following one could pack something outside it).
pub fn scan_dir(root: &Path) -> Result<Vec<Entry>> {
    fn walk(root: &Path, rel: &str, out: &mut Vec<Entry>) -> Result<()> {
        let dir = if rel.is_empty() { root.to_path_buf() } else { root.join(rel) };
        let mut names: Vec<_> = fs::read_dir(&dir)
            .map_err(|e| io_err(format!("read {}", dir.display()), e))?
            .collect::<io::Result<Vec<_>>>()
            .map_err(|e| io_err(format!("read {}", dir.display()), e))?;
        names.sort_by_key(|e| e.file_name());
        for e in names {
            let name = e.file_name().into_string().map_err(|n| Error(format!("name is not UTF-8: {n:?}")))?;
            let rel = if rel.is_empty() { name } else { format!("{rel}/{name}") };
            safe_rel(&rel)?;
            let path = e.path();
            let md = fs::symlink_metadata(&path).map_err(|e| io_err(format!("stat {}", path.display()), e))?;
            let mode = file_mode(&md);
            if md.file_type().is_symlink() {
                return Err(Error(format!("symbolic link in the player folder: {}", path.display())));
            } else if md.is_dir() {
                out.push(Entry { rel: rel.clone(), dir: true, mode, size: 0, src: path });
                walk(root, &rel, out)?;
            } else if md.is_file() {
                out.push(Entry { rel, dir: false, mode, size: md.len(), src: path });
            } else {
                return Err(Error(format!("not a file or folder: {}", path.display())));
            }
        }
        Ok(())
    }
    let mut out = Vec::new();
    walk(root, "", &mut out)?;
    Ok(out)
}

#[cfg(unix)]
fn file_mode(md: &fs::Metadata) -> u32 {
    use std::os::unix::fs::PermissionsExt;
    md.permissions().mode() & 0o777
}

#[cfg(not(unix))]
fn file_mode(md: &fs::Metadata) -> u32 {
    if md.is_dir() { 0o755 } else { 0o644 }
}

/// Writes the archive stream for `entries` (sizes are checked again while copying).
pub fn write_archive<W: Write>(entries: &[Entry], mut w: W) -> Result<W> {
    let werr = |e| io_err("write the archive", e);
    let total: u64 = entries.iter().map(|e| e.size).sum();
    w.write_all(ARCHIVE_MAGIC).map_err(werr)?;
    w.write_all(&total.to_le_bytes()).map_err(werr)?;
    w.write_all(&(entries.len() as u64).to_le_bytes()).map_err(werr)?;
    for e in entries {
        w.write_all(&[if e.dir { KIND_DIR } else { KIND_FILE }]).map_err(werr)?;
        w.write_all(&e.mode.to_le_bytes()).map_err(werr)?;
        let rel = e.rel.as_bytes();
        w.write_all(&(rel.len() as u16).to_le_bytes()).map_err(werr)?;
        w.write_all(rel).map_err(werr)?;
        if !e.dir {
            w.write_all(&e.size.to_le_bytes()).map_err(werr)?;
            let f = File::open(&e.src).map_err(|x| io_err(format!("open {}", e.src.display()), x))?;
            let n = io::copy(&mut f.take(e.size), &mut w).map_err(werr)?;
            if n != e.size {
                return Err(Error(format!("{} changed size while packing", e.src.display())));
            }
        }
    }
    w.write_all(&[KIND_END]).map_err(werr)?;
    Ok(w)
}

/// A zstd frame made of raw (stored) blocks: valid zstd with no compression. Used by tests and by
/// `ffxu-pack --store`, so packing works without the zstd tool.
pub struct StoredZstd<W: Write> {
    inner: W,
    buf: Vec<u8>,
    started: bool,
}

const RAW_BLOCK: usize = 128 * 1024;

impl<W: Write> StoredZstd<W> {
    pub fn new(inner: W) -> Self {
        StoredZstd { inner, buf: Vec::with_capacity(RAW_BLOCK), started: false }
    }

    fn header(&mut self) -> io::Result<()> {
        if !self.started {
            self.started = true;
            // magic, frame header descriptor 0 (no content size, no checksum), window 2^17.
            self.inner.write_all(&[0x28, 0xB5, 0x2F, 0xFD, 0x00, (17 - 10) << 3])?;
        }
        Ok(())
    }

    fn block(&mut self, last: bool) -> io::Result<()> {
        self.header()?;
        let h = (self.buf.len() as u32) << 3 | last as u32; // block type 0 = raw
        self.inner.write_all(&h.to_le_bytes()[..3])?;
        self.inner.write_all(&self.buf)?;
        self.buf.clear();
        Ok(())
    }

    pub fn finish(mut self) -> io::Result<W> {
        self.block(true)?;
        self.inner.flush()?;
        Ok(self.inner)
    }
}

impl<W: Write> Write for StoredZstd<W> {
    fn write(&mut self, data: &[u8]) -> io::Result<usize> {
        if self.buf.len() == RAW_BLOCK {
            self.block(false)?;
        }
        let n = data.len().min(RAW_BLOCK - self.buf.len());
        self.buf.extend_from_slice(&data[..n]);
        Ok(n)
    }

    fn flush(&mut self) -> io::Result<()> {
        Ok(())
    }
}

/// Counts and hashes everything written through it.
struct HashWriter<W: Write> {
    inner: W,
    hasher: Sha256,
    len: u64,
}

impl<W: Write> Write for HashWriter<W> {
    fn write(&mut self, data: &[u8]) -> io::Result<usize> {
        let n = self.inner.write(data)?;
        self.hasher.update(&data[..n]);
        self.len += n as u64;
        Ok(n)
    }

    fn flush(&mut self) -> io::Result<()> {
        self.inner.flush()
    }
}

pub enum Compressor {
    /// Stored blocks (no compression).
    Store,
    /// The `zstd` command-line tool: one frame, window 2^26 (the decoder caps windows at 100 MiB).
    ZstdCli { level: u32, threads: u32 },
}

#[derive(Debug)]
pub struct PackStats {
    pub files: usize,
    pub dirs: usize,
    pub raw_bytes: u64,
    pub payload: Payload,
    pub package_len: u64,
}

/// Writes `out` = `launcher` + the packed `dir` + meta + trailer.
pub fn pack(launcher: &Path, dir: &Path, exe_rel: &str, label: &str, out: &Path, comp: &Compressor) -> Result<PackStats> {
    safe_rel(exe_rel)?;
    if label.contains('\0') || label.len() > 200 {
        return Err(Error("label must be short text".into()));
    }
    let entries = scan_dir(dir)?;
    if !entries.iter().any(|e| !e.dir && e.rel == exe_rel) {
        return Err(Error(format!("{exe_rel} is not a file in {}", dir.display())));
    }
    fs::copy(launcher, out).map_err(|e| io_err(format!("copy {} to {}", launcher.display(), out.display()), e))?;
    let mut file = fs::OpenOptions::new().append(true).open(out).map_err(|e| io_err("open the package", e))?;
    let offset = file.metadata().map_err(|e| io_err("stat the package", e))?.len();
    let (hasher, len) = {
        let hw = HashWriter { inner: BufWriter::new(&mut file), hasher: Sha256::new(), len: 0 };
        let hw = match comp {
            Compressor::Store => {
                let z = write_archive(&entries, BufWriter::with_capacity(1 << 20, StoredZstd::new(hw)))?;
                z.into_inner()
                    .map_err(|e| io_err("write the package", e.into_error()))?
                    .finish()
                    .map_err(|e| io_err("write the package", e))?
            }
            Compressor::ZstdCli { level, threads } => zstd_cli(&entries, *level, *threads, hw)?,
        };
        let HashWriter { inner, hasher, len } = hw;
        inner.into_inner().map_err(|e| io_err("write the package", e.into_error()))?;
        (hasher, len)
    };
    let sha256: [u8; 32] = hasher.finalize().into();
    let meta = format!("{label}\0{exe_rel}");
    let mut t = Vec::with_capacity(TRAILER_LEN as usize);
    t.extend_from_slice(TRAILER_MAGIC);
    t.extend_from_slice(&FORMAT_VERSION.to_le_bytes());
    t.extend_from_slice(&(meta.len() as u32).to_le_bytes());
    t.extend_from_slice(&offset.to_le_bytes());
    t.extend_from_slice(&len.to_le_bytes());
    t.extend_from_slice(&sha256);
    t.extend_from_slice(TRAILER_END);
    file.write_all(meta.as_bytes()).and_then(|_| file.write_all(&t)).map_err(|e| io_err("write the package", e))?;
    file.sync_all().map_err(|e| io_err("write the package", e))?;
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        fs::set_permissions(out, fs::Permissions::from_mode(0o755)).map_err(|e| io_err("chmod the package", e))?;
    }
    let package_len = file.metadata().map_err(|e| io_err("stat the package", e))?.len();
    Ok(PackStats {
        files: entries.iter().filter(|e| !e.dir).count(),
        dirs: entries.iter().filter(|e| e.dir).count(),
        raw_bytes: entries.iter().map(|e| e.size).sum(),
        payload: Payload { offset, len, sha256, label: label.into(), exe: exe_rel.into() },
        package_len,
    })
}

fn zstd_cli<W: Write>(entries: &[Entry], level: u32, threads: u32, mut sink: W) -> Result<W> {
    use std::process::{Command, Stdio};
    let mut child = Command::new("zstd")
        .args([format!("-{level}"), "--long=26".into(), format!("-T{threads}"), "-q".into(), "-c".into()])
        .args(if level > 19 { vec!["--ultra"] } else { vec![] })
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .spawn()
        .map_err(|e| io_err("run zstd (install it, or pack with --store)", e))?;
    let stdin = child.stdin.take().unwrap();
    let mut stdout = child.stdout.take().unwrap();
    let entries = entries.to_vec();
    let writer = std::thread::spawn(move || write_archive(&entries, BufWriter::with_capacity(1 << 20, stdin)).map(drop));
    let copied = io::copy(&mut stdout, &mut sink).map_err(|e| io_err("read zstd output", e));
    let wrote = writer.join().map_err(|_| Error("archive writer panicked".into()))?;
    let status = child.wait().map_err(|e| io_err("wait for zstd", e))?;
    wrote?;
    copied?;
    if !status.success() {
        return Err(Error(format!("zstd failed: {status}")));
    }
    Ok(sink)
}

// ---------------------------------------------------------------- extracting

/// Reads at most `remaining` bytes and hashes them.
struct HashReader<R: Read> {
    inner: R,
    hasher: Sha256,
    remaining: u64,
}

impl<R: Read> Read for HashReader<R> {
    fn read(&mut self, buf: &mut [u8]) -> io::Result<usize> {
        let max = buf.len().min(self.remaining.min(usize::MAX as u64) as usize);
        if max == 0 {
            return Ok(0);
        }
        let n = self.inner.read(&mut buf[..max])?;
        if n == 0 {
            return Err(io::Error::new(io::ErrorKind::UnexpectedEof, "payload ends early"));
        }
        self.hasher.update(&buf[..n]);
        self.remaining -= n as u64;
        Ok(n)
    }
}

fn read_u8(r: &mut impl Read) -> Result<u8> {
    let mut b = [0u8; 1];
    r.read_exact(&mut b).map_err(|e| damaged(format!("archive cut short: {e}")))?;
    Ok(b[0])
}

fn read_n<const N: usize>(r: &mut impl Read) -> Result<[u8; N]> {
    let mut b = [0u8; N];
    r.read_exact(&mut b).map_err(|e| damaged(format!("archive cut short: {e}")))?;
    Ok(b)
}

/// Unpacks an archive stream into `dest` (which must exist and be empty), returning (files, file bytes).
/// `progress(done, total)` gets file bytes written so far.
pub fn extract_archive(r: &mut impl Read, dest: &Path, progress: &mut dyn FnMut(u64, u64)) -> Result<(usize, u64)> {
    if &read_n::<8>(r)? != ARCHIVE_MAGIC {
        return Err(damaged("not an FFXU archive"));
    }
    let total = u64::from_le_bytes(read_n(r)?);
    let count = u64::from_le_bytes(read_n(r)?);
    let mut done = 0u64;
    let mut seen = 0u64;
    let mut files = 0usize;
    let mut buf = vec![0u8; 1 << 20];
    loop {
        let kind = read_u8(r)?;
        if kind == KIND_END {
            break;
        }
        seen += 1;
        if seen > count {
            return Err(damaged("more entries than the header says"));
        }
        let mode = u32::from_le_bytes(read_n(r)?);
        let plen = u16::from_le_bytes(read_n(r)?) as usize;
        let mut p = vec![0u8; plen];
        r.read_exact(&mut p).map_err(|e| damaged(format!("archive cut short: {e}")))?;
        let rel = String::from_utf8(p).map_err(|_| damaged("path is not text"))?;
        let path = dest.join(safe_rel(&rel)?);
        match kind {
            KIND_DIR => fs::create_dir(&path).map_err(|e| io_err(format!("create {}", path.display()), e))?,
            KIND_FILE => {
                let size = u64::from_le_bytes(read_n(r)?);
                files += 1;
                if done.saturating_add(size) > total {
                    return Err(damaged("files larger than the header says"));
                }
                let f = fs::OpenOptions::new()
                    .write(true)
                    .create_new(true)
                    .open(&path)
                    .map_err(|e| io_err(format!("create {}", path.display()), e))?;
                let mut w = BufWriter::with_capacity(1 << 20, f);
                let mut left = size;
                while left > 0 {
                    let n = buf.len().min(left as usize);
                    r.read_exact(&mut buf[..n]).map_err(|e| damaged(format!("archive cut short: {e}")))?;
                    w.write_all(&buf[..n]).map_err(|e| io_err(format!("write {}", path.display()), e))?;
                    left -= n as u64;
                    done += n as u64;
                    progress(done, total);
                }
                let f = w.into_inner().map_err(|e| io_err(format!("write {}", path.display()), e.into_error()))?;
                f.sync_all().map_err(|e| io_err(format!("write {}", path.display()), e))?;
            }
            _ => return Err(damaged(format!("unknown entry kind {kind}"))),
        }
        set_mode(&path, mode)?;
    }
    if seen != count || done != total {
        return Err(damaged("fewer entries than the header says"));
    }
    Ok((files, done))
}

#[cfg(unix)]
fn set_mode(path: &Path, mode: u32) -> Result<()> {
    use std::os::unix::fs::PermissionsExt;
    // Owner always keeps read/write (and enter for folders), so the cache can be pruned later.
    let dir = path.is_dir();
    let mode = (mode & 0o755) | if dir { 0o700 } else { 0o600 };
    fs::set_permissions(path, fs::Permissions::from_mode(mode)).map_err(|e| io_err(format!("chmod {}", path.display()), e))
}

#[cfg(not(unix))]
fn set_mode(_: &Path, _: u32) -> Result<()> {
    Ok(())
}

/// Decompresses and unpacks the payload of `file` into `dest`, checking the payload hash before returning.
pub fn extract_payload(file: &File, p: &Payload, dest: &Path, progress: &mut dyn FnMut(u64, u64)) -> Result<(usize, u64)> {
    let mut f = file;
    f.seek(SeekFrom::Start(p.offset)).map_err(|e| io_err("read the package", e))?;
    let mut hr = HashReader { inner: BufReader::with_capacity(1 << 20, f), hasher: Sha256::new(), remaining: p.len };
    let result = {
        match ruzstd::streaming_decoder::StreamingDecoder::new(&mut hr) {
            Ok(mut dec) => extract_archive(&mut dec, dest, progress),
            Err(e) => Err(damaged(format!("zstd: {e}"))),
        }
    };
    // Hash whatever the decoder did not need, so the check covers the whole payload.
    io::copy(&mut hr, &mut io::sink()).map_err(|e| damaged(format!("read the payload: {e}")))?;
    let got: [u8; 32] = hr.hasher.finalize().into();
    if got != p.sha256 {
        return Err(damaged("checksum mismatch"));
    }
    result
}

fn marker_ok(dir: &Path, p: &Payload) -> bool {
    match fs::read_to_string(dir.join(MARKER)) {
        Ok(s) => s.trim() == p.hash_hex() && dir.join(safe_rel(&p.exe).unwrap_or_default()).is_file(),
        Err(_) => false,
    }
}

/// What `ensure_extracted` did.
#[derive(Debug, PartialEq, Eq)]
pub enum Outcome {
    /// The build folder was already complete.
    Reused,
    /// The payload was unpacked now (files, bytes).
    Extracted(usize, u64),
}

/// Makes sure `cache/<build id>/` holds the complete player of the package at `package`, and returns the
/// player's program path. Holds `cache/.lock` while it checks and unpacks, so two launches never unpack at
/// once; leftovers from a killed unpack (`.tmp-*`) are deleted under the same lock.
pub fn ensure_extracted(
    package: &Path,
    cache: &Path,
    keep: usize,
    progress: &mut dyn FnMut(u64, u64),
) -> Result<(PathBuf, Payload, Outcome)> {
    let mut file = File::open(package).map_err(|e| io_err(format!("open {}", package.display()), e))?;
    let p = find_payload(&mut file)?;
    let rel = safe_rel(&p.exe)?;
    fs::create_dir_all(cache).map_err(|e| io_err(format!("create {}", cache.display()), e))?;
    let lock_path = cache.join(LOCK);
    let lock = fs::OpenOptions::new()
        .create(true)
        .truncate(false)
        .write(true)
        .open(&lock_path)
        .map_err(|e| io_err(format!("open {}", lock_path.display()), e))?;
    lock.lock().map_err(|e| io_err(format!("lock {}", lock_path.display()), e))?;
    let id = p.build_id();
    let dir = cache.join(&id);
    let outcome = if marker_ok(&dir, &p) {
        Outcome::Reused
    } else {
        remove_leftovers(cache);
        if dir.exists() {
            // A folder without the right marker is not ours to trust (half deleted, or edited): unpack again.
            fs::remove_dir_all(&dir).map_err(|e| io_err(format!("remove the broken {}", dir.display()), e))?;
        }
        let tmp = cache.join(format!("{TMP_PREFIX}{id}-{}", std::process::id()));
        fs::create_dir(&tmp).map_err(|e| io_err(format!("create {}", tmp.display()), e))?;
        let r = extract_payload(&file, &p, &tmp, progress).and_then(|n| {
            write_marker(&tmp, &p)?;
            fs::rename(&tmp, &dir).map_err(|e| io_err(format!("rename {} to {}", tmp.display(), dir.display()), e))?;
            Ok(n)
        });
        match r {
            Ok((files, bytes)) => Outcome::Extracted(files, bytes),
            Err(e) => {
                let _ = fs::remove_dir_all(&tmp);
                return Err(e);
            }
        }
    };
    prune(cache, &id, keep);
    drop(lock);
    Ok((dir.join(rel), p, outcome))
}

fn write_marker(dir: &Path, p: &Payload) -> Result<()> {
    let path = dir.join(MARKER);
    let mut f = File::create(&path).map_err(|e| io_err(format!("create {}", path.display()), e))?;
    writeln!(f, "{}", p.hash_hex())
        .and_then(|_| f.sync_all())
        .map_err(|e| io_err(format!("write {}", path.display()), e))
}

fn remove_leftovers(cache: &Path) {
    let Ok(rd) = fs::read_dir(cache) else { return };
    for e in rd.flatten() {
        if e.file_name().to_string_lossy().starts_with(TMP_PREFIX) {
            let _ = fs::remove_dir_all(e.path());
        }
    }
}

/// Deletes complete build folders other than `current`, keeping the newest `keep` in all (current counts
/// as one). Only folders holding our marker are touched; errors (a folder in use on Windows) are ignored
/// and retried next launch.
pub fn prune(cache: &Path, current: &str, keep: usize) -> Vec<PathBuf> {
    let Ok(rd) = fs::read_dir(cache) else { return Vec::new() };
    let mut others: Vec<(std::time::SystemTime, PathBuf)> = rd
        .flatten()
        .filter(|e| {
            let n = e.file_name().to_string_lossy().into_owned();
            !n.starts_with('.') && n != current && e.path().is_dir()
        })
        .filter_map(|e| {
            let t = fs::metadata(e.path().join(MARKER)).and_then(|m| m.modified()).ok()?;
            Some((t, e.path()))
        })
        .collect();
    others.sort_by_key(|a| std::cmp::Reverse(a.0));
    let mut removed = Vec::new();
    for (_, path) in others.into_iter().skip(keep.saturating_sub(1)) {
        if fs::remove_dir_all(&path).is_ok() {
            removed.push(path);
        }
    }
    removed
}

/// `%LOCALAPPDATA%\FFXUnity` on Windows, `${XDG_CACHE_HOME:-~/.cache}/ffxunity` elsewhere;
/// `FFXU_LAUNCHER_CACHE` overrides both (tests).
pub fn cache_base() -> Result<PathBuf> {
    let env = |k: &str| std::env::var_os(k).filter(|v| !v.is_empty()).map(PathBuf::from);
    if let Some(p) = env("FFXU_LAUNCHER_CACHE") {
        return Ok(p);
    }
    if cfg!(windows) {
        return env("LOCALAPPDATA")
            .map(|p| p.join("FFXUnity"))
            .ok_or_else(|| Error("LOCALAPPDATA is not set, so there is nowhere to unpack the game.".into()));
    }
    if let Some(p) = env("XDG_CACHE_HOME").filter(|p| p.is_absolute()) {
        return Ok(p.join("ffxunity"));
    }
    env("HOME")
        .map(|h| h.join(".cache").join("ffxunity"))
        .ok_or_else(|| Error("HOME is not set, so there is nowhere to unpack the game.".into()))
}
