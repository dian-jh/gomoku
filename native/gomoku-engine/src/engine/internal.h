#ifndef GOMOKU_INTERNAL_H
#define GOMOKU_INTERNAL_H

#include "engine/board.h"
#include "gomoku_engine.h"

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/* Default parameters when caller passes <= 0 / < 0 in gomoku_engine_config_t. */
#define GOMOKU_DEFAULT_MINIMAX_DEPTH 2
#define GOMOKU_MAX_SEARCH_DEPTH 16
#define GOMOKU_DEFAULT_CANDIDATE_RADIUS 2

/* Private engine instance holding all mutable state (no global mutable state). */
struct gomoku_engine {
    int32_t strategy;
    int32_t max_depth;
    int32_t candidate_radius;
    uint64_t rng_state;
    gomoku_board_t board;
};

/* Returns the compiled semantic version string. */
const char *gomoku_internal_version(void);

/* Builds a 225-byte rejection mask (1 = rejected, 0 = allowed) from request->rejected_indices. */
void gomoku_build_rejected_mask(const gomoku_search_request_t *request,
                                uint8_t out_mask[GOMOKU_CELL_COUNT]);

/* Checks cooperative cancellation flag safely. */
static inline bool gomoku_is_cancelled(const volatile int32_t *cancel_flag) {
    return cancel_flag != NULL && (*cancel_flag != 0);
}

/* Strategy entry points dispatched from api.c. */
int32_t gomoku_search_random(gomoku_engine_t *engine, const gomoku_search_request_t *request,
                             gomoku_search_result_t *out_result);

int32_t gomoku_search_minimax(gomoku_engine_t *engine, const gomoku_search_request_t *request,
                              gomoku_search_result_t *out_result);

#endif /* GOMOKU_INTERNAL_H */
