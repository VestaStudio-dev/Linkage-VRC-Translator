namespace VrcTranslator;

/// <summary>
/// The one translation engine of this program. It is started when somebody first needs it, shared by everybody who
/// translates, and ended a while after the last of them is gone, because it takes more than a gigabyte of memory.
/// </summary>
public static class LocalEngine
{
    private static readonly EngineHost Host = new(StartAsync);

    public static string Program => Path.Combine(AppContext.BaseDirectory, "engine", "llama-server.exe");

    /// <summary>Keeps the engine, once it is started, until what is returned here is disposed.</summary>
    public static IDisposable Use() => Host.Use();

    /// <summary>Starts the engine if it is not running, also after it has crashed.</summary>
    /// <param name="cancel">Only ends the waiting. A model that is being loaded is needed again a moment later.</param>
    public static Task<EngineAddress> GetAsync(string modelDir, CancellationToken cancel) =>
        GetAsync(modelDir, LocalModel.Standard, cancel);

    /// <summary>Starts the engine with <paramref name="model"/>, ending any different model that was running first.</summary>
    /// <param name="cancel">Only ends the waiting. A model that is being loaded is needed again a moment later.</param>
    public static Task<EngineAddress> GetAsync(string modelDir, LocalModel model, CancellationToken cancel) =>
        Host.GetAsync(modelDir, model, cancel);

    /// <summary>Ends the engine right away, as before its model is deleted.</summary>
    public static void End() => Host.End();

    /// <summary>Ends it only when it works with <paramref name="model"/>.</summary>
    public static void End(LocalModel model) => Host.End(model);

    private static async Task<IEngine> StartAsync(string modelDir, LocalModel model, CancellationToken cancel)
    {
        var package = model == LocalModel.Light ? ModelFiles.LightTranslation : ModelFiles.Translation;
        var models = new ModelFiles(modelDir);
        if (!models.Has(package)) throw NotDownloaded();
        try
        {
            return await EngineProcess.StartAsync(Program, models.Find(package.Files[0]), cancel);
        }
        // Reading all of it takes seconds, so that is only done when something is wrong.
        catch (UserFacingException) when (File.Exists(Program) && !models.Verify(package))
        {
            throw NotDownloaded();
        }
    }

    internal static UserFacingException NotDownloaded() =>
        new("这台电脑上还没有翻译模型，或者它坏了。去“设置”的“翻译”里点一下下载。");
}

/// <summary>
/// Manages one engine process at a time: shares it among callers asking for the same model, stops the old one
/// completely before starting another, and ends it after a quiet stretch once nobody is using it.
/// </summary>
internal sealed class EngineHost
{
    /// <summary>Whoever stops translating often starts again soon, with other settings or in another place.</summary>
    private static readonly TimeSpan DefaultLingerTime = TimeSpan.FromSeconds(60);

    private readonly Func<string, LocalModel, CancellationToken, Task<IEngine>> _start;
    private readonly TimeSpan _lingerTime;
    private readonly object _door = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _ending;
    private IEngine? _running;
    private (string Dir, LocalModel Model)? _runningKey;
    private CancellationTokenSource? _starting;
    private (string Dir, LocalModel Model)? _startingKey;
    private Task<IEngine>? _startingTask;
    private (string Dir, LocalModel Model)? _wanted;
    private long _epoch;
    private int _users;

    public EngineHost(Func<string, LocalModel, CancellationToken, Task<IEngine>> start, TimeSpan? lingerTime = null)
    {
        _start = start;
        _lingerTime = lingerTime ?? DefaultLingerTime;
        _ending = new(_ => EndIfUnused());
    }

    public IDisposable Use()
    {
        lock (_door)
        {
            _users++;
            _ending.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        return new Usage(this);
    }

    public async Task<EngineAddress> GetAsync(string modelDir, LocalModel model, CancellationToken cancel)
    {
        var key = (Path.GetFullPath(modelDir), model);
        Task<IEngine>? join = null;
        lock (_door)
        {
            if (_running is { HasEnded: false } && _runningKey == key) return _running.Address;
            _wanted = key;
            if (_startingTask != null && _startingKey == key) join = _startingTask;
            else if (_starting != null && _startingKey != key) _starting.Cancel();
        }
        if (join != null) return (await join.WaitAsync(cancel)).Address;

        await _gate.WaitAsync(cancel);
        var ownGate = true;
        Task<IEngine> loading;
        try
        {
            long epoch;
            lock (_door)
            {
                if (_running is { HasEnded: false } && _runningKey == key) return _running.Address;
                if (_wanted != key) throw new OperationCanceledException();
                epoch = ++_epoch;
            }
            DisposeRunning();

            var cts = new CancellationTokenSource();
            lock (_door)
            {
                // Another caller may have asked for a different model or called End() while the old one was stopping.
                if (_wanted != key || _epoch != epoch)
                {
                    cts.Dispose();
                    throw new OperationCanceledException();
                }
                (_starting, _startingKey) = (cts, key);
                loading = _startingTask = Task.Run(() => RunStartAsync(key, epoch, cts));
            }
            ownGate = false;
            // A caller whose wait is cancelled leaves the startup running; keep any failure from going unobserved.
            _ = loading.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        finally
        {
            if (ownGate) _gate.Release();
        }
        return (await loading.WaitAsync(cancel)).Address;
    }

    public void End()
    {
        long epoch;
        lock (_door)
        {
            _wanted = null;
            epoch = ++_epoch;
            _starting?.Cancel();
        }
        if (_gate.Wait(0))
        {
            try
            {
                DisposeRunning();
            }
            finally
            {
                _gate.Release();
            }
        }
        else
        {
            _ = EndWhenFreeAsync(epoch);
        }
    }

    /// <summary>Only when it works with this model, so that its file can be deleted.</summary>
    public void End(LocalModel model)
    {
        lock (_door)
            if (_runningKey?.Model != model && _startingKey?.Model != model) return;
        End();
    }

    private async Task<IEngine> RunStartAsync((string Dir, LocalModel Model) key, long epoch, CancellationTokenSource cts)
    {
        try
        {
            var engine = await _start(key.Dir, key.Model, cts.Token);
            lock (_door)
            {
                if (cts.IsCancellationRequested || _epoch != epoch)
                {
                    engine.Dispose();
                    throw new OperationCanceledException(cts.Token);
                }
                _running = engine;
                _runningKey = key;
            }
            return engine;
        }
        finally
        {
            lock (_door)
            {
                if (_starting == cts) (_starting, _startingKey, _startingTask) = (null, null, null);
            }
            cts.Dispose();
            _gate.Release();
        }
    }

    private async Task EndWhenFreeAsync(long endEpoch)
    {
        await _gate.WaitAsync();
        try
        {
            bool stillEnding;
            lock (_door) stillEnding = _epoch == endEpoch;
            if (stillEnding) DisposeRunning();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void DisposeRunning()
    {
        IEngine? old;
        lock (_door) (old, _running, _runningKey) = (_running, null, null);
        old?.Dispose();
    }

    private void EndIfUnused()
    {
        lock (_door)
            if (_users > 0) return;
        End();
    }

    private sealed class Usage(EngineHost host) : IDisposable
    {
        private bool _over;

        public void Dispose()
        {
            lock (host._door)
            {
                if (_over) return;
                _over = true;
                if (--host._users == 0) host._ending.Change(host._lingerTime, Timeout.InfiniteTimeSpan);
            }
        }
    }
}
