#include "engine/board.h"

#include <string.h>

static const int32_t k_dir_steps[GOMOKU_DIR_COUNT] = {
    1,                        /* Horizontal (East) */
    GOMOKU_PADDED_STRIDE,     /* Vertical (South) */
    GOMOKU_PADDED_STRIDE + 1, /* Main diagonal (South-East) */
    GOMOKU_PADDED_STRIDE - 1  /* Anti-diagonal (South-West) */
};

bool gomoku_board_load(gomoku_board_t *board, const uint8_t *snapshot_cells) {
    if (board == NULL || snapshot_cells == NULL) {
        return false;
    }

    memset(board->cells, GOMOKU_SENTINEL, sizeof(board->cells));
    board->stone_count = 0;

    for (int32_t row = 0; row < GOMOKU_BOARD_SIZE; ++row) {
        int32_t dst_row_offset = (row + 1) * GOMOKU_PADDED_STRIDE + 1;
        int32_t src_row_offset = row * GOMOKU_BOARD_SIZE;

        for (int32_t col = 0; col < GOMOKU_BOARD_SIZE; ++col) {
            uint8_t value = snapshot_cells[src_row_offset + col];
            if (value > GOMOKU_CELL_WHITE) {
                return false;
            }
            board->cells[dst_row_offset + col] = (int8_t)value;
            if (value != GOMOKU_CELL_EMPTY) {
                board->stone_count++;
            }
        }
    }

    return true;
}

void gomoku_board_make_move(gomoku_board_t *board, int32_t row, int32_t col, int32_t player) {
    int32_t idx = gomoku_to_internal_idx(row, col);
    board->cells[idx] = (int8_t)player;
    board->stone_count++;
}

void gomoku_board_unmake_move(gomoku_board_t *board, int32_t row, int32_t col) {
    int32_t idx = gomoku_to_internal_idx(row, col);
    board->cells[idx] = GOMOKU_CELL_EMPTY;
    board->stone_count--;
}

bool gomoku_board_is_winning_move(const gomoku_board_t *board, int32_t row, int32_t col,
                                  int32_t player, int32_t rule) {
    const int8_t target = (int8_t)player;
    const int32_t origin = gomoku_to_internal_idx(row, col);
    const bool exact_five = (rule == GOMOKU_RULE_STANDARD) ||
                            (rule == GOMOKU_RULE_RENJU && player == GOMOKU_CELL_BLACK);

    for (int32_t d = 0; d < GOMOKU_DIR_COUNT; ++d) {
        int32_t step = k_dir_steps[d];
        int32_t count = 1;

        int32_t pos = origin + step;
        while (board->cells[pos] == target) {
            count++;
            pos += step;
        }

        pos = origin - step;
        while (board->cells[pos] == target) {
            count++;
            pos -= step;
        }

        if (exact_five) {
            if (count == 5) {
                return true;
            }
        } else {
            if (count >= 5) {
                return true;
            }
        }
    }

    return false;
}

static bool has_stone_within_radius(const gomoku_board_t *board, int32_t row, int32_t col,
                                    int32_t radius) {
    int32_t r_min = (row - radius < 0) ? 0 : (row - radius);
    int32_t r_max = (row + radius >= GOMOKU_BOARD_SIZE) ? (GOMOKU_BOARD_SIZE - 1) : (row + radius);
    int32_t c_min = (col - radius < 0) ? 0 : (col - radius);
    int32_t c_max = (col + radius >= GOMOKU_BOARD_SIZE) ? (GOMOKU_BOARD_SIZE - 1) : (col + radius);

    for (int32_t r = r_min; r <= r_max; ++r) {
        int32_t row_base = (r + 1) * GOMOKU_PADDED_STRIDE + 1;
        for (int32_t c = c_min; c <= c_max; ++c) {
            if (board->cells[row_base + c] != GOMOKU_CELL_EMPTY) {
                return true;
            }
        }
    }
    return false;
}

int32_t gomoku_board_generate_candidates(const gomoku_board_t *board, const uint8_t *rejected_mask,
                                         int32_t radius, uint8_t *out_moves) {
    /* On an empty board with neighborhood search, prefer the center (Tengen, 7,7). */
    if (board->stone_count == 0 && radius > 0) {
        int32_t center_flat = (GOMOKU_BOARD_SIZE / 2) * GOMOKU_BOARD_SIZE + (GOMOKU_BOARD_SIZE / 2);
        if (rejected_mask == NULL || rejected_mask[center_flat] == 0) {
            out_moves[0] = (uint8_t)center_flat;
            return 1;
        }
    }

    int32_t count = 0;
    for (int32_t row = 0; row < GOMOKU_BOARD_SIZE; ++row) {
        int32_t padded_row = (row + 1) * GOMOKU_PADDED_STRIDE + 1;
        int32_t flat_row = row * GOMOKU_BOARD_SIZE;

        for (int32_t col = 0; col < GOMOKU_BOARD_SIZE; ++col) {
            if (board->cells[padded_row + col] != GOMOKU_CELL_EMPTY) {
                continue;
            }

            int32_t flat_idx = flat_row + col;
            if (rejected_mask != NULL && rejected_mask[flat_idx] != 0) {
                continue;
            }

            if (radius > 0 && board->stone_count > 0 &&
                !has_stone_within_radius(board, row, col, radius)) {
                continue;
            }

            out_moves[count++] = (uint8_t)flat_idx;
        }
    }

    /* Fallback: if neighborhood filter yielded nothing (e.g. all neighbors rejected), scan all. */
    if (count == 0 && radius > 0) {
        return gomoku_board_generate_candidates(board, rejected_mask, 0, out_moves);
    }

    return count;
}
