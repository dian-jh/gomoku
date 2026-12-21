#include "engine/eval.h"

/*
 * Pattern weight hierarchy (ordered strictly by tactical severity):
 *   FIVE       >> OPEN_FOUR >> HALF_FOUR > OPEN_THREE >> HALF_THREE > OPEN_TWO > HALF_TWO
 *
 * Keeping a clean separation between tiers guarantees that, for example,
 * blocking an opponent's open three or four takes priority over building
 * multiple disconnected twos.
 */
enum {
    SCORE_FIVE = 1000000,
    SCORE_OPEN_FOUR = 100000,
    SCORE_HALF_FOUR = 10000,
    SCORE_OPEN_THREE = 5000,
    SCORE_HALF_THREE = 500,
    SCORE_OPEN_TWO = 200,
    SCORE_HALF_TWO = 30,
    SCORE_OPEN_ONE = 10,
    SCORE_HALF_ONE = 2
};

static inline int32_t score_run(int32_t run_len, int32_t open_ends) {
    if (run_len >= 5) {
        return SCORE_FIVE;
    }
    if (open_ends == 0) {
        return 0;
    }

    switch (run_len) {
    case 4:
        return (open_ends == 2) ? SCORE_OPEN_FOUR : SCORE_HALF_FOUR;
    case 3:
        return (open_ends == 2) ? SCORE_OPEN_THREE : SCORE_HALF_THREE;
    case 2:
        return (open_ends == 2) ? SCORE_OPEN_TWO : SCORE_HALF_TWO;
    default:
        return (open_ends == 2) ? SCORE_OPEN_ONE : SCORE_HALF_ONE;
    }
}

/*
 * Evaluates a single line starting at padded index `start` with stride `step`
 * until hitting GOMOKU_SENTINEL (-1). Accumulates scores into black_score and
 * white_score in a single forward pass.
 */
static void eval_line(const int8_t *cells, int32_t start, int32_t step, int32_t *black_score,
                      int32_t *white_score) {
    int32_t pos = start;

    while (cells[pos] != GOMOKU_SENTINEL) {
        int8_t stone = cells[pos];
        if (stone == GOMOKU_CELL_EMPTY) {
            pos += step;
            continue;
        }

        int32_t open_before = (cells[pos - step] == GOMOKU_CELL_EMPTY) ? 1 : 0;
        int32_t run_len = 0;

        while (cells[pos] == stone) {
            run_len++;
            pos += step;
        }

        int32_t open_after = (cells[pos] == GOMOKU_CELL_EMPTY) ? 1 : 0;
        int32_t pts = score_run(run_len, open_before + open_after);

        if (stone == GOMOKU_CELL_BLACK) {
            *black_score += pts;
        } else {
            *white_score += pts;
        }
    }
}

/* Small positional tie-breaker favoring central control over edges/corners. */
static void eval_center_bias(const gomoku_board_t *board, int32_t *black_score,
                             int32_t *white_score) {
    const int32_t center = GOMOKU_BOARD_SIZE / 2;

    for (int32_t row = 0; row < GOMOKU_BOARD_SIZE; ++row) {
        int32_t dr = (row > center) ? (row - center) : (center - row);
        int32_t row_base = (row + 1) * GOMOKU_PADDED_STRIDE + 1;

        for (int32_t col = 0; col < GOMOKU_BOARD_SIZE; ++col) {
            int8_t stone = board->cells[row_base + col];
            if (stone == GOMOKU_CELL_EMPTY) {
                continue;
            }

            int32_t dc = (col > center) ? (col - center) : (center - col);
            int32_t dist = (dr > dc) ? dr : dc;
            int32_t bonus = center - dist; /* 7 at Tengen (7,7), 0 on outer rim. */

            if (stone == GOMOKU_CELL_BLACK) {
                *black_score += bonus;
            } else {
                *white_score += bonus;
            }
        }
    }
}

int32_t gomoku_eval_board(const gomoku_board_t *board, int32_t perspective_player) {
    const int8_t *cells = board->cells;
    int32_t black_score = 0;
    int32_t white_score = 0;

    /* 1. Horizontal rows (15 lines, step = +1). */
    for (int32_t row = 0; row < GOMOKU_BOARD_SIZE; ++row) {
        eval_line(cells, gomoku_to_internal_idx(row, 0), 1, &black_score, &white_score);
    }

    /* 2. Vertical columns (15 lines, step = +17). */
    for (int32_t col = 0; col < GOMOKU_BOARD_SIZE; ++col) {
        eval_line(cells, gomoku_to_internal_idx(0, col), GOMOKU_PADDED_STRIDE, &black_score,
                  &white_score);
    }

    /* 3. Main diagonals of length >= 5 (21 lines, step = +18). */
    const int32_t diag_se = GOMOKU_PADDED_STRIDE + 1;
    for (int32_t col = 0; col <= GOMOKU_BOARD_SIZE - 5; ++col) {
        eval_line(cells, gomoku_to_internal_idx(0, col), diag_se, &black_score, &white_score);
    }
    for (int32_t row = 1; row <= GOMOKU_BOARD_SIZE - 5; ++row) {
        eval_line(cells, gomoku_to_internal_idx(row, 0), diag_se, &black_score, &white_score);
    }

    /* 4. Anti-diagonals of length >= 5 (21 lines, step = +16). */
    const int32_t diag_sw = GOMOKU_PADDED_STRIDE - 1;
    for (int32_t col = 4; col < GOMOKU_BOARD_SIZE; ++col) {
        eval_line(cells, gomoku_to_internal_idx(0, col), diag_sw, &black_score, &white_score);
    }
    for (int32_t row = 1; row <= GOMOKU_BOARD_SIZE - 5; ++row) {
        eval_line(cells, gomoku_to_internal_idx(row, GOMOKU_BOARD_SIZE - 1), diag_sw, &black_score,
                  &white_score);
    }

    /* 5. Mild center-proximity tie-breaker. */
    eval_center_bias(board, &black_score, &white_score);

    if (perspective_player == GOMOKU_CELL_BLACK) {
        return black_score - white_score;
    }
    return white_score - black_score;
}
