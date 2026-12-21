#include "engine/internal.h"
#include "gomoku_engine.h"

#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

static uint64_t compute_default_seed(const void *instance_addr) {
    struct timespec ts;
    uint64_t t = 0;
    if (timespec_get(&ts, TIME_UTC) == TIME_UTC) {
        t = ((uint64_t)ts.tv_sec << 32) ^ (uint64_t)ts.tv_nsec;
    }
    uint64_t addr = (uint64_t)(uintptr_t)instance_addr;
    uint64_t mixed = t ^ (addr * UINT64_C(0x9E3779B97F4A7C15));
    return (mixed != 0u) ? mixed : UINT64_C(0xD1B54A32D192ED03);
}

void gomoku_build_rejected_mask(const gomoku_search_request_t *request,
                                uint8_t out_mask[GOMOKU_CELL_COUNT]) {
    memset(out_mask, 0, GOMOKU_CELL_COUNT);
    if (request->rejected_indices == NULL || request->rejected_count <= 0) {
        return;
    }

    for (int32_t i = 0; i < request->rejected_count; ++i) {
        int32_t idx = request->rejected_indices[i];
        if (idx >= 0 && idx < GOMOKU_CELL_COUNT) {
            out_mask[idx] = 1;
        }
    }
}

static bool is_valid_strategy(int32_t strategy) {
    return strategy == GOMOKU_STRATEGY_RANDOM || strategy == GOMOKU_STRATEGY_MINIMAX;
}

static bool is_valid_rule(int32_t rule) {
    return rule == GOMOKU_RULE_FREESTYLE || rule == GOMOKU_RULE_STANDARD ||
           rule == GOMOKU_RULE_RENJU;
}

const char *gomoku_engine_version(void) {
    return gomoku_internal_version();
}

gomoku_engine_t *gomoku_engine_create(const gomoku_engine_config_t *config) {
    if (config == NULL || !is_valid_strategy(config->strategy)) {
        return NULL;
    }

    int32_t depth = config->max_depth;
    if (depth <= 0) {
        depth = GOMOKU_DEFAULT_MINIMAX_DEPTH;
    } else if (depth > GOMOKU_MAX_SEARCH_DEPTH) {
        return NULL;
    }

    int32_t radius = config->candidate_radius;
    if (radius < 0) {
        radius = GOMOKU_DEFAULT_CANDIDATE_RADIUS;
    } else if (radius > GOMOKU_BOARD_SIZE) {
        return NULL;
    }

    gomoku_engine_t *engine = (gomoku_engine_t *)calloc(1, sizeof(gomoku_engine_t));
    if (engine == NULL) {
        return NULL;
    }

    engine->strategy = config->strategy;
    engine->max_depth = depth;
    engine->candidate_radius = radius;
    engine->rng_state = (config->use_seed != 0) ? config->seed : compute_default_seed(engine);
    return engine;
}

void gomoku_engine_destroy(gomoku_engine_t *engine) {
    free(engine);
}

int32_t gomoku_engine_search(gomoku_engine_t *engine, const gomoku_search_request_t *request,
                             gomoku_search_result_t *out_result) {
    if (engine == NULL || request == NULL || out_result == NULL || request->cells == NULL) {
        return GOMOKU_ERR_INVALID_ARG;
    }

    if (request->current_player != GOMOKU_CELL_BLACK &&
        request->current_player != GOMOKU_CELL_WHITE) {
        return GOMOKU_ERR_INVALID_ARG;
    }

    if (!is_valid_rule(request->rule)) {
        return GOMOKU_ERR_INVALID_ARG;
    }

    if (request->rejected_count < 0 ||
        (request->rejected_count > 0 && request->rejected_indices == NULL)) {
        return GOMOKU_ERR_INVALID_ARG;
    }

    switch (engine->strategy) {
    case GOMOKU_STRATEGY_RANDOM:
        return gomoku_search_random(engine, request, out_result);
    case GOMOKU_STRATEGY_MINIMAX:
        return gomoku_search_minimax(engine, request, out_result);
    default:
        return GOMOKU_ERR_UNSUPPORTED;
    }
}
