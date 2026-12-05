#ifndef FFX_UNITY_BATTLE_CAMERAS_H
#define FFX_UNITY_BATTLE_CAMERAS_H

/* Included by ffx_unity.h. Lane B52 (battle-cameras): the battle's idle
 * cameras (the shots of the formation's idle switch, the one entry the game
 * runs for camera requests 0x18, 0x19 and 0x1c) and which of them the live
 * camera stands at. Nothing of the game is written.
 *
 * ffxu_battle_cameras: the newest frame boundary's state into out (cap bytes),
 * little-endian. Returns its length (80 + 24 per shot), or 0 without a game
 * or room or when it does not fit (80 + 24 * 16 = 464 bytes always suffice).
 * Nothing is read at a frame boundary until this has been called, and the
 * reading stops again after 120 frame boundaries without a call.
 *   0  char[4]  "FXBC"
 *   4  uint16   version 1
 *   6  uint8    1 in a battle
 *   7  uint8    why no shots: 0 shots, 1 no idle entry, 2 malformed,
 *               3 no site, 4 one shot, 5 no battle
 *   8  uint8    shot count (at most 16)
 *   9  uint8    the game's own shot (the lowest present actor's case)
 *   10 uint8    reserved (0xff)
 *   11 uint8    reserved (0)
 *   12 uint8    the formation's camera worker
 *   13 uint8    reserved (0)
 *   14 uint16   the idle entry
 *   16 uint32[3] reserved (0)
 *   28 uint32   the live camera slot's request id, as the game keeps it
 *               (byte 2 its level; 0 none)
 *   32 float[3] the live camera's eye
 *   44 float[3] the live camera's look-at
 *   56 char[12] the battle file's name, 0-padded
 *   68 uint32   the battle's serial (1 for the first seen)
 *   72 uint32   frame boundaries seen in this battle
 *   76 uint8    the shot the live camera stands at (0xff: another camera,
 *               or a shot whose place is not known yet)
 *   77 uint8    reserved (0)
 *   78 uint8    1 while the camera has a move under way (Cam_IsMoving)
 *   79 uint8    0
 *   80 per shot: int16 case id (INT16_MIN the default), uint8 ids reaching
 *      it, uint8 1 where its place is known, uint32 its label (code offset),
 *      float[3] where it puts the camera, uint32 0
 *
 * Where a shot puts the camera is learned from the live camera while the
 * game waits for a command: a camera that stands still for two seconds with
 * the command window open, nothing running and no move under way. */
int32_t ffxu_battle_cameras(ffxu_game *g, uint8_t *out, uint32_t cap);

#endif
