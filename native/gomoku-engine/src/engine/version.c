#include "engine/internal.h"

#ifndef GOMOKU_ENGINE_VERSION_STR
#define GOMOKU_ENGINE_VERSION_STR "0.0.0"
#endif

const char *gomoku_internal_version(void) {
    return GOMOKU_ENGINE_VERSION_STR;
}
