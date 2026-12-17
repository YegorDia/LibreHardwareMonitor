using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

public enum TrackerPhase
{
    Idle,

    Learning,

    Active,

    Alerting
}

public enum AnomalyDirection
{
    High,
    Low,
    Both
}

public enum TrackerMode
{
    Baseline,
    RangeTop,
    RangeBottom,
    P1,
    P99
}

public class TrackerConfig
{
    public bool Enabled = true;

    public bool AnomalyCheckingEnabled;

    public int LearningDaysTarget = 7;

    public int MinSamples = 100;

    public int SampleIntervalSeconds = 5;

    public float MarginPercent = 10f;

    public float? DeltaAbsolute;

    public AnomalyDirection Direction = AnomalyDirection.Both;

    public TrackerMode Mode = TrackerMode.Baseline;

    public int DebounceSamples = 3;

    public int CooldownMinutes = 15;

    public int RecoverSamples = 5;
}

public class DailyAggregate
{
    public float Min;
    public float Max;
    public double Sum;
    public long Count;

    public double Average => Count > 0 ? Sum / Count : double.NaN;
}

public class Histogram
{
    public int BinCount;
    public long[] Counts;
    public float Min;
    public float Max;
    public long Total;

    public Histogram()
    {
        BinCount = 64;
        Counts = new long[BinCount];
        Min = float.NaN;
        Max = float.NaN;
        Total = 0;
    }

    public Histogram(int binCount)
    {
        BinCount = Math.Max(2, binCount);
        Counts = new long[BinCount];
        Min = float.NaN;
        Max = float.NaN;
        Total = 0;
    }

    public void Add(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return;

        if (float.IsNaN(Min))
        {
            Min = value;
            Max = value;
        }
        else if (value < Min || value > Max)
        {
            Rebin(Math.Min(Min, value), Math.Max(Max, value));
        }

        Counts[BinIndex(value)]++;
        Total++;
    }

    public float Percentile(double percentile)
    {
        if (Total == 0 || float.IsNaN(Min))
            return float.NaN;

        long target = (long)Math.Ceiling(percentile / 100.0 * Total);
        if (target < 1)
            target = 1;

        long cumulative = 0;
        float range = Max - Min;
        float binWidth = range / BinCount;

        for (int i = 0; i < BinCount; i++)
        {
            cumulative += Counts[i];
            if (cumulative >= target)
                return Min + (i + 0.5f) * binWidth;
        }

        return Max;
    }

    private int BinIndex(float value)
    {
        float range = Max - Min;
        if (range <= 0f)
            return 0;

        int index = (int)((value - Min) / range * BinCount);
        if (index < 0)
            index = 0;
        if (index >= BinCount)
            index = BinCount - 1;

        return index;
    }

    private void Rebin(float newMin, float newMax)
    {
        long[] newCounts = new long[BinCount];
        float oldRange = Max - Min;
        float newRange = newMax - newMin;

        if (oldRange > 0f)
        {
            float oldBinWidth = oldRange / BinCount;
            for (int i = 0; i < BinCount; i++)
            {
                if (Counts[i] == 0)
                    continue;

                float oldCenter = Min + (i + 0.5f) * oldBinWidth;
                int newBin = (int)((oldCenter - newMin) / newRange * BinCount);
                if (newBin < 0)
                    newBin = 0;
                if (newBin >= BinCount)
                    newBin = BinCount - 1;

                newCounts[newBin] += Counts[i];
            }
        }
        else
        {
            newCounts[BinCount / 2] = Total;
        }

        Counts = newCounts;
        Min = newMin;
        Max = newMax;
    }
}

public class FrozenBaseline
{
    public long SampleCount;
    public double Mean;
    public double StdDev;
    public float Min;
    public float Max;
    public float Percentile1;
    public float Percentile99;
    public DateTime FrozenUtc;
}

public class TrackerState
{
    public TrackerConfig Config = new TrackerConfig();

    public double RuntimeSeconds;

    public HashSet<string> DaysWithData = new HashSet<string>();

    public long SampleCount;

    public long N;
    public double Mean;
    public double M2;
    public float Min = float.NaN;
    public float Max = float.NaN;
    public Histogram Histogram = new Histogram(64);

    public FrozenBaseline Frozen;

    public Dictionary<string, DailyAggregate> Daily = new Dictionary<string, DailyAggregate>();

    public bool InAlert;
    public int ConsecutiveDeviant;
    public int ConsecutiveNormal;
    public float PendingHigh = float.NaN;
    public int PendingHighCount;
    public float PendingLow = float.NaN;
    public int PendingLowCount;
    public float EpisodeHigh = float.NaN;
    public float EpisodeLow = float.NaN;
    public DateTime LastAlertUtc = DateTime.MinValue;
    public long AlertCount;
    public long InvalidSampleCount;

    public DateTime LastSampleLocal = DateTime.MinValue;

    [JsonIgnore]
    public double StdDev => N > 1 ? Math.Sqrt(M2 / (N - 1)) : 0.0;

    [JsonIgnore]
    public TrackerPhase Phase
    {
        get
        {
            if (!Config.Enabled)
                return TrackerPhase.Idle;
            if (InAlert)
                return TrackerPhase.Alerting;
            if (Frozen != null)
                return TrackerPhase.Active;
            return TrackerPhase.Learning;
        }
    }

    public double GetReferenceValue()
    {
        switch (Config.Mode)
        {
            case TrackerMode.RangeTop:
                return Max;
            case TrackerMode.RangeBottom:
                return Min;
            case TrackerMode.P1:
                return Histogram.Percentile(1);
            case TrackerMode.P99:
                return Histogram.Percentile(99);
            default:
                return Frozen != null ? Frozen.Mean : double.NaN;
        }
    }

    public float GetTolerance(float reference)
    {
        float tolerance = (float)(reference * Config.MarginPercent / 100.0);
        if (Config.DeltaAbsolute.HasValue)
            tolerance = Math.Max(tolerance, Config.DeltaAbsolute.Value);

        return tolerance;
    }

    public bool TryGetThresholdBounds(out float lower, out float upper)
    {
        lower = float.NaN;
        upper = float.NaN;

        double reference = GetReferenceValue();
        if (double.IsNaN(reference))
            return false;

        float tolerance = GetTolerance((float)reference);

        if (Config.Direction == AnomalyDirection.High || Config.Direction == AnomalyDirection.Both)
            upper = (float)reference + tolerance;
        if (Config.Direction == AnomalyDirection.Low || Config.Direction == AnomalyDirection.Both)
            lower = (float)reference - tolerance;

        return true;
    }
}