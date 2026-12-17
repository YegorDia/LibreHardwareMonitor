using System;
using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class TrackerSettingsForm : Form
{
    private readonly SensorTrackerService _trackerService;
    private readonly ISensor _sensor;
    private readonly TrackerState _state;
    private readonly UnitManager _unitManager;

    private CheckBox _anomalyCheckingCheck;
    private NumericUpDown _learningDays;
    private NumericUpDown _minSamples;
    private NumericUpDown _sampleInterval;
    private NumericUpDown _marginPercent;
    private ComboBox _mode;
    private ComboBox _direction;
    private CheckBox _useDeltaCheck;
    private NumericUpDown _delta;
    private NumericUpDown _debounce;
    private NumericUpDown _cooldown;
    private NumericUpDown _recover;
    private Label _statusLabel;
    private Label _baselineLabel;

    public TrackerSettingsForm(SensorTrackerService trackerService, ISensor sensor, UnitManager unitManager)
    {
        _trackerService = trackerService;
        _sensor = sensor;
        _state = trackerService.GetState(sensor);
        _unitManager = unitManager;

        Text = "Tracker Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 530);

        TrackerConfig config = _state != null ? _state.Config : new TrackerConfig();
        BuildUi(config);
        UpdateStatusLabels();
    }

    private void BuildUi(TrackerConfig config)
    {
        int y = 15;

        Label header = new Label
        {
            Text = $"{_sensor.Name}   ({_sensor.Hardware.Name} · {TypeNode.GetDisplayName(_sensor.SensorType)})",
            Font = new Font(Font, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(15, y)
        };
        Controls.Add(header);
        y += 26;

        _statusLabel = new Label
        {
            AutoSize = true,
            Location = new Point(15, y),
            ForeColor = Color.SteelBlue
        };
        Controls.Add(_statusLabel);
        y += 20;

        _baselineLabel = new Label
        {
            AutoSize = true,
            Location = new Point(15, y)
        };
        Controls.Add(_baselineLabel);
        y += 34;

        void AddRow(string labelText, Control control)
        {
            Label label = new Label
            {
                Text = labelText,
                AutoSize = false,
                Size = new Size(190, 23),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(15, y + 3)
            };
            Controls.Add(label);
            control.Location = new Point(210, y);
            Controls.Add(control);
            y += 30;
        }

        _anomalyCheckingCheck = new CheckBox
        {
            Text = "Enable anomaly checking",
            AutoSize = true,
            Checked = config.AnomalyCheckingEnabled,
            Location = new Point(15, y)
        };
        Controls.Add(_anomalyCheckingCheck);
        y += 34;

        AddRow("Learning days:", _learningDays = MakeNumeric(1, 365, 0, config.LearningDaysTarget));
        AddRow("Minimum samples:", _minSamples = MakeNumeric(1, 1000000, 0, config.MinSamples));
        AddRow("Sample interval (sec):", _sampleInterval = MakeNumeric(1, 3600, 0, config.SampleIntervalSeconds));
        AddRow("Margin (%):", _marginPercent = MakeNumeric(0, 1000, 1, config.MarginPercent));
        AddRow("Mode:", _mode = MakeMode(config.Mode));
        AddRow("Direction:", _direction = MakeDirection(config.Direction));

        _useDeltaCheck = new CheckBox
        {
            Text = "Use an absolute delta threshold",
            AutoSize = true,
            Checked = config.DeltaAbsolute.HasValue,
            Location = new Point(15, y)
        };
        Controls.Add(_useDeltaCheck);
        y += 30;

        AddRow("Delta value:", _delta = MakeNumeric(0, 1000000, 1, config.DeltaAbsolute.GetValueOrDefault(0)));
        _delta.Enabled = config.DeltaAbsolute.HasValue;
        _useDeltaCheck.CheckedChanged += delegate { _delta.Enabled = _useDeltaCheck.Checked; };

        AddRow("Debounce samples:", _debounce = MakeNumeric(1, 100, 0, config.DebounceSamples));
        AddRow("Cooldown (min):", _cooldown = MakeNumeric(0, 1440, 0, config.CooldownMinutes));
        AddRow("Recovery samples:", _recover = MakeNumeric(1, 100, 0, config.RecoverSamples));

        y += 12;
        Button saveButton = new Button
        {
            Text = "Save",
            Size = new Size(85, 28),
            Location = new Point(ClientSize.Width - 180, y)
        };
        saveButton.Click += Save_Click;
        Button cancelButton = new Button
        {
            Text = "Cancel",
            Size = new Size(85, 28),
            Location = new Point(ClientSize.Width - 90, y),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(saveButton);
        Controls.Add(cancelButton);

        AcceptButton = saveButton;
        CancelButton = cancelButton;
    }

    private NumericUpDown MakeNumeric(decimal min, decimal max, int decimalPlaces, float value)
    {
        decimal v = (decimal)value;
        decimal clamped = v < min ? min : (v > max ? max : v);
        return new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimalPlaces,
            Value = clamped,
            Width = 90
        };
    }

    private ComboBox MakeMode(TrackerMode mode)
    {
        ComboBox combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 120
        };
        combo.Items.AddRange(new object[] { "Baseline", "Range Top", "Range Bottom", "p1", "p99" });
        combo.SelectedIndex = (int)mode;
        return combo;
    }

    private ComboBox MakeDirection(AnomalyDirection direction)
    {
        ComboBox combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 120
        };
        combo.Items.AddRange(new object[] { "High", "Low", "Both" });
        combo.SelectedIndex = (int)direction;
        return combo;
    }

    private void UpdateStatusLabels()
    {
        if (_state == null)
        {
            _statusLabel.Text = "This sensor is not currently tracked.";
            _baselineLabel.Text = string.Empty;
            return;
        }

        TrackerConfig config = _state.Config;
        string statusText;
        switch (_state.Phase)
        {
            case TrackerPhase.Alerting:
                statusText = "Status: ALERT — deviating beyond the threshold.";
                _statusLabel.ForeColor = Color.Firebrick;
                break;
            case TrackerPhase.Active:
                statusText = "Status: Active — baseline frozen, monitoring.";
                _statusLabel.ForeColor = Color.Green;
                break;
            case TrackerPhase.Learning:
                statusText = $"Status: Learning — {_state.DaysWithData.Count}/{config.LearningDaysTarget} days, {_state.SampleCount} samples.";
                _statusLabel.ForeColor = Color.SteelBlue;
                break;
            default:
                statusText = "Status: Paused.";
                _statusLabel.ForeColor = Color.Gray;
                break;
        }

        _statusLabel.Text = statusText;

        if (_state.Frozen != null)
        {
            FrozenBaseline frozen = _state.Frozen;
            _baselineLabel.Text =
                $"Baseline: {frozen.Mean:F1} ± {frozen.StdDev:F1}   ·   range {frozen.Min:F1}–{frozen.Max:F1}   ·   p1 {frozen.Percentile1:F1} / p99 {frozen.Percentile99:F1}";
        }
        else
        {
            _baselineLabel.Text = "Baseline: not frozen yet (still learning).";
        }
    }

    private void Save_Click(object sender, EventArgs e)
    {
        TrackerConfig config = new TrackerConfig
        {
            Enabled = _state != null && _state.Config.Enabled,
            AnomalyCheckingEnabled = _anomalyCheckingCheck.Checked,
            LearningDaysTarget = (int)_learningDays.Value,
            MinSamples = (int)_minSamples.Value,
            SampleIntervalSeconds = (int)_sampleInterval.Value,
            MarginPercent = (float)_marginPercent.Value,
            DeltaAbsolute = _useDeltaCheck.Checked ? (float)_delta.Value : (float?)null,
            Direction = (AnomalyDirection)_direction.SelectedIndex,
            Mode = (TrackerMode)_mode.SelectedIndex,
            DebounceSamples = (int)_debounce.Value,
            CooldownMinutes = (int)_cooldown.Value,
            RecoverSamples = (int)_recover.Value
        };

        _trackerService.UpdateConfig(_sensor, config);
        _trackerService.Save();

        DialogResult = DialogResult.OK;
        Close();
    }
}