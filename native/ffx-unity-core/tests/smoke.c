#include "ffx_unity.h"
#include <string.h>

int ffxu_c_smoke(void) {
    char buf[512];
    const int32_t n = ffxu_version(NULL, 0);
    if (ffxu_abi_version() != 2 || n < 1 || n >= (int32_t)sizeof buf) return 1;
    if (ffxu_version(buf, sizeof buf) != n || strlen(buf) != (size_t)n) return 2;
    if (!strstr(buf, "state_api_version")) return 3;
    if (ffxu_start(NULL, NULL, buf, sizeof buf) != NULL || !*buf) return 4;
    if (ffxu_battler_name(NULL, 0, buf, sizeof buf) >= 0 || !*buf) return 5;
    ffxu_buf view = { (const uint8_t *)buf, 1 };
    if (ffxu_battle_view(NULL, &view) != 0 || view.ptr != NULL || view.len != 0) return 6;
    return 0;
}
