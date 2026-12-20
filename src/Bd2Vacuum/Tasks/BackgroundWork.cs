namespace Bd2Vacuum;

// 单个任务最多保留一份计算结果。只从主线程提交和取回，取消后旧结果不可见。
internal sealed class BackgroundWork<T> : IDisposable where T : class
{
    private CancellationTokenSource? source;
    private Task<T>? work;
    private string? key;
    private readonly List<Task> retiring = new();

    public Task Drain()
    {
        Dispose();
        return Task.WhenAll(retiring);
    }

    public T? Get(string input, Func<CancellationToken, T> compute)
    {
        if (key != input)
        {
            Dispose();
            source = new CancellationTokenSource();
            var token = source.Token;
            work = Task.Run(() => compute(token), token);
            key = input;
        }
        return work!.IsCompleted ? work.GetAwaiter().GetResult() : null;
    }

    public void Dispose()
    {
        if (work == null) return;
        var cancellation = source!;
        cancellation.Cancel();
        retiring.RemoveAll(t => t.IsCompleted);
        retiring.Add(work.ContinueWith(t =>
        {
            _ = t.Exception;
            cancellation.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
        work = null;
        key = null;
    }
}
