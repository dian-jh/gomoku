namespace Gomoku.Benchmark;

/// <summary>
/// Exports a <see cref="BenchmarkReport"/> to a text output stream in a specific format (such as CSV).
/// </summary>
public interface IBenchmarkReportExporter
{
    /// <summary>
    /// Gets the canonical format identifier produced by this exporter (for example, <c>"csv"</c>).
    /// </summary>
    string Format { get; }

    /// <summary>
    /// Writes the formatted benchmark report to <paramref name="writer"/>.
    /// </summary>
    /// <param name="report">The benchmark report to export.</param>
    /// <param name="writer">The destination text writer.</param>
    /// <param name="ct">Cancellation token used to cancel the export operation.</param>
    /// <returns>A task that completes when the report has been written.</returns>
    Task ExportAsync(
        BenchmarkReport report,
        TextWriter writer,
        CancellationToken ct = default);
}
