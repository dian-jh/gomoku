#ifndef GOMOKU_ENGINE_H
#define GOMOKU_ENGINE_H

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

/* Returns the semantic version string of the native engine. */
GOMOKU_API const char *gomoku_engine_version(void);

#ifdef __cplusplus
}
#endif

#endif /* GOMOKU_ENGINE_H */
