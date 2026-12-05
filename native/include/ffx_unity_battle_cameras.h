#ifndef FFX_UNITY_BATTLE_CAMERAS_H
#define FFX_UNITY_BATTLE_CAMERAS_H

/* Included by ffx_unity.h. Lane B52 (battle-cameras): the battle's idle
 * cameras (the shots of the formation's idle switch, the one entry the game
 * runs for camera requests 0x18, 0x19 and 0x1c), which of them the live
 * camera stands at, and FFXU's pick.
 *
 * ffxu_battle_cameras: the newest frame boundary's state into out (cap bytes),
 * little-endian. Returns its length (80 + 24 per shot), or 0 without a game
 * or room or when it does not fit (80 + 24 * 16 = 464 bytes always suffice).
 * Nothing is read at a frame boundary until this has been called, and the
 * module goes back to sleep after 120 frame boundaries without a call (a
 * pick held is given back first).
 *   0  char[4]  "FXBC"
 *   4  uint16   version 1
 *   6  uint8    1 in a battle
 *   7  uint8    why no shots: 0 shots, 1 no idle entry, 2 malformed,
 *               3 no site, 4 one shot, 5 no battle
 *   8  uint8    shot count (at most 16)
 *   9  uint8    the game's own shot (the lowest present actor's case)
 *   10 int8     FFXU's pick, -1 auto
 *   11 uint8    1 while the script carries the pick
 *   12 uint8    the formation's camera worker
 *   13 uint8    1 while an idle request waits for the game to be idle
 *   14 uint16   the idle entry
 *   16 uint32   writes so far
 *   20 uint32   restores so far
 *   24 uint32   idle requests FFXU made
 *   28 uint32   the live camera slot's request id, as the game keeps it
 *               (byte 2 its level; 0 none)
 *   32 float[3] the live camera's eye
 *   44 float[3] the live camera's look-at
 *   56 char[12] the battle file's name, 0-padded
 *   68 uint32   the battle's serial (1 for the first seen)
 *   72 uint32   frame boundaries seen in this battle
 *   76 uint8    the shot the live camera stands at (0xff: another camera,
 *               or a shot whose place is not known yet)
 *   77 uint8    idle requests the game did not take
 *   78 uint8    1 while the camera has a move under way (Cam_IsMoving)
 *   79 uint8    0
 *   80 per shot: int16 case id (INT16_MIN the default), uint8 ids reaching
 *      it, uint8 1 where its place is known, uint32 its label (code offset),
 *      float[3] where it puts the camera, uint32 0
 *
 * Where a shot puts the camera is learned from the live camera while the
 * game waits: right after FFXU's own idle request, and from a camera that
 * stands still for two seconds with nothing running.
 *
 * ffxu_battle_camera_pick: asks for shot `shot` (0-based), or with shot < 0
 * for auto (the game's own). The game thread applies it at its next boundary:
 * a pick rewrites the switch's ActorGetId(-5) to the case's id; auto puts the
 * game's bytes back. A new battle, a party swap, a battle's end and a reader
 * that stops calling ffxu_battle_cameras reset the ask to auto. Returns 1, or
 * 0 without a game. */
int32_t ffxu_battle_cameras(ffxu_game *g, uint8_t *out, uint32_t cap);
int32_t ffxu_battle_camera_pick(ffxu_game *g, int32_t shot);

#endif
