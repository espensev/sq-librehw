// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Aga.Controls.Tree;
using LibreHardwareMonitor.Windows.Forms.UI.Themes;

namespace LibreHardwareMonitor.Windows.Forms.UI;

/// <summary>
/// The filter box above the sensor tree. It filters as the user types, shows how many sensors match, and puts the
/// tree back as it was when the filter is cleared.
/// </summary>
internal sealed class SensorFilterBar : Panel
{
    private readonly Label _count = new() { Name = "sensorFilterCount", TextAlign = ContentAlignment.MiddleRight };
    private readonly TreeModel _model;
    private readonly HintTextBox _textBox = new() { Name = "sensorFilterTextBox", AccessibleName = "Find sensor", BorderStyle = BorderStyle.None };
    private readonly TreeViewAdv _tree;

    private Color _borderColor;
    private Color _focusColor;
    private Font _scaledFont;

    // The tree as it was before the filter.
    private Dictionary<object, bool> _expansion;
    private int _firstRow;

    // What the user selected last, the rows that stand for it in the tree now, and whether it came after the filter.
    private bool _isNewSelection;
    private List<TreeNodeAdv> _selectedRows = new();
    private List<object> _selection;

    internal SensorFilterBar(TreeViewAdv tree, TreeModel model)
    {
        _tree = tree;
        _model = model;

        Name = "sensorFilterBar";
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        Controls.AddRange(new Control[] { _textBox, _count });

        _textBox.GotFocus += delegate { Invalidate(true); };
        _textBox.LostFocus += delegate { Invalidate(true); };
        _textBox.TextChanged += delegate { ApplyFilter(); };
        _textBox.KeyDown += TextBox_KeyDown;
        _tree.KeyDown += Tree_KeyDown;
        _tree.MouseUp += Tree_MouseUp;
        _model.MatchesChanged += Model_MatchesChanged;

        ApplyTheme();
        ApplyTextScale(UiScale.DefaultPercent);
    }

    private Rectangle Box => new(Gap, Gap, Width - 2 * Gap, Height - 2 * Gap);

    private int Gap => LogicalToDeviceUnits(4);

    private VScrollBar ScrollBar => _tree.Controls.OfType<VScrollBar>().Single();

    /// <summary>Moves to the filter box, ready to type over what is in it.</summary>
    internal void FocusFilter()
    {
        _textBox.Focus();
        _textBox.SelectAll();
    }

    internal void ApplyTheme() => ApplyColors(SystemInformation.HighContrast);

    internal void ApplyColors(bool highContrast)
    {
        Theme theme = Theme.Current;
        BackColor = highContrast ? SystemColors.Window : theme.BackgroundColor;
        _textBox.BackColor = BackColor;
        _textBox.ForeColor = highContrast ? SystemColors.WindowText : theme.ForegroundColor;
        _textBox.HintColor = _count.ForeColor = highContrast ? SystemColors.WindowText : theme.MenuStateForegroundColor;
        _borderColor = highContrast ? SystemColors.WindowText : theme.MenuBorderColor;
        _focusColor = highContrast ? SystemColors.Highlight : theme.ForegroundColor;
        Invalidate(true);
    }

    internal void ApplyTextScale(int percent)
    {
        OwnedFont.Apply(this, new Font(
            SystemFonts.MessageBoxFont.FontFamily,
            UiScale.ScaledFontSize(SystemFonts.MessageBoxFont.SizeInPoints, percent),
            SystemFonts.MessageBoxFont.Style), ref _scaledFont);

        Height = _textBox.PreferredHeight + 4 * Gap;
        PerformLayout();
    }

    private void ApplyFilter()
    {
        SensorTreeFilter filter = SensorTreeFilter.Parse(_textBox.Text);
        bool wasFiltered = _model.Matches != null;
        if (filter == null && !wasFiltered)
            return;

        if (!wasFiltered)
        {
            _expansion = _tree.AllNodes.Where(node => node.Children.Count > 0).ToDictionary(node => node.Tag, node => node.IsExpanded);
            _firstRow = ScrollBar.Value;
        }

        // A filter that leaves selected rows out does not forget them.
        bool hasSelected = wasFiltered && HasUserChangedSelection();
        if (!wasFiltered || hasSelected)
            _selection = _tree.SelectedNodes.OrderByDescending(node => node == _tree.SelectedNode).Select(node => node.Tag).ToList();
        _isNewSelection = hasSelected || (wasFiltered && _isNewSelection);

        // The tree opens every node it reads, so all matches are in view.
        _model.SetFilter(filter);

        _tree.BeginUpdate();
        try
        {
            if (filter == null)
                RestoreExpansion();

            RestoreSelection();
        }
        finally
        {
            _tree.EndUpdate();
        }

        if (filter != null)
            return;

        // The user goes on with what they found, or back to the page they left.
        if (_isNewSelection && _selectedRows.Count > 0)
            _tree.ScrollTo(_selectedRows[0]);
        else
            ScrollBar.Value = Math.Max(ScrollBar.Minimum, Math.Min(_firstRow, ScrollBar.Maximum - ScrollBar.LargeChange + 1));
    }

    // The tree also drops selected rows, when it reads them again. A row the user deselected is still there.
    private bool HasUserChangedSelection() =>
        _tree.SelectedNodes.Except(_selectedRows).Any() ||
        _selectedRows.Any(row => !row.IsSelected && _tree.FindNodeByTag(row.Tag) == row);

    private void RestoreExpansion()
    {
        foreach (TreeNodeAdv node in _tree.AllNodes)
        {
            if (_expansion.TryGetValue(node.Tag, out bool expanded))
                node.IsExpanded = expanded;
            else if (node.Tag is IExpandPersistNode { Expanded: false })
                node.IsExpanded = false; // It arrived while the filter was active.
        }
    }

    private void RestoreSelection()
    {
        _selectedRows = new List<TreeNodeAdv>();
        foreach (object tag in _selection)
        {
            TreeNodeAdv row = _tree.FindNodeByTag(tag);
            if (row == null)
                continue;

            // The earlier expansion comes first, so a sensor in a closed group leaves the group selected.
            for (TreeNodeAdv parent = row.Parent; parent != null; parent = parent.Parent)
            {
                if (!parent.IsExpanded)
                    row = parent;
            }

            row.IsSelected = true;
            _selectedRows.Add(row);
        }
    }

    private void SelectFirstMatch()
    {
        TreeNodeAdv match = _model.Matches == null ? null : _tree.AllNodes.FirstOrDefault(node => node.Tag is SensorNode);
        if (match == null)
            return;

        _tree.SelectedNode = match;
        _selectedRows.Clear(); // It is the user's choice, also when it was selected before.
        _tree.Focus();
    }

    private void TextBox_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.KeyData)
        {
            case Keys.Enter:
            case Keys.Down:
                SelectFirstMatch();
                break;
            case Keys.Escape:
                _textBox.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData != Keys.Escape || _model.Matches == null)
            return;

        _textBox.Clear();
        e.Handled = true;
    }

    // A click on a row that is selected already changes nothing in the tree, but it is the user's choice.
    private void Tree_MouseUp(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _tree.GetNodeAt(e.Location)?.IsSelected == true)
            _selectedRows.Clear();
    }

    private void Model_MatchesChanged(object sender, EventArgs e)
    {
        SensorTreeMatches matches = _model.Matches;
        _count.Text = matches == null
            ? string.Empty
            : $"{matches.Shown} of {matches.Total}" + (matches.Hidden > 0 ? $" + {matches.Hidden} hidden" : string.Empty);
        _textBox.AccessibleDescription = _count.Text;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);

        // A label sizes itself taller than the text box, which would cover the border.
        Rectangle text = Rectangle.Inflate(Box, -Gap, -Gap);
        int countWidth = _count.Text.Length == 0 ? 0 : Math.Min(_count.PreferredWidth, text.Width);
        _count.SetBounds(text.Right - countWidth, text.Top, countWidth, text.Height);
        _textBox.SetBounds(text.Left, text.Top, text.Width - countWidth, text.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_textBox.Focused ? _focusColor : _borderColor);
        Rectangle box = Box;
        e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        ApplyTheme();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _scaledFont?.Dispose();
    }

    /// <summary>
    /// Shows a hint in the theme's colour while it is empty. The placeholder of the base class does not exist on
    /// .NET Framework and is always the system's grey, which is hard to read on a dark theme.
    /// </summary>
    private sealed class HintTextBox : TextBox
    {
        internal Color HintColor { get; set; }

        protected override void WndProc(ref Message m)
        {
            const int WM_PAINT = 0x000F;
            const int WM_PRINTCLIENT = 0x0318;

            base.WndProc(ref m);
            if ((m.Msg != WM_PAINT && m.Msg != WM_PRINTCLIENT) || Focused || TextLength > 0)
                return;

            using Graphics graphics = m.Msg == WM_PAINT ? Graphics.FromHwnd(Handle) : Graphics.FromHdc(m.WParam);
            TextRenderer.DrawText(graphics, "Find sensor (Ctrl+F)", Font, ClientRectangle, HintColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }
}
