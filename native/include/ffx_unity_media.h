#ifndef FFX_UNITY_MEDIA_H
#define FFX_UNITY_MEDIA_H

/* Included by ffx_unity.h. Buffers are byte-counted and held as in the
 * classic area; return 1 when nonempty, else 0. Copy before any next call. */
/* Audio events: eight LE32 words per record: kind, action, command, id,
 * three arguments, replaced (0/1). Kinds 0 music, 1 SFX, 2 voice, 3
 * settings; actions 1 start, 2 stop, 3 volume, 4 fade, 5 pause, 6 stop
 * all, 7 other. A successful call with out drains the queue. */
int32_t ffxu_audio_events(ffxu_game *g, ffxu_buf *out);
void ffxu_set_audio_replaced(ffxu_game *g, int64_t kind, const int32_t *ids, uint32_t count);
/* LE32 pairs: id, start count. */
int32_t ffxu_audio_seen(ffxu_game *g, int64_t kind, ffxu_buf *out);
/* [{opened,name,path,player,looping}]; drained after successful copy. */
int32_t ffxu_movie_events(ffxu_game *g, char *buf, uint32_t cap);
/* {playing,frame,paused,ended,player}; 29.97 fps. */
int32_t ffxu_movie_state(ffxu_game *g, char *buf, uint32_t cap);
/* Queue a skip for the active player; returns 1 if accepted, not yet completed. */
int32_t ffxu_request_movie_skip(ffxu_game *g, uint32_t player);
/* Import a stock WebM by basename into the initialized classic cache. Returns a UTF-8 path or empty. */
int32_t ffxu_import_movie(const char *name, char *buf, uint32_t cap);
double ffxu_audio_mix_level(ffxu_game *g);
/* {master,music,voice,sfx,music_held,voice_held}; volume range 0–1. */
int32_t ffxu_audio_holds(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_set_movie_muted(ffxu_game *g, int32_t on);

#endif
