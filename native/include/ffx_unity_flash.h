#ifndef FFX_UNITY_FLASH_H
#define FFX_UNITY_FLASH_H

/* Included by ffx_unity.h. Implemented by native-import. */
void ffxu_set_native_opening(ffxu_game *g, int32_t on);
int32_t ffxu_opening_state(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_opening_finish(ffxu_game *g);
int32_t ffxu_flash_movies(ffxu_game *g, char *buf, uint32_t cap);
int64_t ffxu_flash_calls_pending(ffxu_game *g);
int32_t ffxu_flash_calls(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_flash_info(ffxu_game *g, const char *movie, char *buf, uint32_t cap);
int32_t ffxu_flash_symbols(ffxu_game *g, const char *movie, char *buf, uint32_t cap);
int32_t ffxu_flash_render(ffxu_game *g, const char *movie, int64_t id, int64_t frame, double x, double y, int64_t width, int64_t height, double scale, ffxu_buf *out);
int32_t ffxu_flash_bounds(ffxu_game *g, const char *movie, int64_t id, int64_t frame, ffxu_rect *out);
int64_t ffxu_flash_class(ffxu_game *g, const char *movie, const char *name);
int64_t ffxu_flash_label(ffxu_game *g, const char *movie, int64_t id, const char *label);
int32_t ffxu_flash_alphas(ffxu_game *g, const char *movie, int64_t depth, ffxu_buf *out);
int32_t ffxu_flash_bitmap(ffxu_game *g, const char *movie, int64_t id, ffxu_buf *pixels, char *buf, uint32_t cap);

#endif
