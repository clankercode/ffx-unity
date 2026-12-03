#ifndef FFX_UNITY_H
#define FFX_UNITY_H
#include <stdint.h>

/* ABI v2. The library owns only one live game per process. All calls except
 * audio_pull are Unity main-thread-only. No native thread calls back into Unity.
 * Stop the audio callback before calling stop. Calling stop consumes a non-NULL g, even if it times out.
 * Struct arguments/results are passed by pointer; input strings are UTF-8 and
 * NUL-terminated. Boolean inputs and outputs use int32_t (0 or 1).
 * Text results return the UTF-8 byte length excluding NUL (also when buf is
 * null or cap is insufficient). Allocate at least length + 1. On error the
 * result is negative and error text is NUL-terminated when it fits.
 * Held buffers are read-only and valid until the next ffxu_* call on g
 * (audio_pull excepted); copy them before that call. Lengths are bytes, not
 * element counts. No memory returned by the ABI may be freed by the caller. */
#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;
typedef struct ffxu_buf { const uint8_t *ptr; uint32_t len; } ffxu_buf;

#include "ffx_unity_core.h"
#include "ffx_unity_classic.h"
#include "ffx_unity_media.h"
#include "ffx_unity_flash.h"
#include "ffx_unity_fx.h"

#ifdef __cplusplus
}
#endif
#endif
