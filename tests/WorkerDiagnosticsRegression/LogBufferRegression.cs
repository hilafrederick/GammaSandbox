using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using GammaSandbox.Services;

internal static partial class Program
{
    private static void CheckLogBuffer()
    {
        var jobs = new ConcurrentQueue<Action>();
        var log = new WorkerLogBuffer(jobs.Enqueue);
        int batches = 0;
        log.Changed += added =>
        {
            Require(added is >= 0 and <= WorkerLogBuffer.BatchSize, "Unbounded dispatch");
            batches++;
        };
        void Drain()
        {
            while (jobs.TryDequeue(out var job))
            {
                Require(jobs.IsEmpty, "More than one drain was outstanding");
                job();
                Require(log.Records.Count <= WorkerLogBuffer.MaxRecords && log.RetainedBytes <= WorkerLogBuffer.MaxBytes &&
                    log.RetainedBytes == 2 * log.Records.Sum(row => row.Text.Length), "Incorrect retained text budget");
            }
            Require(log.PendingCount == 0 && log.PendingBytes == 0, "Lost dispatcher wake-up");
        }

        log.AddStartup("fallback", WorkerLogSeverity.Warning);
        var start = DateTimeOffset.UtcNow;
        log.BeginOperation("MCA Run");
        log.Receive("  verbatim 😃\t", WorkerLogSource.Stderr);
        log.BeginOperation("Trace");
        log.Receive("[STDERR] stdout text");
        Drain();
        Require(log.Records[0] is { OperationId: 0, Severity: WorkerLogSeverity.Warning } &&
            log.Records[2] is { Sequence: 3, OperationId: 1, Source: WorkerLogSource.Stderr,
                Severity: WorkerLogSeverity.Unknown, Text: "  verbatim 😃\t" } stderr && stderr.Received >= start &&
            log.Records[4] is { OperationId: 2, Source: WorkerLogSource.Stdout, Severity: WorkerLogSeverity.Unknown },
            "Messages were retagged or changed while queued");

        batches = 0;
        Parallel.For(0, 30000, i => log.Receive("worker " + i));
        Require(log.PendingCount == 5000 && log.PendingBytes <= WorkerLogBuffer.MaxBytes && jobs.Count == 1,
            "A stalled UI did not bound the incoming burst");
        Drain();
        Require(batches == 25 && log.Records.Count == 5000 && log.Records[0].Text == "fallback" &&
            log.Records.Skip(1).Select(x => x.Sequence).SequenceEqual(Enumerable.Range(25007, 4999).Select(n => (long)n)) &&
            log.Omitted == 25005, "Concurrent ordering, startup retention or omission count");
        long watermark = log.LastSequence;
        log.Receive("after watermark");
        Drain();
        log.ClearThrough(watermark);
        Require(log.Omitted == 0 && log.Records.Single().Text == "after watermark", "Clear removed a later line");
        for (int i = 0; i < 300; i++) log.Receive("discard");
        watermark = log.LastSequence;
        log.Receive("keep");
        log.ClearThrough(watermark);
        Drain();
        Require(log.Records.Single().Text == "keep" && log.Omitted == 0, "Old pending entries reappeared after clear");

        string longLine = new string('a', 1024 * 1024 - 1) + "Ω";
        log.Receive(longLine);
        log.Receive(longLine);
        log.Receive(longLine);
        log.Receive(longLine + longLine + "!");
        Require(log.PendingBytes == WorkerLogBuffer.MaxBytes && log.PendingCount == 2,
            "Oversized line displaced valid records or pending byte budget exceeded");
        Drain();
        Require(log.Omitted == 3 && log.Records.Count == 2 && log.Records.All(row => row.Text == longLine) &&
            log.RetainedBytes == WorkerLogBuffer.MaxBytes, "Long line split, silently lost or miscounted");
        log.ClearThrough(log.LastSequence);

        var send = Task.Run(() => Parallel.For(0, 50000, i => log.Receive(i.ToString())));
        while (!send.IsCompleted)
        {
            if (jobs.TryDequeue(out var job)) job();
        }
        send.GetAwaiter().GetResult();
        Drain();
        Require(log.Omitted == 45000 && log.Records.Count == 5000 && log.Records.Last().Sequence == log.LastSequence &&
            log.Records.Zip(log.Records.Skip(1)).All(pair => pair.First.Sequence < pair.Second.Sequence),
            "Concurrent producers lost records or dispatched out of sequence");
        Console.WriteLine("Passed concurrent log-buffer checks, coalescing, operation identity, startup, both limits and clear watermarks.");
    }
}
