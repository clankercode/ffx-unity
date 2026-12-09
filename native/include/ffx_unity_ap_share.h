#ifndef FFX_UNITY_AP_SHARE_H
#define FFX_UNITY_AP_SHARE_H

/* Included by ffx_unity.h. Optional AP share (native/ffx-unity-core/src/ap_share.rs).
 *
 * Disabled by default. When enabled, a pre-hook on MsBtlGetTerm marks every
 * eligible party member (present in the battle party, not KO'd, not petrified,
 * and having gained AP) as having taken part and counted the battle, so all
 * party members receive AP at the end of battle as if they had participated. */

/* Enables (1) or disables (0, default) AP share. Safe with NULL g. */
void ffxu_set_ap_share(ffxu_game *g, int32_t enabled);

/* Returns 1 when AP share is enabled, 0 when disabled (default). */
int32_t ffxu_ap_share(void);

#endif
