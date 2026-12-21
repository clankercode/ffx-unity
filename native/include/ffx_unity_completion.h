/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B400, completionist): read-only completion state of a save, and the NavMap's selected destination.
 * Nothing is written to the game. */
#ifndef FFX_UNITY_COMPLETION_H
#define FFX_UNITY_COMPLETION_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_completion_record: one save's completion bytes. Every save offset is relative to g_SaveData (0x0112ca90);
 * the aeons' flags come from the party save. Returns 1 from ffxu_completion_read with a valid record, 0 when no
 * save could be read. */
typedef struct ffxu_completion_record {
    uint32_t valid;             /* 1 when read */
    /* 4 bytes padding before the 8-byte fingerprint */
    uint64_t fingerprint;       /* FNV-1a 64 over the bytes read; same fingerprint = nothing changed */
    uint32_t primers_mask;      /* +0x3d10: bit n = Al Bhed Primer n+1 (26 bits) */
    uint8_t primers_count;      /* +0xc4c: primaries found byte */
    uint8_t celestial_mirror;   /* +0xc38: 1 after the Celestial Mirror upgrade */
    uint8_t celestial_acquired; /* +0xc39: bit per character, bit 0..6 = Tidus, Yuna, Rikku, Kimahri, Auron, Lulu, Wakka;
                                 * held is acquired | half | full: this bit can stay clear after the half step */
    uint8_t celestial_half;     /* +0xc6c: half-powered mask */
    uint8_t celestial_full;     /* +0xc6d: fully-powered mask */
    uint8_t optional_aeons;     /* +0xc7b: bit 0 Anima, bit 1 Yojimbo, bit 2 Magus Sisters (bit 3 rides with Yojimbo's) */
    uint8_t penance;            /* +0xc91: 1 when Penance is unlocked (the last Dark Aeon's exit scene sets it); the fight leaves no flag */
    uint8_t cloister_chests;    /* +0xc5c: bits Besaid 0x01, Kilika 0x02, Djose 0x04, Macalania 0x08, Bevelle 0x10, Zanarkand 0x20;
                                 * 0x40 = every statue lit */
    uint8_t cactuar;            /* +0xc83 (storage-0 0xa97): Cactuar village quest state */
    uint8_t chocobo_clears;     /* +0x27b: bits 0x02, 0x08, 0x10, 0x20 = courses cleared */
    uint16_t airship_found;     /* +0xc81: u16 found bits (0x07f5 = all nine; bits 0,2,4,5,6,7,8,9,10); bit 1 Sin and
                                 * bit 3 the Highbridge are story destinations, bit 11 Penance's unlock */
    uint16_t jecht_flags;       /* +0xc7c (storage-0 0xa90): u16, bits 0..=8 placed spheres (bit 9 is Cid's flag) */
    uint8_t jecht_taken;        /* placed bits + story tenth */
    uint8_t jecht_total;        /* always 10 */
    uint8_t dark_aeons[8];      /* +0xc89..0xc90: Valefor, Ifrit, Ixion, Shiva, Bahamut, Yojimbo, Anima, Magus Sisters; 0x80 = beaten
                                 * (the low bits are other state: Dark Yojimbo's are the cavern's own visit) */
    uint16_t lightning[3];      /* +0x3fc: bolts, bolts dodged, best streak */
    uint8_t chocobo_records[12];/* +0x294: 4 courses x (min, sec, tenths) */
    uint8_t captures[139];      /* +0x420c: Monster Arena capture counts (0..=10) */
    uint16_t key_items[8];      /* +0x448c: key item bitsets */
    uint16_t story;             /* +0xbec (storage-0 0xa00): story_progress */
    uint16_t blitz_league_wins; /* +0x1752: league wins */
    uint8_t aeon_flags[10];     /* g_PlySave (0x0113205c) + 0x94 * slot, slots 8..17 (Valefor..the Magus Sisters), +0x2c:
                                 * bit 0 can be summoned, bit 4 ever was; 0 when the party save is unreadable */
} ffxu_completion_record;

/* ffxu_completion_navmap: the NavMap's selected destination (hi/hiku2100 worker 9: v7 = row, v16 = last row,
 * v18 = destination ids). Returns 1 from ffxu_completion_navmap while active. */
typedef struct ffxu_completion_navmap {
    uint32_t active;    /* 1 when hi/hiku2100 runs and its variables were read */
    int32_t row;        /* v7: cursor row, 0-based */
    int32_t last_row;   /* v16: last row index (count - 1) */
    int32_t dest_id;    /* v18[row]: destination id 1..26 */
    int32_t map_id;     /* map worker 9 changes to for that destination (0 unknown) */
} ffxu_completion_navmap;

int32_t ffxu_completion_read(ffxu_game *g, ffxu_completion_record *out);
int32_t ffxu_completion_navmap(ffxu_game *g, ffxu_completion_navmap *out);
/* ffxu_completion_navmap_list: the NavMap's whole destination list (v18[0..=v16], the list's order: ids 1..26) into
 * out (cap bytes). Returns the row count, or 0 when the NavMap is not on its list, the list is longer than cap or a
 * row is out of 1..26 (out untouched then). Lane B463b. */
int32_t ffxu_completion_navmap_list(ffxu_game *g, uint8_t *out, int32_t cap);

/* ffxu_completion_navmap_cursor: the NavMap event's cursor alone (hi/hiku2100 worker 9: v7 = row, v16 = last
 * row), whatever its list holds: the game's own top menu (List / Input / Search) has v16 = 2 and no list yet.
 * Returns 1 while active. Lane B587. */
typedef struct ffxu_completion_navmap_cursor {
    uint32_t active;    /* 1 when hi/hiku2100 runs and 0 <= v7 <= v16 */
    int32_t row;        /* v7 */
    int32_t last_row;   /* v16 */
} ffxu_completion_navmap_cursor;
int32_t ffxu_completion_navmap_cursor(ffxu_game *g, ffxu_completion_navmap_cursor *out);

#ifdef __cplusplus
}
#endif

#endif
