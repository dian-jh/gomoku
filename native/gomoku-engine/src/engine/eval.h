#ifndef GOMOKU_ENGINE_EVAL_H
#define GOMOKU_ENGINE_EVAL_H

#include "engine/board.h"

#include <stdint.h>

/*
 * Terminal win/loss score magnitude.
 * Must exceed any possible sum of non-terminal pattern scores so forced wins
 * always dominate heuristic positions. Ply distance is subtracted from wins
 * (and added to losses) to prefer faster mates and delay defeats.
 */
#define GOMOKU_SCORE_WIN 10000000
#define GOMOKU_SCORE_INF 20000000

/*
 * Static heuristic evaluation of `board` from `perspective_player`'s viewpoint.
 * Positive scores favor `perspective_player`; negative scores favor the opponent.
 * Evaluation is strictly zero-sum: eval(board, BLACK) == -eval(board, WHITE).
 */
int32_t gomoku_eval_board(const gomoku_board_t *board, int32_t perspective_player);

#endif /* GOMOKU_ENGINE_EVAL_H */
