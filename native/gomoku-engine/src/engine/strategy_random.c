#include "engine/internal.h"

#include <stdint.h>

/*
 * Per-instance SplitMix64 PRNG.
 * Fast (~1-2 ns/call), passes BigCrush, deterministic per seed, zero global state.
 */
static uint64_t next_u64(uint64_t *state) {
    uint64_t z = (*state += UINT64_C(0x9E3779B97F4A7C15));
    z = (z ^ (z >> 30)) * UINT64_C(0xBF58476D1CE4E5B9);
    z = (z ^ (z >> 27)) * UINT64_C(0x94D049BB133111EB);
    return z ^ (z >> 31);
}

/*
 * Unbiased bounded integer in [0, bound) using Lemire's nearly divisionless method.
 * Avoids modulo bias while remaining branch-free in the common case.
 */
static uint32_t next_bounded_u32(uint64_t *state, uint32_t bound) {
    uint32_t x = (uint32_t)next_u64(state);
    uint64_t m = (uint64_t)x * (uint64_t)bound;
    uint32_t l = (uint32_t)m;

    if (l < bound) {
        uint32_t threshold = (uint32_t)(-bound) % bound;
        while (l < threshold) {
            x = (uint32_t)next_u64(state);
            m = (uint64_t)x * (uint64_t)bound;
            l = (uint32_t)m;
        }
    }
    return (uint32_t)(m >> 32);
}

int32_t gomoku_search_random(gomoku_engine_t *engine, const gomoku_search_request_t *request,
                             gomoku_search_result_t *out_result) {
    if (gomoku_is_cancelled(request->cancel_flag)) {
        return GOMOKU_ERR_CANCELLED;
    }

    uint8_t rejected_mask[GOMOKU_CELL_COUNT];
    gomoku_build_rejected_mask(request, rejected_mask);

    /*
     * Compact 225-byte stack buffer (fits in 4 cache lines vs 900 bytes for int32_t[225]).
     * Collect all legal empty cells in a single linear pass, then sample once.
     */
    uint8_t candidates[GOMOKU_CELL_COUNT];
    int32_t candidate_count = 0;

    for (int32_t i = 0; i < GOMOKU_CELL_COUNT; ++i) {
        if (request->cells[i] == GOMOKU_CELL_EMPTY && rejected_mask[i] == 0) {
            candidates[candidate_count++] = (uint8_t)i;
        }
    }

    if (candidate_count == 0) {
        return GOMOKU_ERR_NO_LEGAL_MOVE;
    }

    uint32_t pick = next_bounded_u32(&engine->rng_state, (uint32_t)candidate_count);
    int32_t chosen_flat = (int32_t)candidates[pick];

    out_result->best_row = chosen_flat / GOMOKU_BOARD_SIZE;
    out_result->best_col = chosen_flat % GOMOKU_BOARD_SIZE;
    out_result->score = 0;
    out_result->depth_reached = 0;
    out_result->nodes_visited = 1;
    return GOMOKU_OK;
}
