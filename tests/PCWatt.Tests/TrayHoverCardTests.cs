using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.ExceptionServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCWatt.App.Services;
using PCWatt.Core.Models;
using Forms = System.Windows.Forms;

namespace PCWatt.Tests;

[TestClass]
public sealed class TrayHoverCardTests
{
    [TestMethod]
    public void TooltipRowsUseHardwareColorsAndDisposeWhenClosed()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                const string text = "整机估算：156.9 W\nCPU：12.5% · 55°C\n显卡：25% · 38°C\n内存：65%";
                using var card = new TrayHoverCard(text);
                card.Show();
                card.PerformLayout();
                var labels = card.Controls.OfType<Forms.FlowLayoutPanel>().Single().Controls.OfType<Forms.Label>().ToArray();
                Assert.HasCount(4, labels);
                CollectionAssert.AreEqual(text.Split('\n'), labels.Select(row => row.Text).ToArray());
                Assert.AreEqual(text, card.AccessibleName);
                Assert.IsFalse(card.ShowInTaskbar);
                Assert.AreNotSame(card, Forms.Form.ActiveForm, "只读托盘提示不能抢走焦点。");
                var kinds = new[] { PowerComponentKind.WholePc, PowerComponentKind.Cpu, PowerComponentKind.Gpu, PowerComponentKind.Memory };
                for (var index = 0; index < labels.Length; index++)
                {
                    var expected = Forms.SystemInformation.HighContrast ? SystemColors.InfoText : ColorTranslator.FromHtml(HardwarePalette.Get(kinds[index]).InkHex);
                    Assert.AreEqual(expected, labels[index].ForeColor);
                    var bounds = new Rectangle(card.PointToClient(labels[index].PointToScreen(Point.Empty)), labels[index].Size);
                    Assert.IsTrue(card.ClientRectangle.Contains(bounds), "每个读数应完整放进提示框。");
                }
                var root = new DirectoryInfo(AppContext.BaseDirectory);
                while (root is not null && !File.Exists(Path.Combine(root.FullName, "PCWatt.sln"))) root = root.Parent;
                Assert.IsNotNull(root);
                var directory = Path.Combine(root.FullName, "artifacts", "ui");
                Directory.CreateDirectory(directory);
                using var bitmap = new Bitmap(card.Width, card.Height);
                card.DrawToBitmap(bitmap, card.ClientRectangle);
                bitmap.Save(Path.Combine(directory, "tray-category-colors-fixture.png"), ImageFormat.Png);
                card.UpdateReadings("整机功耗：暂不可读 · 已暂停\nCPU：暂不可读\n显卡：暂不可读\n内存：暂不可读");
                Assert.DoesNotContain("PC Watt", card.AccessibleName ?? "");
                card.Close();
                Assert.IsTrue(card.IsDisposed);
            }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)));
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    public void TooltipPlacementStaysInsideNegativeCoordinateMonitorAtEveryEdge()
    {
        var area = new Rectangle(-1920, -1080, 1920, 1040);
        var card = new Size(280, 145);
        foreach (var pointer in new[] { new Point(-1920, -1080), new Point(-1, -1080), new Point(-1, -41), new Point(-1920, -41) })
        {
            var location = TrayHoverCard.Placement(area, card, pointer, 8);
            Assert.IsTrue(area.Contains(new Rectangle(location, card)));
            Assert.IsFalse(new Rectangle(location, card).Contains(pointer));
        }
    }
}
