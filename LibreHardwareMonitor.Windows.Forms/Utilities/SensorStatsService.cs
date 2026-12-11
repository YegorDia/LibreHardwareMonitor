using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

public sealed class SensorStatsService
{
    private readonly object _lock = new();
    private readonly Dictionary<string, AverageState> _averages = new();
    private readonly IComputer _computer;
    private readonly SensorVisitor _visitor;

    public SensorStatsService(IComputer computer)
    {
        _computer = computer ?? throw new ArgumentNullException(nameof(computer));
        _visitor = new SensorVisitor(SampleSensor);
    }

    public void Update()
    {
        _computer.Accept(_visitor);
    }

    private void SampleSensor(ISensor sensor)
    {
        float? value = sensor.Value;
        if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value))
            return;

        string key = sensor.Identifier.ToString();
        lock (_lock)
        {
            if (!_averages.TryGetValue(key, out AverageState state))
            {
                state = new AverageState();
                _averages[key] = state;
            }

            state.Sum += value.Value;
            state.Count++;
        }
    }

    public float? GetAverage(Identifier identifier)
    {
        if (identifier == null)
            return null;

        string key = identifier.ToString();
        lock (_lock)
        {
            if (_averages.TryGetValue(key, out AverageState state) && state.Count > 0)
                return (float)(state.Sum / state.Count);
        }

        return null;
    }

    public void Reset(Identifier identifier)
    {
        if (identifier == null)
            return;

        lock (_lock)
            _averages.Remove(identifier.ToString());
    }

    public void ResetAll()
    {
        lock (_lock)
            _averages.Clear();
    }

    private sealed class AverageState
    {
        public double Sum;
        public long Count;
    }
}