#ifndef FFX_UNITY_FLASH_H
#define FFX_UNITY_FLASH_H

/* Included by ffx_unity.h. Archive functions accept NULL g before start.
 * Copy held bytes before any next call. Buffer-only functions return 1 for
 * a nonempty buffer, otherwise 0. */
/* PC menu: latest boundary eligibility, then a confirmed request on the held
 * game thread (0 items, 1 abilities, 2 gil). Request returns a positive ticket
 * or 0 when rejected. Result: 0 pending, -1 denied/stale, 1 applied (gil: gil+1).
 * Lane B601: not enabled, and rejected (ffxu_last_error), while the save block is
 * borrowed for a shared battle. */
int32_t ffxu_parameters_enabled(ffxu_game *g);
int64_t ffxu_parameters_request(ffxu_game *g, int32_t action);
int64_t ffxu_parameters_result(ffxu_game *g, int64_t ticket);
void ffxu_pc_menu_close(ffxu_game *g);
void ffxu_set_native_opening(ffxu_game *g, int32_t on);
/* {waiting,finish_sent,ended,timed_out}. */
int32_t ffxu_opening_state(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_opening_finish(ffxu_game *g);
/* [{name,seq,draws}] in opening order. */
int32_t ffxu_flash_movies(ffxu_game *g, char *buf, uint32_t cap);
int64_t ffxu_flash_calls_pending(ffxu_game *g);
/* {calls:[{movie,seq,function,args:[string,...]}],dropped}; drained on copy. */
int32_t ffxu_flash_calls(ffxu_game *g, char *buf, uint32_t cap);
/* {width,height,fps,frames}, or {}. */
int32_t ffxu_flash_info(ffxu_game *g, const char *movie, char *buf, uint32_t cap);
/* [{id,kind,class,frames,labels:[{name,frame}]}]. */
int32_t ffxu_flash_symbols(ffxu_game *g, const char *movie, char *buf, uint32_t cap);
/* UTF-8 JSON bytes (not NUL terminated): painter-ordered flat array.
 * Each item has {kind,id,transform:[a,b,c,d,tx,ty],mul:[r,g,b,a],add:[r,g,b,a]}.
 * Transform: x'=a*x+c*y+tx, y'=b*x+d*y+ty; final coordinates are
 * (stage - [x,y]) * scale. Unity clips to [0,width) × [0,height).
 * Shapes have edges [{from:[x,y],control:null|[x,y],to:[x,y],fill0,fill1,line}]
 * and fills/lines style arrays (indices 1-based, 0 absent). Edges and line
 * widths use local twips. Fill0 is left, fill1 right. Lines are {width,fill}.
 * Fills: {kind:"solid",rgba}, {kind:"gradient",matrix,spread,stops,radial},
 * or {kind:"bitmap",bitmap_id,matrix,repeat}. Fill matrix maps its own space
 * to shape twips. Gradient spread 0 pad, 1 reflect, 2 repeat; stops are
 * [ratio,rgba] in [0,1], across -16384..16384 gradient units (radius 16384).
 * Standalone bitmap items have bitmap_id; draw in local pixel coordinates.
 * Texture/shape colours are straight RGBA: clamp(rgba*mul+add, 0, 1).
 * Resolve bitmap_id via flash_bitmap. Editable text items have initial text,
 * variable, bounds:[xmin,ymin,xmax,ymax], font_id/font_class/height (nullable),
 * and rgba. Bounds and height are twips. Unity supplies the font and updates
 * live text from Flash calls; static SWF glyph runs are not translated. */
int32_t ffxu_flash_render(ffxu_game *g, const char *movie, int64_t id, int64_t frame, double x, double y, int64_t width, int64_t height, double scale, ffxu_buf *out);
int32_t ffxu_flash_bounds(ffxu_game *g, const char *movie, int64_t id, int64_t frame, ffxu_rect *out);
int64_t ffxu_flash_class(ffxu_game *g, const char *movie, const char *name);
int64_t ffxu_flash_label(ffxu_game *g, const char *movie, int64_t id, const char *label);
/* LE32 floats: alpha multiplier at depth by frame (index 0 = frame 1). */
int32_t ffxu_flash_alphas(ffxu_game *g, const char *movie, int64_t depth, ffxu_buf *out);
/* {width,height} or {}; held straight-alpha RGBA8, top row first. */
int32_t ffxu_flash_bitmap(ffxu_game *g, const char *movie, int64_t id, ffxu_buf *pixels, char *buf, uint32_t cap);

#endif
