using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class AlertsForm : Form
{
    private readonly SensorAlertLog _alertLog;
    private readonly ListView _listView;
    private readonly Timer _refreshTimer;

    public AlertsForm(SensorAlertLog alertLog)
    {
        _alertLog = alertLog;

        Text = "Sensor Alerts";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 440);
        MinimumSize = new Size(620, 260);

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false
        };

        AddColumn("Time", 145);
        AddColumn("Sensor", 150);
        AddColumn("Hardware", 160);
        AddColumn("Type", 100);
        AddColumn("Value", 75);
        AddColumn("Baseline", 75);
        AddColumn("Threshold", 75);
        AddColumn("Direction", 75);

        FlowLayoutPanel buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 8, 8, 8)
        };
        Button openButton = new Button { Text = "Open CSV File", AutoSize = true };
        openButton.Click += delegate { OpenCsv(); };
        Button refreshButton = new Button { Text = "Refresh", AutoSize = true };
        refreshButton.Click += delegate { RefreshList(); };
        buttonPanel.Controls.Add(openButton);
        buttonPanel.Controls.Add(refreshButton);

        TableLayoutPanel layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));
        layout.Controls.Add(_listView, 0, 0);
        layout.Controls.Add(buttonPanel, 0, 1);
        Controls.Add(layout);

        _refreshTimer = new Timer { Interval = 4000 };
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

    private void RefreshList()
    {
        List<AlertRecord> records = _alertLog.LoadFromCsv();

        _listView.BeginUpdate();
        _listView.Items.Clear();

        for (int i = records.Count - 1; i >= 0; i--)
        {
            AlertRecord record = records[i];

            ListViewItem item = new ListViewItem(record.TimestampLocal.ToString("yyyy-MM-dd HH:mm:ss"));
            item.SubItems.Add(record.SensorName);
            item.SubItems.Add(record.HardwareName);
            item.SubItems.Add(record.SensorType);
            item.SubItems.Add(record.Value.ToString("F1"));
            item.SubItems.Add(double.IsNaN(record.BaselineMean) ? "—" : record.BaselineMean.ToString("F1"));
            item.SubItems.Add(record.Threshold.ToString("F1"));
            item.SubItems.Add(record.Direction.ToString());
            _listView.Items.Add(item);
        }

        _listView.EndUpdate();

        Text = $"Sensor Alerts — {records.Count} recorded";
    }

    private void OpenCsv()
    {
        try
        {
            if (File.Exists(_alertLog.CsvPath))
                Process.Start(new ProcessStartInfo(_alertLog.CsvPath) { UseShellExecute = true });
        }
        catch
        {
        }
    }
}