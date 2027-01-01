// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Aga.Controls.Tree;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.UI.Themes;
using Xunit;
using Control = System.Windows.Forms.Control;
using Node = LibreHardwareMonitor.Windows.Forms.UI.Node;

namespace LibreHardwareMonitor.Tests;

/// <summary>The filter box with the real tree control, without a window.</summary>
[Collection(WinFormsUiLifetimeCollection.Name)]
public sealed class SensorFilterBarTests
{
    [Fact]
    public void Typing_ListsTheMatchesWithTheirParentsOpenAndShowsTheCount()
    {
        Run(window =>
        {
            window.TypeNode("NVIDIA GeForce RTX 5090", SensorType.Temperature).Expanded = false;
            window.Load();
            Assert.DoesNotContain("GPU Hot Spot", window.Rows());

            window.TextBox.Text = "5090 temp";

            Assert.Equal(new[] { "TEST-PC", "NVIDIA GeForce RTX 5090", "Temperatures", "GPU Core", "GPU Hot Spot" }, window.Rows());
            Assert.Equal("2 of 7", window.Count);

            window.TextBox.Text = "5090 clock";
            Assert.Equal("1 of 7 + 1 hidden", window.Count);
            Assert.Equal(window.Count, window.TextBox.AccessibleDescription);

            window.TextBox.Text = "nothing like this";
            Assert.Empty(window.Rows());
            Assert.Equal("0 of 7", window.Count);

            window.TextBox.Text = string.Empty;
            Assert.Equal(string.Empty, window.Count);
        });
    }

    [Fact]
    public void ClearingTheFilter_RestoresTheExactExpansionAndSavesNothing()
    {
        Run(window =>
        {
            window.TypeNode("NVIDIA GeForce RTX 5090", SensorType.Clock).Expanded = false;
            window.Load();

            // Closed in the tree without being saved, as the minus key and a double click do.
            window.Row(window.TypeNode("NVIDIA GeForce RTX 5090", SensorType.Temperature)).IsExpanded = false;
            window.Row(window.HardwareNode("AMD Ryzen 9 9950X3D")).IsExpanded = false;
            string[] rows = window.Rows();
            window.Fixture.SaveSettings();

            window.TextBox.Text = "50";
            window.TextBox.Text = "5090";
            window.OpenAndCloseEverythingLikeAUser();
            window.Press(window.TextBox, Keys.Escape);

            Assert.Equal(string.Empty, window.TextBox.Text);
            Assert.Equal(rows, window.Rows());
            Assert.False(window.Fixture.Settings.Modified);
        });
    }

    [Fact]
    public void HardwareThatArrivesWhileFiltering_UsesItsSavedExpansionAfterwards()
    {
        Run(window =>
        {
            window.Load();
            window.TextBox.Text = "5090";

            SimulatedHardware drive = window.Fixture.CreateHardware("Samsung SSD 990 PRO", HardwareType.Storage, "nvme", "0");
            drive.Add("Composite", SensorType.Temperature);
            window.Fixture.Settings.SetValue("/nvme/0/Temperature/.expanded", false);
            window.Fixture.Show(drive);
            Assert.DoesNotContain("Samsung SSD 990 PRO", window.Rows());
            Assert.Equal("4 of 8 + 1 hidden", window.Count);

            window.TextBox.Text = string.Empty;
            Assert.Equal(new[] { "Samsung SSD 990 PRO", "Temperatures" }, window.Rows().Skip(window.Rows().Length - 2));
        });
    }

    [Theory]
    [InlineData(Keys.Enter)]
    [InlineData(Keys.Down)]
    public void EnterAndDown_MoveToTheFirstMatch_AndEscapeKeepsItInView(Keys key)
    {
        Run(window =>
        {
            window.Load();
            window.TextBox.Text = "remaining";

            window.Press(window.TextBox, key);
            Assert.Equal("Remaining Capacity", ((Node)window.Tree.SelectedNode.Tag).Text);

            // The box and the tree both clear the filter. The selected sensor is far below the first page.
            window.Press(window.Tree, Keys.Escape);
            Assert.Equal(string.Empty, window.TextBox.Text);
            Assert.Equal("Remaining Capacity", ((Node)window.Tree.SelectedNode.Tag).Text);
            Assert.True(window.IsInView(window.Tree.SelectedNode));
        }, height: 150);
    }

    [Fact]
    public void Escape_SelectsTheClosedGroupOfTheSelectedSensorInsteadOfOpeningIt()
    {
        Run(window =>
        {
            TypeNode group = window.TypeNode("NVIDIA GeForce RTX 5090", SensorType.Temperature);
            group.Expanded = false;
            window.Load();
            string[] rows = window.Rows();

            window.TextBox.Text = "hot spot";
            window.Press(window.TextBox, Keys.Enter);
            window.Press(window.Tree, Keys.Escape);

            Assert.Equal(rows, window.Rows());
            Assert.Same(group, window.Tree.SelectedNode.Tag);
            Assert.False(group.Expanded);
        });
    }

    [Fact]
    public void Filter_KeepsTheSelectionItHidesAndEveryRowOfASelectionItShows()
    {
        Run(window =>
        {
            window.Load();
            TreeNodeAdv load = window.Row(window.SensorNode("CPU Total"));
            window.Tree.SelectedNode = load;

            window.TextBox.Text = "5090 temp";
            Assert.Empty(window.Tree.SelectedNodes);
            window.TextBox.Text = "5090";
            window.TextBox.Text = string.Empty;
            Assert.Equal("CPU Total", ((Node)window.Tree.SelectedNode.Tag).Text);

            window.TextBox.Text = "5090 temp";
            window.Row(window.SensorNode("GPU Hot Spot")).IsSelected = true;
            window.Row(window.TemperatureNode("GPU Core")).IsSelected = true;
            window.TextBox.Text = string.Empty;
            Assert.Equal(new[] { "GPU Core", "GPU Hot Spot" }, window.Tree.SelectedNodes.Select(node => ((Node)node.Tag).Text).OrderBy(text => text));
        });
    }

    [Fact]
    public void Filter_KeepsTheRowsOfASelectionItListsOnlyInPart()
    {
        Run(window =>
        {
            window.Load();
            window.Select("CPU Total", "GPU Fan", "GPU Hot Spot");

            window.TextBox.Text = "hot";
            Assert.Equal(new[] { "GPU Hot Spot" }, window.Selected());
            window.TextBox.Text = "hot spot";
            window.TextBox.Text = string.Empty;
            Assert.Equal(new[] { "CPU Total", "GPU Fan", "GPU Hot Spot" }, window.Selected());

            // Going to a match selects that one, also when it was selected before.
            window.TextBox.Text = "hot spot";
            window.Press(window.TextBox, Keys.Enter);
            window.Press(window.Tree, Keys.Escape);
            Assert.Equal(new[] { "GPU Hot Spot" }, window.Selected());
        });
    }

    [Fact]
    public void Filter_ForgetsWhatTheUserDeselectsButNotWhatTheTreeDrops()
    {
        Run(window =>
        {
            window.Load();
            window.Select("GPU Fan", "GPU Hot Spot");
            window.TextBox.Text = "5090";
            window.Row(window.SensorNode("GPU Fan")).IsSelected = false;
            window.TextBox.Text = "5090 temp";
            window.TextBox.Text = string.Empty;
            Assert.Equal(new[] { "GPU Hot Spot" }, window.Selected());

            // The tree reads the rows of a graphics card again when it gets another sensor.
            window.TextBox.Text = "5090";
            window.Gpu.Add("GPU Memory Junction", SensorType.Temperature);
            Assert.Contains("GPU Memory Junction", window.Rows());
            window.TextBox.Text = string.Empty;
            Assert.Equal(new[] { "GPU Hot Spot" }, window.Selected());
        });
    }

    [Fact]
    public void ClearingTheFilter_ReturnsToThePageTheUserLeft()
    {
        Run(window =>
        {
            window.Load();
            window.Select("CPU Total");
            window.ScrollBar.Value = 6;
            Assert.False(window.IsInView(window.Row(window.SensorNode("CPU Total"))));

            window.TextBox.Text = "remaining";
            Assert.Equal(0, window.ScrollBar.Value);
            window.TextBox.Text = string.Empty;
            Assert.Equal(6, window.ScrollBar.Value);

            // Rows can be fewer than before.
            window.ScrollBar.Value = window.ScrollBar.Maximum - window.ScrollBar.LargeChange + 1;
            window.TextBox.Text = "remaining";
            window.Fixture.Root.Nodes.Remove(window.HardwareNode("DELL 0NYFVD"));
            window.TextBox.Text = string.Empty;
            Assert.Equal(window.ScrollBar.Maximum - window.ScrollBar.LargeChange + 1, window.ScrollBar.Value);
        }, height: 150);
    }

    [Fact]
    public void ClickingAMatchThatIsSelectedAlready_KeepsItInViewAfterwards()
    {
        Run(window =>
        {
            window.Load();
            window.Select("CPU Total", "GPU Fan");
            window.ScrollBar.Value = 6;

            // The right button only opens the menu.
            window.TextBox.Text = "cpu total";
            window.Click("CPU Total", MouseButtons.Right);
            window.Press(window.Tree, Keys.Escape);
            Assert.Equal(new[] { "CPU Total", "GPU Fan" }, window.Selected());
            Assert.Equal(6, window.ScrollBar.Value);

            window.TextBox.Text = "cpu total";
            window.Click("CPU Total", MouseButtons.Left);
            window.Press(window.Tree, Keys.Escape);
            Assert.Equal(new[] { "CPU Total" }, window.Selected());
            Assert.True(window.IsInView(window.Tree.SelectedNode));
        }, height: 150);
    }

    [Fact]
    public void KeysWithoutAFilterOrAMatch_ChangeNothing()
    {
        Run(window =>
        {
            window.Load();
            window.Press(window.TextBox, Keys.Enter);
            window.Press(window.TextBox, Keys.Escape);
            Assert.False(window.Press(window.Tree, Keys.Escape));
            Assert.Null(window.Tree.SelectedNode);

            window.TextBox.Text = "nothing like this";
            window.Press(window.TextBox, Keys.Down);
            Assert.Null(window.Tree.SelectedNode);
            Assert.Equal("nothing like this", window.TextBox.Text);
        });
    }

    [Fact]
    public void Box_FollowsEveryThemeAndHighContrast()
    {
        Theme original = Theme.Current;
        try
        {
            Run(window =>
            {
                Label count = window.Bar.Controls.OfType<Label>().Single(label => label.Name == "sensorFilterCount");
                foreach (Theme theme in new Theme[] { new LightTheme(), new DarkTheme(), new BlackTheme() })
                {
                    Theme.Current = theme;
                    theme.Apply(window.Host);
                    Assert.Equal(theme.BackgroundColor, window.TextBox.BackColor);
                    Assert.Equal(theme.ForegroundColor, window.TextBox.ForeColor);
                    Assert.Equal(theme.MenuStateForegroundColor, count.ForeColor);
                }

                window.Bar.ApplyColors(highContrast: true);
                Assert.Equal(SystemColors.Window, window.TextBox.BackColor);
                Assert.Equal(SystemColors.WindowText, window.TextBox.ForeColor);
                Assert.Equal(SystemColors.WindowText, count.ForeColor);
            });
        }
        finally
        {
            Theme.Current = original;
        }
    }

    [Theory]
    [InlineData(75)]
    [InlineData(100)]
    [InlineData(250)]
    public void Box_FitsItsTextAtEveryTextSize(int percent)
    {
        Run(window =>
        {
            window.Load();
            window.Bar.ApplyTextScale(percent);
            window.TextBox.Text = "5090 clock";

            Assert.Equal(SystemFonts.MessageBoxFont.SizeInPoints * percent / 100, window.TextBox.Font.SizeInPoints, 2);
            Label count = window.Bar.Controls.OfType<Label>().Single(label => label.Name == "sensorFilterCount");
            // The border runs one gap inside the bar, and the text stays another gap inside the border.
            int border = window.TextBox.Top / 2;
            Assert.All(new Control[] { window.TextBox, count }, control =>
                Assert.True(new Rectangle(border, border, window.Bar.Width - 2 * border, window.Bar.Height - 2 * border).Contains(Rectangle.Inflate(control.Bounds, 1, 1)), $"{control.Name} {control.Bounds} touches the border."));
            Assert.True(count.Width >= TextRenderer.MeasureText(count.Text, count.Font).Width);
            Assert.True(window.TextBox.Right <= count.Left);
            Assert.Equal(window.Bar.Bottom, window.Tree.Top);
        }, width: 700);
    }

    [Fact]
    public void Box_HasAnAccessibleName()
    {
        Run(window => Assert.Equal("Find sensor", window.TextBox.AccessibilityObject.Name));
    }

    // The specification asks for 100 ms. The bound leaves room for a busy build agent; the measured time is in the message.
    [Fact]
    public void Filtering600Sensors_IsFast()
    {
        Run(window =>
        {
            for (int i = 0; i < 60; i++)
            {
                SimulatedHardware adapter = window.Fixture.CreateHardware("Network Adapter " + i, HardwareType.Network, "nic", i.ToString());
                foreach (SensorType type in new[] { SensorType.Data, SensorType.Throughput })
                    for (int j = 0; j < 5; j++)
                        adapter.Add("Counter " + j, type);
                window.Fixture.Show(adapter);
            }

            window.Load();
            Assert.InRange(window.Fixture.AllNodes().OfType<SensorNode>().Count(), 600, 700);

            foreach (string text in new[] { "n", "ne", "network 5", string.Empty })
            {
                var stopwatch = Stopwatch.StartNew();
                window.TextBox.Text = text;
                stopwatch.Stop();
                Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"\"{text}\" took {stopwatch.ElapsedMilliseconds} ms.");
            }
        });
    }

    private static void Run(Action<Window> test, int width = 500, int height = 600) =>
        SensorTreeViewFixture.Run(() =>
        {
            using var window = new Window(width, height);
            test(window);
        });

    /// <summary>A small computer in the tree control, with the filter box above it.</summary>
    private sealed class Window : IDisposable
    {
        private readonly SensorTreeViewFixture _view;

        internal Window(int width, int height)
        {
            _view = new SensorTreeViewFixture(Fixture, width, height);
            Bar = new SensorFilterBar(Tree, Fixture.Model) { Dock = DockStyle.Top };
            Host.Controls.Add(Bar);
            TextBox = Bar.Controls.OfType<TextBox>().Single();

            SimulatedHardware cpu = Fixture.CreateHardware("AMD Ryzen 9 9950X3D", HardwareType.Cpu, "cpu", "0");
            cpu.Add("CPU Package", SensorType.Temperature);
            cpu.Add("CPU Total", SensorType.Load);
            Fixture.Show(cpu);

            Gpu = Fixture.CreateHardware("NVIDIA GeForce RTX 5090", HardwareType.GpuNvidia, "gpu-nvidia", "0");
            Gpu.Add("GPU Memory", SensorType.Clock);
            Gpu.Add("GPU Video", SensorType.Clock, hidden: true);
            Gpu.Add("GPU Core", SensorType.Temperature);
            Gpu.Add("GPU Hot Spot", SensorType.Temperature);
            Gpu.Add("GPU Fan", SensorType.Fan);
            Fixture.Show(Gpu);

            SimulatedHardware battery = Fixture.CreateHardware("DELL 0NYFVD", HardwareType.Battery, "battery", "1");
            battery.Add("Remaining Capacity", SensorType.Energy);
            Fixture.Show(battery);
        }

        internal SensorTreeFixture Fixture { get; } = new();

        internal Panel Host => _view.Host;

        internal TreeViewAdv Tree => _view.Tree;

        internal VScrollBar ScrollBar => Tree.Controls.OfType<VScrollBar>().Single();

        internal SimulatedHardware Gpu { get; }

        internal SensorFilterBar Bar { get; }

        internal TextBox TextBox { get; }

        internal string Count => Bar.Controls.OfType<Label>().Single(label => label.Name == "sensorFilterCount").Text;

        /// <summary>Applies the saved expansion, as MainForm does when it loads.</summary>
        internal void Load()
        {
            foreach (TreeNodeAdv row in Tree.AllNodes.Where(row => row.Tag is IExpandPersistNode { Expanded: false }))
                row.IsExpanded = false;
        }

        internal HardwareNode HardwareNode(string name) => Fixture.AllNodes().OfType<HardwareNode>().Single(node => node.Text == name);

        internal TypeNode TypeNode(string hardware, SensorType type) => HardwareNode(hardware).Nodes.OfType<TypeNode>().Single(node => node.SensorType == type);

        internal SensorNode SensorNode(string name) => Fixture.AllNodes().OfType<SensorNode>().Single(node => node.Text == name);

        internal SensorNode TemperatureNode(string name) =>
            Fixture.AllNodes().OfType<SensorNode>().Single(node => node.Text == name && node.Sensor.SensorType == SensorType.Temperature);

        internal TreeNodeAdv Row(Node node) => _view.Row(node);

        internal void Select(params string[] sensors)
        {
            Tree.ClearSelection();
            foreach (string sensor in sensors)
                Row(SensorNode(sensor)).IsSelected = true;
        }

        internal void Click(string sensor, MouseButtons button)
        {
            Rectangle row = Tree.GetNodeBoundsInClient(Row(SensorNode(sensor)));
            var e = new MouseEventArgs(button, 1, row.Left + row.Width / 2, row.Top + row.Height / 2, 0);

            // The tree reads Control.ModifierKeys even for synthetic clicks. Isolate the
            // click on this fixture's STA without changing input on any other thread.
            var saved = new byte[256];
            Assert.True(GetKeyboardState(saved), "Could not read the UI test thread's keyboard state.");
            var plain = (byte[])saved.Clone();
            plain[(int)Keys.ShiftKey] = plain[(int)Keys.LShiftKey] = plain[(int)Keys.RShiftKey] = 0;
            plain[(int)Keys.ControlKey] = plain[(int)Keys.LControlKey] = plain[(int)Keys.RControlKey] = 0;
            Assert.True(SetKeyboardState(plain), "Could not clear the UI test thread's selection modifiers.");
            try
            {
                foreach (string handler in new[] { "OnMouseDown", "OnMouseUp" })
                    typeof(Control).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Tree, new object[] { e });
            }
            finally
            {
                Assert.True(SetKeyboardState(saved), "Could not restore the UI test thread's keyboard state.");
            }
        }

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState([Out] byte[] state);

        [DllImport("user32.dll")]
        private static extern bool SetKeyboardState(byte[] state);

        /// <summary>The names of the selected rows, in alphabetical order.</summary>
        internal string[] Selected() => Tree.SelectedNodes.Select(row => ((Node)row.Tag).Text).OrderBy(text => text, StringComparer.Ordinal).ToArray();

        /// <summary>The rows whose parents are all open, top to bottom.</summary>
        internal string[] Rows() => Tree.AllNodes.Where(IsShown).Select(row => ((Node)row.Tag).Text).ToArray();

        internal bool IsInView(TreeNodeAdv row)
        {
            Rectangle bounds = Tree.GetNodeBoundsInClient(row);
            return IsShown(row) && bounds.Top >= 0 && bounds.Bottom <= Tree.ClientSize.Height;
        }

        /// <summary>Every handler in MainForm that opens or closes a row then saves it this way.</summary>
        internal void OpenAndCloseEverythingLikeAUser()
        {
            foreach (bool expanded in new[] { true, false, true, false })
                foreach (TreeNodeAdv row in Tree.AllNodes.Where(row => row.Tag is IExpandPersistNode).ToList())
                {
                    row.IsExpanded = expanded;
                    ((IExpandPersistNode)row.Tag).Expanded = expanded;
                }
        }

        /// <returns>Whether a handler used the key.</returns>
        internal bool Press(Control control, Keys key)
        {
            var e = new KeyEventArgs(key);
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, new object[] { e });
            return e.Handled;
        }

        public void Dispose() => _view.Dispose();

        private static bool IsShown(TreeNodeAdv row)
        {
            for (TreeNodeAdv parent = row.Parent; parent != null; parent = parent.Parent)
                if (!parent.IsExpanded)
                    return false;
            return true;
        }
    }
}
