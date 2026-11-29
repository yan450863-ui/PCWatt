using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PCWatt.App.ViewModels;
using PCWatt.App.Services;
using PCWatt.Core.Abstractions;

namespace PCWatt.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ISamplingController? _sampling;
    private readonly Func<bool>? _closeToTray;
    private readonly Func<Task>? _exit;
    private readonly Action? _releaseView;
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource _presentationLifetime = new();
    private volatile bool _presenting;
    private bool _contentRendered;
    private bool _refreshQueued;
    private bool _refreshRunning;
    private bool _refreshRequested;
    private DateTime? _calendarThrough;
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel, int samplingIntervalSeconds, int maximumGapSeconds,
        ISamplingController? sampling = null, Func<bool>? closeToTray = null, Func<Task>? exit = null, Action? releaseView = null,
        bool setupPrice = false)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/PCWatt.App;component/Themes/Theme.xaml", UriKind.Absolute) });
        InitializeComponent();
        SensorPopup.CustomPopupPlacementCallback = PlaceSensorPopup;
        SourceInitialized += (_, _) => WindowAppearance.Apply(this);
        StateChanged += (_, _) => UpdateWindowChromeState();
        _viewModel = viewModel;
        viewModel.SetQueryLifetime(_presentationLifetime.Token);
        _sampling = sampling;
        _closeToTray = closeToTray;
        _exit = exit;
        _releaseView = releaseView;
        DataContext = viewModel;
        UpdateHistoryCalendar();
        Trend.MaximumGapSeconds = maximumGapSeconds;
        viewModel.UpdatePreferences(viewModel.MotionEnabled, samplingIntervalSeconds, maximumGapSeconds);
        if (sampling is not null) sampling.StateChanged += OnSampleChanged;
        _clockTimer.Tick += (_, _) =>
        {
            _viewModel.TickClock();
            UpdateHistoryCalendar();
        };
        ContentRendered += (_, _) => { _contentRendered = true; RequestRefresh(); };
        if (setupPrice) Loaded += (_, _) => FocusSettingsSection(BillingSectionHeading, PriceInputBox);
        IsVisibleChanged += (_, _) => UpdateActivity();
        StateChanged += (_, _) => UpdateActivity();
        Activated += (_, _) => UpdateActivity();
        Deactivated += (_, _) => UpdateActivity();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _clockTimer.Stop();
            _presenting = false;
            _viewModel.SetPresentationActive(false);
            MoneyMotion.Release(); HardwareMotion.Release();
            _lifetime.Cancel();
            _presentationLifetime.Cancel();
            _presentationLifetime.Dispose();
            _lifetime.Dispose();
            if (_sampling is not null) _sampling.StateChanged -= OnSampleChanged;
            DataContext = null;
            Content = null;
            Resources.MergedDictionaries.Clear();
        };
    }

    public void ApplyPreferences(bool motion, int interval, int maximumGap)
    {
        Trend.MaximumGapSeconds = maximumGap;
        _viewModel.UpdatePreferences(motion, interval, maximumGap);
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void ToggleMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateWindowChromeState()
    {
        var maximized = WindowState == WindowState.Maximized;
        // Segoe 图标：E922 最大化 / E923 还原。标题栏为自绘，需要手动同步字形。
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        var label = maximized ? "还原" : "最大化";
        MaximizeButton.ToolTip = label;
        AutomationProperties.SetName(MaximizeButton, label);
    }

    private void SettingsAnchorClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FrameworkElement section }) FocusSettingsSection(section);
    }

    private void OpenTariffClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ShowSettingsCommand.Execute(null);
        FocusSettingsSection(BillingSectionHeading, PriceInputBox);
    }

    private void OpenHardwareClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ShowSettingsCommand.Execute(null);
        FocusSettingsSection(HardwareSectionHeading);
    }

    private void FocusSettingsSection(FrameworkElement heading, FrameworkElement? input = null)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!heading.IsVisible) return;
            heading.BringIntoView();
            (input ?? heading).Focus();
        }, DispatcherPriority.Loaded);
    }

    private void HistoryCalendarOpened(object? sender, RoutedEventArgs e) => UpdateHistoryCalendar();

    private void UpdateHistoryCalendar()
    {
        var today = _viewModel.LatestHistoryDate;
        if (_calendarThrough == today) return;
        _calendarThrough = today;
        var monthEnd = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        HistoryDatePicker.BlackoutDates.Clear();
        if (HistoryDatePicker.SelectedDate is { } selected && selected > today)
            HistoryDatePicker.SetCurrentValue(DatePicker.SelectedDateProperty, today);
        HistoryDatePicker.DisplayDateEnd = monthEnd;
        if (today < monthEnd) HistoryDatePicker.BlackoutDates.Add(new CalendarDateRange(today.AddDays(1), monthEnd));
    }

    private void SensorPopupOpened(object? sender, EventArgs e)
    {
        if (SensorToggle.IsKeyboardFocused) SensorCloseButton.Focus();
    }

    private void SensorPopupClosed(object? sender, EventArgs e)
    {
        if (IsActive && _viewModel.IsOverview && SensorPopup.Child is UIElement { IsKeyboardFocusWithin: true })
            SensorToggle.Focus();
    }

    private void SensorPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseSensorPopup();
        e.Handled = true;
    }

    private void SensorCloseClick(object sender, RoutedEventArgs e) => CloseSensorPopup();

    private void CloseSensorPopup()
    {
        _viewModel.IsSensorsOpen = false;
        SensorToggle.Focus();
    }

    private CustomPopupPlacement[] PlaceSensorPopup(Size popup, Size anchor, Point offset) =>
        [new(new Point(anchor.Width - popup.Width, anchor.Height + 6), PopupPrimaryAxis.Horizontal),
         new(new Point(anchor.Width - popup.Width, -popup.Height - 6), PopupPrimaryAxis.Horizontal)];

    private bool Presenting => IsVisible && WindowState != WindowState.Minimized && IsActive;
    private void OnSampleChanged(object? sender, EventArgs e)
    {
        if (!_presenting || !_viewModel.IsOverview || Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.InvokeAsync(RequestRefresh, DispatcherPriority.Background);
    }
    private void RequestRefresh()
    {
        if (!_contentRendered || !Presenting || !_viewModel.IsOverview || _lifetime.IsCancellationRequested) return;
        if (_refreshRunning) { _refreshRequested = true; return; }
        if (_refreshQueued) return;
        _refreshQueued = true;
        _ = Dispatcher.InvokeAsync(RefreshAsync, DispatcherPriority.Background);
    }
    private async Task RefreshAsync()
    {
        _refreshQueued = false;
        if (!Presenting || !_viewModel.IsOverview || _lifetime.IsCancellationRequested) return;
        _refreshRunning = true;
        _refreshRequested = false;
        var token = _presentationLifetime.Token;
        try
        {
            await _viewModel.RefreshAsync(false, token);
            if (!token.IsCancellationRequested && _sampling?.LastError is { } error) _viewModel.ReportError(error);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _refreshRunning = false;
            if (_refreshRequested) RequestRefresh();
        }
    }
    private void UpdateActivity()
    {
        if (_lifetime.IsCancellationRequested) return;
        var wasPresenting = _presenting;
        _presenting = Presenting;
        if (Presenting && _presentationLifetime.IsCancellationRequested)
        {
            _presentationLifetime.Dispose();
            _presentationLifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        }
        if (!Presenting) _presentationLifetime.Cancel();
        _viewModel.SetQueryLifetime(_presentationLifetime.Token);
        _viewModel.SetPresentationActive(IsVisible && WindowState != WindowState.Minimized);
        _viewModel.SetForegroundActive(Presenting);
        if (Presenting)
        {
            _clockTimer.Start();
            if (!wasPresenting) RequestRefresh();
        }
        else _clockTimer.Stop();
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        if (_closeToTray?.Invoke() == true)
        {
            e.Cancel = true;
            if (_releaseView is not null) _ = Dispatcher.BeginInvoke(_releaseView);
            else Hide();
            return;
        }
        if (_exit is not null) { e.Cancel = true; await _exit(); }
    }
    public void CloseForExit() { _allowClose = true; Close(); }
}
