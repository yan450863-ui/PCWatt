using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCWatt.App.ViewModels;
using PCWatt.Core.Abstractions;
using PCWatt.Core.Models;
using PCWatt.Core.Services;
using PCWatt.Infrastructure.Persistence;

namespace PCWatt.Tests;

[TestClass]
public sealed class ForegroundLoadingTests
{
    private static readonly PowerChannel[] Channels =
    [
        new("whole", "整机", "电脑", PowerComponentKind.WholePc, "整机", PowerAvailability.Available, IsPrimary: true),
        new("gpu", "显卡", "独立显卡", PowerComponentKind.Gpu, "显卡", PowerAvailability.Available, IsPrimary: true)
    ];

    [TestMethod]
    public async Task SynchronousSqliteReadsRunOutsideTheCallingUiThread()
    {
        using var scope = new TemporaryRepository();
        await SeedAsync(scope.Repository);
        var repository = new ObservedRepository(scope.Repository);
        var clock = new FakeClock(TestData.Origin);
        var tariffs = new SqliteTariffRepository(scope.DatabasePath);
        await using var sampling = new SamplingCoordinator(() => throw new InvalidOperationException("不得启动硬件采样。"), repository);
        var dashboard = new ChannelDashboardService(repository, repository, sampling, tariffs, clock, TimeZoneInfo.Utc,
            () => TimeSpan.FromSeconds(90)) { SelectedSourceId = "whole" };
        var billing = new WholePcBillingService(repository, repository, () => Channels, tariffs, clock, TimeZoneInfo.Utc,
            () => TimeSpan.FromSeconds(90));

        OnDedicatedThread(callerId =>
        {
            foreach (var operation in new Func<Task>[]
            {
                () => dashboard.RefreshChannelsAsync(),
                () => dashboard.GetDateAsync(DateOnly.FromDateTime(TestData.Origin.UtcDateTime)),
                () => dashboard.GetRecentAsync(2),
                () => billing.GetOverviewAsync()
            })
            {
                repository.ReadThreads.Clear();
                operation().GetAwaiter().GetResult();
                Assert.IsTrue(repository.ReadThreads.Count > 0, "应实际调用 SQLite 读取。");
                Assert.IsFalse(repository.ReadThreads.Contains(callerId), "数据库读取不得占用调用服务的界面线程。");
            }
        });
    }

    [TestMethod]
    public async Task CancelledChannelRefreshDoesNotPublishItsCompletedRead()
    {
        using var scope = new TemporaryRepository();
        await SeedAsync(scope.Repository);
        using var lifetime = new CancellationTokenSource();
        var repository = new ObservedRepository(scope.Repository) { AfterChannelsRead = lifetime.Cancel };
        await using var sampling = new SamplingCoordinator(() => throw new InvalidOperationException(), repository);
        var dashboard = new ChannelDashboardService(repository, repository, sampling, new SqliteTariffRepository(scope.DatabasePath),
            new FakeClock(TestData.Origin), TimeZoneInfo.Utc, () => TimeSpan.FromSeconds(90)) { SelectedSourceId = "gpu" };

        await Assert.ThrowsAsync<OperationCanceledException>(() => dashboard.RefreshChannelsAsync(lifetime.Token));

        Assert.IsEmpty(dashboard.Channels);
        Assert.AreEqual("gpu", dashboard.SelectedSourceId);
    }

    [TestMethod]
    public async Task DateAndRecentReadsKeepTheirOriginalSourceWhenSelectionChanges()
    {
        using var scope = new TemporaryRepository();
        await SeedAsync(scope.Repository);
        var repository = new ObservedRepository(scope.Repository);
        await using var sampling = new SamplingCoordinator(() => throw new InvalidOperationException(), repository);
        var dashboard = new ChannelDashboardService(repository, repository, sampling, new SqliteTariffRepository(scope.DatabasePath),
            new FakeClock(TestData.Origin), TimeZoneInfo.Utc, () => TimeSpan.FromSeconds(90));
        await dashboard.RefreshChannelsAsync();
        repository.BeforeSamplesRead = () => dashboard.SelectedSourceId = "gpu";

        dashboard.SelectedSourceId = "whole";
        var day = await dashboard.GetDateAsync(DateOnly.FromDateTime(TestData.Origin.UtcDateTime));
        Assert.AreEqual("gpu", dashboard.SelectedSourceId);
        Assert.AreEqual("whole", day.Channel!.Id);
        Assert.AreEqual("whole", day.LatestSample!.Source);
        Assert.AreEqual(150m, day.LatestSample.Watts);

        dashboard.SelectedSourceId = "whole";
        var recent = await dashboard.GetRecentAsync(2);
        Assert.AreEqual("gpu", dashboard.SelectedSourceId);
        Assert.HasCount(2, recent);
        Assert.IsTrue(recent.All(sample => sample.Source == "whole" && sample.Watts == 150m));
    }

    [TestMethod]
    public void FirstFrameShowsWholePcSelectionAndLivePowerWithoutHistoryReads()
    {
        var dashboard = new StartupDashboard();
        var model = new MainViewModel(dashboard, new CostCalculator(), null, new FakeClock(TestData.Origin), TimeZoneInfo.Utc,
            TimeSpan.FromSeconds(90), showWholePc: true, liveSamples: () => [TestData.Sample(0, 150, "whole"), TestData.Sample(0, 80, "gpu")]);

        Assert.IsTrue(model.IsOverview);
        Assert.IsTrue(model.IsWholePcView);
        Assert.AreEqual("whole", model.PowerCategories.Single(category => category.IsSelected).Key);
        Assert.AreEqual(150m, model.PowerWatts);
        Assert.IsNull(model.HistoryData);
        Assert.IsEmpty(model.TrendSamples);
        Assert.AreEqual("—", model.TodayEnergy);
        Assert.IsFalse(model.HasError);
        Assert.AreEqual(0, dashboard.HistoryReads);
    }

    [TestMethod]
    public void FirstFrameRejectsPausedStaleFutureAndMissingPowerAndReleasesItOnHide()
    {
        var dashboard = new StartupDashboard();
        var clock = new FakeClock(TestData.Origin);
        var recording = true;
        IReadOnlyList<PowerSample> samples = [TestData.Sample(0, 150, "whole")];
        var model = new MainViewModel(dashboard, new CostCalculator(), null, clock, TimeZoneInfo.Utc,
            TimeSpan.FromSeconds(90), recording: () => recording, showWholePc: true, liveSamples: () => samples);

        foreach (var invalid in new[] { TestData.Sample(-91, 150, "whole"), TestData.Sample(1, 150, "whole"),
            TestData.Sample(0, null, "whole"), TestData.Sample(0, -1, "whole") })
        {
            samples = [invalid];
            model.TickClock();
            Assert.IsNull(model.PowerWatts);
            Assert.AreEqual("—", model.CurrentPower);
        }
        samples = [TestData.Sample(0, 0, "whole")];
        model.TickClock();
        Assert.AreEqual(0m, model.PowerWatts);
        recording = false;
        Assert.IsNull(model.PowerWatts);
        recording = true;
        samples = [];
        model.TickClock();
        Assert.IsNull(model.PowerWatts);
        samples = [TestData.Sample(0, 150, "whole")];
        model.TickClock();
        Assert.AreEqual(150m, model.PowerWatts);
        model.SetPresentationActive(false);
        Assert.IsNull(model.PowerWatts);
        Assert.AreEqual(0, dashboard.HistoryReads);
    }

    private static async Task SeedAsync(SqliteEnergyRepository repository)
    {
        await repository.InitializeAsync();
        await repository.AddBatchAsync([TestData.Sample(-30, 150, "whole"), TestData.Sample(0, 150, "whole"),
            TestData.Sample(-30, 80, "gpu"), TestData.Sample(0, 80, "gpu")], Channels);
    }

    private static void OnDedicatedThread(Action<int> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(Environment.CurrentManagedThreadId); }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)), "专用调用线程未完成，检查死锁。");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class ObservedRepository(SqliteEnergyRepository inner) : IPowerChannelRepository
    {
        public ConcurrentQueue<int> ReadThreads { get; } = new();
        public Action? AfterChannelsRead { get; init; }
        public Action? BeforeSamplesRead { get; set; }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => inner.InitializeAsync(cancellationToken);
        public Task<bool> AddAsync(PowerSample sample, CancellationToken cancellationToken = default) => inner.AddAsync(sample, cancellationToken);
        public Task AddBatchAsync(IReadOnlyList<PowerSample> samples, IReadOnlyList<PowerChannel> channels, CancellationToken cancellationToken = default) =>
            inner.AddBatchAsync(samples, channels, cancellationToken);
        public Task<IReadOnlyList<PowerChannel>> ReadChannelsAsync(CancellationToken cancellationToken = default)
        {
            ReadThreads.Enqueue(Environment.CurrentManagedThreadId);
            var channels = inner.ReadChannelsAsync(cancellationToken).GetAwaiter().GetResult();
            AfterChannelsRead?.Invoke();
            return Task.FromResult(channels);
        }
        public Task<IReadOnlyList<PowerSample>> ReadWindowAsync(string source, DateTimeOffset start, DateTimeOffset end,
            CancellationToken cancellationToken = default)
        {
            ReadThreads.Enqueue(Environment.CurrentManagedThreadId);
            BeforeSamplesRead?.Invoke();
            return inner.ReadWindowAsync(source, start, end, cancellationToken);
        }
    }

    private sealed class StartupDashboard : IChannelDashboardService
    {
        public string? SelectedSourceId { get; set; } = "whole";
        public IReadOnlyList<PowerChannel> Channels => ForegroundLoadingTests.Channels;
        public string SourceDisplayName => "整机";
        public int HistoryReads { get; private set; }
        public Task RefreshChannelsAsync(CancellationToken cancellationToken = default) => throw UnexpectedHistoryRead();
        public Task<DailyEnergySnapshot> GetTodayAsync(CancellationToken cancellationToken = default) => throw UnexpectedHistoryRead();
        public Task<DailyEnergySnapshot> CaptureAsync(CancellationToken cancellationToken = default) => throw UnexpectedHistoryRead();
        public Task<IReadOnlyList<PowerSample>> GetRecentAsync(int count, CancellationToken cancellationToken = default) => throw UnexpectedHistoryRead();
        public Task<IReadOnlyList<PowerSample>> GetRecentForSourceAsync(string sourceId, int count, CancellationToken cancellationToken = default) => throw UnexpectedHistoryRead();
        private InvalidOperationException UnexpectedHistoryRead()
        {
            HistoryReads++;
            return new("首帧不应触发历史读取。");
        }
    }
}
