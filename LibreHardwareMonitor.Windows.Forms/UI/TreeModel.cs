// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aga.Controls.Tree;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class TreeModel : ITreeModel
{
    private readonly Node _root;
    private SensorTreeFilter _filter;
    private bool _forceVisible;

    public TreeModel()
    {
        _root = new Node { Model = this };
    }

    public TreePath GetPath(Node node)
    {
        if (node == _root)
            return TreePath.Empty;


        Stack<object> stack = new Stack<object>();
        while (node != _root)
        {
            stack.Push(node);
            node = node.Parent;
        }
        return new TreePath(stack.ToArray());
    }

    public Collection<Node> Nodes
    {
        get { return _root.Nodes; }
    }

    private Node GetNode(TreePath treePath)
    {
        Node parent = _root;
        foreach (object obj in treePath.FullPath)
        {
            if (!(obj is Node node) || node.Parent != parent)
                return null;
            parent = node;
        }
        return parent;
    }

    public IEnumerable GetChildren(TreePath treePath)
    {
        Node node = GetNode(treePath);
        if (node != null)
        {
            return node.Nodes.Where(n => Matches?.Nodes.Contains(n) ?? (_forceVisible || n.IsVisible)).ToList();
        }

        return Enumerable.Empty<Node>();
    }

    public bool IsLeaf(TreePath treePath)
    {
        return false;
    }

    public bool ForceVisible
    {
        get
        {
            return _forceVisible;
        }
        set
        {
            if (value != _forceVisible)
            {
                _forceVisible = value;
                OnStructureChanged(_root);
            }
        }
    }

    /// <summary>What the active filter found, or null while every sensor is listed.</summary>
    internal SensorTreeMatches Matches { get; private set; }

    /// <summary>Raised after a filter was set, removed, or applied again because the tree behind it changed.</summary>
    internal event EventHandler MatchesChanged;

    /// <summary>Lists only the sensors the filter finds, in their usual place. Null lists every sensor.</summary>
    internal void SetFilter(SensorTreeFilter filter)
    {
        _filter = filter;
        Matches = filter?.Apply(_root, _forceVisible);
        RaiseStructureChanged(_root);
        MatchesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies the filter again after a change below <paramref name="changed"/>. A change can bring in or take
    /// out the parents of a match, so the tree is told to read the closest node that is listed before and after.
    /// </summary>
    private void Refilter(Node changed)
    {
        HashSet<Node> before = Matches.Nodes;
        Matches = _filter.Apply(_root, _forceVisible);

        if (!Matches.Nodes.SetEquals(before))
        {
            while (changed != _root && !(before.Contains(changed) && Matches.Nodes.Contains(changed)))
                changed = changed.Parent;

            RaiseStructureChanged(changed);
        }

        MatchesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseStructureChanged(Node node)
    {
        StructureChanged?.Invoke(this, new TreeModelEventArgs(GetPath(node), new object[0]));
    }

#pragma warning disable 67
    public event EventHandler<TreeModelEventArgs> NodesChanged;
    public event EventHandler<TreePathEventArgs> StructureChanged;
    public event EventHandler<TreeModelEventArgs> NodesInserted;
    public event EventHandler<TreeModelEventArgs> NodesRemoved;
#pragma warning restore 67

    public void OnNodeChanged(Node parent, int index, Node node)
    {
        if (parent != null)
        {
            // The index counts nodes a filter leaves out, so a filtered tree finds the node itself.
            int[] indices = _filter == null ? new[] { index } : null;
            TreePath path = GetPath(parent);
            if (path != null)
                NodesChanged?.Invoke(this, new TreeModelEventArgs(path, indices, new object[] { node }));
        }
    }

    public void OnStructureChanged(Node node)
    {
        if (_filter != null)
            Refilter(node);
        else
            RaiseStructureChanged(node);
    }

    public void OnNodeInserted(Node parent, int index, Node node)
    {
        if (_filter != null)
        {
            Refilter(parent);
            return;
        }

        TreeModelEventArgs args = new TreeModelEventArgs(GetPath(parent), new[] { index }, new object[] { node });
        NodesInserted?.Invoke(this, args);
    }

    public void OnNodeRemoved(Node parent, int index, Node node)
    {
        if (_filter != null)
        {
            Refilter(parent);
            return;
        }

        TreeModelEventArgs args = new TreeModelEventArgs(GetPath(parent), new[] { index }, new object[] { node });
        NodesRemoved?.Invoke(this, args);
    }

}
