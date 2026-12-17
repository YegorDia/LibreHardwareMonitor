using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class TrackingForm : Form
{
    private readonly SensorTrackerService _trackerService;
    private readonly IComputer _computer;
    private readonly UnitManager _unitManager;
    private readonly ListView _listView;
    private readonly Timer _refreshTimer;
    private readonly ToolStripMenuItem _stopResumeItem;
    private readonly ToolStripMenuItem _finishLearningItem;
    private readonly ToolStripMenuItem _restartLearningItem;
    private ISensor _contextSensor;

    public TrackingForm(SensorTrackerService trackerService, IComputer computer, UnitManager unitManager)
    {
        _trackerService = trackerService;
        _computer = computer;
        _unitManager = unitManager;

        Text = "Sensor Tracking";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1000, 440);
        MinimumSize = new Size(640, 260);

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false
        };

        AddColumn("Sensor", 170);
        AddColumn("Hardware", 150);
        AddColumn("Type", 100);
        AddColumn("Status", 80);
        AddColumn("Learning", 100);
        AddColumn("Samples", 70);
        AddColumn("Current", 90);
        AddColumn("Baseline", 120);
        AddColumn("Threshold", 170);
        AddColumn("Range", 120);
        AddColumn("Alerts", 60);

        ContextMenuStrip contextMenu = new ContextMenuStrip();

        ToolStripMenuItem settingsItem = new ToolStripMenuItem("Settings…");
        settingsItem.Click += delegate { OpenSettingsFor(_contextSensor ?? GetSelectedSensor()); };
        contextMenu.Items.Add(settingsItem);

        ToolStripMenuItem trendItem = new ToolStripMenuItem("Trend…");
        trendItem.Click += delegate { OpenTrendFor(_contextSensor ?? GetSelectedSensor()); };
        contextMenu.Items.Add(trendItem);
        contextMenu.Items.Add(new ToolStripSeparator());

        _stopResumeItem = new ToolStripMenuItem("Stop Tracking");
        _stopResumeItem.Click += delegate
        {
            ISensor sensor = _contextSensor ?? GetSelectedSensor();
            if (sensor == null)
                return;

            _trackerService.SetTracked(sensor, !_trackerService.IsTracked(sensor));
            _trackerService.Save();
            RefreshList();
        };
        contextMenu.Items.Add(_stopResumeItem);

        _finishLearningItem = new ToolStripMenuItem("Finish Learning");
        _finishLearningItem.Click += delegate
        {
            ISensor sensor = _contextSensor ?? GetSelectedSensor();
            if (sensor == null)
                return;

            _trackerService.FinishLearning(sensor);
            _trackerService.Save();
            RefreshList();
        };
        contextMenu.Items.Add(_finishLearningItem);

        _restartLearningItem = new ToolStripMenuItem("Restart Learning");
        _restartLearningItem.Click += delegate
        {
            ISensor sensor = _contextSensor ?? GetSelectedSensor();
            if (sensor == null)
                return;

            _trackerService.RestartLearning(sensor);
            _trackerService.Save();
            RefreshList();
        };
        contextMenu.Items.Add(_restartLearningItem);

        ToolStripMenuItem removeItem = new ToolStripMenuItem("Remove Tracker");
        removeItem.Click += delegate
        {
            ISensor sensor = _contextSensor ?? GetSelectedSensor();
            if (sensor == null)
                return;

            _trackerService.RemoveTracker(sensor);
            _trackerService.Save();
            RefreshList();
        };
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(removeItem);
        _listView.ContextMenuStrip = contextMenu;

        _listView.MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
                return;

            ListViewHitTestInfo hit = _listView.HitTest(e.Location);
            ListViewItem item = hit != null ? hit.Item : null;
            _contextSensor = item != null ? item.Tag as ISensor : null;

            if (item != null)
            {
                foreach (ListViewItem li in _listView.Items)
                    li.Selected = ReferenceEquals(li, item);
            }
        };

        contextMenu.Opening += delegate
        {
            ListViewHitTestInfo hit = _listView.HitTest(_listView.PointToClient(Cursor.Position));
            ListViewItem hitItem = hit != null ? hit.Item : null;
            if (hitItem != null)
                _contextSensor = hitItem.Tag as ISensor;

            if (_contextSensor == null)
                _contextSensor = GetSelectedSensor();

            _refreshTimer.Stop();
            UpdateContextMenuItemStates();
        };
        contextMenu.Closed += delegate
        {
            _refreshTimer.Start();
            RefreshList();
        };

        _listView.DoubleClick += delegate { OpenSettingsFor(GetSelectedSensor()); };

        Controls.Add(_listView);

        _refreshTimer = new Timer { Interval = 1500 };
        _refreshTimer.Tick += delegate { RefreshList(); };
        _refreshTimer.Start();

        VisibleChanged += delegate { _refreshTimer.Enabled = Visible; };
        FormClosed += delegate { _refreshTimer.Dispose(); };

        RefreshList();
    }

    private void AddColumn(string text, int width)
    {
        _listView.Columns.Add(text, width, HorizontalAlignment.Left);
    }

    private ISensor GetSelectedSensor()
    {
        return _listView.SelectedItems.Count > 0 ? _listView.SelectedItems[0].Tag as ISensor : null;
    }

    private void UpdateContextMenuItemStates()
    {
        ISensor sensor = _contextSensor;
        TrackerState state = sensor != null ? _trackerService.GetState(sensor) : null;

        _stopResumeItem.Text = sensor != null && _trackerService.IsTracked(sensor)
            ? "Stop Tracking"
            : "Resume Tracking";
        _stopResumeItem.Enabled = sensor != null;

        _finishLearningItem.Enabled = state != null && state.Frozen == null && state.N > 0;

        _restartLearningItem.Enabled = state != null;
    }

    private void OpenSettingsFor(ISensor sensor)
    {
        if (sensor == null)
            return;

        using (TrackerSettingsForm settingsForm = new TrackerSettingsForm(_trackerService, sensor, _unitManager))
            settingsForm.ShowDialog(this);

        RefreshList();
    }

    private void OpenTrendFor(ISensor sensor)
    {
        if (sensor == null)
            return;

        TrackerState state = _trackerService.GetState(sensor);
        if (state == null)
            return;

        using (TrendPlotForm trendForm = new TrendPlotForm(sensor, state, _unitManager))
            trendForm.ShowDialog(this);
    }

    private void RefreshList()
    {
        string selectedKey = GetSelectedSensor()?.Identifier.ToString();

        List<ISensor> sensors = new List<ISensor>();
        _computer.Accept(new SensorVisitor(s => sensors.Add(s)));

        _listView.BeginUpdate();
        _listView.Items.Clear();

        int learning = 0;
        int active = 0;
        int alerting = 0;
        int paused = 0;

        foreach (ISensor sensor in sensors)
        {
            TrackerState state = _trackerService.GetState(sensor);
            if (state == null)
                continue;

            ListViewItem item = new ListViewItem(sensor.Name);
            item.Tag = sensor;
            item.SubItems.Add(sensor.Hardware.Name);
            item.SubItems.Add(TypeNode.GetDisplayName(sensor.SensorType));

            TrackerPhase phase = state.Phase;
            string statusText;
            Color statusColor;
            switch (phase)
            {
                case TrackerPhase.Alerting:
                    statusText = "ALERT";
                    statusColor = Color.Firebrick;
                    alerting++;
                    break;
                case TrackerPhase.Active:
                    statusText = "Active";
                    statusColor = Color.Green;
                    active++;
                    break;
                case TrackerPhase.Learning:
                    statusText = "Learning";
                    statusColor = Color.SteelBlue;
                    learning++;
                    break;
                default:
                    statusText = "Paused";
                    statusColor = Color.Gray;
                    paused++;
                    break;
            }

            item.SubItems.Add(statusText);
            item.ForeColor = statusColor;

            item.SubItems.Add(state.Frozen != null
                ? $"done ({state.DaysWithData.Count} d)"
                : $"{state.DaysWithData.Count}/{state.Config.LearningDaysTarget} d");

            item.SubItems.Add(state.SampleCount.ToString());
            item.SubItems.Add(FormatValue(sensor, sensor.Value));

            string baseline = "—";
            if (state.Frozen != null)
            {
                double stdDev = state.Frozen.StdDev;
                if (sensor.SensorType == SensorType.Temperature && _unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit)
                    stdDev *= 1.8;

                baseline = $"{FormatValue(sensor, (float)state.Frozen.Mean)} ± {stdDev:F1}";
            }

            item.SubItems.Add(baseline);

            string threshold = "—";
            if (state.Config.AnomalyCheckingEnabled && state.TryGetThresholdBounds(out float lowBound, out float highBound))
            {
                string lowText = !float.IsNaN(lowBound) ? FormatValue(sensor, lowBound) : null;
                string highText = !float.IsNaN(highBound) ? FormatValue(sensor, highBound) : null;

                if (lowText != null && highText != null)
                    threshold = $"↓ {lowText} / ↑ {highText}";
                else if (highText != null)
                    threshold = $"↑ {highText}";
                else
                    threshold = $"↓ {lowText}";
            }

            item.SubItems.Add(threshold);

            string range = (float.IsNaN(state.Min) || float.IsNaN(state.Max))
                ? "—"
                : $"{FormatValue(sensor, state.Min)} – {FormatValue(sensor, state.Max)}";
            item.SubItems.Add(range);

            item.SubItems.Add(state.AlertCount.ToString());

            _listView.Items.Add(item);
        }

        _listView.EndUpdate();

        if (selectedKey != null)
        {
            foreach (ListViewItem item in _listView.Items)
            {
                if ((item.Tag as ISensor)?.Identifier.ToString() == selectedKey)
                {
                    item.Selected = true;
                    break;
                }
            }
        }

        int total = learning + active + alerting + paused;
        Text = $"Sensor Tracking — {total} tracked · {learning} learning · {active} active · {alerting} alerting · {paused} paused";
    }

    private string FormatValue(ISensor sensor, float? value)
    {
        if (!value.HasValue)
            return "—";

        float v = value.Value;
        switch (sensor.SensorType)
        {
            case SensorType.Temperature when _unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit:
                return $"{v * 1.8 + 32:F1} °F";
            case SensorType.Temperature:
                return $"{v:F1} °C";
            case SensorType.Load:
            case SensorType.Level:
            case SensorType.Control:
            case SensorType.Humidity:
                return $"{v:F1} %";
            case SensorType.Fan:
                return $"{v:F0} RPM";
            case SensorType.Clock:
                return $"{v:F1} MHz";
            case SensorType.Voltage:
                return $"{v:F3} V";
            case SensorType.Power:
                return $"{v:F1} W";
            case SensorType.Data:
                return UnitManager.BytesToString(v);
            default:
                return $"{v:F1}";
        }
    }
}