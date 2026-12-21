#ifndef GOMOKU_ENGINE_BOARD_H
#define GOMOKU_ENGINE_BOARD_H

#include "gomoku_engine.h"

#include <stdbool.h>
#include <stdint.h>

/*
 * Private 17x17 sentinel board layout used inside the native engine workspace.
 * Outer perimeter cells hold GOMOKU_SENTINEL (-1) so 4-direction line scans
 * stop automatically without explicit bounds checks.
 *
 * Coordinate mapping:
 *   logical (row, col) in 0..14 -> padded (row + 1, col + 1)
 *   internal index = (row + 1) * 17 + (col + 1)
 */
#define GOMOKU_PADDED_STRIDE 17
#define GOMOKU_PADDED_CELLS (GOMOKU_PADDED_STRIDE * GOMOKU_PADDED_STRIDE)
#define GOMOKU_SENTINEL (-1)

/* Four directional strides on the 17x17 sentinel grid: E, S, SE, SW. */
#define GOMOKU_DIR_COUNT 4

typedef struct gomoku_board {
    /* 17x17 grid: -1 = border sentinel, 0 = empty, 1 = black, 2 = white. */
    int8_t cells[GOMOKU_PADDED_CELLS];
    /* Total stones currently placed on the 15x15 playable interior. */
    int32_t stone_count;
} gomoku_board_t;

static inline int32_t gomoku_to_internal_idx(int32_t row, int32_t col) {
    return (row + 1) * GOMOKU_PADDED_STRIDE + (col + 1);
}

static inline int32_t gomoku_flat_to_internal_idx(int32_t flat_idx) {
    int32_t row = flat_idx / GOMOKU_BOARD_SIZE;
    int32_t col = flat_idx % GOMOKU_BOARD_SIZE;
    return gomoku_to_internal_idx(row, col);
}

static inline int32_t gomoku_opponent(int32_t player) {
    return (player == GOMOKU_CELL_BLACK) ? GOMOKU_CELL_WHITE : GOMOKU_CELL_BLACK;
}

/* Copies a read-only 225-byte 15x15 snapshot into the private 17x17 sentinel board. */
bool gomoku_board_load(gomoku_board_t *board, const uint8_t *snapshot_cells);

/* Places a stone on an empty cell in O(1). Caller guarantees cell is empty. */
void gomoku_board_make_move(gomoku_board_t *board, int32_t row, int32_t col, int32_t player);

/* Reverts a previously placed stone in O(1). */
void gomoku_board_unmake_move(gomoku_board_t *board, int32_t row, int32_t col);

/* Returns true if the stone at (row, col) forms a winning line under `rule`. */
bool gomoku_board_is_winning_move(const gomoku_board_t *board, int32_t row, int32_t col,
                                  int32_t player, int32_t rule);

/*
 * Generates legal empty candidate moves as flat 0..224 indices into `out_moves`.
 * - If `rejected_mask` is non-NULL (length 225), masked cells are excluded.
 * - If `radius > 0` and the board has stones, only empty cells within Chebyshev
 *   distance `radius` of an existing stone are included.
 * - If `radius == 0`, all unmasked empty cells are included.
 * - On an empty board with `radius > 0`, returns the center cell (7, 7) unless rejected.
 * Returns the number of generated moves (0..225).
 */
int32_t gomoku_board_generate_candidates(const gomoku_board_t *board, const uint8_t *rejected_mask,
                                         int32_t radius, uint8_t *out_moves);

#endif /* GOMOKU_ENGINE_BOARD_H */
