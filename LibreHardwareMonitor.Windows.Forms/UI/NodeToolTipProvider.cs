// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Text;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

internal class NodeToolTipProvider : IToolTipProvider
{
    private readonly SensorTrackerService _trackerService;

    public NodeToolTipProvider(SensorTrackerService trackerService)
    {
        _trackerService = trackerService;
    }

    public string GetToolTip(TreeNodeAdv node, NodeControl nodeControl)
    {
        string tip = (node.Tag as Node)?.ToolTip ?? string.Empty;

        SensorNode sensorNode = node.Tag as SensorNode;
        if (sensorNode != null && _trackerService != null)
        {
            TrackerState state = _trackerService.GetState(sensorNode.Sensor);
            if (state != null && state.Config.Enabled)
            {
                if (!string.IsNullOrEmpty(tip))
                    tip = tip.TrimEnd() + Environment.NewLine;
                tip += FormatTrackerInfo(sensorNode, state);
            }
        }

        return tip;
    }

    private static string FormatTrackerInfo(SensorNode sensorNode, TrackerState state)
    {
        var sb = new StringBuilder();

        sb.Append("Tracking: ");
        switch (state.Phase)
        {
            case TrackerPhase.Learning:
                sb.Append("Learning (").Append(state.DaysWithData.Count).Append('/').Append(state.Config.LearningDaysTarget).Append(" days)");
                break;
            case TrackerPhase.Active:
                sb.Append("Active");
                break;
            case TrackerPhase.Alerting:
                sb.Append("Alerting");
                break;
            default:
                sb.Append(state.Phase.ToString());
                break;
        }

        double baseline = state.Frozen != null ? state.Frozen.Mean : state.Mean;
        if (!double.IsNaN(baseline))
        {
            sb.AppendLine();
            sb.Append("Baseline: ").Append(sensorNode.ValueToString((float)baseline)).Append(state.Frozen != null ? " (frozen)" : " (running)");
        }

        sb.AppendLine();
        sb.Append("Margin: ±").Append(state.Config.MarginPercent.ToString("0.#")).Append('%');
        if (state.Config.DeltaAbsolute.HasValue)
            sb.Append(" / ").Append(sensorNode.ValueToString(state.Config.DeltaAbsolute.Value));

        if (state.AlertCount > 0)
        {
            sb.AppendLine();
            sb.Append("Alerts: ").Append(state.AlertCount);
        }

        return sb.ToString();
    }
}