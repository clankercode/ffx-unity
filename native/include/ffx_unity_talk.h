/* SPDX-License-Identifier: MIT OR Apache-2.0 */
/* Included by ffx_unity.h. Lane B70 (click-to-move): read-only Atel talk target inspection. */
#ifndef FFX_UNITY_TALK_H
#define FFX_UNITY_TALK_H

typedef struct ffxu_talk_target {
    uint16_t worker_id;
    uint8_t worker_type; /* 1 Actor, 2 LineTrigger, 3 BoxTrigger */
    uint8_t _pad;
    int32_t actor_slot;  /* g_ChrArray slot, or -1 */
    float pos[3];        /* field space (y down) */
    float aux[3];        /* type 2: Q; type 3: half_x, yaw_rad, half_z */
    float reach;         /* ctrl+0x1f0 + move+0x40 */
    float height_band;   /* move+0x2c (type 1) or move+0x1c (types 2/3) */
    float angle_tol;     /* move+0x3c (radians) */
} ffxu_talk_target;

/* Copies up to cap active talk targets into out; returns total count found. */
int32_t ffxu_talk_targets(ffxu_game *g, ffxu_talk_target *out, uint32_t cap);

#endif /* FFX_UNITY_TALK_H */
