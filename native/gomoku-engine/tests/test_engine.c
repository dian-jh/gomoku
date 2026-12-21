#include "engine/board.h"
#include "engine/eval.h"
#include "gomoku_engine.h"

#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#define ASSERT_TRUE(cond)                                                                          \
    do {                                                                                           \
        if (!(cond)) {                                                                             \
            fprintf(stderr, "FAIL [%s:%d]: %s\n", __FILE__, __LINE__, #cond);                      \
            exit(1);                                                                               \
        }                                                                                          \
    } while (0)

#define ASSERT_EQ_INT(expected, actual)                                                            \
    do {                                                                                           \
        int32_t _e = (expected);                                                                   \
        int32_t _a = (actual);                                                                     \
        if (_e != _a) {                                                                            \
            fprintf(stderr, "FAIL [%s:%d]: expected %" PRId32 ", got %" PRId32 "\n", __FILE__,     \
                    __LINE__, _e, _a);                                                             \
            exit(1);                                                                               \
        }                                                                                          \
    } while (0)

static int32_t flat(int32_t row, int32_t col) {
    return row * GOMOKU_BOARD_SIZE + col;
}

static double now_ms(void) {
    struct timespec ts;
    timespec_get(&ts, TIME_UTC);
    return (double)ts.tv_sec * 1000.0 + (double)ts.tv_nsec / 1000000.0;
}

static gomoku_search_request_t make_request(const uint8_t *cells, int32_t player,
                                            int32_t move_count) {
    gomoku_search_request_t req;
    memset(&req, 0, sizeof(req));
    req.cells = cells;
    req.current_player = player;
    req.move_count = move_count;
    req.rule = GOMOKU_RULE_FREESTYLE;
    req.last_move_index = -1;
    return req;
}

static void test_api_validation(void) {
    gomoku_engine_destroy(NULL);
    ASSERT_TRUE(gomoku_engine_create(NULL) == NULL);

    gomoku_engine_config_t bad_cfg = {99, 2, 2, 0, 0};
    ASSERT_TRUE(gomoku_engine_create(&bad_cfg) == NULL);

    gomoku_engine_config_t cfg = {GOMOKU_STRATEGY_RANDOM, 0, 2, 1, 42};
    gomoku_engine_t *engine = gomoku_engine_create(&cfg);
    ASSERT_TRUE(engine != NULL);

    uint8_t cells[GOMOKU_CELL_COUNT] = {0};
    gomoku_search_request_t req = make_request(cells, GOMOKU_CELL_BLACK, 0);
    gomoku_search_result_t res;

    ASSERT_EQ_INT(GOMOKU_ERR_INVALID_ARG, gomoku_engine_search(NULL, &req, &res));
    ASSERT_EQ_INT(GOMOKU_ERR_INVALID_ARG, gomoku_engine_search(engine, NULL, &res));
    ASSERT_EQ_INT(GOMOKU_ERR_INVALID_ARG, gomoku_engine_search(engine, &req, NULL));

    req.current_player = 3;
    ASSERT_EQ_INT(GOMOKU_ERR_INVALID_ARG, gomoku_engine_search(engine, &req, &res));

    req.current_player = GOMOKU_CELL_BLACK;
    req.rule = 99;
    ASSERT_EQ_INT(GOMOKU_ERR_INVALID_ARG, gomoku_engine_search(engine, &req, &res));

    gomoku_engine_destroy(engine);
}

static void test_random_strategy(void) {
    gomoku_engine_config_t cfg = {GOMOKU_STRATEGY_RANDOM, 0, 0, 1, 2026};
    gomoku_engine_t *engine_a = gomoku_engine_create(&cfg);
    gomoku_engine_t *engine_b = gomoku_engine_create(&cfg);
    ASSERT_TRUE(engine_a != NULL && engine_b != NULL);

    /* Deterministic sequence with identical seed. */
    uint8_t cells_a[GOMOKU_CELL_COUNT] = {0};
    uint8_t cells_b[GOMOKU_CELL_COUNT] = {0};
    for (int32_t turn = 0; turn < 20; ++turn) {
        int32_t player = ((turn & 1) == 0) ? GOMOKU_CELL_BLACK : GOMOKU_CELL_WHITE;
        gomoku_search_request_t req_a = make_request(cells_a, player, turn);
        gomoku_search_request_t req_b = make_request(cells_b, player, turn);
        gomoku_search_result_t res_a;
        gomoku_search_result_t res_b;

        ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine_a, &req_a, &res_a));
        ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine_b, &req_b, &res_b));
        ASSERT_EQ_INT(res_a.best_row, res_b.best_row);
        ASSERT_EQ_INT(res_a.best_col, res_b.best_col);

        cells_a[flat(res_a.best_row, res_a.best_col)] = (uint8_t)player;
        cells_b[flat(res_b.best_row, res_b.best_col)] = (uint8_t)player;
    }

    /* Excludes rejected moves and ignores out-of-bounds indices. */
    uint8_t almost_full[GOMOKU_CELL_COUNT];
    memset(almost_full, GOMOKU_CELL_BLACK, sizeof(almost_full));
    almost_full[flat(0, 0)] = GOMOKU_CELL_EMPTY;
    almost_full[flat(14, 14)] = GOMOKU_CELL_EMPTY;
    almost_full[flat(7, 7)] = GOMOKU_CELL_EMPTY;
    uint8_t snapshot_copy[GOMOKU_CELL_COUNT];
    memcpy(snapshot_copy, almost_full, sizeof(almost_full));

    int32_t rejected[] = {flat(0, 0), flat(14, 14), -1, 999};
    gomoku_search_request_t req = make_request(almost_full, GOMOKU_CELL_WHITE, 222);
    req.rejected_indices = rejected;
    req.rejected_count = 4;
    gomoku_search_result_t res;

    ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine_a, &req, &res));
    ASSERT_EQ_INT(7, res.best_row);
    ASSERT_EQ_INT(7, res.best_col);
    ASSERT_TRUE(memcmp(snapshot_copy, almost_full, sizeof(almost_full)) == 0);

    /* All empty cells rejected -> GOMOKU_ERR_NO_LEGAL_MOVE. */
    int32_t all_rejected[] = {flat(0, 0), flat(14, 14), flat(7, 7)};
    req = make_request(almost_full, GOMOKU_CELL_WHITE, 222);
    req.rejected_indices = all_rejected;
    req.rejected_count = 3;
    ASSERT_EQ_INT(GOMOKU_ERR_NO_LEGAL_MOVE, gomoku_engine_search(engine_a, &req, &res));

    /* Full board -> GOMOKU_ERR_NO_LEGAL_MOVE. */
    almost_full[flat(0, 0)] = GOMOKU_CELL_BLACK;
    almost_full[flat(14, 14)] = GOMOKU_CELL_BLACK;
    almost_full[flat(7, 7)] = GOMOKU_CELL_WHITE;
    req = make_request(almost_full, GOMOKU_CELL_BLACK, 225);
    ASSERT_EQ_INT(GOMOKU_ERR_NO_LEGAL_MOVE, gomoku_engine_search(engine_a, &req, &res));

    /* Cooperative cancellation. */
    volatile int32_t cancel = 1;
    uint8_t empty[GOMOKU_CELL_COUNT] = {0};
    req = make_request(empty, GOMOKU_CELL_BLACK, 0);
    req.cancel_flag = &cancel;
    ASSERT_EQ_INT(GOMOKU_ERR_CANCELLED, gomoku_engine_search(engine_a, &req, &res));

    gomoku_engine_destroy(engine_a);
    gomoku_engine_destroy(engine_b);
}

static void test_eval_zero_sum(void) {
    uint8_t cells[GOMOKU_CELL_COUNT] = {0};
    cells[flat(7, 6)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 7)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 8)] = GOMOKU_CELL_BLACK;
    cells[flat(8, 7)] = GOMOKU_CELL_WHITE;
    cells[flat(9, 7)] = GOMOKU_CELL_WHITE;

    gomoku_board_t board;
    ASSERT_TRUE(gomoku_board_load(&board, cells));
    int32_t black_eval = gomoku_eval_board(&board, GOMOKU_CELL_BLACK);
    int32_t white_eval = gomoku_eval_board(&board, GOMOKU_CELL_WHITE);

    ASSERT_TRUE(black_eval > 0);
    ASSERT_EQ_INT(-black_eval, white_eval);
}

static void test_minimax_tactics(void) {
    gomoku_engine_config_t cfg = {GOMOKU_STRATEGY_MINIMAX, 2, 2, 0, 0};
    gomoku_engine_t *engine = gomoku_engine_create(&cfg);
    ASSERT_TRUE(engine != NULL);

    /* 1. Empty board -> Tengen (7, 7). */
    uint8_t cells[GOMOKU_CELL_COUNT] = {0};
    gomoku_search_request_t req = make_request(cells, GOMOKU_CELL_BLACK, 0);
    gomoku_search_result_t res;
    ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine, &req, &res));
    ASSERT_EQ_INT(7, res.best_row);
    ASSERT_EQ_INT(7, res.best_col);

    /* 2. Immediate 1-move win (Black has 4 in a row at row 7, cols 5..8, blocked at 4). */
    memset(cells, 0, sizeof(cells));
    cells[flat(7, 4)] = GOMOKU_CELL_WHITE;
    cells[flat(7, 5)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 6)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 7)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 8)] = GOMOKU_CELL_BLACK;
    cells[flat(6, 5)] = GOMOKU_CELL_WHITE;
    cells[flat(6, 6)] = GOMOKU_CELL_WHITE;
    cells[flat(6, 7)] = GOMOKU_CELL_WHITE;

    uint8_t copy[GOMOKU_CELL_COUNT];
    memcpy(copy, cells, sizeof(cells));

    req = make_request(cells, GOMOKU_CELL_BLACK, 8);
    ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine, &req, &res));
    ASSERT_EQ_INT(7, res.best_row);
    ASSERT_EQ_INT(9, res.best_col);
    ASSERT_EQ_INT(GOMOKU_SCORE_WIN - 1, res.score);
    ASSERT_TRUE(memcmp(copy, cells, sizeof(cells)) == 0);

    /* 3. Must-block defense (Black threatens 5 at (7, 9); White to move must block at (7, 9)). */
    req = make_request(cells, GOMOKU_CELL_WHITE, 8);
    ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine, &req, &res));
    ASSERT_EQ_INT(7, res.best_row);
    ASSERT_EQ_INT(9, res.best_col);

    /* 4. Rejecting (7, 9) forces another legal move without crashing. */
    int32_t rejected[] = {flat(7, 9)};
    req.rejected_indices = rejected;
    req.rejected_count = 1;
    ASSERT_EQ_INT(GOMOKU_OK, gomoku_engine_search(engine, &req, &res));
    ASSERT_TRUE(!(res.best_row == 7 && res.best_col == 9));

    /* 5. Cooperative cancellation. */
    volatile int32_t cancel = 1;
    req = make_request(cells, GOMOKU_CELL_WHITE, 8);
    req.cancel_flag = &cancel;
    ASSERT_EQ_INT(GOMOKU_ERR_CANCELLED, gomoku_engine_search(engine, &req, &res));

    gomoku_engine_destroy(engine);
}

static void benchmark_minimax_baseline(void) {
    /* Balanced 6-stone opening position (no immediate 1-ply win). */
    uint8_t cells[GOMOKU_CELL_COUNT] = {0};
    cells[flat(7, 7)] = GOMOKU_CELL_BLACK;
    cells[flat(7, 8)] = GOMOKU_CELL_WHITE;
    cells[flat(8, 7)] = GOMOKU_CELL_BLACK;
    cells[flat(6, 7)] = GOMOKU_CELL_WHITE;
    cells[flat(8, 8)] = GOMOKU_CELL_BLACK;
    cells[flat(6, 8)] = GOMOKU_CELL_WHITE;

    struct {
        const char *label;
        int32_t depth;
        int32_t radius;
    } cases[] = {
        {"Minimax d=1, radius=2", 1, 2},
        {"Minimax d=2, radius=2", 2, 2},
        {"Minimax d=3, radius=2", 3, 2},
        {"Minimax d=2, full-board (radius=0)", 2, 0},
    };

    printf("\n=== Pure Minimax (Unpruned) Baseline Performance ===\n");
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); ++i) {
        gomoku_engine_config_t cfg = {GOMOKU_STRATEGY_MINIMAX, cases[i].depth, cases[i].radius, 0,
                                      0};
        gomoku_engine_t *engine = gomoku_engine_create(&cfg);
        ASSERT_TRUE(engine != NULL);

        gomoku_search_request_t req = make_request(cells, GOMOKU_CELL_BLACK, 6);
        gomoku_search_result_t res;

        double t0 = now_ms();
        int32_t rc = gomoku_engine_search(engine, &req, &res);
        double elapsed_ms = now_ms() - t0;

        ASSERT_EQ_INT(GOMOKU_OK, rc);
        double nps = (elapsed_ms > 0.001) ? ((double)res.nodes_visited / (elapsed_ms / 1000.0))
                                          : 0.0;
        printf("  %-36s | move=(%2" PRId32 ",%2" PRId32 ") | score=%7" PRId32
               " | nodes=%9" PRIu64 " | time=%8.2f ms | NPS=%.0f\n",
               cases[i].label, res.best_row, res.best_col, res.score, res.nodes_visited, elapsed_ms,
               nps);

        gomoku_engine_destroy(engine);
    }
}

int main(void) {
    test_api_validation();
    test_random_strategy();
    test_eval_zero_sum();
    test_minimax_tactics();
    benchmark_minimax_baseline();
    printf("PASS: all gomoku_engine C11 tests succeeded.\n");
    return 0;
}
