using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

public class AlertRecord
{
    public DateTime TimestampLocal;
    public string SensorName;
    public string HardwareName;
    public string SensorType;
    public float Value;
    public double BaselineMean;
    public float Threshold;
    public AnomalyDirection Direction;
}

public class SensorAlertLog
{
    private const string FileName = "SensorAlerts.csv";
    private const int MaxRecent = 500;
    private const long MaxCsvBytes = 5L * 1024 * 1024;

    private readonly object _lock = new object();
    private readonly List<AlertRecord> _recent = new List<AlertRecord>();
    private readonly string _csvPath;
    private bool _headerEnsured;

    public SensorAlertLog(string csvPath = null)
    {
        _csvPath = csvPath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
    }

    public string CsvPath => _csvPath;

    public IReadOnlyList<AlertRecord> Recent
    {
        get { lock (_lock) return new List<AlertRecord>(_recent); }
    }

    public void Log(ISensor sensor, TrackerState state)
    {
        if (sensor == null || state == null)
            return;

        FrozenBaseline frozen = state.Frozen;
        double mean = frozen != null ? frozen.Mean : double.NaN;

        AlertRecord record = new AlertRecord
        {
            TimestampLocal = DateTime.Now,
            SensorName = sensor.Name,
            HardwareName = sensor.Hardware != null ? sensor.Hardware.Name : null,
            SensorType = sensor.SensorType.ToString(),
            Value = sensor.Value.GetValueOrDefault(),
            BaselineMean = mean,
            Threshold = ComputeThreshold(state, mean),
            Direction = state.Config.Direction
        };

        AppendToCsv(record);

        lock (_lock)
        {
            _recent.Add(record);
            if (_recent.Count > MaxRecent)
                _recent.RemoveAt(0);
        }
    }

    private static float ComputeThreshold(TrackerState state, double mean)
    {
        float threshold = (float)(mean * state.Config.MarginPercent / 100.0);
        if (state.Config.DeltaAbsolute.HasValue)
            threshold = Math.Max(threshold, state.Config.DeltaAbsolute.Value);

        return threshold;
    }

    private void AppendToCsv(AlertRecord record)
    {
        try
        {
            RotateIfNeeded();

            if (!_headerEnsured)
            {
                EnsureHeader();
                _headerEnsured = true;
            }

            string line = string.Join(",",
                record.TimestampLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Quote(record.SensorName),
                Quote(record.HardwareName),
                record.SensorType,
                record.Value.ToString("F2", CultureInfo.InvariantCulture),
                record.BaselineMean.ToString("F2", CultureInfo.InvariantCulture),
                record.Threshold.ToString("F2", CultureInfo.InvariantCulture),
                record.Direction.ToString());

            File.AppendAllText(_csvPath, line + Environment.NewLine);
        }
        catch
        {
        }
    }

    private void RotateIfNeeded()
    {
        try
        {
            FileInfo info = new FileInfo(_csvPath);
            if (info.Exists && info.Length >= MaxCsvBytes)
            {
                string oldPath = _csvPath + ".old";
                File.Delete(oldPath);
                File.Move(_csvPath, oldPath);
                _headerEnsured = false;
            }
        }
        catch
        {
        }
    }

    private void EnsureHeader()
    {
        try
        {
            if (!File.Exists(_csvPath) || new FileInfo(_csvPath).Length == 0)
                File.AppendAllText(_csvPath,
                    "Timestamp,Sensor,Hardware,Type,Value,BaselineMean,Threshold,Direction" + Environment.NewLine);
        }
        catch
        {
        }
    }

    private static string Quote(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        if (value.IndexOf(',') >= 0 || value.IndexOf('"') >= 0 || value.IndexOf('\n') >= 0)
            return "\"" + value.Replace("\"", "\"\"") + "\"";

        return value;
    }

    public List<AlertRecord> LoadFromCsv()
    {
        List<AlertRecord> records = new List<AlertRecord>();

        try
        {
            if (!File.Exists(_csvPath))
                return records;

            string[] lines = File.ReadAllLines(_csvPath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                    continue;

                if (i == 0 && lines[i].StartsWith("Timestamp,", StringComparison.Ordinal))
                    continue;

                List<string> fields = ParseCsvLine(lines[i]);
                if (fields.Count < 8)
                    continue;

                AlertRecord record = new AlertRecord
                {
                    TimestampLocal = DateTime.TryParse(fields[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime timestamp) ? timestamp : DateTime.MinValue,
                    SensorName = fields[1],
                    HardwareName = fields[2],
                    SensorType = fields[3],
                    Value = float.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : 0f,
                    BaselineMean = double.TryParse(fields[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double mean) ? mean : double.NaN,
                    Threshold = float.TryParse(fields[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float threshold) ? threshold : 0f,
                    Direction = Enum.TryParse(fields[7], out AnomalyDirection direction) ? direction : AnomalyDirection.Both
                };

                records.Add(record);
            }
        }
        catch
        {
        }

        return records;
    }

    private static List<string> ParseCsvLine(string line)
    {
        List<string> fields = new List<string>();
        StringBuilder current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}