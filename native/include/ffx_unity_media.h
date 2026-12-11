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
/* [{opened,name,path,player,looping,seq}]; drained after successful copy.
 * seq numbers every open (a terminate carries the manager movie's, else 0). */
int32_t ffxu_movie_events(ffxu_game *g, char *buf, uint32_t cap);
/* The manager's movie: {playing,frame,paused,ended,player,id,seq,
 * skip_pending,skip_applied,skip_rejected,skip_silenced_after,
 * skip_applied_after,skip_ended_after,skip_held,skip_flushed,skip_reads,
 * skip_read_peak,read_level,output_level}. frame at 29.97 fps (0xfffe ended
 * or skipped); ended since this open; id the game's movie number (0 the
 * opening); the skip_* of this open's skip (updates after the press, -1 not
 * yet; frames dropped from the output queue; the movie's reads after the
 * press and their peak RMS); read_level the RMS of the movie's last read,
 * output_level of the last output fill. */
int32_t ffxu_movie_state(ffxu_game *g, char *buf, uint32_t cap);
/* Ask for the skip of open seq on player (the manager's movie). From the call
 * the movie's reads are silence and the output queue is dropped and held; the
 * next update zeroes the movie channel and releases the output, and the
 * game's own skip writes follow once the movie shows frame 2. 1 if accepted
 * (not yet completed), 0 if the movie cannot be skipped. */
int32_t ffxu_request_movie_skip(ffxu_game *g, uint32_t player, uint32_t seq);
/* Import a stock WebM by basename into the initialized classic cache: the UTF-8
 * path's length, or -1 with the reason in buf. Every stock movie read is
 * registered by its file (lane B229): never two reads of one file at a time. A
 * read of a file another read is still copying waits up to 30 s (lane B234) for
 * that one to end, or fails with -1 ("timed out waiting for another read: ..."). */
int32_t ffxu_import_movie(const char *name, char *buf, uint32_t cap);
/* Lane B226. As ffxu_import_movie, a read the player watches by its own number
 * `ask` (never 0). A movie another read, watched or not, is still copying fails
 * at once (-1, "already being read: ..."). A read ffxu_movie_read_cancel told to
 * end fails with -1, "cancelled: ...". */
int32_t ffxu_import_movie_watched(uint64_t ask, const char *name, char *buf, uint32_t cap);
/* The stock movie read of ask `ask` as "done,total,going,running,most": bytes
 * read and of how many (the whole size at once for a file already in the
 * cache), whether it is going on (1 or 0), how many stock movie reads run now
 * and the most there have been at once. The text's length, or -1. */
int32_t ffxu_movie_read(uint64_t ask, char *buf, uint32_t cap);
/* Tell the stock movie read of ask `ask` to end at its next block: 1 when it
 * is going on (told to), 0 otherwise. */
int32_t ffxu_movie_read_cancel(uint64_t ask);
double ffxu_audio_mix_level(ffxu_game *g);
/* {master,music,voice,sfx,music_held,voice_held,levels}; volumes 0–1 as the
 * game's FMOD holds them (held ones 0); levels the player's own (0..100 by kind
 * below, -1 where the game's settings rule). */
int32_t ffxu_audio_holds(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_set_movie_muted(ffxu_game *g, int32_t on);
/* The player's level of kind 0 master, 1 music, 2 voice, 3 sound effects,
 * 0..100: queued, applied at the next game update through the game's own
 * settings commands; a replacement's hold stays on top. 1 if accepted, 0 for
 * any other kind or level. */
int32_t ffxu_set_audio_volume(ffxu_game *g, int32_t kind, int32_t level);

#endif
