using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCWatt.App;
using PCWatt.App.Services;
using PCWatt.Core.Models;

namespace PCWatt.Tests;

[TestClass]
public sealed class WindowRenderTests
{
    [TestMethod]
    public void DashboardXamlRendersAtDefaultAndMinimumSizes()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var application = new PCWatt.App.App();
                Assert.AreEqual(0, application.Resources.Count, "监控启动不预加载界面主题。");
                var model = new PCWatt.App.ViewModels.MainViewModel(new DashboardViewModelTests.FakeDashboard(),
                    new PCWatt.Core.Services.CostCalculator(), null, new FakeClock(TestData.Origin),
                    TimeZoneInfo.Local, TimeSpan.FromSeconds(30));
                model.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                var preferences = new PCWatt.Infrastructure.Configuration.AppSettings();
                model.Settings = new PCWatt.App.ViewModels.SettingsViewModel(() => preferences,
                    update => { preferences = update(preferences); return Task.CompletedTask; },
                    () => Task.FromResult<IReadOnlyList<TariffVersion>>([new(Guid.NewGuid(), new(2026, 10, 23), new("CNY", 0.6m), TestData.Origin)]),
                    yesterday: () => Task.FromResult(NotificationTests.Report(new(2026, 10, 23))))
                { PriceInput = "0.6", EffectiveDate = new(2026, 10, 24) };
                var window = new MainWindow(model, 30, 30);
                model.UpdatePreferences(false, 30, 30);
                // Render only; never starts a window, timer, hardware source or real user database.
                var content = (FrameworkElement)window.Content;
                var root = FindProjectRoot();
                var directory = Path.Combine(root, "artifacts", "ui");
                Directory.CreateDirectory(directory);
                foreach (var (width, height, name) in new[] { (1164, 810, "dashboard.png"), (944, 660, "dashboard-minimum.png"),
                    (1164, 810, "settings.png"), (1164, 810, "settings-tariffs.png"), (944, 660, "settings-tariffs-minimum.png"), (1164, 810, "settings-report.png"), (1164, 810, "settings-peripherals.png"), (944, 660, "settings-peripherals-minimum.png"), (944, 660, "settings-data-minimum.png") })
                {
                    if (name == "settings.png") model.ShowSettingsCommand.Execute(null);
                    content.Measure(new Size(width, height));
                    content.Arrange(new Rect(0, 0, width, height));
                    content.UpdateLayout();
                    if (name.StartsWith("settings-", StringComparison.Ordinal))
                    {
                        FrameworkElement target;
                        if (name == "settings-report.png")
                        {
                            Descendants<System.Windows.Controls.Expander>(content).Single(e => e.Header?.ToString() == "通知与昨日报告（可选）").IsExpanded = true;
                            content.UpdateLayout();
                            var expander = Descendants<System.Windows.Controls.Expander>(content)
                                .Single(e => e.Header?.ToString()?.StartsWith("查看昨日报告", StringComparison.Ordinal) == true);
                            expander.IsExpanded = true;
                            target = expander;
                        }
                        else target = (FrameworkElement)window.FindName(name.StartsWith("settings-peripherals", StringComparison.Ordinal) ? "PeripheralEditorHeading" :
                            name.StartsWith("settings-data", StringComparison.Ordinal) ? "DataEditorHeading" : "TariffEditorHeading");
                        content.UpdateLayout();
                        DependencyObject ancestor = target;
                        while (ancestor is not System.Windows.Controls.ScrollViewer) ancestor = VisualTreeHelper.GetParent(ancestor)
                            ?? throw new InvalidOperationException("设置项必须位于设置滚动容器内。");
                        var scroll = (System.Windows.Controls.ScrollViewer)ancestor;
                        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + target.TranslatePoint(new Point(), scroll).Y - 24);
                        content.UpdateLayout();
                    }
                    Assert.IsTrue(content.ActualWidth > 0);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name));
                    encoder.Save(file);
                }
                window.Close();
                var money = WholePcBillingTests.CreateModel(temperatures: TemperatureTests.FixtureTemperatures(), utilization: UtilizationAndTrayTests.FixtureUsage(), history: new HistoryStatisticsTests.FixtureHistory(), display: new DisplayStateTests.FixtureDisplay());
                money.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                var moneyWindow = new MainWindow(money, 30, 30); money.UpdatePreferences(false, 30, 30);
                foreach (var (width, height, name) in new[] { (1120, 800, "period-chart-day-fixture.png"), (960, 700, "period-chart-day-minimum-fixture.png") })
                {
                    var panel = (FrameworkElement)moneyWindow.Content;
                    panel.Measure(new Size(width, height)); panel.Arrange(new Rect(0, 0, width, height)); panel.UpdateLayout();
                    Assert.AreEqual("¥0.80", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("BillingCostValue")).Text);
                    var close = (UIElement)moneyWindow.FindName("CloseButton");
                    Assert.AreEqual("关闭", UIElementAutomationPeer.CreatePeerForElement(close)!.GetName());
                    Assert.AreEqual("48 °C", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("CpuTemperatureValue")).Text);
                    Assert.AreEqual("12.5%", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("CpuUtilizationValue")).Text);
                    Assert.AreEqual("25.0%", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("GpuUtilizationValue")).Text);
                    Assert.AreEqual("65.0%", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("MemoryUtilizationValue")).Text);
                    Assert.AreEqual("亮屏", ((System.Windows.Controls.TextBlock)moneyWindow.FindName("DisplayStateValue")).Text);
                    var chart = (FrameworkElement)moneyWindow.FindName("Trend");
                    Assert.IsTrue(((PCWatt.App.Controls.PowerTrend)chart).IsHistoryMode);
                    Assert.IsFalse(((PCWatt.App.Controls.SvgMotion)moneyWindow.FindName("MoneyMotion")).IsAnimating, "布局渲染不应启动动效。");
                    Assert.IsFalse(((PCWatt.App.Controls.SvgMotion)moneyWindow.FindName("HardwareMotion")).IsAnimating);
                    Assert.AreEqual(EnergyPeriod.Day, ((PCWatt.App.Controls.PowerTrend)chart).History!.Period);
                    Assert.IsTrue(chart.TranslatePoint(new Point(0, chart.ActualHeight), panel).Y < height - 30, $"默认与最小窗口均应展示完整功耗曲线：{width}×{height}，图表高 {chart.ActualHeight}，底部 {chart.TranslatePoint(new Point(0, chart.ActualHeight), panel).Y}。");
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(panel);
                    var label = new DrawingVisual();
                    using (var draw = label.RenderOpen())
                        draw.DrawText(new FormattedText("测试数据", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                            new Typeface("Microsoft YaHei UI"), 12, Brushes.DimGray, 1), new Point(151, 13));
                    bitmap.Render(label);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                }
                money.SelectCategoryCommand.ExecuteAsync("whole").GetAwaiter().GetResult();
                // 日 / 月 / 年共用电费卡与整机分色柱，总量折线同步变化。
                foreach (var (period, selectorText, name) in new[] { ("今日", "日", "stacked-chart-day-fixture.png"),
                    ("本月", "月", "stacked-chart-month-fixture.png"), ("今年", "年", "stacked-chart-year-fixture.png") })
                {
                    var command = period == "今日" ? money.ShowDayBillingCommand : period == "本月" ? money.ShowMonthBillingCommand : money.ShowYearBillingCommand;
                    command.Execute(null);
                    money.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                    var panel = (FrameworkElement)moneyWindow.Content;
                    panel.Measure(new Size(1104, 760)); panel.Arrange(new Rect(0, 0, 1104, 760)); panel.UpdateLayout();
                    var choice = Descendants<System.Windows.Controls.RadioButton>(panel).Single(r => r.Content?.ToString() == selectorText);
                    Assert.IsTrue(choice.IsChecked == true, $"切换后应高亮“{selectorText}”。");
                    Assert.Contains(period + "至今覆盖", money.BillingCoverage);
                    var trend = (PCWatt.App.Controls.PowerTrend)moneyWindow.FindName("Trend");
                    Assert.IsTrue(trend.ActualHeight > 220, "图表应填满指标卡下方的空间。");
                    Assert.AreSame(money.HistoryData, trend.History);
                    Assert.AreEqual(period == "今日" ? EnergyPeriod.Day : period == "本月" ? EnergyPeriod.Month : EnergyPeriod.Year, trend.History!.Period);
                    Assert.AreEqual(period == "今日" ? 12 : period == "本月" ? 24 : 10, trend.History.Buckets.Count);
                    Assert.IsNull(trend.History.Source);
                    Assert.IsTrue(trend.History.Buckets.All(b => b.Contributions.Count == 5));
                    Assert.AreEqual(money.SelectedRangeText, ((System.Windows.Controls.TextBlock)moneyWindow.FindName("RangeSelectionLabel")).Text);
                    if (selectorText == "日")
                    {
                        var peer = UIElementAutomationPeer.CreatePeerForElement(trend)!;
                        var details = (IValueProvider)peer.GetPattern(PatternInterface.Value)!;
                        Assert.IsTrue(trend.Focusable && trend.SelectHistoryPoint(Key.Home));
                        Assert.Contains("Wh", details.Value);
                        var first = details.Value;
                        Assert.IsTrue(trend.SelectHistoryPoint(Key.Right));
                        Assert.AreNotEqual(first, details.Value);
                        Assert.IsTrue(trend.SelectHistoryPoint(Key.Escape));
                        Assert.AreEqual("", details.Value);
                    }
                    var bitmap = new RenderTargetBitmap(1104, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(panel);
                    var label = new DrawingVisual();
                    using (var draw = label.RenderOpen())
                        draw.DrawText(new FormattedText("界面预览 · 测试数据，非真实测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                            new Typeface("Microsoft YaHei UI"), 12, Brushes.DimGray, 1), new Point(151, 13));
                    bitmap.Render(label);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                    var firstRecorded = trend.History.Buckets.First(b => b.Energy.CoveredDuration > TimeSpan.Zero);
                    var domain = PCWatt.App.Controls.PowerTrend.AxisEnd(trend.History, trend.TimeZone) - trend.History.Summary.Start;
                    var center = firstRecorded.Energy.Start + (firstRecorded.Energy.End - firstRecorded.Energy.Start) / 2;
                    trend.SetHoverPosition(new Point(58 + (center - trend.History.Summary.Start).TotalSeconds / domain.TotalSeconds * (trend.ActualWidth - 88), trend.ActualHeight / 2));
                    panel.UpdateLayout();
                    var hover = new RenderTargetBitmap(1104, 760, 96, 96, PixelFormats.Pbgra32); hover.Render(panel); hover.Render(label);
                    var hoverEncoder = new PngBitmapEncoder(); hoverEncoder.Frames.Add(BitmapFrame.Create(hover));
                    using (var hoverFile = File.Create(Path.Combine(directory, name.Replace("stacked-chart", "clear-chart-hover", StringComparison.Ordinal)))) hoverEncoder.Save(hoverFile);
                    trend.SetHoverPosition(null);
                    panel.Measure(new Size(944, 660)); panel.Arrange(new Rect(0, 0, 944, 660)); panel.UpdateLayout();
                    Assert.IsTrue(trend.TranslatePoint(new Point(0, trend.ActualHeight), panel).Y < 630);
                    Assert.IsTrue(trend.ActualHeight > 140);
                    var minimum = new RenderTargetBitmap(944, 660, 96, 96, PixelFormats.Pbgra32); minimum.Render(panel);
                    var stamp = new DrawingVisual();
                    using (var draw = stamp.RenderOpen()) draw.DrawText(new FormattedText("测试数据，非真实测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        new Typeface("Microsoft YaHei UI"), 11, Brushes.DarkGoldenrod, 1), new Point(770, 640));
                    minimum.Render(stamp); var small = new PngBitmapEncoder(); small.Frames.Add(BitmapFrame.Create(minimum));
                    using var smallFile = File.Create(Path.Combine(directory, name.Replace("-fixture", "-minimum-fixture", StringComparison.Ordinal))); small.Save(smallFile);
                }
                money.ShowDayBillingCommand.Execute(null);
                money.SelectCategoryCommand.ExecuteAsync("peripherals").GetAwaiter().GetResult();
                var memoryPanel = (FrameworkElement)moneyWindow.Content;
                memoryPanel.Measure(new Size(1104, 760)); memoryPanel.Arrange(new Rect(0, 0, 1104, 760)); memoryPanel.UpdateLayout();
                var memoryChart = (PCWatt.App.Controls.PowerTrend)moneyWindow.FindName("Trend");
                Assert.IsTrue(memoryChart.History!.Buckets.All(b => b.Contributions.Count == 0));
                Assert.Contains("手动瓦数估算", money.CompactPowerHint);
                var memoryBitmap = new RenderTargetBitmap(1104, 760, 96, 96, PixelFormats.Pbgra32); memoryBitmap.Render(memoryPanel);
                var memoryStamp = new DrawingVisual();
                using (var draw = memoryStamp.RenderOpen()) draw.DrawText(new FormattedText("界面预览 · 测试数据，非真实测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 12, Brushes.DarkGoldenrod, 1), new Point(809, 734));
                memoryBitmap.Render(memoryStamp);
                var memoryEncoder = new PngBitmapEncoder(); memoryEncoder.Frames.Add(BitmapFrame.Create(memoryBitmap));
                using (var memoryFile = File.Create(Path.Combine(directory, "wave-chart-peripherals-fixture.png"))) memoryEncoder.Save(memoryFile);
                moneyWindow.Close();
                var historyFixture = new HistoryUiFixture();
                var historyModel = new PCWatt.App.ViewModels.MainViewModel(new SimpleSelectionTests.SelectionDashboard(includeExternal: true),
                    new PCWatt.Core.Services.CostCalculator(), null, new FakeClock(TestData.Origin), TimeZoneInfo.Utc,
                    TimeSpan.FromSeconds(90), billing: historyFixture, history: historyFixture, sensors: historyFixture);
                historyModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                historyModel.SelectCategoryCommand.ExecuteAsync("whole").GetAwaiter().GetResult();
                var historyWindow = new MainWindow(historyModel, 30, 30); historyModel.UpdatePreferences(false, 30, 30);
                foreach (var (mode, width, height) in new[] { ("hour", 1104, 760), ("hour-minimum", 944, 660),
                    ("week", 1104, 760), ("historical-month", 1104, 760) })
                {
                    if (mode.StartsWith("hour", StringComparison.Ordinal)) historyModel.ShowHourBillingCommand.Execute(null);
                    else if (mode == "week") historyModel.ShowWeekBillingCommand.Execute(null);
                    else { historyModel.ShowMonthBillingCommand.Execute(null); historyModel.HistoryDate = new(2026, 9, 15); }
                    historyModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                    Assert.AreEqual("", historyModel.ErrorMessage);
                    var panel = (FrameworkElement)historyWindow.Content;
                    panel.Measure(new Size(width, height)); panel.Arrange(new Rect(0, 0, width, height)); panel.UpdateLayout();
                    var trend = (PCWatt.App.Controls.PowerTrend)historyWindow.FindName("Trend");
                    Assert.AreEqual(mode.StartsWith("hour", StringComparison.Ordinal) ? EnergyPeriod.Hour : mode == "week" ? EnergyPeriod.Week : EnergyPeriod.Month, trend.History!.Period);
                    if (mode == "historical-month")
                    {
                        Assert.AreEqual("2026年9月", ((System.Windows.Controls.TextBlock)historyWindow.FindName("RangeSelectionLabel")).Text);
                        Assert.IsTrue(historyModel.CanReturnToCurrentRange);
                    }
                    Assert.IsTrue(trend.ActualHeight >= 140);
                    Assert.IsTrue(trend.TranslatePoint(new Point(0, trend.ActualHeight), panel).Y < height - 30);
                    Assert.AreEqual(historyModel.BillingEnergy, "已记录 " + PCWatt.Core.Services.EnergyDisplay.Format(trend.History.Summary.KilowattHours) + " 度");
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(panel);
                    var label = new DrawingVisual(); using (var draw = label.RenderOpen())
                        draw.DrawText(new FormattedText("测试界面 · 模拟展示数据", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        new Typeface("Microsoft YaHei UI"), 11, Brushes.DimGray, 1), new Point(151, 13));
                    bitmap.Render(label);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, "history-" + mode + "-fixture.png")); encoder.Save(file);
                }
                historyModel.ShowDayBillingCommand.Execute(null);
                historyModel.HistoryDate = new(2026, 10, 24);
                var datePanel = (FrameworkElement)historyWindow.Content;
                datePanel.Measure(new Size(960, 700)); datePanel.Arrange(new Rect(0, 0, 960, 700)); datePanel.UpdateLayout();
                var periodLabels = Descendants<System.Windows.Controls.RadioButton>(datePanel)
                    .Where(button => button.GroupName == "BillingPeriod").Select(button => button.Content?.ToString()).ToArray();
                CollectionAssert.AreEqual(new[] { "日", "周", "月", "年" }, periodLabels, "周期栏只保留日、周、月、年。");
                Assert.IsFalse(Descendants<System.Windows.Controls.ComboBox>(datePanel)
                    .Any(combo => AutomationProperties.GetName(combo) == "查询小时"));
                var datePicker = (System.Windows.Controls.DatePicker)historyWindow.FindName("HistoryDatePicker");
                var dateInput = (System.Windows.Controls.Primitives.DatePickerTextBox)datePicker.Template.FindName("PART_TextBox", datePicker);
                var dateLabel = (System.Windows.Controls.TextBlock)dateInput.Template.FindName("CompactDateText", dateInput);
                Assert.AreEqual("26/10/24", dateLabel.Text);
                Assert.AreEqual(Visibility.Visible, dateLabel.Visibility);
                var dateHost = (System.Windows.Controls.ScrollViewer)dateInput.Template.FindName("PART_ContentHost", dateInput);
                var dateTextSize = new FormattedText(dateInput.Text, System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight, new Typeface(dateInput.FontFamily, dateInput.FontStyle, dateInput.FontWeight, dateInput.FontStretch),
                    dateInput.FontSize, Brushes.Black, 1);
                Assert.IsTrue(dateHost.ViewportWidth >= dateTextSize.Width, $"编辑时应能显示完整日期，宽度 {dateHost.ViewportWidth}，文字 {dateTextSize.Width}。");
                var dateFrame = (System.Windows.Controls.Border)datePicker.Template.FindName("Frame", datePicker);
                var dateButtons = Descendants<System.Windows.Controls.Button>(dateFrame).ToArray();
                var previousDay = dateButtons.Single(button => AutomationProperties.GetName(button) == "前一天");
                var nextDay = dateButtons.Single(button => AutomationProperties.GetName(button) == "后一天");
                var openCalendar = dateButtons.Single(button => AutomationProperties.GetName(button) == "打开日历");
                Assert.HasCount(3, dateButtons);
                foreach (var button in dateButtons)
                {
                    Assert.AreSame(dateFrame.Child, button.Parent, "三个日期按钮应位于同一个日期框内的同一层。");
                    Assert.AreSame(openCalendar.Style, button.Style);
                    Assert.AreEqual(openCalendar.RenderSize, button.RenderSize);
                    Assert.AreEqual(new Thickness(0), button.BorderThickness);
                }
                Assert.IsFalse(nextDay.IsEnabled, "当天不能继续向后切换。");
                var nextFace = (System.Windows.Controls.Panel)nextDay.Template.FindName("Face", nextDay);
                Assert.AreEqual(Colors.Transparent, ((SolidColorBrush)nextFace.Background).Color, "禁用的日期按钮只降低图标对比度。");
                historyModel.HistoryDate = new(2026, 10, 2);
                datePanel.UpdateLayout();
                Assert.AreEqual("26/10/2", dateLabel.Text);
                previousDay.Command.Execute(null);
                Assert.AreEqual(new DateTime(2026, 10, 1), datePicker.SelectedDate);
                nextDay.Command.Execute(null);
                Assert.AreEqual(new DateTime(2026, 10, 2), datePicker.SelectedDate);
                datePanel.UpdateLayout();
                var controls = new RenderTargetBitmap(960, 700, 96, 96, PixelFormats.Pbgra32);
                controls.Render(datePanel);
                var controlsEncoder = new PngBitmapEncoder(); controlsEncoder.Frames.Add(BitmapFrame.Create(controls));
                using (var file = File.Create(Path.Combine(directory, "history-date-control-fixture.png"))) controlsEncoder.Save(file);

                var calendarPopup = (System.Windows.Controls.Primitives.Popup)datePicker.Template.FindName("PART_Popup", datePicker);
                var calendar = (System.Windows.Controls.Calendar)calendarPopup.Child;
                calendar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                calendar.Arrange(new Rect(calendar.DesiredSize)); calendar.UpdateLayout();
                var currentMonthDates = Descendants<System.Windows.Controls.Primitives.CalendarDayButton>(calendar)
                    .Where(button => button.DataContext is DateTime date && date.Month == 10 && date.Year == 2026).ToArray();
                Assert.HasCount(31, currentMonthDates);
                Assert.IsTrue(currentMonthDates.All(button => new Rect(calendar.RenderSize)
                    .Contains(new Rect(button.TranslatePoint(new Point(), calendar), button.RenderSize))), "展开的月份应完整显示所有日期。");
                var unavailableDates = currentMonthDates.Where(button => button.IsBlackedOut).ToArray();
                Assert.HasCount(7, unavailableDates);
                Assert.IsTrue(unavailableDates.All(button => button.Opacity < 1), "未来日期应在月历中以较淡的文字显示。");
                var calendarBitmap = new RenderTargetBitmap((int)Math.Ceiling(calendar.ActualWidth), (int)Math.Ceiling(calendar.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                calendarBitmap.Render(calendar);
                var calendarEncoder = new PngBitmapEncoder(); calendarEncoder.Frames.Add(BitmapFrame.Create(calendarBitmap));
                using (var file = File.Create(Path.Combine(directory, "expanded-calendar-fixture.png"))) calendarEncoder.Save(file);

                var popup = (System.Windows.Controls.Primitives.Popup)historyWindow.FindName("SensorPopup");
                System.Windows.Data.BindingOperations.ClearBinding(popup, System.Windows.Controls.Primitives.Popup.IsOpenProperty);
                popup.IsOpen = false; historyModel.IsSensorsOpen = true;
                ((FrameworkElement)historyWindow.Content).UpdateLayout();
                var toggle = (System.Windows.Controls.Primitives.ToggleButton)historyWindow.FindName("SensorToggle");
                var toggleText = Descendants<System.Windows.Controls.TextBlock>(toggle).Single(t => t.Text == "硬件状态");
                Assert.AreEqual(Color.FromRgb(0x18, 0x3D, 0x96), ((SolidColorBrush)toggleText.Foreground).Color,
                    "打开硬件状态时，深蓝文字应继承到淡蓝选中面。");
                var sensorPanel = (FrameworkElement)popup.Child; sensorPanel.DataContext = historyModel;
                sensorPanel.Measure(new Size(440, 500)); sensorPanel.Arrange(new Rect(sensorPanel.DesiredSize)); sensorPanel.UpdateLayout();
                Assert.HasCount(4, historyModel.SensorRows);
                Assert.IsTrue(Descendants<System.Windows.Controls.TextBlock>(sensorPanel).Any(t => t.Text == "1050 RPM"));
                var sensorBitmap = new RenderTargetBitmap(440, (int)Math.Ceiling(sensorPanel.ActualHeight), 96, 96, PixelFormats.Pbgra32); sensorBitmap.Render(sensorPanel);
                var sensorEncoder = new PngBitmapEncoder(); sensorEncoder.Frames.Add(BitmapFrame.Create(sensorBitmap));
                using (var file = File.Create(Path.Combine(directory, "expanded-sensors-fixture.png"))) sensorEncoder.Save(file);
                historyWindow.Close(); Assert.IsFalse(historyModel.IsSensorsOpen);

                Assert.IsNull(moneyWindow.Content); Assert.IsNull(moneyWindow.DataContext);
                Assert.AreEqual(0, moneyWindow.Resources.MergedDictionaries.Count);
                Assert.IsNull(money.HistoryData); Assert.IsTrue(money.IsSampling);
                var hardware = HardwareViewModelTests.Create(new HardwareViewModelTests.FakeChannelDashboard());
                hardware.Settings = model.Settings;
                hardware.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                var hardwareWindow = new MainWindow(hardware, 30, 30);
                hardware.UpdatePreferences(false, 30, 30);
                foreach (var (width, height, name) in new[] { (1164, 880, "hardware-dashboard.png"),
                    (944, 660, "hardware-minimum.png"), (1164, 880, "hardware-all-hidden.png"), (1164, 880, "hardware-modes.png") })
                {
                    if (name == "hardware-all-hidden.png")
                    {
                        foreach (var row in hardware.ChannelOptions.ToArray()) row.IsPlotted = false;
                        hardware.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                    }
                    if (name == "hardware-modes.png") hardware.ShowSettingsCommand.Execute(null);
                    var hardwareContent = (FrameworkElement)hardwareWindow.Content;
                    hardwareContent.Measure(new Size(width, height));
                    hardwareContent.Arrange(new Rect(0, 0, width, height));
                    hardwareContent.UpdateLayout();
                    if (name == "hardware-dashboard.png")
                    {
                        hardware.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                        hardwareContent.UpdateLayout();
                        var selector = (FrameworkElement)hardwareWindow.FindName("CategorySelector");
                        var categories = Descendants<System.Windows.Controls.RadioButton>(selector).ToArray();
                        Assert.HasCount(5, categories);
                        Assert.AreEqual("显卡", categories.Single(c => c.IsChecked == true).Content);
                        Assert.IsFalse(Descendants<System.Windows.Controls.CheckBox>(hardwareContent).Any(c => c.DataContext is PCWatt.App.ViewModels.PowerChannelViewModel));
                        Assert.IsNull(hardwareWindow.FindName("RecordingDetails"));
                    }
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(hardwareContent);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                }
                hardwareWindow.Close();
                var simpleModel = SimpleSelectionTests.Create();
                simpleModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                var simpleWindow = new MainWindow(simpleModel, 30, 30); simpleModel.UpdatePreferences(false, 30, 30);
                foreach (var key in new[] { "whole", "other", "peripherals" })
                {
                    simpleModel.SelectCategoryCommand.ExecuteAsync(key).GetAwaiter().GetResult();
                    var panel = (FrameworkElement)simpleWindow.Content;
                    panel.Measure(new Size(1104, 760)); panel.Arrange(new Rect(0, 0, 1104, 760)); panel.UpdateLayout();
                    var chart = (FrameworkElement)simpleWindow.FindName("Trend");
                    Assert.IsTrue(chart.TranslatePoint(new Point(0, chart.ActualHeight), panel).Y < 730, "默认窗口中应能看到完整曲线。");
                    var bitmap = new RenderTargetBitmap(1104, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(panel);
                    var label = new DrawingVisual();
                    using (var draw = label.RenderOpen())
                        draw.DrawText(new FormattedText("界面预览 · 测试数据，非真实测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                            new Typeface("Microsoft YaHei UI"), 12, Brushes.Gold, 1), new Point(810, 734));
                    bitmap.Render(label);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, "simple-" + key + "-fixture.png")); encoder.Save(file);
                }
                simpleModel.SelectCategoryCommand.ExecuteAsync("gpu").GetAwaiter().GetResult();
                Assert.IsTrue(simpleModel.HasDeviceChoices, "GPU 视图应提供两个设备选项。");
                var gpuPanel = (FrameworkElement)simpleWindow.Content;
                gpuPanel.Measure(new Size(944, 660)); gpuPanel.Arrange(new Rect(0, 0, 944, 660)); gpuPanel.UpdateLayout();
                var deviceSelector = (FrameworkElement)simpleWindow.FindName("DeviceSelector");
                var renderedDevices = Descendants<System.Windows.Controls.RadioButton>(deviceSelector)
                    .Where(r => r.Visibility == Visibility.Visible && r.ActualWidth > 0 && r.ActualHeight > 0).ToArray();
                Assert.HasCount(2, renderedDevices, "GPU 视图应同时显示独立显卡和集成显卡选项。");
                var selectorBounds = new Rect(0, 0, deviceSelector.ActualWidth, deviceSelector.ActualHeight);
                foreach (var device in renderedDevices)
                {
                    var deviceBounds = new Rect(device.TranslatePoint(new Point(0, 0), deviceSelector), device.RenderSize);
                    Assert.IsTrue(selectorBounds.Contains(deviceBounds),
                        $"设备选项不得超出选择区：{deviceBounds}，选择区 {selectorBounds}。");
                }
                Assert.IsTrue(deviceSelector.ActualHeight <= 40, $"设备选择控件不得在最小窗口中换行，实际高度 {deviceSelector.ActualHeight}。");
                var gpuChart = (FrameworkElement)simpleWindow.FindName("Trend");
                Assert.IsTrue(gpuChart.TranslatePoint(new Point(0, gpuChart.ActualHeight), gpuPanel).Y < 630,
                    "多设备选择在最小窗口中不应把功耗曲线挤出底部。");
                var categorySelector = (FrameworkElement)simpleWindow.FindName("CategorySelector");
                var categoryButtons = Descendants<System.Windows.Controls.RadioButton>(categorySelector).ToArray();
                var categoryBounds = categoryButtons.Select(button => new Rect(button.TranslatePoint(new Point(), gpuPanel), button.RenderSize)).ToArray();
                var devicePositions = renderedDevices.Select(button => new Rect(button.TranslatePoint(new Point(), gpuPanel), button.RenderSize)).ToArray();
                var integratedDevice = renderedDevices.Single(button => AutomationProperties.GetName(button) == "集成显卡");
                simpleModel.SelectDeviceCommand.ExecuteAsync(integratedDevice.CommandParameter).GetAwaiter().GetResult();
                gpuPanel.UpdateLayout();
                CollectionAssert.AreEqual(renderedDevices, Descendants<System.Windows.Controls.RadioButton>(deviceSelector).ToArray(), "切换显卡时应保留现有按钮。");
                CollectionAssert.AreEqual(devicePositions, renderedDevices.Select(button => new Rect(button.TranslatePoint(new Point(), gpuPanel), button.RenderSize)).ToArray(),
                    "切换显卡时两个按钮的位置和尺寸应保持一致。");
                Assert.AreSame(integratedDevice, renderedDevices.Single(button => button.IsChecked == true));
                var selectedCategory = categoryButtons.Single(r => r.IsChecked == true);
                Assert.AreEqual("显卡", selectedCategory.Content?.ToString());
                var selectedLabel = Descendants<System.Windows.Controls.TextBlock>(selectedCategory).Single(t => t.Text == "显卡");
                Assert.AreEqual(ColorConverter.ConvertFromString(HardwarePalette.Gpu.InkHex), ((SolidColorBrush)selectedLabel.Foreground).Color,
                    "选中显卡使用与分类一致的深橙色文字。");
                var categoryPalettes = new[] { HardwarePalette.Whole, HardwarePalette.Cpu, HardwarePalette.Gpu,
                    HardwarePalette.Peripheral, HardwarePalette.Other };
                for (var index = 0; index < categoryButtons.Length; index++)
                {
                    Assert.AreEqual(ColorConverter.ConvertFromString(categoryPalettes[index].InkHex),
                        ((SolidColorBrush)categoryButtons[index].Foreground).Color, "每个硬件分类的文字使用对应主题色。");
                }
                var gpuSurface = (System.Windows.Controls.Border)selectedCategory.Template.FindName("Tab", selectedCategory);
                Assert.AreEqual(ColorConverter.ConvertFromString(HardwarePalette.Gpu.SoftHex), ((SolidColorBrush)gpuSurface.Background).Color,
                    "选中显卡使用同色系浅底。");
                Assert.IsTrue(renderedDevices.All(button => ((SolidColorBrush)button.Foreground).Color ==
                    (Color)ColorConverter.ConvertFromString(HardwarePalette.Gpu.InkHex)), "显卡子选项沿用显卡分类色。");
                var overviewButton = Descendants<System.Windows.Controls.Button>(gpuPanel)
                    .Single(b => Descendants<System.Windows.Controls.TextBlock>(b).Any(t => t.Text == "概览"));
                var selectedIndicator = overviewButton.Template.FindName("Indicator", overviewButton) as System.Windows.Controls.Border
                    ?? throw new AssertFailedException("侧栏导航模板应包含选中指示条。");
                Assert.AreEqual(Visibility.Visible, selectedIndicator.Visibility, "当前概览导航应显示选中指示条。");
                var gpuBitmap = new RenderTargetBitmap(944, 660, 96, 96, PixelFormats.Pbgra32); gpuBitmap.Render(gpuPanel);
                var gpuLabel = new DrawingVisual();
                using (var draw = gpuLabel.RenderOpen())
                    draw.DrawText(new FormattedText("界面预览 · 测试数据，非真实测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        new Typeface("Microsoft YaHei UI"), 11, Brushes.Gold, 1), new Point(770, 640));
                gpuBitmap.Render(gpuLabel);
                var gpuEncoder = new PngBitmapEncoder(); gpuEncoder.Frames.Add(BitmapFrame.Create(gpuBitmap));
                using (var gpuFile = File.Create(Path.Combine(directory, "simple-gpu-minimum-fixture.png"))) gpuEncoder.Save(gpuFile);
                simpleModel.SelectCategoryCommand.ExecuteAsync("cpu").GetAwaiter().GetResult();
                gpuPanel.UpdateLayout();
                CollectionAssert.AreEqual(categoryBounds, categoryButtons.Select(button => new Rect(button.TranslatePoint(new Point(), gpuPanel), button.RenderSize)).ToArray(),
                    "切换硬件类别时，主选项的位置和尺寸应保持一致。");
                simpleWindow.Close();
                var easyModel = HardwareViewModelTests.Create(new HardwareViewModelTests.FakeChannelDashboard(true));
                var easyPreferences = new PCWatt.Infrastructure.Configuration.AppSettings();
                easyModel.Settings = new PCWatt.App.ViewModels.SettingsViewModel(() => easyPreferences,
                    update => { easyPreferences = update(easyPreferences); return Task.CompletedTask; },
                    powerChannels: () => new HardwareViewModelTests.FakeChannelDashboard(true).Channels);
                easyModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                easyModel.ShowSettingsCommand.Execute(null);
                var easyWindow = new MainWindow(easyModel, 30, 30); easyModel.UpdatePreferences(false, 30, 30);
                var easyPanel = (FrameworkElement)easyWindow.Content;
                easyPanel.Measure(new Size(1164, 880)); easyPanel.Arrange(new Rect(0, 0, 1164, 880)); easyPanel.UpdateLayout();
                Assert.IsFalse(Descendants<System.Windows.Controls.Expander>(easyPanel).Any(e => e.Header?.ToString()?.Contains("高级", StringComparison.Ordinal) == true));
                Assert.IsFalse(Descendants<System.Windows.Controls.Button>(easyPanel).Any(b => b.Content?.ToString() == "保存为新估算方案"));
                Assert.IsNotNull(easyWindow.FindName("PeripheralEditorHeading"), "外设设置必须保留。");
                Assert.IsNotNull(easyWindow.FindName("DataEditorHeading"));
                Assert.IsTrue(Descendants<System.Windows.Controls.Button>(easyPanel).Any(b => b.Content?.ToString() == "备份数据"));
                Assert.IsTrue(Descendants<System.Windows.Controls.Button>(easyPanel).Any(b => b.Content?.ToString() == "恢复数据"));
                easyWindow.Close();
                foreach (var (profile, name) in new (WholePcEstimateProfile?, string)[] { (null, "whole-unknown.png"), (WholePcAndCpuTests.Profile, "whole-estimated-fixture.png") })
                {
                    var wholeModel = new PCWatt.App.ViewModels.MainViewModel(new WholePcAndCpuTests.WholeDashboard(profile),
                        new PCWatt.Core.Services.CostCalculator(), null, new FakeClock(TestData.Origin), TimeZoneInfo.Utc,
                        TimeSpan.FromSeconds(90), showWholePc: true);
                    wholeModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                    var wholeWindow = new MainWindow(wholeModel, 30, 30); wholeModel.UpdatePreferences(false, 30, 30);
                    var panel = (FrameworkElement)wholeWindow.Content;
                    panel.Measure(new Size(1164, 880)); panel.Arrange(new Rect(0, 0, 1164, 880)); panel.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(1164, 880, 96, 96, PixelFormats.Pbgra32); bitmap.Render(panel);
                    var watermark = new DrawingVisual();
                    using (var draw = watermark.RenderOpen())
                    {
                        draw.DrawRectangle(new SolidColorBrush(Color.FromArgb(230, 30, 40, 55)), null, new Rect(650, 848, 490, 27));
                        draw.DrawText(new FormattedText("布局测试 · 固定样本，非真实硬件测量", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                            new Typeface("Microsoft YaHei UI"), 12, Brushes.Gold, 1), new Point(670, 854));
                    }
                    bitmap.Render(watermark);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                    wholeWindow.Close();
                }
                var monitorTime = new ManualSamplingTime();
                var monitorSource = new TrackingPowerSource(monitorTime);
                var monitorRepository = new MemoryEnergyRepository();
                var monitor = new PCWatt.Core.Services.SamplingCoordinator(() => monitorSource, monitorRepository, 5, monitorTime);
                monitor.Start();
                SamplingCoordinatorTests.UntilAsync(() => monitorSource.Reads == 1 && monitorTime.ActiveTimers == 1).GetAwaiter().GetResult();
                var creations = 0;
                var session = new PCWatt.App.Services.OnDemandWindowSession(() =>
                {
                    creations++;
                    var freshModel = SimpleSelectionTests.Create();
                    freshModel.RefreshAsync(false, CancellationToken.None).GetAwaiter().GetResult();
                    return new MainWindow(freshModel, 5, 30, monitor);
                });
                Assert.IsNull(session.Current); Assert.AreEqual(0, creations, "后台不应提前创建窗口。");
                MainWindow? previousWindow = null;
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    var freshWindow = session.Open();
                    Assert.AreSame(freshWindow, session.Open()); Assert.AreNotSame(previousWindow, freshWindow);
                    Assert.AreEqual(1, freshWindow.Resources.MergedDictionaries.Count);
                    Assert.AreEqual(cycle + 1, creations);
                    session.Release(); session.Release(); Assert.IsNull(session.Current);
                    Assert.IsNull(freshWindow.Content); Assert.IsNull(freshWindow.DataContext);
                    Assert.AreEqual(0, freshWindow.Resources.MergedDictionaries.Count);
                    var reads = monitorSource.Reads;
                    monitorTime.Advance(TimeSpan.FromSeconds(5));
                    SamplingCoordinatorTests.UntilAsync(() => monitorSource.Reads > reads && monitorTime.ActiveTimers == 1).GetAwaiter().GetResult();
                    Assert.AreEqual(0, monitorSource.Disposals, "关闭界面不能释放仍在监控的硬件对象。");
                    previousWindow = freshWindow;
                }
                monitor.StopAsync().GetAwaiter().GetResult(); monitor.DisposeAsync().AsTask().GetAwaiter().GetResult();
                Assert.AreEqual(4, monitorRepository.Samples.Length, "按需重建界面后仍只保留一个有效采样循环。");
                Assert.AreEqual(0, application.Windows.Count);
                application.Shutdown();
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "WPF 渲染超时。");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T value) yield return value;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static string FindProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PCWatt.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("找不到解决方案目录。");
    }
}
