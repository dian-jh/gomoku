using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gomoku.Ai.Native;

internal static unsafe partial class NativeMethods
{
    private const string LibraryName = "gomoku_engine";

    internal const int StatusOk = 0;
    internal const int StatusInvalidArg = -1;
    internal const int StatusOutOfMemory = -2;
    internal const int StatusNoLegalMove = -3;
    internal const int StatusCancelled = -4;
    internal const int StatusUnsupported = -5;

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeEngineConfig
    {
        public int Strategy;
        public int MaxDepth;
        public int CandidateRadius;
        public int UseSeed;
        public ulong Seed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeSearchRequest
    {
        public byte* Cells;
        public int CurrentPlayer;
        public int MoveCount;
        public int Rule;
        public int LastMoveIndex;
        public int* RejectedIndices;
        public int RejectedCount;
        public int TimeBudgetMs;
        public int* CancelFlag;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeSearchResult
    {
        public int BestRow;
        public int BestCol;
        public int Score;
        public int DepthReached;
        public ulong NodesVisited;
    }

    [LibraryImport(LibraryName, EntryPoint = "gomoku_engine_version")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial nint Version();

    [LibraryImport(LibraryName, EntryPoint = "gomoku_engine_create")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial EngineSafeHandle Create(in NativeEngineConfig config);

    [LibraryImport(LibraryName, EntryPoint = "gomoku_engine_destroy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial void Destroy(nint engine);

    [LibraryImport(LibraryName, EntryPoint = "gomoku_engine_search")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int Search(
        EngineSafeHandle engine,
        in NativeSearchRequest request,
        out NativeSearchResult result);
}
