namespace Bd2Vacuum;

// 单个任务最多保留一份计算结果。只从主线程提交和取回，取消后旧结果不可见。
internal sealed class BackgroundWork<T> : IDisposable where T : class
{
    private CancellationTokenSource? source;
    private Task<T>? work;
    private string? key;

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
        source!.Cancel();
        source.Dispose();
        // 切换任务时也观察已取消计算的异常，防止漏到游戏的未观察异常处理。
        _ = work.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        work = null;
        key = null;
    }
}
