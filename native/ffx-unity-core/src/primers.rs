// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B297 (minimap-fixes): the Al Bhed primers placed in the rooms.
//!
//! A primer is a type-1 worker whose `e0` sets the model `f011` (`SetModel 0x500b`), gives it its
//! stand motion (`0x501b 0x500b1000`), places it (`setPosition` or `0x0126`, `x y z`) and then asks
//! the game's primer flags (`Native_010e`) for one bit (`and` with a constant). When the bit is set
//! the primer was taken: the same `e0` hides the model (`Native_ChrHide 1`, the event hide bit) and
//! switches its trigger off; its talk entry hides it again as it is picked up. So the map needs
//! nothing beyond the actor itself: a present `f011` in the stand motion is an untaken primer, a
//! taken one is hidden by the game. Two `f011` in the Thunder Plains agency (`kami0100`) are props with
//! a message and no flag; they never get the stand motion, which is why the map asks for it. The game
//! has 26 primers (bits 0..=25); 25 are placed in rooms. Primer VIII (bit 7) is never placed: Rin
//! hands it over in Mi'ihen's agency (`mihn0300`, a worker with no model that reads the bit and gives
//! primer 7 with `0x010d`), so there is nothing to mark. The census holds both halves of the rule over
//! every event script of the game and pins the placed set to exactly those 25 bits.

#[cfg(test)]
mod tests {
    use ffx_script::opcode::by_name;
    use ffx_script::{Instr, Script};

    const PRIMER_MODEL: i32 = 0x500b;
    const SET_MODEL: u16 = 0x0001;
    const SET_POSITION: u16 = 0x0013;
    const SET_POSITION_0126: u16 = 0x0126;
    const SET_MOTION: u16 = 0x501b;
    /// `MapMarkers.PrimerMotion` in Unity.
    const PRIMER_MOTION: i32 = 0x500b_1000;
    const PRIMER_FLAGS: u16 = 0x010e;
    const CHR_HIDE: u16 = 0x5008;

    /// One primer worker: where its script puts it and the bit of the primer flags it reads.
    #[derive(Debug)]
    struct Primer {
        event: String,
        map: u16,
        worker: usize,
        position: Option<[f32; 3]>,
        stand_motion: bool,
        bit: Option<i32>,
        hides_when_taken: bool,
    }

    fn native(i: &Instr) -> Option<u16> {
        let func = by_name("func").unwrap_or(0xff);
        let func_facc = by_name("func_facc").unwrap_or(0xff);
        if i.opcode == func || i.opcode == func_facc { i.operand } else { None }
    }

    fn int(s: &Script, w: usize, i: &Instr) -> Option<i32> {
        if i.opcode == by_name("pushimm")? {
            return Some(i32::from(i.operand?.cast_signed()));
        }
        if i.opcode == by_name("pushc")? {
            return s.int_const(w, i.operand?);
        }
        None
    }

    fn float(s: &Script, w: usize, i: &Instr) -> Option<f32> {
        if i.opcode != by_name("pushfc")? {
            return None;
        }
        s.float_const(w, i.operand?)
    }

    /// The primer workers of one script: `e0` sets the model `f011`.
    fn primers(s: &Script, event: &str, map: u16) -> Vec<Primer> {
        let and = by_name("and").unwrap_or(0xff);
        let mut out = Vec::new();
        for (k, w) in s.workers().iter().enumerate() {
            let Some(&e0) = w.entries.first() else { continue };
            let end = w.entries.iter().copied().filter(|&e| e > e0).min().unwrap_or(w.range.end);
            let Ok(code) = s.decode(e0..end) else { continue };
            let sets = code
                .windows(2)
                .any(|p| native(&p[1]) == Some(SET_MODEL) && int(s, k, &p[0]) == Some(PRIMER_MODEL));
            if !sets {
                continue;
            }
            let position = code
                .windows(4)
                .find(|p| matches!(native(&p[3]), Some(SET_POSITION | SET_POSITION_0126)))
                .and_then(|p| Some([float(s, k, &p[0])?, float(s, k, &p[1])?, float(s, k, &p[2])?]));
            let stand_motion = code
                .windows(2)
                .any(|p| native(&p[1]) == Some(SET_MOTION) && int(s, k, &p[0]) == Some(PRIMER_MOTION));
            // `func 0x010e; pushc BIT; and; popa_jz skip; ... pushimm 1; ChrHide; skip:`
            let mut bit = None;
            let mut hides_when_taken = false;
            for (n, p) in code.windows(3).enumerate() {
                if native(&p[0]) == Some(PRIMER_FLAGS) && p[2].opcode == and {
                    bit = int(s, k, &p[1]);
                    hides_when_taken = code[n + 3..]
                        .windows(2)
                        .any(|q| native(&q[1]) == Some(CHR_HIDE) && int(s, k, &q[0]) == Some(1));
                    break;
                }
            }
            out.push(Primer { event: event.to_ascii_lowercase(), map, worker: k, position, stand_motion, bit, hides_when_taken });
        }
        out
    }

    /// Every event script of the game: each primer worker sets `f011` in the stand motion, stands at a fixed place,
    /// reads one bit of the game's primer flags and hides itself when that bit is set, so a primer is marked exactly
    /// while the game shows it; every other `f011` never gets the stand motion, so it is never marked. Writes the
    /// census to `FFXU_PRIMER_CENSUS` when set.
    #[test]
    fn every_primer_hides_itself_once_taken() {
        let test = "primers::every_primer_hides_itself_once_taken";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let mut events = 0;
        let mut all = Vec::new();
        for e in importer.map_table().levels.iter().flat_map(|l| l.events.iter()) {
            let Ok(raw) = importer.read(&e.script) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            events += 1;
            all.extend(primers(&c.script, &e.name, e.map));
        }
        all.sort_by(|a, b| (a.bit, &a.event, a.worker).cmp(&(b.bit, &b.event, b.worker)));
        if let Some(out) = std::env::var_os("FFXU_PRIMER_CENSUS") {
            let mut text = String::from("event map worker bit x y z stand hides\n");
            for p in &all {
                let [x, y, z] = p.position.unwrap_or([f32::NAN; 3]);
                let bit = p.bit.unwrap_or(0);
                text.push_str(&format!(
                    "{} {} w{} {bit:#x} {x:.1} {y:.1} {z:.1} {} {}\n",
                    p.event, p.map, p.worker, p.stand_motion, p.hides_when_taken
                ));
            }
            std::fs::write(out, text).expect("write census");
        }
        assert!(events > 300, "read {events} event scripts");
        let (primers, props): (Vec<_>, Vec<_>) = all.iter().partition(|p| p.bit.is_some());
        assert!(primers.len() >= 25, "{} primer worker(s)", primers.len());
        let odd: Vec<_> = primers.iter().filter(|p| p.position.is_none() || !p.stand_motion || !p.hides_when_taken).collect();
        assert!(odd.is_empty(), "primers off the rule: {odd:#?}");
        let marked: Vec<_> = props.iter().filter(|p| p.stand_motion).collect();
        assert!(marked.is_empty(), "f011 props the map would mark: {marked:#?}");
        let mut bits: Vec<i32> = primers.iter().filter_map(|p| p.bit).collect();
        bits.sort_unstable();
        bits.dedup();
        assert!(bits.iter().all(|b| b.count_ones() == 1), "one bit each: {bits:x?}");
        // every primer bit 0..=25 but Primer VIII (bit 7), which Rin gives in dialogue
        let placed: Vec<i32> = (0..26).filter(|&n| n != 7).map(|n| 1 << n).collect();
        assert_eq!(bits, placed, "placed primer bits");
        eprintln!(
            "primers: {} worker(s), {} other f011 worker(s) in {events} event script(s), {} distinct bit(s)",
            primers.len(),
            props.len(),
            bits.len()
        );
    }
}

