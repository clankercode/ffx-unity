// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B599, mp-field-read).

//! The player character's own motion speed (`Ch_SetSp`, `+0x154`): 0 while he stands, about 37.7 at a full run. It is
//! what the game picks the walk and the run by, and what a multiplayer Pose carries as its gait. The snapshot has the
//! position but not this, and the position cannot stand in for it: a leader running against a wall does not move, and
//! one a script slides along moves without walking. Read-only.

use crate::battle::Source;
use crate::heading::SP;

/// `Sg_SetPlayer`'s player character (0: none), as `crate::heading::PLAYER`.
const PLAYER: u32 = 0x0130_0788;

/// The player's motion speed; `None` without a player, with memory that isn't mapped, or with a value that is no
/// number.
#[must_use]
pub fn read<S: Source>(src: &S) -> Option<f32> {
    let mut b = [0u8; 4];
    let player = src.read(PLAYER, &mut b).then(|| u32::from_le_bytes(b)).filter(|&p| p != 0)?;
    let at = player.checked_add(SP)?;
    src.read(at, &mut b).then(|| f32::from_le_bytes(b)).filter(|v| v.is_finite())
}

#[cfg(test)]
mod tests {
    use super::*;

    const CHR: u32 = 0x0400_0880;

    /// The player pointer and the speed word; anything else is not mapped.
    struct Game {
        player: u32,
        speed: Option<f32>,
    }
    impl Source for Game {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let word = match addr {
                0x0130_0788 => self.player.to_le_bytes(),
                a if a == CHR + 0x154 => match self.speed {
                    Some(v) => v.to_le_bytes(),
                    None => return false,
                },
                _ => return false,
            };
            out.copy_from_slice(&word);
            true
        }
    }

    #[test]
    fn the_players_own_speed_word_is_read() {
        for v in [0.0f32, 12.5, 37.7] {
            assert_eq!(read(&Game { player: CHR, speed: Some(v) }), Some(v));
        }
    }

    #[test]
    fn no_player_unmapped_memory_and_no_number_are_unknown() {
        assert_eq!(read(&Game { player: 0, speed: Some(5.0) }), None);
        assert_eq!(read(&Game { player: CHR, speed: None }), None);
        assert_eq!(read(&Game { player: 0xffff_ffff, speed: Some(5.0) }), None);
        assert_eq!(read(&Game { player: CHR, speed: Some(f32::NAN) }), None);
        assert_eq!(read(&Game { player: CHR, speed: Some(f32::INFINITY) }), None);
    }
}
