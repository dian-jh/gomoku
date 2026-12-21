#include "engine/board.h"
#include "engine/eval.h"
#include "engine/internal.h"

#include <stdbool.h>
#include <stdint.h>
#include <time.h>

/* Poll cancel_flag and soft time deadline every 1024 visited nodes. */
#define GOMOKU_POLL_NODE_MASK 1023u

typedef struct minimax_ctx {
    gomoku_board_t *board;
    int32_t root_player;
    int32_t rule;
    int32_t candidate_radius;
    const volatile int32_t *cancel_flag;
    int64_t deadline_ms;
    bool has_deadline;
    bool cancelled;
    bool time_exceeded;
    uint64_t nodes_visited;
} minimax_ctx_t;

static int64_t now_utc_ms(void) {
    struct timespec ts;
    if (timespec_get(&ts, TIME_UTC) != TIME_UTC) {
        return 0;
    }
    return (int64_t)ts.tv_sec * 1000 + (int64_t)(ts.tv_nsec / 1000000);
}

static bool should_abort_search(minimax_ctx_t *ctx) {
    if (ctx->cancelled || ctx->time_exceeded) {
        return true;
    }

    if ((ctx->nodes_visited & GOMOKU_POLL_NODE_MASK) != 0u) {
        return false;
    }

    if (gomoku_is_cancelled(ctx->cancel_flag)) {
        ctx->cancelled = true;
        return true;
    }

    if (ctx->has_deadline && now_utc_ms() >= ctx->deadline_ms) {
        ctx->time_exceeded = true;
        return true;
    }

    return false;
}

/*
 * Pure unpruned Minimax recursion (no Alpha-Beta pruning by design).
 *
 * Alternates between:
 *   - Maximizing ply (side_to_move == root_player): chooses max child score.
 *   - Minimizing ply (side_to_move != root_player): chooses min child score.
 *
 * Terminal wins/losses are scored as +/-(GOMOKU_SCORE_WIN - ply) so the
 * engine prefers shorter winning lines and resists longer losing lines.
 */
static int32_t minimax_node(minimax_ctx_t *ctx, int32_t depth_remaining, int32_t ply,
                            int32_t side_to_move, bool is_maximizing) {
    ctx->nodes_visited++;

    if (should_abort_search(ctx)) {
        return 0;
    }

    if (depth_remaining <= 0) {
        return gomoku_eval_board(ctx->board, ctx->root_player);
    }

    if (ctx->board->stone_count >= GOMOKU_CELL_COUNT) {
        return 0;
    }

    uint8_t moves[GOMOKU_CELL_COUNT];
    int32_t move_count =
        gomoku_board_generate_candidates(ctx->board, NULL, ctx->candidate_radius, moves);
    if (move_count == 0) {
        return 0;
    }

    int32_t best_score = is_maximizing ? -GOMOKU_SCORE_INF : GOMOKU_SCORE_INF;
    int32_t next_player = gomoku_opponent(side_to_move);

    for (int32_t i = 0; i < move_count; ++i) {
        int32_t flat_idx = (int32_t)moves[i];
        int32_t row = flat_idx / GOMOKU_BOARD_SIZE;
        int32_t col = flat_idx % GOMOKU_BOARD_SIZE;

        gomoku_board_make_move(ctx->board, row, col, side_to_move);

        int32_t child_score;
        if (gomoku_board_is_winning_move(ctx->board, row, col, side_to_move, ctx->rule)) {
            int32_t mate_score = GOMOKU_SCORE_WIN - (ply + 1);
            child_score = is_maximizing ? mate_score : -mate_score;
            ctx->nodes_visited++;
        } else if (ctx->board->stone_count >= GOMOKU_CELL_COUNT) {
            child_score = 0;
            ctx->nodes_visited++;
        } else {
            child_score =
                minimax_node(ctx, depth_remaining - 1, ply + 1, next_player, !is_maximizing);
        }

        gomoku_board_unmake_move(ctx->board, row, col);

        if (ctx->cancelled || ctx->time_exceeded) {
            return best_score;
        }

        if (is_maximizing) {
            if (child_score > best_score) {
                best_score = child_score;
            }
        } else {
            if (child_score < best_score) {
                best_score = child_score;
            }
        }
    }

    return best_score;
}

int32_t gomoku_search_minimax(gomoku_engine_t *engine, const gomoku_search_request_t *request,
                              gomoku_search_result_t *out_result) {
    if (gomoku_is_cancelled(request->cancel_flag)) {
        return GOMOKU_ERR_CANCELLED;
    }

    if (!gomoku_board_load(&engine->board, request->cells)) {
        return GOMOKU_ERR_INVALID_ARG;
    }

    uint8_t rejected_mask[GOMOKU_CELL_COUNT];
    gomoku_build_rejected_mask(request, rejected_mask);

    uint8_t root_moves[GOMOKU_CELL_COUNT];
    int32_t root_count = gomoku_board_generate_candidates(&engine->board, rejected_mask,
                                                          engine->candidate_radius, root_moves);
    if (root_count == 0) {
        return GOMOKU_ERR_NO_LEGAL_MOVE;
    }

    /* Fast path: only one legal candidate (e.g. Tengen on an empty board). */
    if (root_count == 1) {
        int32_t only_flat = (int32_t)root_moves[0];
        out_result->best_row = only_flat / GOMOKU_BOARD_SIZE;
        out_result->best_col = only_flat % GOMOKU_BOARD_SIZE;
        out_result->score = 0;
        out_result->depth_reached = 1;
        out_result->nodes_visited = 1;
        return GOMOKU_OK;
    }

    minimax_ctx_t ctx;
    ctx.board = &engine->board;
    ctx.root_player = request->current_player;
    ctx.rule = request->rule;
    ctx.candidate_radius = engine->candidate_radius;
    ctx.cancel_flag = request->cancel_flag;
    ctx.has_deadline = (request->time_budget_ms > 0);
    ctx.deadline_ms = ctx.has_deadline ? (now_utc_ms() + (int64_t)request->time_budget_ms) : 0;
    ctx.cancelled = false;
    ctx.time_exceeded = false;
    ctx.nodes_visited = 1; /* Count root node. */

    int32_t best_flat = (int32_t)root_moves[0];
    int32_t best_score = -GOMOKU_SCORE_INF;
    int32_t opponent = gomoku_opponent(ctx.root_player);

    for (int32_t i = 0; i < root_count; ++i) {
        if (gomoku_is_cancelled(ctx.cancel_flag)) {
            return GOMOKU_ERR_CANCELLED;
        }

        int32_t flat_idx = (int32_t)root_moves[i];
        int32_t row = flat_idx / GOMOKU_BOARD_SIZE;
        int32_t col = flat_idx % GOMOKU_BOARD_SIZE;

        gomoku_board_make_move(ctx.board, row, col, ctx.root_player);

        int32_t score;
        if (gomoku_board_is_winning_move(ctx.board, row, col, ctx.root_player, ctx.rule)) {
            score = GOMOKU_SCORE_WIN - 1;
            ctx.nodes_visited++;
        } else if (ctx.board->stone_count >= GOMOKU_CELL_COUNT) {
            score = 0;
            ctx.nodes_visited++;
        } else {
            score = minimax_node(&ctx, engine->max_depth - 1, 1, opponent, false);
        }

        gomoku_board_unmake_move(ctx.board, row, col);

        if (ctx.cancelled) {
            return GOMOKU_ERR_CANCELLED;
        }

        if (score > best_score) {
            best_score = score;
            best_flat = flat_idx;
        }

        /* Immediate 1-ply win cannot be beaten by any other root move. */
        if (best_score == GOMOKU_SCORE_WIN - 1) {
            break;
        }

        if (ctx.time_exceeded) {
            break;
        }
    }

    out_result->best_row = best_flat / GOMOKU_BOARD_SIZE;
    out_result->best_col = best_flat % GOMOKU_BOARD_SIZE;
    out_result->score = best_score;
    out_result->depth_reached = engine->max_depth;
    out_result->nodes_visited = ctx.nodes_visited;
    return GOMOKU_OK;
}
