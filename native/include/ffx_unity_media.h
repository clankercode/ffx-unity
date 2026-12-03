#ifndef FFX_UNITY_MEDIA_H
#define FFX_UNITY_MEDIA_H

/* Included by ffx_unity.h. Implemented by native-import. */
int32_t ffxu_audio_events(ffxu_game *g, ffxu_buf *out);
void ffxu_set_audio_replaced(ffxu_game *g, int64_t kind, const int32_t *ids, uint32_t count);
int32_t ffxu_audio_seen(ffxu_game *g, int64_t kind, ffxu_buf *out);
int32_t ffxu_movie_events(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_movie_state(ffxu_game *g, char *buf, uint32_t cap);
double ffxu_audio_mix_level(ffxu_game *g);
int32_t ffxu_audio_holds(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_set_movie_muted(ffxu_game *g, int32_t on);

#endif
