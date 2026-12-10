#include "engine/internal.h"

#include <stdio.h>
#include <string.h>

int main(void) {
    const char *version = gomoku_internal_version();
    if (version == NULL || strcmp(version, "0.1.0") != 0) {
        fprintf(stderr, "FAIL: expected version '0.1.0', got '%s'\n", version ? version : "(null)");
        return 1;
    }
    printf("PASS: gomoku_engine_core smoke test (version=%s)\n", version);
    return 0;
}
