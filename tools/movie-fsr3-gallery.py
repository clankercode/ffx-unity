#!/usr/bin/env -S python3 -I
"""Assemble clips, midpoint stills, cost table, and choice-gallery for lane B119 (movie-fsr3).

Takes player-captured `--movie-clip` directories (JPEGs + `frames.csv` at 60 fps) for B89's
four excerpts, encodes synchronized 60000/1001 fps H.264 MP4 clips (standalone and side-by-side
vs 30 fps and vs B89 RIFE) with audio from the local classic movie cache, extracts matching
midpoint stills, renders the cost comparison table for both x-left (RX 5700 XT) and x-boss
(Radeon 8060S), and writes the choice-gallery at `~/served-html/ffxu/movie-fsr3/`.

Every media file stays local under `.scratch/` and `~/served-html/ffxu/movie-fsr3/` (never committed).
"""
from __future__ import annotations

import argparse
import csv
import json
import os
import shutil
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class Excerpt:
    slug: str
    movie: str
    start_s: float
    duration_s: float
    title: str
    desc: str
    inspect_source_frame: int
    inspect_note: str


EXCERPTS: tuple[Excerpt, ...] = (
    Excerpt(
        slug="fast_camera",
        movie="lva_us",
        start_s=1.0,
        duration_s=10.0,
        title="Fast camera motion (S.S. Liki sea flyby)",
        desc="10.0 s (00:01–00:11) from cached lva_us.webm: high-speed aerial sweep around hull, rigging, sail, and masts (1 hard cut at 5.64 s).",
        inspect_source_frame=128,
        inspect_note="Sail and mast sweeping past bow spray (~4.27 s)",
    ),
    Excerpt(
        slug="character_motion",
        movie="ikm_jp",
        start_s=0.0,
        duration_s=10.0,
        title="Character moving across the frame (Kimahri's Besaid leap)",
        desc="10.0 s (00:00–00:10) from cached ikm_jp.webm: Kimahri leaping from the cliff toward camera and landing beside Tidus (2 hard cuts at 5.28 s, 8.28 s).",
        inspect_source_frame=104,
        inspect_note="Kimahri landing across foreground as Tidus raises his arm (~3.47 s)",
    ),
    Excerpt(
        slug="shot_cuts",
        movie="iyu_us",
        start_s=15.0,
        duration_s=10.0,
        title="Cuts between shots (Besaid Temple stairs)",
        desc="10.0 s (00:15–00:25) from cached iyu_us.webm: five hard shot cuts in 10 s between wide hall, close-up faces, Yuna stumbling, Kimahri catching her, and English voice sync.",
        inspect_source_frame=24,
        inspect_note="First hard cut from wide temple hall to Yuna close-up (~0.83 s)",
    ),
    Excerpt(
        slug="particles_water",
        movie="lvd_us",
        start_s=21.5,
        duration_s=9.5,
        title="Fine detail & particles (Sin's deck deluge)",
        desc="9.5 s (00:21.5–00:31.0) from cached lvd_us.webm: dense roaring ocean spray over crew hands and crisp water droplets across Tidus's hair and wet railing (1 hard cut at 0.73 s).",
        inspect_source_frame=105,
        inspect_note="Crew hands raised against dense wall of sea spray (~3.50 s)",
    ),
)

EXCERPT_BY_SLUG = {e.slug: e for e in EXCERPTS}


def default_movies_dir() -> Path:
    env = os.environ.get("FFXU_MOVIES_CACHE")
    if env:
        return Path(env)
    return Path.home() / ".config/unity3d/ffx-unity/FFX Unity/classic/movies"


def default_b89_dir() -> Path:
    return Path.home() / "served-html/ffxu/movie-60fps"


def default_gallery_dir() -> Path:
    return Path.home() / "served-html/ffxu/movie-fsr3"


def find_choice_gallery_template() -> Path:
    for cand in (
        Path.home() / ".agents/skills/choice-gallery/assets/index.html",
        Path.home() / ".llm-general/skills/choice-gallery/assets/index.html",
    ):
        if cand.is_file():
            return cand
    raise FileNotFoundError("choice-gallery assets/index.html not found")


def run(cmd: list[str]) -> None:
    res = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    if res.returncode != 0:
        raise RuntimeError(f"command failed ({res.returncode}): {' '.join(cmd)}\n{res.stderr[-2000:]}")


def read_clip_meta(clip_dir: Path) -> tuple[bool, list[dict[str, str]]]:
    """Returns (needs_vflip, rows) from frames.csv.
    ImageConversion.EncodeNativeArrayToJPG writes right-side-up JPEGs from AsyncGPUReadback on Vulkan."""
    csv_path = clip_dir / "frames.csv"
    needs_vflip = False
    rows: list[dict[str, str]] = []
    with csv_path.open("r", encoding="utf-8") as f:
        _header_line = f.readline().strip()
        reader = csv.DictReader(f)
        for row in reader:
            if row.get("frame", "").isdigit():
                rows.append(row)
    return needs_vflip, rows


def encode_fsr3_clip(
    clip_dir: Path,
    movie_file: Path,
    ex: Excerpt,
    out_mp4: Path,
    out_mid_png: Path,
    force_vflip: bool | None = None,
) -> dict[str, object]:
    needs_vflip, rows = read_clip_meta(clip_dir)
    if force_vflip is not None:
        needs_vflip = force_vflip
    if not rows:
        raise RuntimeError(f"no frames found in {clip_dir}/frames.csv")

    vf_parts: list[str] = []
    if needs_vflip:
        vf_parts.append("vflip")
    vf_parts.append("scale=1280:720:flags=lanczos")
    vf_parts.append("format=yuv420p")
    vf = ",".join(vf_parts)

    cmd = [
        "ffmpeg", "-y", "-hide_banner", "-loglevel", "error",
        "-framerate", "60000/1001",
        "-i", str(clip_dir / "%04d.jpg"),
        "-ss", f"{ex.start_s:.6f}",
        "-t", f"{ex.duration_s:.6f}",
        "-i", str(movie_file),
        "-map", "0:v:0",
        "-map", "1:a:0?",
        "-vf", vf,
        "-r", "60000/1001",
        "-c:v", "libx264", "-preset", "medium", "-crf", "18",
        "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-b:a", "192k",
        "-shortest",
        "-movflags", "+faststart",
        str(out_mp4),
    ]
    run(cmd)

    # Extract midpoint PNG matching B89's inspect_source_frame (odd frame index = 2 * inspect_source_frame + 1)
    mid_idx = min(len(rows) - 1, ex.inspect_source_frame * 2 + 1)
    mid_jpg = clip_dir / f"{mid_idx:04d}.jpg"
    mid_vf = "vflip,scale=1280:720:flags=lanczos" if needs_vflip else "scale=1280:720:flags=lanczos"
    run([
        "ffmpeg", "-y", "-hide_banner", "-loglevel", "error",
        "-i", str(mid_jpg),
        "-vf", mid_vf,
        str(out_mid_png),
    ])

    cuts = sum(1 for r in rows if r.get("cut") == "1")
    gen = sum(1 for r in rows if r.get("generated") == "1")
    return {
        "frames": len(rows),
        "generated": gen,
        "cuts": cuts,
        "mid_idx": mid_idx,
        "size_mb": round(out_mp4.stat().st_size / (1024 * 1024), 2),
    }


def make_sbs_clip(left_mp4: Path, right_mp4: Path, left_label: str, right_label: str, out_mp4: Path) -> float:
    """Side-by-side 1920x540 (two 960x540 halves) at 60000/1001 fps with right clip's audio."""
    fc = (
        f"[0:v]scale=960:540:flags=lanczos,"
        f"drawbox=x=12:y=12:w=320:h=34:color=black@0.65:t=fill,"
        f"drawtext=text='{left_label}':x=22:y=20:fontsize=20:fontcolor=white[l];"
        f"[1:v]scale=960:540:flags=lanczos,"
        f"drawbox=x=12:y=12:w=360:h=34:color=black@0.65:t=fill,"
        f"drawtext=text='{right_label}':x=22:y=20:fontsize=20:fontcolor=white[r];"
        f"[l][r]hstack=inputs=2[v]"
    )
    run([
        "ffmpeg", "-y", "-hide_banner", "-loglevel", "error",
        "-i", str(left_mp4),
        "-i", str(right_mp4),
        "-filter_complex", fc,
        "-map", "[v]",
        "-map", "1:a:0?",
        "-r", "60000/1001",
        "-c:v", "libx264", "-preset", "medium", "-crf", "18",
        "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-b:a", "192k",
        "-shortest",
        "-movflags", "+faststart",
        str(out_mp4),
    ])
    return round(out_mp4.stat().st_size / (1024 * 1024), 2)


def write_atomic(path: Path, text: str) -> None:
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_text(text, encoding="utf-8")
    tmp.replace(path)


def build_cost_table_html(cost_data: dict) -> str:
    rows_html = []
    for r in cost_data.get("rows", []):
        rows_html.append(
            "<tr>"
            f"<td>{r['box']}</td>"
            f"<td>{r['method']}</td>"
            f"<td>{r['gpu_pass']}</td>"
            f"<td>{r['gpu_frame']}</td>"
            f"<td>{r['main_work']}</td>"
            f"<td>{r['render_thread']}</td>"
            f"<td>{r['pacing']}</td>"
            f"<td><strong>{r['fits_live']}</strong></td>"
            "</tr>"
        )
    notes = cost_data.get("notes", "")
    return f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>FSR 3 live vs RIFE offline cost table</title>
<style>
  :root {{ color-scheme: light dark; font-family: system-ui, -apple-system, sans-serif; }}
  body {{ margin: 0; padding: 12px 16px; font-size: 13.5px; line-height: 1.45; background: transparent; }}
  table {{ width: 100%; border-collapse: collapse; }}
  th, td {{ text-align: left; padding: 7px 9px; border-bottom: 1px solid rgba(128,128,128,0.28); vertical-align: top; }}
  th {{ font-weight: 600; background: rgba(128,128,128,0.12); }}
  .notes {{ margin-top: 10px; font-size: 12.5px; opacity: 0.85; }}
</style>
</head>
<body>
<table>
  <thead>
    <tr>
      <th>Box / GPU</th>
      <th>Method</th>
      <th>Interp GPU / gen frame</th>
      <th>Total GPU (mean / p95 / p99)</th>
      <th>Main work (mean / p95 / p99)</th>
      <th>Render thread (mean / p95 / p99)</th>
      <th>Pacing / notes</th>
      <th>Fits live (33.4 ms)?</th>
    </tr>
  </thead>
  <tbody>
    {''.join(rows_html)}
  </tbody>
</table>
<p class="notes">{notes}</p>
</body>
</html>
"""


def main() -> int:
    ap = argparse.ArgumentParser(description="Build lane B119 movie-fsr3 choice-gallery.")
    ap.add_argument("--captures", type=Path, required=True, help="Directory with <slug>-fsr3/ clip folders from --movie-fg-capture")
    ap.add_argument("--cost-json", type=Path, required=True, help="JSON file with cost table rows and summary text")
    ap.add_argument("--gallery", type=Path, default=default_gallery_dir())
    ap.add_argument("--b89", type=Path, default=default_b89_dir())
    ap.add_argument("--movies", type=Path, default=default_movies_dir())
    ap.add_argument("--vflip", choices=["auto", "yes", "no"], default="auto")
    args = ap.parse_args()

    gallery: Path = args.gallery
    assets = gallery / "assets"
    assets.mkdir(parents=True, exist_ok=True)
    shutil.copy2(find_choice_gallery_template(), gallery / "index.html")

    cost_data = json.loads(args.cost_json.read_text(encoding="utf-8"))
    write_atomic(gallery / "cost-table.html", build_cost_table_html(cost_data))

    force_vflip = None if args.vflip == "auto" else (args.vflip == "yes")
    stats: dict[str, dict] = {}
    questions: list[dict] = []

    for ex in EXCERPTS:
        clip_dir = args.captures / f"{ex.slug}-fsr3"
        if not clip_dir.is_dir():
            raise FileNotFoundError(f"missing capture dir {clip_dir}")
        movie_file = args.movies / f"{ex.movie}.webm"
        if not movie_file.is_file():
            raise FileNotFoundError(f"missing cached movie {movie_file}")

        fsr3_mp4 = assets / f"{ex.slug}-fsr3.mp4"
        fsr3_mid = assets / f"{ex.slug}-mid-fsr3.png"
        info = encode_fsr3_clip(clip_dir, movie_file, ex, fsr3_mp4, fsr3_mid, force_vflip=force_vflip)

        # Copy B89's RIFE and plain 30 fps (frame-doubled) reference clips & midpoint stills for apples-to-apples comparison
        b89_assets = args.b89 / "assets"
        rife_mp4 = assets / f"{ex.slug}-rife.mp4"
        rife_mid = assets / f"{ex.slug}-mid-rife.png"
        rife_sbs = assets / f"{ex.slug}-sbs-rife.mp4"
        ref30_mp4 = assets / f"{ex.slug}-30fps.mp4"
        ref30_mid = assets / f"{ex.slug}-mid-30fps.png"

        shutil.copy2(b89_assets / f"{ex.slug}-rife.mp4", rife_mp4)
        shutil.copy2(b89_assets / f"{ex.slug}-mid-rife.png", rife_mid)
        shutil.copy2(b89_assets / f"{ex.slug}-sbs-rife.mp4", rife_sbs)
        shutil.copy2(b89_assets / f"{ex.slug}-doubled.mp4", ref30_mp4)
        shutil.copy2(b89_assets / f"{ex.slug}-mid-doubled.png", ref30_mid)

        # Build side-by-side: 30 fps left vs FSR 3 live right, and FSR 3 live left vs RIFE right
        fsr3_sbs = assets / f"{ex.slug}-sbs-fsr3.mp4"
        sbs_mb = make_sbs_clip(ref30_mp4, fsr3_mp4, "30 fps (source)", "FSR 3 live (60 fps)", fsr3_sbs)
        vs_rife_mp4 = assets / f"{ex.slug}-fsr3-vs-rife.mp4"
        vs_rife_mb = make_sbs_clip(fsr3_mp4, rife_mp4, "FSR 3 live (60 fps)", "RIFE v4.26 offline (60 fps)", vs_rife_mp4)

        info["sbs_mb"] = sbs_mb
        info["vs_rife_mb"] = vs_rife_mb
        stats[ex.slug] = info

        rife_mb = round(rife_mp4.stat().st_size / (1024 * 1024), 2)
        rife_sbs_mb = round(rife_sbs.stat().st_size / (1024 * 1024), 2)
        ref30_mb = round(ref30_mp4.stat().st_size / (1024 * 1024), 2)

        ex_notes = cost_data.get("excerpt_notes", {}).get(ex.slug, {})
        questions.append({
            "id": ex.slug,
            "prompt": f"{ex.title} ({ex.movie}): which looks best?",
            "desc": ex.desc,
            "expected": 3,
            "allow_none": True,
            "options": [
                {
                    "id": "fsr3",
                    "title": "FSR 3 live (Optical Flow v5 + flow-warped blend, MIT)",
                    "desc": ex_notes.get(
                        "fsr3",
                        f"Captured live in the FFXU player on x-left (1280×720 before FSR 1). Cuts caught: {info['cuts']}.",
                    ),
                    "media": [
                        {"src": f"assets/{ex.slug}-sbs-fsr3.mp4", "caption": f"Side-by-side: 30 fps left vs FSR 3 live 60 fps right ({sbs_mb} MB)"},
                        {"src": f"assets/{ex.slug}-fsr3-vs-rife.mp4", "caption": f"Direct comparison: FSR 3 live left vs RIFE v4.26 right ({vs_rife_mb} MB)"},
                        {"src": f"assets/{ex.slug}-fsr3.mp4", "caption": f"Standalone FSR 3 live 60 fps ({info['size_mb']} MB)"},
                        {"src": f"assets/{ex.slug}-mid-fsr3.png", "caption": f"Midpoint still ({ex.inspect_note}) — FSR 3 live"},
                    ],
                },
                {
                    "id": "rife",
                    "title": "RIFE v4.26 offline + cut guard (B89, MIT)",
                    "desc": ex_notes.get(
                        "rife",
                        "B89 offline GPU neural interpolation (rife-ncnn-vulkan + rife-v4.26): 18–26 ms/frame on x-left, 68 ms/frame on x-boss (too slow to run live on 8060S).",
                    ),
                    "media": [
                        {"src": f"assets/{ex.slug}-sbs-rife.mp4", "caption": f"Side-by-side: 30 fps left vs RIFE v4.26 60 fps right ({rife_sbs_mb} MB)"},
                        {"src": f"assets/{ex.slug}-rife.mp4", "caption": f"Standalone RIFE v4.26 60 fps ({rife_mb} MB)"},
                        {"src": f"assets/{ex.slug}-mid-rife.png", "caption": f"Midpoint still ({ex.inspect_note}) — RIFE v4.26"},
                    ],
                },
                {
                    "id": "30fps",
                    "title": "Plain 30 fps (original cadence)",
                    "desc": "Original 30000/1001 fps frames held twice at 60 Hz. Zero interpolation cost or artefacts; retains 30 Hz judder.",
                    "media": [
                        {"src": f"assets/{ex.slug}-30fps.mp4", "caption": f"Standalone 30 fps reference at 60 Hz ({ref30_mb} MB)"},
                        {"src": f"assets/{ex.slug}-mid-30fps.png", "caption": f"Midpoint still ({ex.inspect_note}) — source frame held"},
                    ],
                },
            ],
        })

    # Final shipping decision question (with cost table shared above it)
    questions.append({
        "id": "ship_how",
        "prompt": "Ship 60 fps movies how?",
        "desc": "Compare the measured live cost on x-left (RX 5700 XT) and x-boss (Radeon 8060S) against offline RIFE quality and cache size.",
        "expected": 4,
        "allow_none": False,
        "options": [
            {
                "id": "live_fsr3",
                "title": "Live FSR 3 as an option",
                "desc": "Keep Settings › Graphics › Movies › '60 fps movies (experimental)' (Off by default, Remastered only). Zero extra disk cache, works immediately on every movie.",
                "media": [{"iframe": "cost-table.html", "height": "26rem", "caption": "Measured cost on x-left (RX 5700 XT) and x-boss (Radeon 8060S) vs B89 RIFE"}],
            },
            {
                "id": "offline_rife",
                "title": "The offline RIFE cache",
                "desc": "Opt-in offline pre-render of the player's own Steam movies via MIT rife-ncnn-vulkan + rife-v4.26 (~50–90 min once on RX 5700 XT, ~1.5–2.5 GB cache, near-zero playback cost).",
                "media": [{"iframe": "cost-table.html", "height": "26rem", "caption": "Measured cost on x-left (RX 5700 XT) and x-boss (Radeon 8060S) vs B89 RIFE"}],
            },
            {
                "id": "both",
                "title": "Both (live FSR 3 option + optional offline RIFE cache)",
                "desc": "Offer live FSR 3 out of the box with an optional offline RIFE pre-render for players who want neural quality without live optical-flow artefacts.",
                "media": [{"iframe": "cost-table.html", "height": "26rem", "caption": "Measured cost on x-left (RX 5700 XT) and x-boss (Radeon 8060S) vs B89 RIFE"}],
            },
            {
                "id": "neither",
                "title": "Neither (keep movies at 30 fps)",
                "desc": "Leave movies at their native 30000/1001 fps (with FSR 1 upscaling) and remove the experimental interpolation toggle.",
                "media": [{"iframe": "cost-table.html", "height": "26rem", "caption": "Measured cost on x-left (RX 5700 XT) and x-boss (Radeon 8060S) vs B89 RIFE"}],
            },
        ],
    })

    manifest = {
        "title": "60 fps movies: live AMD FSR 3 trial vs RIFE offline vs 30 fps",
        "kicker": "FFXU · LANE B119 · LIVE FSR 3 TRIAL",
        "summary": cost_data.get("summary", ""),
        "ready": True,
        "status": "All 4 excerpts captured live in the FFXU player on x-left and benchmarked on both x-left (RX 5700 XT) and x-boss (Radeon 8060S).",
        "questions": questions,
    }
    write_atomic(gallery / "manifest.json", json.dumps(manifest, indent=2) + "\n")
    print(json.dumps({"ok": True, "gallery": str(gallery), "stats": stats}, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
