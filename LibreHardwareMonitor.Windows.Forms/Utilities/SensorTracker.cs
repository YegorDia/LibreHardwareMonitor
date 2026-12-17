using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

public sealed class SensorTrackerService
{
    private readonly object _lock = new object();
    private readonly Dictionary<string, TrackerState> _trackers = new Dictionary<string, TrackerState>();
    private readonly IComputer _computer;
    private readonly SensorTrackersStore _store;
    private readonly SensorVisitor _visitor;

    private DateTime _lastUpdateUtc = DateTime.UtcNow;
    private DateTime _lastSaveUtc = DateTime.UtcNow;
    private bool _dirty;

    public event Action<ISensor, TrackerState> AnomalyDetected;

    public SensorTrackerService(IComputer computer, SensorTrackersStore store)
    {
        _computer = computer;
        _store = store;
        _visitor = new SensorVisitor(SampleSensor);
    }

    public void Load()
    {
        lock (_lock)
        {
            _trackers.Clear();
            foreach (KeyValuePair<string, TrackerState> pair in _store.Load())
                _trackers[pair.Key] = pair.Value;
        }
    }

    public void Save()
    {
        Dictionary<string, TrackerState> snapshot;
        lock (_lock)
            snapshot = new Dictionary<string, TrackerState>(_trackers);

        _store.Save(snapshot);
    }

    public void Update()
    {
        DateTime nowUtc = DateTime.UtcNow;
        double deltaSeconds = (nowUtc - _lastUpdateUtc).TotalSeconds;
        _lastUpdateUtc = nowUtc;

        if (deltaSeconds < 0 || deltaSeconds > 60)
            deltaSeconds = 0;

        if (deltaSeconds > 0)
        {
            lock (_lock)
            {
                foreach (TrackerState state in _trackers.Values)
                {
                    if (state.Config.Enabled)
                        state.RuntimeSeconds += deltaSeconds;
                }
            }
        }

        _computer.Accept(_visitor);

        if (_dirty && (nowUtc - _lastSaveUtc).TotalMinutes >= 5)
        {
            _lastSaveUtc = nowUtc;
            _dirty = false;
            Save();
        }
    }

    public bool IsTracked(ISensor sensor)
    {
        lock (_lock)
            return _trackers.TryGetValue(sensor.Identifier.ToString(), out TrackerState state) && state.Config.Enabled;
    }

    public void SetTracked(ISensor sensor, bool tracked, TrackerConfig config = null)
    {
        lock (_lock)
        {
            string key = sensor.Identifier.ToString();

            if (!tracked)
            {
                if (_trackers.TryGetValue(key, out TrackerState existing))
                    existing.Config.Enabled = false;

                _dirty = true;
                return;
            }

            if (!_trackers.TryGetValue(key, out TrackerState state))
            {
                state = new TrackerState();
                _trackers[key] = state;
            }

            if (config != null)
                state.Config = config;

            state.Config.Enabled = true;
            _dirty = true;
        }
    }

    public TrackerState GetState(ISensor sensor)
    {
        lock (_lock)
            return _trackers.TryGetValue(sensor.Identifier.ToString(), out TrackerState state) ? state : null;
    }

    public void UpdateConfig(ISensor sensor, TrackerConfig config)
    {
        lock (_lock)
        {
            if (_trackers.TryGetValue(sensor.Identifier.ToString(), out TrackerState state))
                state.Config = config;

            _dirty = true;
        }
    }

    public void RemoveTracker(ISensor sensor)
    {
        lock (_lock)
        {
            _trackers.Remove(sensor.Identifier.ToString());
            _dirty = true;
        }
    }

    public bool FinishLearning(ISensor sensor)
    {
        lock (_lock)
        {
            if (!_trackers.TryGetValue(sensor.Identifier.ToString(), out TrackerState state))
                return false;

            if (state.Frozen != null || state.N == 0)
                return false;

            state.Frozen = new FrozenBaseline
            {
                SampleCount = state.SampleCount,
                Mean = state.Mean,
                StdDev = state.StdDev,
                Min = state.Min,
                Max = state.Max,
                Percentile1 = state.Histogram.Percentile(1),
                Percentile99 = state.Histogram.Percentile(99),
                FrozenUtc = DateTime.UtcNow
            };

            _dirty = true;
            return true;
        }
    }

    public void RestartLearning(ISensor sensor)
    {
        lock (_lock)
        {
            if (!_trackers.TryGetValue(sensor.Identifier.ToString(), out TrackerState state))
                return;

            state.Frozen = null;
            state.N = 0;
            state.Mean = 0;
            state.M2 = 0;
            state.Min = float.NaN;
            state.Max = float.NaN;
            state.Histogram = new Histogram(64);
            state.SampleCount = 0;
            state.DaysWithData.Clear();
            state.InAlert = false;
            state.ConsecutiveDeviant = 0;
            state.ConsecutiveNormal = 0;
            state.PendingHigh = float.NaN;
            state.PendingHighCount = 0;
            state.PendingLow = float.NaN;
            state.PendingLowCount = 0;
            state.EpisodeHigh = float.NaN;
            state.EpisodeLow = float.NaN;

            _dirty = true;
        }
    }

    private void SampleSensor(ISensor sensor)
    {
        TrackerState state;
        lock (_lock)
        {
            if (!_trackers.TryGetValue(sensor.Identifier.ToString(), out state) || !state.Config.Enabled)
                return;
        }

        DateTime nowLocal = DateTime.Now;

        if ((nowLocal - state.LastSampleLocal).TotalSeconds < state.Config.SampleIntervalSeconds)
            return;

        state.LastSampleLocal = nowLocal;

        float? value = sensor.Value;
        if (!value.HasValue)
            return;

        if (!IsValuePlausible(sensor.SensorType, value.Value))
        {
            lock (_lock)
                state.InvalidSampleCount++;
            return;
        }

        float sample = value.Value;
        string day = nowLocal.ToString("yyyy-MM-dd");

        lock (_lock)
        {
            state.DaysWithData.Add(day);

            if (IsDeviant(state, sample))
            {
                state.PendingHigh = float.NaN;
                state.PendingHighCount = 0;
                state.PendingLow = float.NaN;
                state.PendingLowCount = 0;
            }
            else
            {
                UpdateStatistics(state, sample);
                UpdateDaily(state, day, sample);
                UpdateRange(state, sample);
            }

            CheckLearningCompletion(state);
            CheckAnomaly(state, sensor, sample);
        }
    }

    private static void UpdateStatistics(TrackerState state, float value)
    {
        state.N++;
        double delta = value - state.Mean;
        state.Mean += delta / state.N;
        state.M2 += delta * (value - state.Mean);

        state.Histogram.Add(value);
        state.SampleCount++;
    }

    private static void UpdateRange(TrackerState state, float value)
    {
        int widenAfter = state.Config.DebounceSamples + 1;

        if (float.IsNaN(state.Max))
        {
            state.Max = value;
        }
        else if (value > state.Max)
        {
            state.PendingHighCount++;
            if (float.IsNaN(state.PendingHigh) || value > state.PendingHigh)
                state.PendingHigh = value;

            if (state.PendingHighCount >= widenAfter)
            {
                state.Max = state.PendingHigh;
                state.PendingHigh = float.NaN;
                state.PendingHighCount = 0;
            }
        }
        else
        {
            state.PendingHighCount = 0;
            state.PendingHigh = float.NaN;
        }

        if (float.IsNaN(state.Min))
        {
            state.Min = value;
        }
        else if (value < state.Min)
        {
            state.PendingLowCount++;
            if (float.IsNaN(state.PendingLow) || value < state.PendingLow)
                state.PendingLow = value;

            if (state.PendingLowCount >= widenAfter)
            {
                state.Min = state.PendingLow;
                state.PendingLow = float.NaN;
                state.PendingLowCount = 0;
            }
        }
        else
        {
            state.PendingLowCount = 0;
            state.PendingLow = float.NaN;
        }
    }

    private static void UpdateDaily(TrackerState state, string day, float value)
    {
        if (!state.Daily.TryGetValue(day, out DailyAggregate aggregate))
        {
            aggregate = new DailyAggregate { Min = value, Max = value };
            state.Daily[day] = aggregate;
        }

        if (value < aggregate.Min)
            aggregate.Min = value;
        if (value > aggregate.Max)
            aggregate.Max = value;

        aggregate.Sum += value;
        aggregate.Count++;
    }

    private static void CheckLearningCompletion(TrackerState state)
    {
        if (state.Frozen != null)
            return;

        if (state.SampleCount < state.Config.MinSamples)
            return;

        bool targetReached = state.DaysWithData.Count >= state.Config.LearningDaysTarget;
        bool earlyEnabled = state.Config.AnomalyCheckingEnabled;

        if (targetReached || earlyEnabled)
        {
            state.Frozen = new FrozenBaseline
            {
                SampleCount = state.SampleCount,
                Mean = state.Mean,
                StdDev = state.StdDev,
                Min = state.Min,
                Max = state.Max,
                Percentile1 = state.Histogram.Percentile(1),
                Percentile99 = state.Histogram.Percentile(99),
                FrozenUtc = DateTime.UtcNow
            };
        }
    }

    private static bool IsDeviant(TrackerState state, float value)
    {
        if (!state.Config.AnomalyCheckingEnabled || state.Frozen == null)
            return false;

        if (!state.TryGetThresholdBounds(out float lower, out float upper))
            return false;

        return (!float.IsNaN(upper) && value > upper) || (!float.IsNaN(lower) && value < lower);
    }

    private void CheckAnomaly(TrackerState state, ISensor sensor, float value)
    {
        if (!state.Config.AnomalyCheckingEnabled || state.Frozen == null)
            return;

        bool deviant = IsDeviant(state, value);

        if (deviant)
        {
            if (state.TryGetThresholdBounds(out float episodeLower, out float episodeUpper))
            {
                if (!float.IsNaN(episodeUpper) && value > episodeUpper)
                {
                    if (float.IsNaN(state.EpisodeHigh) || value > state.EpisodeHigh)
                        state.EpisodeHigh = value;
                }
                if (!float.IsNaN(episodeLower) && value < episodeLower)
                {
                    if (float.IsNaN(state.EpisodeLow) || value < state.EpisodeLow)
                        state.EpisodeLow = value;
                }
            }

            state.ConsecutiveDeviant++;
            state.ConsecutiveNormal = 0;

            if (!state.InAlert && state.ConsecutiveDeviant >= state.Config.DebounceSamples)
            {
                if ((DateTime.UtcNow - state.LastAlertUtc).TotalMinutes >= state.Config.CooldownMinutes)
                {
                    state.InAlert = true;
                    state.LastAlertUtc = DateTime.UtcNow;
                    state.AlertCount++;
                    _dirty = true;

                    AnomalyDetected?.Invoke(sensor, state);
                }
            }
        }
        else
        {
            state.ConsecutiveNormal++;
            state.ConsecutiveDeviant = 0;

            if (state.InAlert && state.ConsecutiveNormal >= state.Config.RecoverSamples)
            {
                state.InAlert = false;

                if (!float.IsNaN(state.EpisodeHigh) && (float.IsNaN(state.Max) || state.EpisodeHigh > state.Max))
                    state.Max = state.EpisodeHigh;
                if (!float.IsNaN(state.EpisodeLow) && (float.IsNaN(state.Min) || state.EpisodeLow < state.Min))
                    state.Min = state.EpisodeLow;

                state.EpisodeHigh = float.NaN;
                state.EpisodeLow = float.NaN;

                _dirty = true;
            }
        }
    }

    private static bool IsValuePlausible(SensorType type, float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return false;

        switch (type)
        {
            case SensorType.Temperature:
                return value > -273.15f && value < 500f;
            case SensorType.Load:
            case SensorType.Level:
            case SensorType.Control:
            case SensorType.Humidity:
                return value >= -5f && value <= 105f;
            case SensorType.Voltage:
                return value >= -100f && value <= 1000f;
            case SensorType.Current:
                return value >= -1000f && value <= 10000f;
            case SensorType.Power:
                return value >= -1000f && value <= 1000000f;
            case SensorType.Clock:
            case SensorType.Frequency:
                return value >= -1000f && value <= 10000000f;
            case SensorType.Fan:
                return value >= -1000f && value <= 200000f;
            case SensorType.Flow:
                return value >= -1000f && value <= 100000f;
            case SensorType.Factor:
                return value >= 0f && value <= 1000f;
            case SensorType.Noise:
                return value >= -100f && value <= 300f;
            case SensorType.Conductivity:
                return value >= -100f && value <= 1000000f;
            case SensorType.Data:
            case SensorType.Throughput:
            case SensorType.Energy:
            case SensorType.TimeSpan:
            case SensorType.Timing:
                return value >= -1f;
            default:
                return true;
        }
    }
}