#ifndef GOMOKU_ENGINE_H
#define GOMOKU_ENGINE_H

#include <stdint.h>

#if defined(_WIN32)
#if defined(GOMOKU_ENGINE_EXPORTS)
#define GOMOKU_API __declspec(dllexport)
#else
#define GOMOKU_API __declspec(dllimport)
#endif
#else
#define GOMOKU_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* Standard 15x15 Gomoku board dimensions. */
#define GOMOKU_BOARD_SIZE 15
#define GOMOKU_CELL_COUNT 225

/* Cell occupancy values matching BoardSnapshot.Cells (0 = empty, 1 = black, 2 = white). */
#define GOMOKU_CELL_EMPTY 0
#define GOMOKU_CELL_BLACK 1
#define GOMOKU_CELL_WHITE 2

/* Supported search strategy identifiers (fixed-width int32_t for ABI stability). */
enum gomoku_strategy_kind {
    GOMOKU_STRATEGY_RANDOM = 0,
    GOMOKU_STRATEGY_MINIMAX = 1
};

/* Rule variants matching C# RuleKind enum values. */
enum gomoku_rule_kind {
    GOMOKU_RULE_FREESTYLE = 0,
    GOMOKU_RULE_STANDARD = 1,
    GOMOKU_RULE_RENJU = 2
};

/* Status and error codes returned by native API functions. */
enum gomoku_status_code {
    GOMOKU_OK = 0,
    GOMOKU_ERR_INVALID_ARG = -1,
    GOMOKU_ERR_OUT_OF_MEMORY = -2,
    GOMOKU_ERR_NO_LEGAL_MOVE = -3,
    GOMOKU_ERR_CANCELLED = -4,
    GOMOKU_ERR_UNSUPPORTED = -5
};

/* Opaque engine handle owning all private workspace and PRNG state (no global mutable state). */
typedef struct gomoku_engine gomoku_engine_t;

/* Configuration passed to gomoku_engine_create(). */
typedef struct gomoku_engine_config {
    /* enum gomoku_strategy_kind */
    int32_t strategy;
    /* Search depth for tree algorithms (1..16; <= 0 uses strategy default). */
    int32_t max_depth;
    /* Chebyshev radius around existing stones (< 0 uses default 2; 0 = full board). */
    int32_t candidate_radius;
    /* Non-zero to seed PRNG deterministically with `seed`. */
    int32_t use_seed;
    /* Deterministic seed value when `use_seed != 0`. */
    uint64_t seed;
} gomoku_engine_config_t;

/* Per-move search request passed to gomoku_engine_search(). */
typedef struct gomoku_search_request {
    /* Required: 225-byte row-major 15x15 board (read-only). */
    const uint8_t *cells;
    /* Required: GOMOKU_CELL_BLACK (1) or GOMOKU_CELL_WHITE (2). */
    int32_t current_player;
    /* Number of stones currently on board (0..225). */
    int32_t move_count;
    /* enum gomoku_rule_kind */
    int32_t rule;
    /* Last move row * 15 + col, or -1 if board is empty. */
    int32_t last_move_index;
    /* Optional array of row * 15 + col indices to exclude. */
    const int32_t *rejected_indices;
    /* Length of rejected_indices (0 if none). */
    int32_t rejected_count;
    /* Optional soft time budget in ms (<= 0 means unlimited). */
    int32_t time_budget_ms;
    /* Optional cooperative cancellation flag (non-zero = stop). */
    const volatile int32_t *cancel_flag;
} gomoku_search_request_t;

/* Search output populated by gomoku_engine_search() on GOMOKU_OK. */
typedef struct gomoku_search_result {
    /* Chosen 0-based row (0..14). */
    int32_t best_row;
    /* Chosen 0-based col (0..14). */
    int32_t best_col;
    /* Static/search evaluation from current_player's perspective. */
    int32_t score;
    /* Search depth completed (0 for non-tree strategies). */
    int32_t depth_reached;
    /* Total search tree nodes evaluated during this call. */
    uint64_t nodes_visited;
} gomoku_search_result_t;

/* Returns the semantic version string of the native engine. */
GOMOKU_API const char *gomoku_engine_version(void);

/* Creates a new isolated engine instance. Returns NULL on invalid config or allocation failure. */
GOMOKU_API gomoku_engine_t *gomoku_engine_create(const gomoku_engine_config_t *config);

/* Destroys an engine instance created by gomoku_engine_create(). Safe to call with NULL. */
GOMOKU_API void gomoku_engine_destroy(gomoku_engine_t *engine);

/* Executes a synchronous search on the provided read-only board snapshot. */
GOMOKU_API int32_t gomoku_engine_search(gomoku_engine_t *engine,
                                        const gomoku_search_request_t *request,
                                        gomoku_search_result_t *out_result);

#ifdef __cplusplus
}
#endif

#endif /* GOMOKU_ENGINE_H */
