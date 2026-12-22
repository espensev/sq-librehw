// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Drawing;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;

namespace LibreHardwareMonitor.Windows.Forms.UI;

internal class NodeToolTipProvider : IToolTipProvider
{
    public string GetToolTip(TreeNodeAdv node, NodeControl nodeControl)
    {
        string details = (node.Tag as Node)?.ToolTip;
        if (nodeControl is not BaseTextControl text || !IsCutOff(node, text))
            return details;

        return string.IsNullOrEmpty(details)
            ? text.GetLabel(node)
            : text.GetLabel(node) + Environment.NewLine + details;
    }

    private static bool IsCutOff(TreeNodeAdv node, BaseTextControl text)
    {
        TreeViewAdv tree = node.Tree;
        int columnRight = -tree.OffsetX;
        foreach (TreeColumn column in tree.Columns)
        {
            if (column.IsVisible)
                columnRight += column.Width;
            if (column == text.ParentColumn)
                break;
        }

        // The text is the last control of its column, so the tree reports its bounds at the column's right edge.
        Rectangle row = tree.GetNodeBoundsInClient(node);
        NodeControlInfo info = tree.GetNodeControlInfoAt(new Point(columnRight - 1, row.Top + row.Height / 2));
        return info.Control == text &&
               text.MeasureSize(node, new DrawContext { Font = tree.Font }).Width + text.LeftMargin > info.Bounds.Width;
    }
}