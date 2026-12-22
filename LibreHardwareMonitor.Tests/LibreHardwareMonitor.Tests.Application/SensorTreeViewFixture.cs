// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Drawing;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using LibreHardwareMonitor.Windows.Forms.UI;
using Xunit;
using Node = LibreHardwareMonitor.Windows.Forms.UI.Node;
using ToolTipProvider = LibreHardwareMonitor.Windows.Forms.UI.NodeToolTipProvider;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// The real tree control over a sensor tree, with the columns and row controls MainForm gives it. It sits in a panel
/// without a window, so nothing is ever shown.
/// </summary>
internal sealed class SensorTreeViewFixture : IDisposable
{
    internal SensorTreeViewFixture(SensorTreeFixture sensors, int width, int height)
    {
        Sensors = sensors;
        var name = new TreeColumn("Sensor", 250);
        var value = new TreeColumn("Value", 100);
        Tree.UseColumns = true;
        Tree.FullRowSelect = true;
        Tree.SelectionMode = TreeSelectionMode.Multi;
        Tree.RowHeight = 18;
        Tree.Dock = DockStyle.Fill;
        Tree.Columns.Add(name);
        Tree.Columns.Add(value);

        var plot = new NodeCheckBox { DataPropertyName = "Plot", LeftMargin = 3, ParentColumn = name };
        plot.IsVisibleValueNeeded += (_, e) => e.Value = e.Node.Tag is SensorNode;
        Name = CreateText("Text", name);
        Tree.NodeControls.Add(new NodeIcon { DataPropertyName = "Image", LeftMargin = 1, ParentColumn = name });
        Tree.NodeControls.Add(plot);
        Tree.NodeControls.Add(Name);
        Tree.NodeControls.Add(CreateText("Value", value));

        Tree.Model = sensors.Model;
        Host.Size = new Size(width, height);
        Host.Controls.Add(Tree);
    }

    internal Panel Host { get; } = new();

    internal NodeTextBox Name { get; }

    internal SensorTreeFixture Sensors { get; }

    internal TreeViewAdv Tree { get; } = new();

    internal TreeNodeAdv Row(Node node) => Tree.AllNodes.Single(row => row.Tag == node);

    /// <summary>
    /// Runs a user interface test on its own thread. An exception in a window procedure fails the test there;
    /// by default WinForms would open an error dialog on the desktop and wait for an answer.
    /// </summary>
    internal static void Run(Action test)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                test();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }) { IsBackground = true, Name = "User interface test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "The user interface test did not finish.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public void Dispose() => Host.Dispose();

    private static NodeTextBox CreateText(string property, TreeColumn column) => new()
    {
        DataPropertyName = property,
        LeftMargin = 3,
        ParentColumn = column,
        ToolTipProvider = new ToolTipProvider(),
        Trimming = StringTrimming.EllipsisCharacter,
        UseCompatibleTextRendering = true
    };
}
